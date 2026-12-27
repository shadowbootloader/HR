using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Shared attempt persistence for <see cref="AssessmentService"/> and <see cref="AssessmentExecutionService"/>.
    /// Callers own the transaction and authorization.
    /// </summary>
    internal static class AssessmentAttemptPersistence
    {
        public const string MaxAttemptsReachedMessage = "سقف تعداد تلاش این آزمون پر شده است.";
        public const string RetakeCooldownMessage = "هنوز فاصله لازم برای تلاش دوباره این آزمون نگذشته است.";
        public const string InvalidEvaluationTypeMessage = "نوع ارزیابی معتبر نیست.";
        public const string MissingEvaluatorMessage = "ارزیاب یافت نشد.";
        public const string ClosedCycleMessage = "چرخه ارزیابی بسته‌شده قابل استفاده نیست.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string CycleEndedMessage = "ثبت ارزیابی پس از تاریخ پایان چرخه ارزیابی ممکن نیست.";
        public const string DuplicateAttemptMessage = "نتیجه این آزمون قبلاً ثبت شده است.";
        public const string FinalizedResultMessage = "نتیجه این ارزیابی نهایی شده و ثبت دوباره ممکن نیست.";
        public const string MismatchedAttemptIdMessage = "شناسه این نتیجه با این ارزیابی هم‌خوان نیست.";
        public const string AttemptAlreadySavedDifferentAnswersMessage =
            "این آزمون قبلاً با پاسخ‌های قبلی ثبت شده است و تغییرهای جدید ذخیره نشدند. برای اصلاح، باید طبق محدودیت‌های معمول آزمون، یک تلاش تازه ثبت کنید.";
        public const string AttemptAlreadySavedDifferentAssessorMessage =
            "این آزمون قبلاً ثبت شده است و تغییر ارزیاب ذخیره نشد.";
        public const string NonResponseIdUsedByCompletedMessage =
            "این شناسه مربوط به نتیجه آزمون است و به‌عنوان ثبت بدون پاسخ قابل استفاده نیست.";
        public const string CompletedIdUsedByNonResponseMessage =
            "این شناسه مربوط به ثبت بدون پاسخ است و به‌عنوان نتیجه آزمون قابل استفاده نیست.";
        public const string NonResponseAlreadyRecordedMessage =
            "این شناسه قبلاً ثبت شده است.";
        public const string NonResponseAlreadyRecordedDifferentDispositionMessage =
            "این شناسه قبلاً با وضعیت دیگری ثبت شده است.";
        public const string CompletedResultExistsMessage =
            "برای این ارزیابی نتیجه تکمیل‌شده وجود دارد و ثبت بدون پاسخ ممکن نیست.";

        public static string OutOfRangeAnswerMessage(string questionCode)
            => $"پاسخ سؤال «{questionCode}» خارج از محدوده مجاز است.";

        public static async Task<AssessmentAttempt> BuildAttemptAsync(
            PersonnelDbContext db,
            Assessment assessment,
            AttemptSave save,
            AttemptExecutionContext context,
            DateTime submittedAt)
        {
            await EnforceAttemptRulesAsync(db, assessment, save.EmployeeId, context, submittedAt, save.StartedAt);
            RequireAnswersInRange(assessment, save.Answers);

            var scored = AssessmentAttemptScorer.Score(assessment, save.Answers);
            var attemptNumber = await NextAttemptNumberAsync(db, assessment.AssessmentId, save.EmployeeId, context);
            var attempt = new AssessmentAttempt
            {
                AttemptId = NormalizeAttemptId(save.AttemptId) ?? Guid.NewGuid(),
                AssessmentId = assessment.AssessmentId,
                EmployeeId = save.EmployeeId,
                Status = "Completed",
                StartedAt = save.StartedAt == default ? DateTime.UtcNow : save.StartedAt,
                SubmittedAt = submittedAt,
                TotalScore = scored.TotalScore,
                LevelLabel = scored.LevelLabel,
                Summary = scored.Summary,
                AssessmentVersion = assessment.Version < 1 ? 1 : assessment.Version,
                AssessmentTitleSnapshot = assessment.Title,
                AssessmentCategorySnapshot = assessment.Category,
                ProjectId = context.ProjectId,
                EvaluatorEmployeeId = context.EvaluatorEmployeeId,
                EvaluationType = context.EvaluationType,
                EvaluationCycleId = context.EvaluationCycleId,
                AttemptNumber = attemptNumber,
                ValidUntil = assessment.ValidityDays is int days && days >= 0
                    ? submittedAt.AddDays(days)
                    : null,
                RecordedByUserId = SessionRecorderUserId()
            };

            foreach (var answer in scored.Answers)
            {
                attempt.Answers.Add(new AssessmentAnswer
                {
                    AnswerId = Guid.NewGuid(),
                    QuestionId = answer.Question.QuestionId,
                    OptionId = answer.Option?.OptionId,
                    NumericValue = answer.NumericValue,
                    TextValue = answer.TextValue,
                    Score = answer.Score
                });
            }

            foreach (var dimension in scored.Dimensions)
            {
                attempt.DimensionScores.Add(new AttemptDimensionScore
                {
                    Id = Guid.NewGuid(),
                    AttemptId = attempt.AttemptId,
                    DimensionKey = dimension.DimensionKey,
                    CompetencyId = dimension.CompetencyId,
                    RawScore = dimension.RawScore,
                    MaxScore = dimension.MaxScore,
                    NormalizedScore = dimension.NormalizedScore
                });
            }

            return attempt;
        }

        public static async Task CompleteMatchingAssignmentAsync(
            PersonnelDbContext db,
            AssessmentAttempt attempt)
        {
            var assignments = await db.AssessmentAssignments
                .Where(item => item.EmployeeId == attempt.EmployeeId && item.AssessmentId == attempt.AssessmentId)
                .ToListAsync();

            var open = assignments.Where(item => AssignmentStatuses.IsOpen(item.Status)).ToList();
            var match = open.FirstOrDefault(item =>
                AssessmentAssignmentMatching.SameScope(item, attempt)
                && AssessmentAssignmentMatching.ExactAssessor(item, attempt));
            if (match == null)
            {
                match = open.FirstOrDefault(item =>
                    AssessmentAssignmentMatching.SameScope(item, attempt)
                    && AssessmentAssignmentMatching.SelfAssessorEquivalent(item, attempt));
            }

            if (match == null)
            {
                match = open.FirstOrDefault(item =>
                    AssessmentAssignmentMatching.SameScope(item, attempt)
                    && AssessmentAssignmentMatching.EmptyAssessorSlot(item));
            }

            // A Manager/Peer/ThreeSixty/TechnicalExam result must never close a Self assignment.
            if (match == null
                && EvaluationTypes.Normalize(attempt.EvaluationType) == EvaluationTypes.Self)
            {
                match = open.FirstOrDefault(AssessmentAssignmentMatching.IsLegacySelf);
            }

            if (match == null)
                return;

            match.Status = AssignmentStatuses.Submitted;
            match.CompletedAttemptId = attempt.AttemptId;
        }

        public static async Task<Assessment> LoadAssignableAsync(PersonnelDbContext db, string assessmentCode)
        {
            IQueryable<Assessment> assessed = db.Assessments
                .Include(item => item.Dimensions)
                .Include(item => item.Questions).ThenInclude(question => question.Options);
            if (AssessmentService.LoadsStoredLevels(assessmentCode))
                assessed = assessed.Include(item => item.Levels);

            var rows = await assessed.Where(item => item.Code == assessmentCode).ToListAsync();
            if (rows.Count == 0)
                throw new InvalidOperationException("آزمون پیدا نشد.");

            var live = rows
                .Where(item => item.IsActive
                    && !AssessmentStatuses.IsDraft(item.Status)
                    && !AssessmentStatuses.IsRetired(item.Status))
                .OrderByDescending(item => item.Version)
                .FirstOrDefault();
            if (live != null)
                return live;

            if (rows.Any(item => AssessmentStatuses.IsDraft(item.Status)))
                throw new InvalidOperationException("آزمون پیش‌نویس قابل اختصاص یا اجرا نیست.");
            if (rows.Any(item => AssessmentStatuses.IsRetired(item.Status)))
                throw new InvalidOperationException("آزمون بازنشسته قابل اختصاص یا اجرا نیست.");
            throw new InvalidOperationException("آزمون پیدا نشد.");
        }

        public static async Task ValidateContextAsync(
            PersonnelDbContext db,
            AttemptExecutionContext context,
            Guid employeeId,
            bool requireActiveProjectMembership,
            bool forRecording = false)
        {
            if (!EvaluationTypes.IsDefined(context.EvaluationType))
                throw new InvalidOperationException(InvalidEvaluationTypeMessage);

            if (context.EvaluatorEmployeeId is Guid evaluatorId)
            {
                if (!await db.Employees.AnyAsync(item => item.EmployeeId == evaluatorId && !item.IsDeleted))
                    throw new InvalidOperationException(MissingEvaluatorMessage);
            }

            if (context.EvaluationCycleId is Guid cycleId)
            {
                await RequireUsableCycleAsync(db, cycleId);
                if (forRecording)
                    await RequireCycleOpenForRecordingAsync(db, cycleId);
            }

            if (context.ProjectId is int projectId)
                await RequireActiveProjectMembershipAsync(db, projectId, employeeId, requireActiveProjectMembership);

            if (!forRecording && context.EvaluatorEmployeeId is Guid namedAssessor)
            {
                var evaluationType = EvaluationTypes.Normalize(context.EvaluationType);
                if (evaluationType is EvaluationTypes.Manager or EvaluationTypes.Peer
                    && namedAssessor != employeeId
                    && !await AssessmentAssessorRules.IsEligibleAssessorAsync(
                        db, employeeId, evaluationType, namedAssessor, context.ProjectId))
                {
                    throw new InvalidOperationException(
                        evaluationType == EvaluationTypes.Manager
                            ? AssessmentAssessorRules.ManagerAssessorInvalidMessage
                            : AssessmentAssessorRules.PeerAssessorInvalidMessage);
                }
            }
        }

        public static async Task RequireUsableCycleAsync(PersonnelDbContext db, Guid cycleId)
        {
            var cycle = await db.EvaluationCycles.AsNoTracking().FirstOrDefaultAsync(item => item.Id == cycleId)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleStatuses.IsClosed(cycle.Status) || !cycle.IsActive)
                throw new InvalidOperationException(ClosedCycleMessage);
        }

        public static async Task RequireCycleOpenForRecordingAsync(PersonnelDbContext db, Guid cycleId)
        {
            var cycle = await db.EvaluationCycles.AsNoTracking().FirstOrDefaultAsync(item => item.Id == cycleId)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleStatuses.IsClosed(cycle.Status) || !cycle.IsActive)
                throw new InvalidOperationException(ClosedCycleMessage);
            if (DateTime.Today > cycle.EndDate.Date)
                throw new InvalidOperationException(CycleEndedMessage);
        }

        public static async Task RequireActiveProjectMembershipAsync(
            PersonnelDbContext db,
            int projectId,
            Guid employeeId,
            bool requireMembership)
        {
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(item => item.Id == projectId)
                ?? throw new InvalidOperationException(ProjectMissingMessage);
            if (!string.Equals(project.Status, ProjectStatuses.Active, StringComparison.Ordinal))
                throw new InvalidOperationException(InactiveProjectMessage);

            if (!requireMembership)
                return;

            var member = await db.ProjectMembers.AsNoTracking().AnyAsync(item =>
                item.ProjectId == projectId && item.EmployeeId == employeeId && item.IsActive);
            if (!member)
                throw new InvalidOperationException(InactiveMemberMessage);
        }

        public const string ProjectMissingMessage = "پروژه یافت نشد.";
        public const string InactiveProjectMessage = "فقط پروژه فعال برای ارزیابی قابل استفاده است.";
        public const string InactiveMemberMessage = "کارمند عضو فعال این پروژه نیست.";

        public static void DiscardAttemptGraph(PersonnelDbContext db, AssessmentAttempt attempt)
        {
            foreach (var score in attempt.DimensionScores.ToList())
            {
                var scoreEntry = db.Entry(score);
                if (scoreEntry.State != EntityState.Detached)
                    scoreEntry.State = EntityState.Detached;
            }

            foreach (var answer in attempt.Answers.ToList())
            {
                var answerEntry = db.Entry(answer);
                if (answerEntry.State != EntityState.Detached)
                    answerEntry.State = EntityState.Detached;
            }

            var attemptEntry = db.Entry(attempt);
            if (attemptEntry.State != EntityState.Detached)
                attemptEntry.State = EntityState.Detached;
        }

        internal static Func<Task>? AfterUnmatchedReplayLookupForTests;

        public static Guid? NormalizeAttemptId(Guid? attemptId)
            => attemptId is Guid id && id != Guid.Empty ? id : null;

        public static async Task<StoredAttemptResult?> ResolveReplayAsync(
            PersonnelDbContext db,
            AttemptSave save,
            AttemptExecutionContext context,
            bool invokeLookupHook = false)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(save);
            ArgumentNullException.ThrowIfNull(context);

            var attemptId = NormalizeAttemptId(save.AttemptId);
            if (attemptId == null)
                return null;

            var existing = await db.AssessmentAttempts.AsNoTracking()
                .Include(item => item.Assessment)!.ThenInclude(item => item!.Questions).ThenInclude(question => question.Options)
                .Include(item => item.Answers).ThenInclude(answer => answer.Question)
                .Include(item => item.Answers).ThenInclude(answer => answer.Option)
                .FirstOrDefaultAsync(item => item.AttemptId == attemptId.Value);
            if (existing == null)
            {
                if (invokeLookupHook && AfterUnmatchedReplayLookupForTests != null)
                    await AfterUnmatchedReplayLookupForTests();
                return null;
            }

            if (!MatchesIdentity(existing, save.EmployeeId, save.AssessmentCode, context))
                throw new InvalidOperationException(MismatchedAttemptIdMessage);

            if (AssessmentResponseDispositions.IsNonResponse(existing.ResponseDisposition))
            {
                if (!await AssessmentNonResponseAccess.CanSeeAsync(db, existing.EmployeeId, existing.EvaluationType))
                    throw new InvalidOperationException(AssessmentNonResponseAccess.HiddenIdMessage);
                throw new InvalidOperationException(CompletedIdUsedByNonResponseMessage);
            }

            var answersMatch = AssessmentAttemptAnswerComparison.SameAsStored(existing, save.Answers);
            var assessorMatches = MatchesAssessor(existing, save.EmployeeId, context);
            if (!answersMatch)
                throw CreateAlreadySaved(existing, AttemptAlreadySavedDifferentAnswersMessage);
            if (!assessorMatches)
                throw CreateAlreadySaved(existing, AttemptAlreadySavedDifferentAssessorMessage);

            return ToStoredResult(existing);
        }

        /// <summary>
        /// شناسه حساب نشست جاری. از آرگومان فراخوان خوانده نمی‌شود.
        /// نشست بدون شناسه حساب، ردیف را خالی می‌گذارد.
        /// </summary>
        internal static Guid? SessionRecorderUserId()
        {
            var userId = AuthSession.Current?.UserId ?? Guid.Empty;
            return userId == Guid.Empty ? null : userId;
        }

        public static StoredAttemptResult ToStoredResult(AssessmentAttempt existing)
        {
            ArgumentNullException.ThrowIfNull(existing);
            return new StoredAttemptResult
            {
                AttemptId = existing.AttemptId,
                TotalScore = existing.TotalScore,
                LevelLabel = existing.LevelLabel,
                Summary = existing.Summary,
                SubmittedAt = existing.SubmittedAt
            };
        }

        private static AttemptAlreadySavedException CreateAlreadySaved(AssessmentAttempt existing, string message)
            => new(
                existing.AttemptId,
                message,
                existing.TotalScore,
                existing.LevelLabel,
                existing.Summary,
                existing.SubmittedAt);

        private static bool MatchesIdentity(
            AssessmentAttempt existing,
            Guid employeeId,
            string? assessmentCode,
            AttemptExecutionContext context)
        {
            ArgumentNullException.ThrowIfNull(existing);
            ArgumentNullException.ThrowIfNull(context);
            if (existing.EmployeeId != employeeId)
                return false;
            if (existing.Assessment == null
                || !string.Equals(existing.Assessment.Code, assessmentCode, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (existing.ProjectId != context.ProjectId)
                return false;
            if (existing.EvaluationCycleId != context.EvaluationCycleId)
                return false;
            return EvaluationTypes.Normalize(existing.EvaluationType) == EvaluationTypes.Normalize(context.EvaluationType);
        }

        private static bool MatchesAssessor(
            AssessmentAttempt existing,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            var storedAssessor = AssessmentAssessorRules.AssessorThatWouldBeStored(
                employeeId, context.EvaluationType, context.EvaluatorEmployeeId);
            if (EvaluationTypes.Normalize(context.EvaluationType) == EvaluationTypes.Self)
            {
                return SelfAssessorsMatch(
                    existing.EvaluatorEmployeeId,
                    storedAssessor,
                    employeeId);
            }

            return existing.EvaluatorEmployeeId == storedAssessor;
        }

        public static bool IsPrimaryKeyConflict(Exception exception)
        {
            for (var current = exception; current != null; current = current.InnerException)
            {
                var message = current.Message ?? string.Empty;
                if (message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("PRIMARY KEY", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase)
                    || message.Contains("2627", StringComparison.Ordinal)
                    || message.Contains("2601", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        public static Task EnsureAttemptAllowedAsync(
            PersonnelDbContext db,
            Assessment assessment,
            Guid employeeId,
            AttemptExecutionContext context,
            DateTime submittedAt,
            DateTime startedAt = default)
            => EnforceAttemptRulesAsync(db, assessment, employeeId, context, submittedAt, startedAt);

        private static async Task EnforceAttemptRulesAsync(
            PersonnelDbContext db,
            Assessment assessment,
            Guid employeeId,
            AttemptExecutionContext context,
            DateTime submittedAt,
            DateTime startedAt)
        {
            var prior = await ContextAttempts(db, assessment.AssessmentId, employeeId, context)
                .WhereCompletedResult()
                .Where(item => item.SubmittedAt != null)
                .OrderByDescending(item => item.SubmittedAt)
                .ToListAsync();

            if (assessment.MaxAttempts is int max && max >= 1 && prior.Count >= max)
                throw new InvalidOperationException(MaxAttemptsReachedMessage);

            if (assessment.RetakeCooldownDays is int cooldown && cooldown > 0 && prior.Count > 0)
            {
                var latest = prior[0].SubmittedAt!.Value;
                if (latest.AddDays(cooldown) > submittedAt)
                    throw new InvalidOperationException(RetakeCooldownMessage);
            }

            if (context.EvaluationCycleId != null && prior.Count > 0)
            {
                var priorIds = prior.Select(item => item.AttemptId).ToList();
                var finalized = await db.AssessmentAppeals.AsNoTracking().AnyAsync(appeal =>
                    priorIds.Contains(appeal.AttemptId)
                    && (appeal.Status == AppealStatuses.Upheld
                        || appeal.Status == AppealStatuses.Adjusted
                        || appeal.Status == AppealStatuses.Rejected));
                if (finalized)
                    throw new InvalidOperationException(FinalizedResultMessage);
            }

            if (startedAt != default
                && !string.Equals(assessment.Code, SelfAssessmentCatalog.Code, StringComparison.OrdinalIgnoreCase)
                && prior.Any(item => item.StartedAt == startedAt))
                throw new InvalidOperationException(DuplicateAttemptMessage);
        }

        private static void RequireAnswersInRange(Assessment assessment, IReadOnlyList<AnswerSave>? answers)
        {
            if (answers == null)
                return;

            var byCode = new Dictionary<string, AssessmentQuestion>(StringComparer.OrdinalIgnoreCase);
            foreach (var question in assessment.Questions)
            {
                if (!string.IsNullOrWhiteSpace(question.Code))
                    byCode.TryAdd(question.Code, question);
            }

            foreach (var answer in answers)
            {
                if (answer?.NumericValue is not double value)
                    continue;
                if (string.IsNullOrWhiteSpace(answer.QuestionCode))
                    continue;
                if (!byCode.TryGetValue(answer.QuestionCode, out var question))
                    continue;

                var type = question.QuestionType?.Trim() ?? string.Empty;
                if (!IsRangedQuestion(type))
                    continue;
                if (double.IsNaN(value) || double.IsInfinity(value))
                    throw new InvalidOperationException(OutOfRangeAnswerMessage(question.Code));

                if (IsRankOrMatrix(type))
                {
                    if (question.MinValue is int rankMin && value < rankMin)
                        throw new InvalidOperationException(OutOfRangeAnswerMessage(question.Code));
                    if (question.MaxValue is int rankMax && value > rankMax)
                        throw new InvalidOperationException(OutOfRangeAnswerMessage(question.Code));
                    continue;
                }

                var min = question.MinValue ?? DefaultMin(type);
                var max = question.MaxValue ?? DefaultMax(type);
                if (value < min || value > max)
                    throw new InvalidOperationException(OutOfRangeAnswerMessage(question.Code));
            }
        }

        private static bool IsRangedQuestion(string type)
            => type.Equals("Likert", StringComparison.OrdinalIgnoreCase)
                || type.Equals("Scale", StringComparison.OrdinalIgnoreCase)
                || IsRankOrMatrix(type);

        private static bool IsRankOrMatrix(string type)
            => type.Equals("Ranking", StringComparison.OrdinalIgnoreCase)
                || type.Equals("Matrix", StringComparison.OrdinalIgnoreCase);

        private static int DefaultMin(string type)
            => type.Equals("Likert", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

        private static int DefaultMax(string type)
        {
            if (type.Equals("Likert", StringComparison.OrdinalIgnoreCase)) return 5;
            if (type.Equals("Scale", StringComparison.OrdinalIgnoreCase)) return 10;
            return 0;
        }

        private static async Task<int> NextAttemptNumberAsync(
            PersonnelDbContext db,
            Guid assessmentId,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            var count = await ContextAttempts(db, assessmentId, employeeId, context)
                .WhereCompletedResult()
                .CountAsync();
            return count + 1;
        }

        internal static IQueryable<AssessmentAttempt> ContextAttempts(
            PersonnelDbContext db,
            Guid assessmentId,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            var query = db.AssessmentAttempts.Where(item =>
                item.AssessmentId == assessmentId && item.EmployeeId == employeeId);
            query = context.ProjectId is int projectId
                ? query.Where(item => item.ProjectId == projectId)
                : query.Where(item => item.ProjectId == null);
            query = context.EvaluationCycleId is Guid cycleId
                ? query.Where(item => item.EvaluationCycleId == cycleId)
                : query.Where(item => item.EvaluationCycleId == null);
            query = query.Where(item => item.EvaluationType == context.EvaluationType);
            if (EvaluationTypes.Normalize(context.EvaluationType) != EvaluationTypes.Self)
            {
                query = context.EvaluatorEmployeeId is Guid evaluatorId
                    ? query.Where(item => item.EvaluatorEmployeeId == evaluatorId)
                    : query.Where(item => item.EvaluatorEmployeeId == null);
            }

            return query;
        }

        public static async Task EnsureNonResponseRecordingAllowedAsync(
            PersonnelDbContext db,
            Assessment assessment,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            var completed = await ContextAttempts(db, assessment.AssessmentId, employeeId, context)
                .WhereCompletedResult()
                .Where(item => item.SubmittedAt != null)
                .Select(item => item.AttemptId)
                .ToListAsync();
            if (completed.Count == 0)
                return;

            if (context.EvaluationCycleId != null)
            {
                var finalized = await db.AssessmentAppeals.AsNoTracking().AnyAsync(appeal =>
                    completed.Contains(appeal.AttemptId)
                    && (appeal.Status == AppealStatuses.Upheld
                        || appeal.Status == AppealStatuses.Adjusted
                        || appeal.Status == AppealStatuses.Rejected));
                if (finalized)
                    throw new InvalidOperationException(FinalizedResultMessage);
            }

            throw new InvalidOperationException(CompletedResultExistsMessage);
        }

        public static async Task<AssessmentAttempt> BuildNonResponseAttemptAsync(
            PersonnelDbContext db,
            Assessment assessment,
            NonResponseSave save,
            AttemptExecutionContext context,
            DateTime recordedAt)
        {
            var disposition = AssessmentResponseDispositions.RequireDefined(save.Disposition);
            var attemptNumber = await NextNonResponseNumberAsync(db, assessment.AssessmentId, save.EmployeeId, context);
            return new AssessmentAttempt
            {
                AttemptId = NormalizeAttemptId(save.AttemptId) ?? Guid.NewGuid(),
                AssessmentId = assessment.AssessmentId,
                EmployeeId = save.EmployeeId,
                Status = AssessmentResponseDispositions.NonResponseAttemptStatus,
                StartedAt = recordedAt,
                SubmittedAt = null,
                TotalScore = null,
                LevelLabel = null,
                Summary = null,
                AssessmentVersion = assessment.Version < 1 ? 1 : assessment.Version,
                AssessmentTitleSnapshot = assessment.Title,
                AssessmentCategorySnapshot = assessment.Category,
                ProjectId = context.ProjectId,
                EvaluatorEmployeeId = context.EvaluatorEmployeeId,
                EvaluationType = context.EvaluationType,
                EvaluationCycleId = context.EvaluationCycleId,
                AttemptNumber = attemptNumber,
                ValidUntil = null,
                ResponseDisposition = disposition,
                RecordedByUserId = SessionRecorderUserId()
            };
        }

        public static async Task<AssessmentAttempt?> FindLatestNonResponseAsync(
            PersonnelDbContext db,
            Guid assessmentId,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            return await ContextAttempts(db, assessmentId, employeeId, context)
                .Where(item => item.ResponseDisposition != null)
                .OrderByDescending(item => item.StartedAt)
                .ThenByDescending(item => item.AttemptId)
                .FirstOrDefaultAsync();
        }

        public static async Task<bool> HasCompletedResultAfterAsync(
            PersonnelDbContext db,
            Guid assessmentId,
            Guid employeeId,
            AttemptExecutionContext context,
            DateTime after)
        {
            return await ContextAttempts(db, assessmentId, employeeId, context)
                .WhereCompletedResult()
                .AnyAsync(item => item.SubmittedAt != null && item.SubmittedAt > after);
        }

        public static async Task<NonResponseReplayLookup> ResolveNonResponseReplayAsync(
            PersonnelDbContext db,
            NonResponseSave save,
            AttemptExecutionContext context,
            string disposition)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(save);
            ArgumentNullException.ThrowIfNull(context);

            var attemptId = NormalizeAttemptId(save.AttemptId);
            if (attemptId == null)
                return NonResponseReplayLookup.None;

            var existing = await db.AssessmentAttempts.AsNoTracking()
                .Include(item => item.Assessment)
                .FirstOrDefaultAsync(item => item.AttemptId == attemptId.Value);
            if (existing == null)
                return NonResponseReplayLookup.None;

            if (AssessmentAttemptResults.IsCompletedResultRow(existing))
                throw new InvalidOperationException(NonResponseIdUsedByCompletedMessage);

            var canSee = await AssessmentNonResponseAccess.CanSeeAsync(
                db, existing.EmployeeId, existing.EvaluationType);
            var exact = MatchesIdentity(existing, save.EmployeeId, save.AssessmentCode, context)
                && MatchesAssessor(existing, save.EmployeeId, context)
                && string.Equals(existing.ResponseDisposition, disposition, StringComparison.Ordinal);

            if (!exact)
            {
                if (!canSee)
                    throw new InvalidOperationException(AssessmentNonResponseAccess.HiddenIdMessage);
                if (!MatchesIdentity(existing, save.EmployeeId, save.AssessmentCode, context)
                    || !MatchesAssessor(existing, save.EmployeeId, context))
                {
                    throw new InvalidOperationException(MismatchedAttemptIdMessage);
                }

                throw new InvalidOperationException(NonResponseAlreadyRecordedDifferentDispositionMessage);
            }

            if (canSee)
                return NonResponseReplayLookup.Visible(ToNonResponseSummary(existing));

            return NonResponseReplayLookup.HiddenExact;
        }

        public static NonResponseSummary ToCallerOnlySummary(NonResponseSave save, string disposition)
        {
            ArgumentNullException.ThrowIfNull(save);
            return new NonResponseSummary
            {
                AttemptId = NormalizeAttemptId(save.AttemptId) ?? Guid.Empty,
                EmployeeId = save.EmployeeId,
                AssessmentCode = save.AssessmentCode ?? string.Empty,
                Title = string.Empty,
                Disposition = disposition,
                DispositionLabel = AssessmentResponseDispositions.Label(disposition),
                RecordedAt = save.RecordedAt,
                EvaluationType = EvaluationTypes.Normalize(save.EvaluationType),
                EvaluatorEmployeeId = save.EvaluatorEmployeeId,
                EvaluationCycleId = save.EvaluationCycleId,
                ProjectId = save.ProjectId
            };
        }

        public static NonResponseSummary ToNonResponseSummary(AssessmentAttempt existing)
        {
            ArgumentNullException.ThrowIfNull(existing);
            var summary = new NonResponseSummary
            {
                AttemptId = existing.AttemptId,
                EmployeeId = existing.EmployeeId,
                AssessmentCode = existing.Assessment?.Code ?? string.Empty,
                Title = string.IsNullOrWhiteSpace(existing.AssessmentTitleSnapshot)
                    ? existing.Assessment?.Title ?? string.Empty
                    : existing.AssessmentTitleSnapshot,
                Disposition = existing.ResponseDisposition ?? string.Empty,
                DispositionLabel = AssessmentResponseDispositions.Label(existing.ResponseDisposition),
                RecordedAt = existing.StartedAt,
                EvaluationType = existing.EvaluationType,
                EvaluatorEmployeeId = existing.EvaluatorEmployeeId,
                EvaluationCycleId = existing.EvaluationCycleId,
                ProjectId = existing.ProjectId
            };
            if (AssessmentAssessorRules.ShouldHidePeerAssessor(
                    existing.EvaluationType, existing.EmployeeId, existing.EvaluatorEmployeeId))
            {
                return new NonResponseSummary
                {
                    AttemptId = summary.AttemptId,
                    EmployeeId = summary.EmployeeId,
                    AssessmentCode = summary.AssessmentCode,
                    Title = summary.Title,
                    Disposition = summary.Disposition,
                    DispositionLabel = summary.DispositionLabel,
                    RecordedAt = summary.RecordedAt,
                    EvaluationType = summary.EvaluationType,
                    EvaluatorEmployeeId = null,
                    AssessorIdentityConfidential = true,
                    AssessorIdentityLabel = AssessmentAssessorRules.ConfidentialAssessorLabel,
                    EvaluationCycleId = summary.EvaluationCycleId,
                    ProjectId = summary.ProjectId
                };
            }

            return summary;
        }

        private static async Task<int> NextNonResponseNumberAsync(
            PersonnelDbContext db,
            Guid assessmentId,
            Guid employeeId,
            AttemptExecutionContext context)
        {
            var count = await ContextAttempts(db, assessmentId, employeeId, context)
                .Where(item => item.ResponseDisposition != null)
                .CountAsync();
            return count + 1;
        }

        /// <summary>
        /// خودارزیابی بدون ارزیاب و خودارزیابی با شناسه خود کارمند یک نفر حساب می‌شوند.
        /// </summary>
        internal static bool SelfAssessorsMatch(Guid? left, Guid? right, Guid employeeId)
        {
            var leftSelf = IsSelfAssessorSlot(left, employeeId);
            var rightSelf = IsSelfAssessorSlot(right, employeeId);
            if (leftSelf && rightSelf)
                return true;
            return left == right;
        }

        internal static bool IsSelfAssessorSlot(Guid? evaluatorEmployeeId, Guid employeeId)
            => evaluatorEmployeeId == null
                || evaluatorEmployeeId == Guid.Empty
                || evaluatorEmployeeId == employeeId;
    }
}
