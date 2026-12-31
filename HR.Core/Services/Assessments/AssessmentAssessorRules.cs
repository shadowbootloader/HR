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
        public const string ManagerAssessorInvalidMessage = "ارزیاب ارزیابی مدیر باید مدیر مستقیم یا مدیر ماتریسی کارمند باشد.";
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
        public const string NonResponseSelfResultAuditMessage =
            "ثبت بدون پاسخ درباره خود انجام شد و ارزیاب ذخیره نشد.";
        public const string NonResponseSelfEnteredForAnotherAuditMessage =
            "ثبت بدون پاسخ خودارزیابی برای کارمند دیگر انجام شد.";
        public const string StoredAssessorNoLongerEligibleNotice =
            "ارزیاب قبلی دیگر واجد شرایط نیست؛ آزمون بدون ارزیاب دوباره تخصیص داده شد.";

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
            => TreatsEvaluationTypeAsPeer(evaluationType)
                && assessorEmployeeId is Guid id
                && id != Guid.Empty
                && !CanSeePeerAssessor(assessedEmployeeId, assessorEmployeeId);

        public static void MaskAttempt(AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            attempt.RecordedByUserId = null;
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

        internal static bool TreatsEvaluationTypeAsPeer(string? evaluationType)
        {
            if (string.IsNullOrWhiteSpace(evaluationType))
                return true;
            var normalized = EvaluationTypes.Normalize(evaluationType);
            return !EvaluationTypes.IsDefined(normalized) || normalized == EvaluationTypes.Peer;
        }

        public static string? VisiblePeerEvidenceName(
            string? evaluationType,
            Guid assessedEmployeeId,
            string? storedName,
            IReadOnlyList<PeerEvidenceNameAccount> accounts)
        {
            if (string.IsNullOrWhiteSpace(storedName))
                return storedName;
            if (!TreatsEvaluationTypeAsPeer(evaluationType))
                return storedName;
            return CanSeePeerEvidenceName(assessedEmployeeId, storedName, accounts)
                ? storedName
                : ConfidentialAssessorLabel;
        }

        public static void MaskEvidence(
            AssessmentEvidence evidence,
            string? evaluationType,
            IReadOnlyList<PeerEvidenceNameAccount> accounts)
        {
            ArgumentNullException.ThrowIfNull(evidence);
            ArgumentNullException.ThrowIfNull(accounts);
            if (evidence.AttemptId == null)
                return;
            var type = string.IsNullOrWhiteSpace(evaluationType) ? EvaluationTypes.Peer : evaluationType;
            evidence.RecordedBy = VisiblePeerEvidenceName(type, evidence.EmployeeId, evidence.RecordedBy, accounts);
            evidence.VerifiedBy = VisiblePeerEvidenceName(type, evidence.EmployeeId, evidence.VerifiedBy, accounts);
        }

        public static AssessmentEvidence DetachAndMaskEvidence(
            DbContext db,
            AssessmentEvidence evidence,
            string? evaluationType,
            IReadOnlyList<PeerEvidenceNameAccount> accounts)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(evidence);
            var entry = db.Entry(evidence);
            if (entry.State != EntityState.Detached)
                entry.State = EntityState.Detached;
            MaskEvidence(evidence, evaluationType, accounts);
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

            var types = await LoadAttemptEvaluationTypesAsync(db, attemptIds);
            var accounts = await LoadAccountsForEvidenceNamesIfNeededAsync(db, rows, types);

            foreach (var row in rows)
            {
                if (row.AttemptId is Guid attemptId)
                {
                    types.TryGetValue(attemptId, out var evaluationType);
                    MaskEvidence(row, evaluationType, accounts);
                }
            }
        }

        internal static async Task<IReadOnlyList<PeerEvidenceNameAccount>> LoadAccountsForEvidenceNamesIfNeededAsync(
            PersonnelDbContext db,
            Guid assessedEmployeeId,
            Guid? attemptId,
            string? evaluationType,
            string? recordedBy,
            string? verifiedBy,
            IEnumerable<string?>? extraNames = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (!NeedsAccountsForEvidenceName(
                assessedEmployeeId, attemptId, evaluationType, recordedBy, verifiedBy, extraNames))
            {
                return Array.Empty<PeerEvidenceNameAccount>();
            }

            return await LoadAccountsForEvidenceNamesAsync(db);
        }

        internal static async Task<IReadOnlyList<PeerEvidenceNameAccount>> LoadAccountsForEvidenceNamesIfNeededAsync(
            PersonnelDbContext db,
            IReadOnlyList<AssessmentEvidence> rows,
            IReadOnlyDictionary<Guid, string> types)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(rows);
            ArgumentNullException.ThrowIfNull(types);
            foreach (var row in rows)
            {
                if (row.AttemptId is not Guid attemptId)
                    continue;
                types.TryGetValue(attemptId, out var evaluationType);
                if (NeedsAccountsForEvidenceName(
                    row.EmployeeId, attemptId, evaluationType, row.RecordedBy, row.VerifiedBy))
                {
                    return await LoadAccountsForEvidenceNamesAsync(db);
                }
            }

            return Array.Empty<PeerEvidenceNameAccount>();
        }

        internal static async Task<IReadOnlyList<PeerEvidenceNameAccount>> LoadAccountsForEvidenceNamesAsync(
            PersonnelDbContext db)
        {
            ArgumentNullException.ThrowIfNull(db);
            return await db.AppUsers.AsNoTracking()
                .Select(item => new PeerEvidenceNameAccount
                {
                    UserId = item.AppUserId,
                    Username = item.Username,
                    DisplayName = item.DisplayName
                })
                .ToListAsync();
        }

        private static bool NeedsAccountsForEvidenceName(
            Guid assessedEmployeeId,
            Guid? attemptId,
            string? evaluationType,
            string? recordedBy,
            string? verifiedBy,
            IEnumerable<string?>? extraNames = null)
        {
            if (attemptId == null)
                return false;
            var current = AuthSession.Current;
            if (current == null || current.UserId == Guid.Empty)
                return false;
            if (current.EmployeeId == assessedEmployeeId)
                return false;
            if (IsHrOrAdmin(current.Roles))
                return false;
            if (!TreatsEvaluationTypeAsPeer(evaluationType))
                return false;
            if (!string.IsNullOrWhiteSpace(recordedBy) || !string.IsNullOrWhiteSpace(verifiedBy))
                return true;
            if (extraNames == null)
                return false;
            foreach (var name in extraNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                    return true;
            }

            return false;
        }

        internal static async Task<Dictionary<Guid, string>> LoadAttemptEvaluationTypesAsync(
            PersonnelDbContext db,
            IReadOnlyCollection<Guid> attemptIds)
        {
            ArgumentNullException.ThrowIfNull(db);
            ArgumentNullException.ThrowIfNull(attemptIds);
            if (attemptIds.Count == 0)
                return new Dictionary<Guid, string>();

            var ids = attemptIds as Guid[] ?? attemptIds.ToArray();
            return await db.AssessmentAttempts.AsNoTracking()
                .Where(item => ids.Contains(item.AttemptId))
                .ToDictionaryAsync(item => item.AttemptId, item => item.EvaluationType);
        }

        private static bool CanSeePeerEvidenceName(
            Guid assessedEmployeeId,
            string storedName,
            IReadOnlyList<PeerEvidenceNameAccount> accounts)
        {
            var current = AuthSession.Current;
            if (current == null)
                return false;
            if (current.EmployeeId == assessedEmployeeId)
                return false;
            if (IsHrOrAdmin(current.Roles))
                return true;
            if (current.UserId == Guid.Empty)
                return false;

            var stored = storedName.Trim();
            Guid? matchedUserId = null;
            foreach (var account in accounts)
            {
                if (!AccountCouldMatchEvidenceName(account, stored))
                    continue;
                if (matchedUserId is Guid existing && existing != account.UserId)
                    return false;
                matchedUserId = account.UserId;
            }

            return matchedUserId == current.UserId
                && AssessmentEvidenceService.IsCurrentSubmitter(storedName);
        }

        private static bool AccountCouldMatchEvidenceName(PeerEvidenceNameAccount account, string storedTrimmed)
        {
            if (!string.IsNullOrWhiteSpace(account.Username)
                && string.Equals(storedTrimmed, account.Username.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(account.DisplayName)
                && string.Equals(storedTrimmed, account.DisplayName.Trim(), StringComparison.OrdinalIgnoreCase);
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

            if (evaluationType == EvaluationTypes.Self
                && evaluatorId is Guid namedSelf
                && namedSelf != employeeId)
            {
                throw new InvalidOperationException(SelfAssessorInvalidMessage);
            }

            if (evaluationType != EvaluationTypes.Self
                && !(evaluationType == EvaluationTypes.TechnicalExam && actorEmployeeId == employeeId)
                && !hrOrAdmin)
            {
                if (actorEmployeeId == null)
                    throw new InvalidOperationException(UnlinkedAccountMessage);
                if (evaluatorId is Guid namedOther && namedOther != actorEmployeeId.Value)
                    throw new InvalidOperationException(MustNameSelfAssessorMessage);
            }

            evaluatorId = AssessorThatWouldBeStored(employeeId, evaluationType, evaluatorId);

            if (IsSelfRecordedHrResult(evaluationType, employeeId, actorEmployeeId, hrOrAdmin)
                && await HasAnotherResultRecorderAsync(db, employeeId, evaluationType, context.ProjectId))
            {
                throw new InvalidOperationException(SelfResultDeniedMessage);
            }

            if (evaluatorId is Guid named)
            {
                if (!await IsEligibleAssessorAsync(db, employeeId, evaluationType, named, context.ProjectId))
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
            string? evaluationType,
            int? projectId = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var type = EvaluationTypes.Normalize(evaluationType);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            if (type == EvaluationTypes.Self)
            {
                var recordingOwnSelf = actorEmployeeId == employeeId;
                return new RecordingAssessorDecision
                {
                    EvaluatorEmployeeId = recordingOwnSelf ? employeeId : null,
                    Notice = recordingOwnSelf ? null : AssessmentAssessorPicker.SelfEnteredForAnotherNotice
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

            if (await IsEligibleAssessorAsync(db, employeeId, type, actorEmployeeId.Value, projectId))
            {
                return new RecordingAssessorDecision { EvaluatorEmployeeId = actorEmployeeId };
            }

            if (hrOrAdmin)
            {
                if (IsSelfRecordedHrResult(type, employeeId, actorEmployeeId, hrOrAdmin))
                {
                    if (await HasAnotherResultRecorderAsync(db, employeeId, type, projectId))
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

        public static Task<string?> ConfirmPendingRecordingAuditAsync(PendingRecordingAudit pending)
        {
            ArgumentNullException.ThrowIfNull(pending);
            return ConfirmCommittedRecordingAuditAsync(pending.ToAttempt());
        }

        public static async Task<string?> ConfirmCommittedRecordingAuditAsync(AssessmentAttempt attempt)
        {
            try
            {
                var entry = BuildCommittedRecordingAudit(attempt);
                if (entry == null)
                    return null;

                var confirmed = await EncryptedAudit.WriteAndConfirmAsync(entry);
                if (confirmed)
                    return null;

                WriteRecordingAuditFailure(attempt, entry.Operation ?? string.Empty);
                return EvaluationTypes.Normalize(attempt.EvaluationType) == EvaluationTypes.Self
                    && AuthSession.Current?.EmployeeId != attempt.EmployeeId
                    ? AssessmentAssessorPicker.SelfAssessmentAuditWarning
                    : AssessmentAssessorPicker.RecordingAuditWarning;
            }
            catch (Exception)
            {
                try
                {
                    WriteRecordingAuditFailure(attempt, "RecordingAudit");
                }
                catch (Exception)
                {
                }

                return AssessmentAssessorPicker.RecordingAuditWarning;
            }
        }

        private static void WriteCommittedRecordingAuditCore(AssessmentAttempt attempt)
        {
            var entry = BuildCommittedRecordingAudit(attempt);
            if (entry != null)
                EncryptedAudit.Write(entry);
        }

        private static EncryptedAuditWrite? BuildCommittedRecordingAudit(AssessmentAttempt attempt)
        {
            ArgumentNullException.ThrowIfNull(attempt);
            var type = EvaluationTypes.Normalize(attempt.EvaluationType);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            var nonResponse = AssessmentResponseDispositions.IsNonResponse(attempt.ResponseDisposition);
            if (type == EvaluationTypes.Self && actorEmployeeId != attempt.EmployeeId)
            {
                return BuildRecordingAudit(
                    attempt,
                    "SelfEnteredForAnother",
                    nonResponse ? NonResponseSelfEnteredForAnotherAuditMessage : SelfEnteredForAnotherAuditMessage,
                    enteredForAnother: true,
                    selfRecord: false);
            }

            if (IsSelfRecordedHrResult(type, attempt.EmployeeId, actorEmployeeId, hrOrAdmin)
                && attempt.EvaluatorEmployeeId == null)
            {
                return BuildRecordingAudit(
                    attempt,
                    "SelfRecord",
                    nonResponse ? NonResponseSelfResultAuditMessage : SelfResultAuditMessage,
                    enteredForAnother: false,
                    selfRecord: true);
            }

            return null;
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
            string evaluationType,
            int? projectId = null)
        {
            var catalog = await AssessmentEvidenceService.LoadReviewerCatalogAsync(db);
            foreach (var candidate in catalog.OtherAccountsThatCanWrite(employeeId))
            {
                if (candidate.IsHrOrAdmin)
                    return true;
                if (candidate.EmployeeId is Guid linked
                    && linked != Guid.Empty
                    && await IsEligibleAssessorAsync(db, employeeId, evaluationType, linked, projectId))
                {
                    return true;
                }
            }

            return false;
        }

        private static EncryptedAuditWrite BuildRecordingAudit(
            AssessmentAttempt attempt,
            string operation,
            string message,
            bool enteredForAnother,
            bool selfRecord)
            => new()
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
            };

        private static void WriteRecordingAuditFailure(AssessmentAttempt attempt, string operation)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = "Error",
                Category = "Assessments.Attempt",
                Operation = operation,
                EntityType = "AssessmentAttempt",
                EntityId = attempt.AttemptId.ToString(),
                Outcome = "failure",
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel,
                Message = "ثبت نتیجه ارزیابی در گزارش رمزنگاری‌شده تأیید نشد.",
                Context = new Dictionary<string, string>
                {
                    ["employeeId"] = attempt.EmployeeId.ToString(),
                    ["attemptId"] = attempt.AttemptId.ToString(),
                    ["evaluationType"] = EvaluationTypes.Normalize(attempt.EvaluationType),
                    ["auditConfirmed"] = "false"
                }
            });
        }

        public static async Task<IReadOnlyList<RecordingAssessorOption>> ListRecordingAssessorOptionsAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType,
            int? projectId = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (!IsHrOrAdmin(AuthSession.Current?.Roles))
                throw new InvalidOperationException(AssessmentAssessorPicker.OptionsDeniedMessage);

            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            if (actorEmployeeId == employeeId)
                throw new InvalidOperationException(AssessmentAssessorPicker.OptionsSelfDeniedMessage);

            var type = EvaluationTypes.Normalize(evaluationType);
            if (type == EvaluationTypes.Self)
                throw new InvalidOperationException(SelfAssessorInvalidMessage);

            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var today = DateTime.Today;
            var people = await db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted && item.EmployeeId != employeeId)
                .Select(item => new
                {
                    item.EmployeeId,
                    item.FirstName,
                    item.LastName,
                    EndDate = item.Supplement != null ? item.Supplement.EndDate : null,
                    DepartmentId = item.Supplement != null ? item.Supplement.DepartmentId : null,
                    Department = item.Supplement != null && item.Supplement.Department != null
                        ? item.Supplement.Department.Title
                        : null,
                    Position = item.Supplement != null ? item.Supplement.PositionTitle : null
                })
                .ToListAsync();

            var current = people
                .Where(item => item.EndDate == null || item.EndDate.Value.Date >= today)
                .ToList();

            Guid? suggestedManagerId = null;
            HashSet<Guid>? eligibleIds = null;
            if (type == EvaluationTypes.Manager)
            {
                suggestedManagerId = await ResolveManagerEmployeeIdAsync(db, employeeId);
                eligibleIds = await LoadEligibleManagerIdsAsync(db, employeeId);
                if (suggestedManagerId == null)
                    suggestedManagerId = await ResolveLiveMatrixManagerEmployeeIdAsync(db, employeeId);
            }
            else if (type == EvaluationTypes.Peer)
            {
                eligibleIds = await LoadPeerIdsAsync(db, employeeId, projectId);
            }

            var options = new List<RecordingAssessorOption>
            {
                new()
                {
                    EmployeeId = null,
                    FullName = AssessmentAssessorPicker.NoAssessorLabel,
                    IsNoAssessor = true
                }
            };

            foreach (var person in current.OrderBy(item => item.LastName).ThenBy(item => item.FirstName))
            {
                if (eligibleIds != null && !eligibleIds.Contains(person.EmployeeId))
                    continue;
                if (type is EvaluationTypes.ThreeSixty or EvaluationTypes.TechnicalExam
                    && person.EmployeeId == employeeId)
                {
                    continue;
                }

                options.Add(new RecordingAssessorOption
                {
                    EmployeeId = person.EmployeeId,
                    FullName = (person.FirstName + " " + person.LastName).Trim(),
                    Department = person.Department,
                    Position = person.Position,
                    IsSuggested = suggestedManagerId == person.EmployeeId
                });
            }

            return options;
        }

        public static async Task<Guid?> ApplyAssignmentAssessorRulesAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType,
            Guid? evaluatorEmployeeId,
            int? projectId = null)
        {
            var decision = await EvaluateAssignmentAssessorAsync(
                db, employeeId, evaluationType, evaluatorEmployeeId, projectId);
            if (decision.Outcome == AssignmentAssessorOutcome.Refused)
                throw new InvalidOperationException(decision.RefusalMessage);
            return decision.EvaluatorEmployeeId;
        }

        /// <summary>
        /// همان منطق <see cref="ApplyAssignmentAssessorRulesAsync"/> را بدون پرتاب برای رد صلاحیت برمی‌گرداند.
        /// شکست پایگاه یا هر خطای دیگر همچنان پرتاب می‌شود.
        /// </summary>
        public static async Task<AssignmentAssessorEligibility> EvaluateAssignmentAssessorAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string? evaluationType,
            Guid? evaluatorEmployeeId,
            int? projectId = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            var type = EvaluationTypes.Normalize(evaluationType);
            var named = NormalizeId(evaluatorEmployeeId);
            if (named == null)
            {
                return new AssignmentAssessorEligibility
                {
                    Outcome = AssignmentAssessorOutcome.Kept,
                    EvaluatorEmployeeId = null
                };
            }

            if (type == EvaluationTypes.TechnicalExam && named == employeeId)
            {
                return new AssignmentAssessorEligibility
                {
                    Outcome = AssignmentAssessorOutcome.Dropped,
                    EvaluatorEmployeeId = null
                };
            }

            if (type == EvaluationTypes.Self)
            {
                if (named != employeeId)
                {
                    return new AssignmentAssessorEligibility
                    {
                        Outcome = AssignmentAssessorOutcome.Refused,
                        RefusalMessage = SelfAssessorInvalidMessage
                    };
                }

                return new AssignmentAssessorEligibility
                {
                    Outcome = AssignmentAssessorOutcome.Kept,
                    EvaluatorEmployeeId = named
                };
            }

            if (!await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == named && !item.IsDeleted))
            {
                return new AssignmentAssessorEligibility
                {
                    Outcome = AssignmentAssessorOutcome.Refused,
                    RefusalMessage = AssessmentAttemptPersistence.MissingEvaluatorMessage
                };
            }

            if (!await IsEligibleAssessorAsync(db, employeeId, type, named.Value, projectId))
            {
                return new AssignmentAssessorEligibility
                {
                    Outcome = AssignmentAssessorOutcome.Refused,
                    RefusalMessage = IneligibleMessage(type, employeeId, named.Value)
                };
            }

            return new AssignmentAssessorEligibility
            {
                Outcome = AssignmentAssessorOutcome.Kept,
                EvaluatorEmployeeId = named
            };
        }

        private static async Task<HashSet<Guid>> LoadPeerIdsAsync(
            PersonnelDbContext db,
            Guid employeeId,
            int? projectId = null)
        {
            var peers = new HashSet<Guid>();
            if (projectId is int scopedProjectId)
            {
                if (!await IsActiveProjectMemberAsync(db, scopedProjectId, employeeId))
                    return peers;

                var scopedPeers = await db.ProjectMembers.AsNoTracking()
                    .Where(item => item.ProjectId == scopedProjectId
                        && item.EmployeeId != employeeId
                        && item.IsActive
                        && item.Project.Status == ProjectStatuses.Active
                        && !item.Employee.IsDeleted)
                    .Select(item => item.EmployeeId)
                    .ToListAsync();
                foreach (var id in scopedPeers)
                    peers.Add(id);
                return peers;
            }

            var employeeDept = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .Select(item => item.DepartmentId)
                .FirstOrDefaultAsync();

            if (employeeDept != null)
            {
                var sameDepartment = await db.EmployeeSupplements.AsNoTracking()
                    .Where(item => item.DepartmentId == employeeDept && item.EmployeeId != employeeId)
                    .Select(item => item.EmployeeId)
                    .ToListAsync();
                foreach (var id in sameDepartment)
                    peers.Add(id);
            }

            var projectIds = await db.ProjectMembers.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && item.IsActive && item.Project.Status == ProjectStatuses.Active)
                .Select(item => item.ProjectId)
                .ToListAsync();
            if (projectIds.Count > 0)
            {
                var projectPeers = await db.ProjectMembers.AsNoTracking()
                    .Where(item => item.EmployeeId != employeeId
                        && item.IsActive
                        && projectIds.Contains(item.ProjectId)
                        && item.Project.Status == ProjectStatuses.Active)
                    .Select(item => item.EmployeeId)
                    .ToListAsync();
                foreach (var id in projectPeers)
                    peers.Add(id);
            }

            return peers;
        }

        /// <summary>
        /// ارزیابی که در صورت مجاز بودن ثبت ذخیره می‌شود. صلاحیت دوباره بررسی نمی‌شود.
        /// </summary>
        public static Guid? AssessorThatWouldBeStored(
            Guid employeeId,
            string? evaluationType,
            Guid? evaluatorEmployeeId)
        {
            var type = EvaluationTypes.Normalize(evaluationType);
            var evaluatorId = NormalizeId(evaluatorEmployeeId);
            var actorEmployeeId = NormalizeId(AuthSession.Current?.EmployeeId);
            var hrOrAdmin = IsHrOrAdmin(AuthSession.Current?.Roles);

            if (type == EvaluationTypes.TechnicalExam && actorEmployeeId == employeeId)
                return null;
            if (type == EvaluationTypes.Self)
                return actorEmployeeId == employeeId ? employeeId : null;
            if (IsSelfRecordedHrResult(type, employeeId, actorEmployeeId, hrOrAdmin))
                return null;
            return evaluatorId;
        }

        public static async Task<bool> IsEligibleAssessorAsync(
            PersonnelDbContext db,
            Guid employeeId,
            string evaluationType,
            Guid assessorEmployeeId,
            int? projectId = null)
        {
            if (assessorEmployeeId == Guid.Empty)
                return false;

            var type = EvaluationTypes.Normalize(evaluationType);
            if (type == EvaluationTypes.Self)
                return assessorEmployeeId == employeeId;

            if (assessorEmployeeId == employeeId)
                return false;

            if (!await db.Employees.AsNoTracking()
                    .AnyAsync(item => item.EmployeeId == assessorEmployeeId && !item.IsDeleted))
            {
                return false;
            }

            if (type == EvaluationTypes.Manager)
            {
                var managerId = await ResolveManagerEmployeeIdAsync(db, employeeId);
                if (managerId == assessorEmployeeId)
                    return true;
                var matrixManagerId = await ResolveLiveMatrixManagerEmployeeIdAsync(db, employeeId);
                return matrixManagerId == assessorEmployeeId;
            }

            if (type == EvaluationTypes.Peer)
                return await ArePeersAsync(db, employeeId, assessorEmployeeId, projectId);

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

        public static async Task<Guid?> ResolveLiveMatrixManagerEmployeeIdAsync(PersonnelDbContext db, Guid employeeId)
        {
            var matrixManagerId = await db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId)
                .Select(item => item.MatrixManagerEmployeeId)
                .FirstOrDefaultAsync();
            if (matrixManagerId is not Guid matrix || matrix == Guid.Empty || matrix == employeeId)
                return null;

            var live = await db.Employees.AsNoTracking()
                .AnyAsync(item => item.EmployeeId == matrix && !item.IsDeleted);
            return live ? matrix : null;
        }

        private static async Task<HashSet<Guid>> LoadEligibleManagerIdsAsync(PersonnelDbContext db, Guid employeeId)
        {
            var eligible = new HashSet<Guid>();
            var managerId = await ResolveManagerEmployeeIdAsync(db, employeeId);
            if (managerId is Guid manager
                && await db.Employees.AsNoTracking().AnyAsync(item => item.EmployeeId == manager && !item.IsDeleted))
            {
                eligible.Add(manager);
            }

            var matrixManagerId = await ResolveLiveMatrixManagerEmployeeIdAsync(db, employeeId);
            if (matrixManagerId is Guid matrix)
                eligible.Add(matrix);

            return eligible;
        }

        private static async Task<bool> ArePeersAsync(
            PersonnelDbContext db,
            Guid employeeId,
            Guid assessorEmployeeId,
            int? projectId = null)
        {
            if (projectId is int scopedProjectId)
            {
                return await IsActiveProjectMemberAsync(db, scopedProjectId, employeeId)
                    && await IsActiveProjectMemberAsync(db, scopedProjectId, assessorEmployeeId);
            }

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

        private static async Task<bool> IsActiveProjectMemberAsync(
            PersonnelDbContext db,
            int projectId,
            Guid employeeId)
        {
            var projectActive = await db.Projects.AsNoTracking()
                .AnyAsync(item => item.Id == projectId && item.Status == ProjectStatuses.Active);
            if (!projectActive)
                return false;

            return await db.ProjectMembers.AsNoTracking()
                .AnyAsync(item =>
                    item.ProjectId == projectId
                    && item.EmployeeId == employeeId
                    && item.IsActive);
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

    public enum AssignmentAssessorOutcome
    {
        Kept,
        Dropped,
        Refused
    }

    public sealed class AssignmentAssessorEligibility
    {
        public AssignmentAssessorOutcome Outcome { get; init; }
        public Guid? EvaluatorEmployeeId { get; init; }
        public string? RefusalMessage { get; init; }
    }

    public sealed class PeerEvidenceNameAccount
    {
        public Guid UserId { get; init; }
        public string Username { get; init; } = string.Empty;
        public string? DisplayName { get; init; }
    }
}
