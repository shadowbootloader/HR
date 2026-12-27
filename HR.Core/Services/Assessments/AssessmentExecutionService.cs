using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Context-aware assignment, project evaluations, attempt submission, expiry, and cancellation.
    /// Writes require people management. Reads require a signed-in session and honor self-scoping.
    /// Each operation opens its own context from <see cref="IDbContextFactory{TContext}"/>.
    /// </summary>
    public sealed class AssessmentExecutionService
    {
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingAssignmentMessage = "اختصاص آزمون یافت نشد.";
        public const string DuplicateAssignmentMessage = "این آزمون همین حالا برای این کارمند در انتظار است و دوباره اختصاص داده نمی‌شود.";
        public const string SubmittedCancelMessage = "اختصاص ارسال‌شده قابل لغو نیست.";
        public const string TerminalCancelMessage = "این اختصاص در وضعیت پایانی است و لغو نمی‌شود.";
        public const string EmptyProjectMembersMessage = "این پروژه عضو فعالی برای ارزیابی ندارد.";
        public const string MissingAssessmentCodeMessage = "شناسه آزمون الزامی است.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public AssessmentExecutionService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public string? LastRecordingAuditWarning { get; private set; }

        public StoredAttemptResult? LastSavedAttempt { get; private set; }

        public async Task<AssessmentAssignment> AssignContextualAsync(ContextualAssignmentRequest request)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(request);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            try
            {
                var assignment = await AssignCoreAsync(db, request);
                await db.SaveChangesAsync();
                return AssessmentAssessorRules.DetachAndMaskAssignment(db, assignment);
            }
            catch (Exception ex)
            {
                WriteAssignmentRefusalAudit(request.EmployeeId, ex);
                throw;
            }
        }

        public async Task<IReadOnlyList<AssessmentAssignment>> AssignProjectEvaluationsAsync(ProjectEvaluationAssignRequest request)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(request);
            if (request.ProjectId <= 0)
                throw new InvalidOperationException(AssessmentAttemptPersistence.ProjectMissingMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                await AssessmentAttemptPersistence.RequireActiveProjectMembershipAsync(
                    db, request.ProjectId, Guid.Empty, requireMembership: false);

                var members = await db.ProjectMembers.AsNoTracking()
                    .Where(item => item.ProjectId == request.ProjectId && item.IsActive)
                    .Select(item => item.EmployeeId)
                    .Distinct()
                    .ToListAsync();
                if (members.Count == 0)
                    throw new InvalidOperationException(EmptyProjectMembersMessage);

                var created = new List<AssessmentAssignment>(members.Count);
                foreach (var employeeId in members)
                {
                    created.Add(await AssignCoreAsync(db, new ContextualAssignmentRequest
                    {
                        EmployeeId = employeeId,
                        AssessmentCode = request.AssessmentCode,
                        DueDate = request.DueDate,
                        ProjectId = request.ProjectId,
                        EvaluatorEmployeeId = request.EvaluatorEmployeeId,
                        EvaluationType = request.EvaluationType,
                        EvaluationCycleId = request.EvaluationCycleId,
                        ExpiresAt = request.ExpiresAt
                    }));
                }

                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                foreach (var assignment in created)
                    AssessmentAssessorRules.DetachAndMaskAssignment(db, assignment);
                return created;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                WriteAssignmentRefusalAudit(request.ProjectId.ToString(), ex);
                throw;
            }
        }

        public Task<Guid> SubmitAttemptWithContextAsync(ContextualAttemptSave save)
            => EncryptedAudit.WatchOutcomeAsync(
                "Assessments.Attempt",
                "SubmitAttemptWithContext",
                "AssessmentAttempt",
                async () =>
                {
                    var outcome = await SubmitAttemptWithContextCoreAsync(save);
                    return (outcome.AttemptId, !outcome.Replayed);
                },
                save?.Attempt?.EmployeeId.ToString());

        private async Task<(Guid AttemptId, bool Replayed)> SubmitAttemptWithContextCoreAsync(ContextualAttemptSave save)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(save);
            ArgumentNullException.ThrowIfNull(save.Attempt);
            LastRecordingAuditWarning = null;
            LastSavedAttempt = null;
            if (save.Attempt.EmployeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            var context = AttemptExecutionContext.From(save);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            AssessmentAccess.RequireRecordAttempt(save.Attempt.EmployeeId, save.EvaluationType);

            if (!await db.Employees.AnyAsync(employee => employee.EmployeeId == save.Attempt.EmployeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var replay = await AssessmentAttemptPersistence.ResolveReplayAsync(db, save.Attempt, context, invokeLookupHook: true);
            if (replay != null)
            {
                LastSavedAttempt = replay;
                return (replay.AttemptId, true);
            }

            AssessmentAttempt attempt;
            try
            {
                await AssessmentAttemptPersistence.ValidateContextAsync(
                    db, context, save.Attempt.EmployeeId, requireActiveProjectMembership: context.ProjectId != null, forRecording: true);
                context = await AssessmentAssessorRules.ApplyRecordingRulesAsync(db, save.Attempt.EmployeeId, context);

                var assessment = await AssessmentAttemptPersistence.LoadAssignableAsync(db, save.Attempt.AssessmentCode);
                var submittedAt = save.Attempt.SubmittedAt == default ? DateTime.UtcNow : save.Attempt.SubmittedAt;
                attempt = await AssessmentAttemptPersistence.BuildAttemptAsync(
                    db, assessment, save.Attempt, context, submittedAt);
            }
            catch (Exception)
            {
                var recovered = await AssessmentAttemptPersistence.ResolveReplayAsync(db, save.Attempt, context);
                if (recovered != null)
                {
                    LastSavedAttempt = recovered;
                    return (recovered.AttemptId, true);
                }
                throw;
            }

            await using var transaction = await db.Database.BeginTransactionAsync();
            try
            {
                db.AssessmentAttempts.Add(attempt);
                await AssessmentAttemptPersistence.CompleteMatchingAssignmentAsync(db, attempt);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
            }
            catch (Exception)
            {
                await transaction.RollbackAsync();
                AssessmentAttemptPersistence.DiscardAttemptGraph(db, attempt);
                var recovered = await AssessmentAttemptPersistence.ResolveReplayAsync(db, save.Attempt, context);
                if (recovered != null)
                {
                    LastSavedAttempt = recovered;
                    return (recovered.AttemptId, true);
                }
                throw;
            }

            LastRecordingAuditWarning = await AssessmentAssessorRules.ConfirmCommittedRecordingAuditAsync(attempt);
            LastSavedAttempt = AssessmentAttemptPersistence.ToStoredResult(attempt);
            return (attempt.AttemptId, false);
        }

        public async Task<int> ExpireOverdueAssignmentsAsync(DateTime? now = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            var instant = now ?? DateTime.UtcNow;

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var overdue = await db.AssessmentAssignments
                .Where(item => item.ExpiresAt != null
                    && item.ExpiresAt <= instant
                    && (item.Status == AssignmentStatuses.Assigned || item.Status == AssignmentStatuses.InProgress))
                .ToListAsync();
            foreach (var assignment in overdue)
                assignment.Status = AssignmentStatuses.Expired;

            if (overdue.Count > 0)
                await db.SaveChangesAsync();
            return overdue.Count;
        }

        public async Task<AssessmentAssignment> CancelAssignmentAsync(Guid assignmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assignmentId == Guid.Empty)
                throw new InvalidOperationException(MissingAssignmentMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);

            var assignment = await db.AssessmentAssignments.FirstOrDefaultAsync(item => item.AssignmentId == assignmentId)
                ?? throw new InvalidOperationException(MissingAssignmentMessage);

            var status = AssignmentStatuses.Normalize(assignment.Status);
            if (status == AssignmentStatuses.Submitted)
                throw new InvalidOperationException(SubmittedCancelMessage);
            if (AssignmentStatuses.IsTerminal(status))
                throw new InvalidOperationException(TerminalCancelMessage);

            assignment.Status = AssignmentStatuses.Cancelled;
            await db.SaveChangesAsync();
            return AssessmentAssessorRules.DetachAndMaskAssignment(db, assignment);
        }

        public async Task<ProjectAssessmentSnapshot> GetProjectAssessmentsAsync(int projectId)
        {
            AccessGuard.RequireAuthenticated();
            if (projectId <= 0)
                throw new InvalidOperationException(AssessmentAttemptPersistence.ProjectMissingMessage);

            await using var db = _factory.CreateDbContext();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            if (!await db.Projects.AsNoTracking().AnyAsync(item => item.Id == projectId))
                throw new InvalidOperationException(AssessmentAttemptPersistence.ProjectMissingMessage);

            var assignmentQuery = db.AssessmentAssignments.AsNoTracking()
                .Where(item => item.ProjectId == projectId);
            var attemptQuery = db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.ProjectId == projectId);

            if (EmployeeReadAccess.IsSelfScoped)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                if (selfId == null)
                {
                    assignmentQuery = assignmentQuery.Where(_ => false);
                    attemptQuery = attemptQuery.Where(_ => false);
                }
                else
                {
                    var employeeId = selfId.Value;
                    assignmentQuery = assignmentQuery.Where(item =>
                        item.EmployeeId == employeeId || item.EvaluatorEmployeeId == employeeId);
                    attemptQuery = attemptQuery.Where(item =>
                        item.EmployeeId == employeeId || item.EvaluatorEmployeeId == employeeId);
                }
            }

            var assignments = await assignmentQuery
                .OrderBy(item => item.AssignedAt)
                .ThenBy(item => item.AssignmentId)
                .ToListAsync();
            var attempts = await attemptQuery
                .OrderByDescending(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToListAsync();

            foreach (var assignment in assignments)
                AssessmentAssessorRules.MaskAssignment(assignment);
            foreach (var attempt in attempts)
                AssessmentAssessorRules.MaskAttempt(attempt);

            return new ProjectAssessmentSnapshot
            {
                ProjectId = projectId,
                Assignments = assignments,
                Attempts = attempts
            };
        }

        private static async Task<AssessmentAssignment> AssignCoreAsync(
            PersonnelDbContext db,
            ContextualAssignmentRequest request)
        {
            if (request.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);
            if (string.IsNullOrWhiteSpace(request.AssessmentCode))
                throw new InvalidOperationException(MissingAssessmentCodeMessage);

            var evaluationType = EvaluationTypes.Normalize(request.EvaluationType);
            var context = new AttemptExecutionContext
            {
                ProjectId = request.ProjectId,
                EvaluatorEmployeeId = request.EvaluatorEmployeeId,
                EvaluationType = evaluationType,
                EvaluationCycleId = request.EvaluationCycleId
            };

            if (!await db.Employees.AnyAsync(item => item.EmployeeId == request.EmployeeId && !item.IsDeleted))
                throw new InvalidOperationException(MissingEmployeeMessage);

            await AssessmentAttemptPersistence.ValidateContextAsync(
                db, context, request.EmployeeId, requireActiveProjectMembership: request.ProjectId != null);
            var storedAssessor = await AssessmentAssessorRules.ApplyAssignmentAssessorRulesAsync(
                db, request.EmployeeId, evaluationType, request.EvaluatorEmployeeId, request.ProjectId);

            var assessment = await AssessmentAttemptPersistence.LoadAssignableAsync(db, request.AssessmentCode.Trim());
            var existing = await db.AssessmentAssignments.FirstOrDefaultAsync(item =>
                item.EmployeeId == request.EmployeeId
                && item.AssessmentId == assessment.AssessmentId
                && item.EvaluationCycleId == request.EvaluationCycleId
                && item.EvaluationType == evaluationType
                && item.EvaluatorEmployeeId == storedAssessor
                && item.ProjectId == request.ProjectId);

            if (existing != null)
            {
                if (AssignmentStatuses.IsOpen(existing.Status))
                    throw new InvalidOperationException(DuplicateAssignmentMessage);

                ApplyAssignmentWrite(existing, request, storedAssessor, evaluationType);
                return existing;
            }

            if (storedAssessor != null)
            {
                var openEmptyAssessor = await db.AssessmentAssignments.FirstOrDefaultAsync(item =>
                    item.EmployeeId == request.EmployeeId
                    && item.AssessmentId == assessment.AssessmentId
                    && item.EvaluationCycleId == request.EvaluationCycleId
                    && item.EvaluationType == evaluationType
                    && item.ProjectId == request.ProjectId
                    && item.EvaluatorEmployeeId == null
                    && (item.Status == AssignmentStatuses.Assigned || item.Status == AssignmentStatuses.InProgress));
                if (openEmptyAssessor != null)
                {
                    ApplyAssignmentWrite(openEmptyAssessor, request, storedAssessor, evaluationType);
                    return openEmptyAssessor;
                }
            }

            var created = new AssessmentAssignment
            {
                AssignmentId = Guid.NewGuid(),
                EmployeeId = request.EmployeeId,
                AssessmentId = assessment.AssessmentId,
                DueDate = request.DueDate.Date,
                AssignedAt = DateTime.UtcNow,
                AssignedBy = AuthSession.ActorName,
                ProjectId = request.ProjectId,
                EvaluatorEmployeeId = storedAssessor,
                EvaluationType = evaluationType,
                EvaluationCycleId = request.EvaluationCycleId,
                Status = AssignmentStatuses.Assigned,
                ExpiresAt = request.ExpiresAt,
                CompletedAttemptId = null
            };
            db.AssessmentAssignments.Add(created);
            return created;
        }

        private static void ApplyAssignmentWrite(
            AssessmentAssignment existing,
            ContextualAssignmentRequest request,
            Guid? storedAssessor,
            string evaluationType)
        {
            existing.DueDate = request.DueDate.Date;
            existing.AssignedAt = DateTime.UtcNow;
            existing.AssignedBy = AuthSession.ActorName;
            existing.ProjectId = request.ProjectId;
            existing.EvaluatorEmployeeId = storedAssessor;
            existing.EvaluationType = evaluationType;
            existing.EvaluationCycleId = request.EvaluationCycleId;
            existing.Status = AssignmentStatuses.Assigned;
            existing.ExpiresAt = request.ExpiresAt;
            existing.CompletedAttemptId = null;
        }

        private static void WriteAssignmentRefusalAudit(Guid employeeId, Exception exception)
            => WriteAssignmentRefusalAudit(employeeId.ToString(), exception);

        private static void WriteAssignmentRefusalAudit(string entityId, Exception exception)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = exception is UnauthorizedAccessException ? "Warning" : "Error",
                Category = "Assessments.Assignment",
                Operation = "Assign",
                EntityType = "AssessmentAssignment",
                EntityId = entityId,
                Outcome = exception is UnauthorizedAccessException ? "denied" : "failure",
                Message = exception.Message,
                Exception = exception,
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel
            });
        }
    }
}
