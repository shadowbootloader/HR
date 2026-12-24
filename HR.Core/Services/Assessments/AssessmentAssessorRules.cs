using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// قوانین ارزیاب هنگام ثبت نتیجه، و پنهان‌سازی هویت ارزیاب همتا در خواندن.
    /// نقش Admin/HR با <see cref="AppRoles.CanManagePeople(IEnumerable{string})"/> تشخیص داده می‌شود،
    /// نه با <see cref="CurrentUser.CanManagePeople"/> که برای هر مجوز نوشتن درست است.
    /// </summary>
    public static class AssessmentAssessorRules
    {
        public const string ConfidentialAssessorLabel = "ارزیاب محرمانه است.";
        public const string SelfAssessorInvalidMessage = "در خودارزیابی، ارزیاب باید خود کارمند باشد یا ثبت نشود.";
        public const string CannotAssessSelfMessage = "کارمند نمی‌تواند ارزیاب خودش باشد.";
        public const string ManagerAssessorInvalidMessage = "ارزیاب ارزیابی مدیر باید مدیر مستقیم کارمند باشد.";
        public const string PeerAssessorInvalidMessage =
            "ارزیاب همتا باید هم‌دپارتمان کارمند باشد یا هر دو عضو فعال یک پروژه فعال باشند.";
        public const string EmptyAssessorDeniedMessage = "ثبت این ارزیابی بدون ارزیاب مجاز نیست.";
        public const string UnlinkedAccountMessage =
            "حساب شما باید به کارمند وصل باشد تا بتوانید ارزیابی را ثبت کنید.";
        public const string IneligibleAssessorMessage =
            "شما برای ثبت این نوع ارزیابی برای این کارمند واجد شرایط نیستید.";
        public const string UnlinkedHrNotice =
            "حساب شما به کارمند وصل نیست؛ ارزیاب این ارزیابی ثبت نمی‌شود.";
        public const string IneligibleHrNotice =
            "شما برای این نوع ارزیابی واجد شرایط نیستید؛ ارزیاب ثبت نمی‌شود.";
        public const string MustNameSelfAssessorMessage =
            "فقط می‌توانید خودتان را به‌عنوان ارزیاب ثبت کنید.";
        public const string SelfResultDeniedMessage =
            "تا وقتی حساب دیگری می‌تواند این نتیجه را ثبت کند، ثبت ارزیابی مدیر، همتا یا ۳۶۰ درجه درباره خودتان مجاز نیست.";
        public const string SelfResultNotice =
            "شما در حال ثبت نتیجه درباره خودتان هستید.";
        public const string SelfResultAuditMessage =
            "نتیجه درباره خود ثبت شد و ارزیاب ذخیره نشد.";
        public const string SelfEnteredForAnotherAuditMessage =
            "خودارزیابی برای کارمند دیگر ثبت شد.";

        public static bool IsHrOrAdmin(IEnumerable<string>? roles)
            => AppRoles.CanManagePeople(roles);

        public static bool CanSeePeerAssessor(Guid assessedEmployeeId, Guid? assessorEmployeeId)
        {
            var current = AuthSession.Current;
            if (current == null)
                return false;
            if (current.EmployeeId == assessedEmployeeId)
                return false;
            if (assessorEmployeeId is Guid assessor && current.EmployeeId == assessor)
                return true;
            return IsHrOrAdmin(current.Roles);
        }

        public static bool ShouldHidePeerAssessor(string? evaluationType, Guid assessedEmployeeId, Guid? assessorEmployeeId)
            => EvaluationTypes.Normalize(evaluationType) == EvaluationTypes.Peer
                && assessorEmployeeId is Guid id
                && id != Guid.Empty
                && !CanSeePeerAssessor(assessedEmployeeId, assessorEmployeeId);

        public static void MaskAttempt(AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            if (!ShouldHidePeerAssessor(attempt.EvaluationType, attempt.EmployeeId, attempt.EvaluatorEmployeeId))
            {
                attempt.AssessorIdentityConfidential = false;
                if (string.IsNullOrWhiteSpace(attempt.AssessorIdentityLabel))
                    attempt.AssessorIdentityLabel = string.Empty;
                return;
            }

            attempt.EvaluatorEmployeeId = null;
            attempt.EvaluatorEmployee = null;
            attempt.AssessorIdentityConfidential = true;
            attempt.AssessorIdentityLabel = ConfidentialAssessorLabel;
        }

        public static void MaskAssignment(AssessmentAssignment assignment)
        {
            ArgumentNullException.ThrowIfNull(assignment);
            if (!ShouldHidePeerAssessor(assignment.EvaluationType, assignment.EmployeeId, assignment.EvaluatorEmployeeId))
            {
                assignment.AssessorIdentityConfidential = false;
                if (string.IsNullOrWhiteSpace(assignment.AssessorIdentityLabel))
                    assignment.AssessorIdentityLabel = string.Empty;
                return;
            }

            assignment.EvaluatorEmployeeId = null;
            assignment.EvaluatorEmployee = null;
            assignment.AssessorIdentityConfidential = true;
            assignment.AssessorIdentityLabel = ConfidentialAssessorLabel;
        }

        public static AssessmentAttempt DetachAndMaskAttempt(DbContext db, AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(attempt);
            var entry = db.Entry(attempt);
            if (entry.State != EntityState.Detached)
                entry.State = EntityState.Detached;
            MaskAttempt(attempt);
            return attempt;
        }

        public static AssessmentAssignment DetachAndMaskAssignment(DbContext db, AssessmentAssignment assignment)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(assignment);
            var entry = db.Entry(assignment);
            if (entry.State != EntityState.Detached)
                entry.State = EntityState.Detached;
            MaskAssignment(assignment);
            if (assignment.CompletedAttempt != null)
                MaskAttempt(assignment.CompletedAttempt);
            return assignment;
        }

        public static string? VisiblePeerEvidenceName(string? evaluationType, Guid assessedEmployeeId, string? storedName)
        {
            if (string.IsNullOrWhiteSpace(storedName))
                return storedName;
            if (EvaluationTypes.Normalize(evaluationType) != EvaluationTypes.Peer)
                return storedName;
            return CanSeePeerEvidenceName(assessedEmployeeId, storedName)
                ? storedName
                : ConfidentialAssessorLabel;
        }

        public static void MaskEvidence(AssessmentEvidence evidence, string? evaluationType)
        {
            ArgumentNullException.ThrowIfNull(evidence);
            if (evidence.AttemptId == null)
                return;
            evidence.RecordedBy = VisiblePeerEvidenceName(evaluationType, evidence.EmployeeId, evidence.RecordedBy);
            evidence.VerifiedBy = VisiblePeerEvidenceName(evaluationType, evidence.EmployeeId, evidence.VerifiedBy);
        }

        public static AssessmentEvidence DetachAndMaskEvidence(
            DbContext db,
            AssessmentEvidence evidence,
            string? evaluationType)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(evidence);
            var entry = db.Entry(evidence);
            if (entry.State != EntityState.Detached)
                entry.State = EntityState.Detached;
            MaskEvidence(evidence, evaluationType);
            return evidence;
        }

        public static async Task MaskEvidenceListAsync(
            PersonnelDbContext db,
            IReadOnlyList<AssessmentEvidence> rows)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(rows);
            var attemptIds = rows
                .Where(item => item.AttemptId.HasValue)
                .Select(item => item.AttemptId!.Value)
                .Distinct()
                .ToArray();
            if (attemptIds.Length == 0)
                return;

            var types = await db.AssessmentAttempts.AsNoTracking()
                .Where(item => attemptIds.Contains(item.AttemptId))
                .ToDictionaryAsync(item => item.AttemptId, item => item.EvaluationType);

            foreach (var row in rows)
            {
                if (row.AttemptId is Guid attemptId && types.TryGetValue(attemptId, out var evaluationType))
                    MaskEvidence(row, evaluationType);
            }
        }

        private static bool CanSeePeerEvidenceName(Guid assessedEmployeeId, string storedName)
        {
            var current = AuthSession.Current;
            if (current == null)
                return false;
            if (current.EmployeeId == assessedEmployeeId)
                return false;
            if (IsHrOrAdmin(current.Roles))
                return true;
            return AssessmentEvidenceService.IsCurrentSubmitter(storedName);
        }

        public static async Task<AttemptExecutionContext> ApplyRecordingRulesAsync(
            PersonnelDbContext db,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(context);

            var evaluationType = EvaluationTypes.Normalize(context.EvaluationType);
            var evaluatorId = NormalizeId(context.EvaluatorEmployeeId);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            if (evaluationType == EvaluationTypes.TechnicalExam
                && actorEmployeeId == employeeId)
            {
                evaluatorId = null;
            }
            else if (evaluationType == EvaluationTypes.Self)
            {
                if (evaluatorId is Guid namedSelf && namedSelf != employeeId)
                    throw new InvalidOperationException(SelfAssessorInvalidMessage);
                evaluatorId = actorEmployeeId == employeeId ? employeeId : null;
            }
            else if (!hrOrAdmin)
            {
                if (actorEmployeeId == null)
                    throw new InvalidOperationException(UnlinkedAccountMessage);
                if (evaluatorId is Guid namedOther && namedOther != actorEmployeeId.Value)
                    throw new InvalidOperationException(MustNameSelfAssessorMessage);
            }

            if (IsSelfRecordedHrResult(evaluationType, employeeId, actorEmployeeId, hrOrAdmin))
            {
                if (await HasAnotherResultRecorderAsync(db, employeeId, evaluationType))
                    throw new InvalidOperationException(SelfResultDeniedMessage);
                evaluatorId = null;
            }

            if (evaluatorId is Guid named)
            {
                if (!await IsEligibleAssessorAsync(db, employeeId, evaluationType, named))
                    throw new InvalidOperationException(IneligibleMessage(evaluationType, employeeId, named));
            }
            else if (evaluationType != EvaluationTypes.Self
                && !(evaluationType == EvaluationTypes.TechnicalExam && actorEmployeeId == employeeId)
                && !hrOrAdmin)
            {
                throw new InvalidOperationException(EmptyAssessorDeniedMessage);
            }

            if (evaluatorId == context.EvaluatorEmployeeId
                && evaluationType == context.EvaluationType)
            {
                return context;
            }

            return new AttemptExecutionContext
            {
                ProjectId = context.ProjectId,
                EvaluatorEmployeeId = evaluatorId,
                EvaluationType = evaluationType,
                EvaluationCycleId = context.EvaluationCycleId
            };
        }

        public static async Task<RecordingAssessorDecision> PrepareRecordingAssessorAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType)
        {
            ArgumentNullException.ThrowIfNull(db);
            var type = EvaluationTypes.Normalize(evaluationType);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            if (type == EvaluationTypes.Self)
            {
                return new RecordingAssessorDecision
                {
                    EvaluatorEmployeeId = actorEmployeeId == employeeId ? employeeId : null
                };
            }

            if (type == EvaluationTypes.TechnicalExam && actorEmployeeId == employeeId)
            {
                return new RecordingAssessorDecision { EvaluatorEmployeeId = null };
            }

            if (actorEmployeeId == null)
            {
                if (hrOrAdmin)
                {
                    return new RecordingAssessorDecision
                    {
                        EvaluatorEmployeeId = null,
                        Notice = UnlinkedHrNotice
                    };
                }

                throw new InvalidOperationException(UnlinkedAccountMessage);
            }

            if (await IsEligibleAssessorAsync(db, employeeId, type, actorEmployeeId.Value))
            {
                return new RecordingAssessorDecision { EvaluatorEmployeeId = actorEmployeeId };
            }

            if (hrOrAdmin)
            {
                if (IsSelfRecordedHrResult(type, employeeId, actorEmployeeId, hrOrAdmin))
                {
                    if (await HasAnotherResultRecorderAsync(db, employeeId, type))
                        throw new InvalidOperationException(SelfResultDeniedMessage);
                    return new RecordingAssessorDecision
                    {
                        EvaluatorEmployeeId = null,
                        Notice = SelfResultNotice
                    };
                }

                return new RecordingAssessorDecision
                {
                    EvaluatorEmployeeId = null,
                    Notice = IneligibleHrNotice
                };
            }

            throw new InvalidOperationException(IneligibleAssessorMessage);
        }

        public static void WriteCommittedRecordingAudit(AssessmentAttempt attempt)
        {
            try
            {
                WriteCommittedRecordingAuditCore(attempt);
            }
            catch (Exception)
            {
            }
        }

        private static void WriteCommittedRecordingAuditCore(AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            var type = EvaluationTypes.Normalize(attempt.EvaluationType);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            if (type == EvaluationTypes.Self && actorEmployeeId != attempt.EmployeeId)
            {
                WriteRecordingAudit(
                    attempt,
                    "SelfEnteredForAnother",
                    SelfEnteredForAnotherAuditMessage,
                    enteredForAnother: true,
                    selfRecord: false);
                return;
            }

            if (IsSelfRecordedHrResult(type, attempt.EmployeeId, actorEmployeeId, hrOrAdmin)
                && attempt.EvaluatorEmployeeId == null)
            {
                WriteRecordingAudit(
                    attempt,
                    "SelfRecord",
                    SelfResultAuditMessage,
                    enteredForAnother: false,
                    selfRecord: true);
            }
        }

        private static bool IsSelfRecordedHrResult(
            string evaluationType,
            Guid employeeId,
            Guid? actorEmployeeId,
            bool hrOrAdmin)
            => hrOrAdmin
                && actorEmployeeId == employeeId
                && evaluationType is EvaluationTypes.Manager or EvaluationTypes.Peer or EvaluationTypes.ThreeSixty;

        private static async Task<bool> HasAnotherResultRecorderAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string evaluationType)
        {
            var catalog = await AssessmentEvidenceService.LoadReviewerCatalogAsync(db);
            foreach (var candidate in catalog.OtherAccountsThatCanWrite(employeeId))
            {
                if (candidate.IsHrOrAdmin)
                    return true;
                if (candidate.EmployeeId is Guid linked
                    && linked != Guid.Empty
                    && await IsEligibleAssessorAsync(db, employeeId, evaluationType, linked))
                {
                    return true;
                }
            }

            return false;
        }

        private static void WriteRecordingAudit(
            AssessmentAttempt attempt,
            string operation,
            string message,
            bool enteredForAnother,
            bool selfRecord)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Information",
                Category = "Assessments.Attempt",
                Operation = operation,
                EntityType = "AssessmentAttempt",
                EntityId = attempt.AttemptId.ToString(),
                Outcome = "success",
                Message = message,
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Context = new Dictionary<string, string>
                {
                    ["employeeId"] = attempt.EmployeeId.ToString(),
                    ["attemptId"] = attempt.AttemptId.ToString(),
                    ["evaluationType"] = EvaluationTypes.Normalize(attempt.EvaluationType),
                    ["enteredForAnother"] = enteredForAnother ? "true" : "false",
                    ["selfRecord"] = selfRecord ? "true" : "false",
                    ["noOtherRecorder"] = selfRecord ? "true" : "false"
                }
            });
        }

        public static async Task<bool> IsEligibleAssessorAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string evaluationType,
            Guid assessorEmployeeId)
        {
            if (assessorEmployeeId == Guid.Empty)
                return false;

            var type = EvaluationTypes.Normalize(evaluationType);
            if (type == EvaluationTypes.Self)
                return assessorEmployeeId == employeeId;

            if (assessorEmployeeId == employeeId)
                return false;

            if (type == EvaluationTypes.Manager)
            {
                var managerId = await ResolveManagerEmployeeIdAsync(db, employeeId);
                return managerId == assessorEmployeeId;
            }

            if (type == EvaluationTypes.Peer)
                return await ArePeersAsync(db, employeeId, assessorEmployeeId);

            return type is EvaluationTypes.ThreeSixty or EvaluationTypes.TechnicalExam;
        }

        public static async Task<Guid?> ResolveManagerEmployeeIdAsync(PersonnelDbContext db, Guid employeeId)
        {
            var supplement = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .Select(item => new { item.DirectManagerEmployeeId, item.DepartmentId })
                .FirstOrDefaultAsync();

            if (supplement?.DirectManagerEmployeeId is Guid direct && direct != Guid.Empty)
                return direct == employeeId ? null : direct;

            if (supplement?.DepartmentId is not short departmentId)
                return null;

            var departments = await db.Departments.AsNoTracking()
                .Select(item => new { item.DepartmentId, item.ParentDepartmentId, item.ManagerEmployeeId })
                .ToListAsync();
            var byId = departments.ToDictionary(item => item.DepartmentId);

            var seen = new HashSet<short>();
            short? current = departmentId;
            while (current is short id)
            {
                if (!seen.Add(id))
                    return null;
                if (!byId.TryGetValue(id, out var department))
                    return null;

                if (department.ManagerEmployeeId is Guid manager
                    && manager != Guid.Empty
                    && manager != employeeId)
                {
                    return manager;
                }

                current = department.ParentDepartmentId;
            }

            return null;
        }

        private static async Task<bool> ArePeersAsync(
            PersonnelDbContext db,
            Guid employeeId,
            Guid assessorEmployeeId)
        {
            var departments = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId || item.EmployeeId == assessorEmployeeId)
                .Select(item => new { item.EmployeeId, item.DepartmentId })
                .ToListAsync();
            var employeeDept = departments.FirstOrDefault(item => item.EmployeeId == employeeId)?.DepartmentId;
            var assessorDept = departments.FirstOrDefault(item => item.EmployeeId == assessorEmployeeId)?.DepartmentId;
            if (employeeDept != null && employeeDept == assessorDept)
                return true;

            var employeeProjects = db.ProjectMembers.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && item.IsActive)
                .Select(item => item.ProjectId);
            return await db.ProjectMembers.AsNoTracking()
                .AnyAsync(item =>
                    item.EmployeeId == assessorEmployeeId
                    && item.IsActive
                    && employeeProjects.Contains(item.ProjectId)
                    && item.Project.Status == ProjectStatuses.Active);
        }

        private static string IneligibleMessage(string evaluationType, Guid employeeId, Guid assessorEmployeeId)
        {
            if (evaluationType == EvaluationTypes.Self)
                return SelfAssessorInvalidMessage;
            if (assessorEmployeeId == employeeId)
                return CannotAssessSelfMessage;
            if (evaluationType == EvaluationTypes.Manager)
                return ManagerAssessorInvalidMessage;
            if (evaluationType == EvaluationTypes.Peer)
                return PeerAssessorInvalidMessage;
            return CannotAssessSelfMessage;
        }

        private static Guid? NormalizeId(Guid? value)
            => value is Guid id && id != Guid.Empty ? id : null;
    }

    public sealed class RecordingAssessorDecision
    {
        public Guid? EvaluatorEmployeeId { get; init; }
        public string? Notice { get; init; }
    }
}
