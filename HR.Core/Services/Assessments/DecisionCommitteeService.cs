using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// کمیته تصمیم، حد نصاب، رأی و تعارض منافع.
    /// اعتراض ارزیابی و ممیزی تعدیل نمره سر جای خود می‌مانند و این کمیته جایگزین آن‌ها نیست.
    /// تا وضعیت Approved هیچ اثر حقوقی یا پرسنلی نوشته نمی‌شود.
    /// </summary>
    public sealed class DecisionCommitteeService : IDecisionCommitteeService
    {
        public const int DefaultQuorum = 3;
        public const int DefaultMinApproveVotes = 2;
        public const string DefaultCommitteeCode = "DEFAULT";
        public const string DefaultCommitteeTitle = "کمیته تصمیم پیش‌فرض";

        public const string MissingDraftMessage = "پیش‌نویس پرونده کمیته الزامی است.";
        public const string MissingVoteDraftMessage = "پیش‌نویس رأی الزامی است.";
        public const string MissingCommitteeMessage = "کمیته تصمیم یافت نشد.";
        public const string InactiveCommitteeMessage = "کمیته تصمیم غیرفعال پرونده جدید نمی‌پذیرد.";
        public const string MissingEmployeeMessage = "کارمند یافت نشد.";
        public const string MissingCycleMessage = "چرخه ارزیابی یافت نشد.";
        public const string MissingAggregateMessage = "نتیجه تجمیع یافت نشد.";
        public const string AggregateEmployeeMismatchMessage = "نتیجه تجمیع متعلق به این کارمند نیست.";
        public const string AggregateCycleMismatchMessage = "نتیجه تجمیع با چرخه پرونده یکی نیست.";
        public const string InvalidCaseTypeMessage = "نوع پرونده کمیته معتبر نیست.";
        public const string MissingCaseMessage = "پرونده کمیته یافت نشد.";
        public const string CaseNotPendingMessage = "فقط پرونده در انتظار رأی قابل تغییر است.";
        public const string MissingMemberMessage = "عضو کمیته یافت نشد.";
        public const string InactiveMemberMessage = "عضو غیرفعال کمیته نمی‌تواند رأی دهد.";
        public const string ConflictedMemberCannotVoteMessage = "عضو دارای تعارض منافع نمی‌تواند رأی دهد.";
        public const string CaseEmployeeCannotVoteMessage = "کارمند موضوع پرونده نمی‌تواند روی پرونده خودش رأی دهد.";
        public const string DuplicateVoteMessage = "این عضو قبلاً رأی داده است و رأی فقط درج می‌شود.";
        public const string CannotVoteForAnotherMessage = "عضو نمی‌تواند به‌جای عضو دیگر رأی دهد یا رأی او را عوض کند.";
        public const string InvalidVoteMessage = "رأی باید یکی از مقادیر Approve، Reject یا Abstain باشد.";
        public const string MissingConflictReasonMessage = "دلیل تعارض منافع الزامی است.";
        public const string DuplicateConflictMessage = "تعارض منافع این عضو برای این پرونده قبلاً ثبت شده است.";
        public const string ShortQuorumMessage = "تعداد آرای اعضای فعال بدون تعارض کمتر از حد نصاب است.";
        public const string ShortApproveMessage = "برای تصویب، تعداد آرای موافق کمتر از حداقل لازم است.";
        public const string InconclusiveCloseMessage =
            "نتیجه آرا تصویب یا رد قطعی نیست. برای بازگرداندن پرونده از اقدام Return استفاده کنید.";
        public const string MissingSessionEmployeeMessage = "برای رأی یا اعلام تعارض باید کارمند نشست مشخص باشد.";
        public const string ReadDeniedMessage = "مشاهده پرونده کمیته این کارمند مجاز نیست.";
        public const string DuplicateCommitteeCodeMessage = "کد کمیته تصمیم تکراری است.";
        public const string DuplicateMemberMessage = "این کارمند قبلاً عضو این کمیته است.";
        public const string InvalidQuorumMessage = "حد نصاب باید حداقل ۳ باشد.";
        public const string InvalidMinApproveMessage = "حداقل آرای موافق باید حداقل ۲ باشد.";
        public const string MinApproveExceedsQuorumMessage = "حداقل آرای موافق نمی‌تواند از حد نصاب بیشتر باشد.";
        public const string DecideHolderSubjectMessage =
            "دارنده مجوز تصمیم کمیته نمی‌تواند پرونده خودش را بگشاید یا ببندد.";
        public const string DecideHolderConflictMessage =
            "دارنده مجوز تصمیم کمیته پس از اعلام تعارض منافع نمی‌تواند این پرونده را ببندد.";
        public const string ClosedCycleMessage = "چرخه بسته‌شده پرونده کمیته را نمی‌پذیرد.";
        public const string FinalizedCycleMessage = "چرخه نهایی‌شده پرونده کمیته را نمی‌پذیرد.";
        public const string MissingReturnReasonMessage = "دلیل بازگرداندن پرونده الزامی است.";
        public const string ConflictOnBehalfAuditFailedMessage =
            "ثبت ممیزی اعلام تعارض به‌نیابت انجام نشد و تغییری اعمال نشد.";
        public const string ConflictSelfOnlyMessage = "فقط خود عضو می‌تواند تعارض منافع خودش را اعلام کند.";
        public const string MissingCommitteeCodeMessage = "کد کمیته الزامی است.";
        public const string MissingCommitteeTitleMessage = "عنوان کمیته الزامی است.";
        public const string MissingMemberRoleMessage = "نقش عضو کمیته الزامی است.";
        public const string MissingMinutesMessage = "متن صورتجلسه الزامی است.";
        public const int MaxCodeLength = 64;
        public const int MaxTitleLength = 200;
        public const int MaxRoleLength = 32;
        public const int MaxReasonLength = 1000;

        private static readonly HashSet<string> CaseTypes = new(StringComparer.Ordinal)
        {
            DecisionCaseTypes.Promotion,
            DecisionCaseTypes.Bonus,
            DecisionCaseTypes.Succession,
            DecisionCaseTypes.Other
        };

        private static readonly HashSet<string> VoteValues = new(StringComparer.Ordinal)
        {
            DecisionCaseVotes.Approve,
            DecisionCaseVotes.Reject,
            DecisionCaseVotes.Abstain
        };

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public DecisionCommitteeService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanOpenScreen
            => PermissionRuntime.Has(PermissionKeys.CommitteeDecide)
                || PermissionRuntime.Has(PermissionKeys.CommitteeVote);

        public Task<DecisionCaseRecord> OpenAsync(DecisionCaseDraft draft, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "Open",
                "DecisionCase",
                () => OpenCoreAsync(draft, ct),
                draft?.EmployeeId.ToString());

        public Task DeclareConflictAsync(Guid caseId, Guid memberEmployeeId, string reason, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "DeclareConflict",
                "DecisionCaseConflict",
                () => DeclareConflictCoreAsync(caseId, memberEmployeeId, reason, ct),
                caseId.ToString());

        public Task VoteAsync(Guid caseId, DecisionVoteDraft vote, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "Vote",
                "DecisionCaseVote",
                () => VoteCoreAsync(caseId, vote, ct),
                caseId.ToString());

        public Task<DecisionCaseRecord> CloseAsync(Guid caseId, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "Close",
                "DecisionCase",
                () => CloseCoreAsync(caseId, ct),
                caseId.ToString());

        public Task<DecisionCaseRecord> ReturnAsync(Guid caseId, string reason, CancellationToken ct)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "Return",
                "DecisionCase",
                () => ReturnCoreAsync(caseId, reason, ct),
                caseId.ToString());

        public Task<DecisionCommitteeRecord> EnsureDefaultCommitteeAsync(CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "EnsureDefault",
                "DecisionCommittee",
                () => EnsureDefaultCommitteeCoreAsync(ct));

        public Task<DecisionCommitteeRecord> CreateCommitteeAsync(
            DecisionCommitteeDraft draft,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "CreateCommittee",
                "DecisionCommittee",
                () => CreateCommitteeCoreAsync(draft, ct),
                draft?.Code);

        public Task<DecisionCommitteeMemberRecord> AddMemberAsync(
            DecisionCommitteeMemberDraft draft,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "AddMember",
                "DecisionCommitteeMember",
                () => AddMemberCoreAsync(draft, ct),
                draft?.EmployeeId.ToString());

        public Task SetMemberActiveAsync(
            Guid memberId,
            bool isActive,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "SetMemberActive",
                "DecisionCommitteeMember",
                () => SetMemberActiveCoreAsync(memberId, isActive, ct),
                memberId.ToString());

        public Task<DecisionCaseMinutesRecord> RecordMinutesAsync(
            Guid caseId,
            string body,
            CancellationToken ct = default)
            => EncryptedAudit.WatchAsync(
                "Assessments.Committee",
                "RecordMinutes",
                "DecisionCaseMinutes",
                () => RecordMinutesCoreAsync(caseId, body, ct),
                caseId.ToString());

        public async Task<IReadOnlyList<DecisionCommitteeRecord>> ListCommitteesAsync(
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCommitteeScreen();

            var committees = await db.DecisionCommittees.AsNoTracking()
                .OrderBy(item => item.Title)
                .ToListAsync(ct);
            var members = await db.DecisionCommitteeMembers.AsNoTracking().ToListAsync(ct);
            var names = await LoadEmployeeNamesAsync(db, members.Select(item => item.EmployeeId), ct);
            return committees.Select(item => MapCommittee(item, members, names)).ToList();
        }

        public async Task<IReadOnlyList<DecisionCaseRecord>> ListCasesAsync(CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var cases = await db.DecisionCases.AsNoTracking()
                .OrderByDescending(item => item.OpenedAt)
                .ToListAsync(ct);
            var records = new List<DecisionCaseRecord>();
            foreach (var item in cases)
            {
                var access = await ResolveReadAccessAsync(db, item, ct);
                if (access == CaseReadAccess.None)
                    continue;
                records.Add(await MapCaseAsync(db, item, access, ct));
            }

            return records;
        }

        public async Task<DecisionCaseRecord> GetCaseAsync(Guid caseId, CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var entity = await db.DecisionCases.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                ?? throw new InvalidOperationException(MissingCaseMessage);
            var access = await ResolveReadAccessAsync(db, entity, ct);
            if (access == CaseReadAccess.None)
                throw new UnauthorizedAccessException(ReadDeniedMessage);
            return await MapCaseAsync(db, entity, access, ct);
        }

        public async Task<IReadOnlyList<DecisionCommitteeEmployeeOption>> ListEmployeesAsync(
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCommitteeScreen();

            if (PermissionRuntime.Has(PermissionKeys.CommitteeDecide)
                || PermissionRuntime.Has(PermissionKeys.EmployeesRead))
            {
                return await db.Employees.AsNoTracking()
                    .Where(item => !item.IsDeleted)
                    .OrderBy(item => item.LastName)
                    .ThenBy(item => item.FirstName)
                    .Select(item => new DecisionCommitteeEmployeeOption
                    {
                        EmployeeId = item.EmployeeId,
                        DisplayName = item.FirstName + " " + item.LastName
                    })
                    .ToListAsync(ct);
            }

            var selfId = AuthSession.Current?.EmployeeId
                ?? throw new UnauthorizedAccessException(ReadDeniedMessage);
            var self = await db.Employees.AsNoTracking()
                .Where(item => item.EmployeeId == selfId && !item.IsDeleted)
                .Select(item => new DecisionCommitteeEmployeeOption
                {
                    EmployeeId = item.EmployeeId,
                    DisplayName = item.FirstName + " " + item.LastName
                })
                .ToListAsync(ct);
            return self;
        }

        public async Task<IReadOnlyList<DecisionCommitteeCycleOption>> ListWritableCyclesAsync(
            CancellationToken ct = default)
        {
            AccessGuard.RequireAuthenticated();
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            RequireCommitteeScreen();

            var cycles = await db.EvaluationCycles.AsNoTracking()
                .OrderByDescending(item => item.StartDate)
                .ThenBy(item => item.Title)
                .ToListAsync(ct);
            return cycles
                .Where(item =>
                    !EvaluationCycleStatuses.IsClosed(item.Status)
                    && !string.Equals(item.LifecycleStatus, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
                .Select(item => new DecisionCommitteeCycleOption
                {
                    CycleId = item.Id,
                    Title = item.Title,
                    Status = item.Status
                })
                .ToList();
        }

        private async Task<DecisionCaseRecord> OpenCoreAsync(DecisionCaseDraft draft, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);

            var caseType = NormalizeToken(draft.CaseType);
            if (!CaseTypes.Contains(caseType))
                throw new InvalidOperationException(InvalidCaseTypeMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            var committee = await ResolveCommitteeAsync(db, draft.CommitteeId, ct);
            if (!committee.IsActive)
                throw new InvalidOperationException(InactiveCommitteeMessage);

            var employee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == draft.EmployeeId && !item.IsDeleted, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            EnsureDecideHolderIsNotSubject(employee.EmployeeId);

            Guid? cycleId = draft.EvaluationCycleId is Guid cycle && cycle != Guid.Empty ? cycle : null;

            Guid? aggregateId = draft.AggregateId is Guid aggregate && aggregate != Guid.Empty ? aggregate : null;
            if (aggregateId is Guid requiredAggregate)
            {
                var row = await db.EvaluationAggregates.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == requiredAggregate, ct)
                    ?? throw new InvalidOperationException(MissingAggregateMessage);
                if (row.EmployeeId != employee.EmployeeId)
                    throw new InvalidOperationException(AggregateEmployeeMismatchMessage);
                if (cycleId is Guid caseCycle && row.EvaluationCycleId != caseCycle)
                    throw new InvalidOperationException(AggregateCycleMismatchMessage);
                cycleId ??= row.EvaluationCycleId;
            }

            if (cycleId is not Guid requiredCycle || requiredCycle == Guid.Empty)
                throw new InvalidOperationException(MissingCycleMessage);
            cycleId = requiredCycle;

            DecisionCase? entity = null;
            await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, requiredCycle, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
                await EnsureWritableCycleAsync(db, requiredCycle, ct);
                entity = new DecisionCase
                {
                    Id = Guid.NewGuid(),
                    CommitteeId = committee.Id,
                    EmployeeId = employee.EmployeeId,
                    EvaluationCycleId = cycleId,
                    AggregateId = aggregateId,
                    CaseType = caseType,
                    Status = DecisionCaseStatuses.Pending,
                    OpenedAt = DateTime.UtcNow,
                    OpenedBy = AuthSession.ActorName
                };
                db.DecisionCases.Add(entity);
                await db.SaveChangesAsync(ct);
            });
            return await MapCaseAsync(db, entity!, CaseReadAccess.Full, ct);
        }

        private async Task DeclareConflictCoreAsync(
            Guid caseId,
            Guid memberEmployeeId,
            string reason,
            CancellationToken ct)
        {
            AccessGuard.RequireAuthenticated();
            if (caseId == Guid.Empty)
                throw new InvalidOperationException(MissingCaseMessage);
            if (memberEmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingMemberMessage);

            var text = NormalizeRequired(reason, MissingConflictReasonMessage, MaxReasonLength);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            var onBehalf = RequireConflictActor(memberEmployeeId);

            await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                var decisionCase = await db.DecisionCases
                    .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                    ?? throw new InvalidOperationException(MissingCaseMessage);
                EnsurePending(decisionCase);
                await EnsureWritableCycleAsync(db, decisionCase.EvaluationCycleId, ct);

                var member = await db.DecisionCommitteeMembers.AsNoTracking()
                    .FirstOrDefaultAsync(
                        item => item.CommitteeId == decisionCase.CommitteeId && item.EmployeeId == memberEmployeeId,
                        ct)
                    ?? throw new InvalidOperationException(MissingMemberMessage);

                var exists = await db.DecisionCaseConflicts.AsNoTracking()
                    .AnyAsync(item => item.CaseId == caseId && item.MemberEmployeeId == member.EmployeeId, ct);
                if (exists)
                    throw new InvalidOperationException(DuplicateConflictMessage);

                db.DecisionCaseConflicts.Add(new DecisionCaseConflict
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseId,
                    MemberEmployeeId = member.EmployeeId,
                    Reason = text,
                    DeclaredAt = DateTime.UtcNow
                });
                await db.SaveChangesAsync(ct);

                if (onBehalf)
                {
                    var confirmed = await EncryptedAudit.WriteAndConfirmAsync(new EncryptedAuditWrite
                    {
                        Level = "Information",
                        Category = "Assessments.Committee",
                        Operation = "DeclareConflictOnBehalf",
                        EntityType = "DecisionCaseConflict",
                        EntityId = caseId.ToString(),
                        Outcome = "success",
                        Message = text,
                        ActorUser = AuthSession.Current?.Username,
                        ActorRole = AuthSession.Current?.RoleLabel,
                        Context = new Dictionary<string, string>
                        {
                            ["MemberEmployeeId"] = member.EmployeeId.ToString(),
                            ["Reason"] = text
                        }
                    });
                    if (!confirmed)
                        throw new InvalidOperationException(ConflictOnBehalfAuditFailedMessage);
                }
            });
        }

        private async Task VoteCoreAsync(Guid caseId, DecisionVoteDraft vote, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeVote);
            ArgumentNullException.ThrowIfNull(vote);
            if (caseId == Guid.Empty)
                throw new InvalidOperationException(MissingCaseMessage);

            var value = NormalizeToken(vote.Vote);
            if (!VoteValues.Contains(value))
                throw new InvalidOperationException(InvalidVoteMessage);

            var actorId = AuthSession.Current?.EmployeeId
                ?? throw new InvalidOperationException(MissingSessionEmployeeMessage);
            if (vote.MemberEmployeeId != Guid.Empty && vote.MemberEmployeeId != actorId)
                throw new InvalidOperationException(CannotVoteForAnotherMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeVote);

            await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.CommitteeVote);
                var decisionCase = await db.DecisionCases
                    .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                    ?? throw new InvalidOperationException(MissingCaseMessage);
                EnsurePending(decisionCase);
                await EnsureWritableCycleAsync(db, decisionCase.EvaluationCycleId, ct);

                if (decisionCase.EmployeeId == actorId)
                    throw new InvalidOperationException(CaseEmployeeCannotVoteMessage);

                var member = await db.DecisionCommitteeMembers.AsNoTracking()
                    .FirstOrDefaultAsync(
                        item => item.CommitteeId == decisionCase.CommitteeId && item.EmployeeId == actorId,
                        ct)
                    ?? throw new InvalidOperationException(MissingMemberMessage);
                if (!member.IsActive)
                    throw new InvalidOperationException(InactiveMemberMessage);

                var conflicted = await db.DecisionCaseConflicts.AsNoTracking()
                    .AnyAsync(item => item.CaseId == caseId && item.MemberEmployeeId == actorId, ct);
                if (conflicted)
                    throw new InvalidOperationException(ConflictedMemberCannotVoteMessage);

                var alreadyVoted = await db.DecisionCaseVotes.AsNoTracking()
                    .AnyAsync(item => item.CaseId == caseId && item.MemberEmployeeId == actorId, ct);
                if (alreadyVoted)
                    throw new InvalidOperationException(DuplicateVoteMessage);

                db.DecisionCaseVotes.Add(new DecisionCaseVote
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseId,
                    MemberEmployeeId = actorId,
                    Vote = value,
                    Reason = NormalizeOptional(vote.Reason, MaxReasonLength),
                    VotedAt = DateTime.UtcNow
                });

                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException)
                {
                    throw new InvalidOperationException(DuplicateVoteMessage);
                }
            });
        }

        private async Task<DecisionCaseRecord> CloseCoreAsync(Guid caseId, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            if (caseId == Guid.Empty)
                throw new InvalidOperationException(MissingCaseMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            return await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
                var decisionCase = await db.DecisionCases
                    .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                    ?? throw new InvalidOperationException(MissingCaseMessage);
                EnsurePending(decisionCase);
                await EnsureCloserMayActAsync(db, decisionCase, ct);
                await EnsureWritableCycleAsync(db, decisionCase.EvaluationCycleId, ct);

                var committee = await db.DecisionCommittees.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == decisionCase.CommitteeId, ct)
                    ?? throw new InvalidOperationException(MissingCommitteeMessage);

                // Tally stays inside the case lock. Short quorum refuses close and leaves the case Pending.
                var tally = await TallyAsync(db, decisionCase, ct);
                if (tally.EligibleVoteCount < committee.Quorum)
                    throw new InvalidOperationException(ShortQuorumMessage);

                var status = ResolveCloseStatus(tally, committee.MinApproveVotes);
                if (status == DecisionCaseStatuses.Returned)
                    throw new InvalidOperationException(InconclusiveCloseMessage);
                if (status == DecisionCaseStatuses.Approved && tally.ApproveVoteCount < committee.MinApproveVotes)
                    throw new InvalidOperationException(ShortApproveMessage);

                decisionCase.Status = status;
                decisionCase.ClosedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return await MapCaseAsync(db, decisionCase, CaseReadAccess.Full, ct);
            });
        }

        private async Task<DecisionCaseRecord> ReturnCoreAsync(Guid caseId, string reason, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            if (caseId == Guid.Empty)
                throw new InvalidOperationException(MissingCaseMessage);
            var text = NormalizeRequired(reason, MissingReturnReasonMessage, MaxReasonLength);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            return await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
                var decisionCase = await db.DecisionCases
                    .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                    ?? throw new InvalidOperationException(MissingCaseMessage);
                EnsurePending(decisionCase);
                await EnsureCloserMayActAsync(db, decisionCase, ct);
                await EnsureWritableCycleAsync(db, decisionCase.EvaluationCycleId, ct);

                decisionCase.Status = DecisionCaseStatuses.Returned;
                decisionCase.ClosedAt = DateTime.UtcNow;
                db.DecisionCaseMinutes.Add(new DecisionCaseMinutes
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseId,
                    Body = text,
                    RecordedAt = DateTime.UtcNow,
                    RecordedBy = AuthSession.ActorName
                });
                await db.SaveChangesAsync(ct);
                return await MapCaseAsync(db, decisionCase, CaseReadAccess.Full, ct);
            });
        }

        private async Task<DecisionCommitteeRecord> EnsureDefaultCommitteeCoreAsync(CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            var existing = await db.DecisionCommittees
                .FirstOrDefaultAsync(item => item.Code == DefaultCommitteeCode, ct);
            if (existing != null)
                return await MapCommitteeAsync(db, existing, ct);

            var created = new DecisionCommittee
            {
                Id = Guid.NewGuid(),
                Code = DefaultCommitteeCode,
                Title = DefaultCommitteeTitle,
                Quorum = DefaultQuorum,
                MinApproveVotes = DefaultMinApproveVotes,
                IsActive = true
            };
            db.DecisionCommittees.Add(created);
            await db.SaveChangesAsync(ct);
            return await MapCommitteeAsync(db, created, ct);
        }

        private async Task<DecisionCommitteeRecord> CreateCommitteeCoreAsync(
            DecisionCommitteeDraft draft,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            ArgumentNullException.ThrowIfNull(draft);
            var code = NormalizeRequired(draft.Code, MissingCommitteeCodeMessage, MaxCodeLength);
            var title = NormalizeRequired(draft.Title, MissingCommitteeTitleMessage, MaxTitleLength);
            var quorum = draft.Quorum <= 0 ? DefaultQuorum : draft.Quorum;
            var minApprove = draft.MinApproveVotes <= 0 ? DefaultMinApproveVotes : draft.MinApproveVotes;
            if (quorum < DefaultQuorum)
                throw new InvalidOperationException(InvalidQuorumMessage);
            if (minApprove < DefaultMinApproveVotes)
                throw new InvalidOperationException(InvalidMinApproveMessage);
            if (minApprove > quorum)
                throw new InvalidOperationException(MinApproveExceedsQuorumMessage);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            if (await db.DecisionCommittees.AsNoTracking().AnyAsync(item => item.Code == code, ct))
                throw new InvalidOperationException(DuplicateCommitteeCodeMessage);

            var entity = new DecisionCommittee
            {
                Id = Guid.NewGuid(),
                Code = code,
                Title = title,
                Quorum = quorum,
                MinApproveVotes = minApprove,
                IsActive = draft.IsActive
            };
            db.DecisionCommittees.Add(entity);
            await db.SaveChangesAsync(ct);
            return await MapCommitteeAsync(db, entity, ct);
        }

        private async Task<DecisionCommitteeMemberRecord> AddMemberCoreAsync(
            DecisionCommitteeMemberDraft draft,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.CommitteeId == Guid.Empty)
                throw new InvalidOperationException(MissingCommitteeMessage);
            if (draft.EmployeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);
            var role = NormalizeRequired(draft.Role, MissingMemberRoleMessage, MaxRoleLength);

            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            if (!await db.DecisionCommittees.AsNoTracking().AnyAsync(item => item.Id == draft.CommitteeId, ct))
                throw new InvalidOperationException(MissingCommitteeMessage);
            var employee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == draft.EmployeeId && !item.IsDeleted, ct)
                ?? throw new InvalidOperationException(MissingEmployeeMessage);
            if (await db.DecisionCommitteeMembers.AsNoTracking()
                    .AnyAsync(item => item.CommitteeId == draft.CommitteeId && item.EmployeeId == draft.EmployeeId, ct))
                throw new InvalidOperationException(DuplicateMemberMessage);

            var entity = new DecisionCommitteeMember
            {
                Id = Guid.NewGuid(),
                CommitteeId = draft.CommitteeId,
                EmployeeId = employee.EmployeeId,
                Role = role,
                IsActive = draft.IsActive
            };
            db.DecisionCommitteeMembers.Add(entity);
            await db.SaveChangesAsync(ct);
            return new DecisionCommitteeMemberRecord
            {
                Id = entity.Id,
                CommitteeId = entity.CommitteeId,
                EmployeeId = entity.EmployeeId,
                EmployeeName = employee.FirstName + " " + employee.LastName,
                Role = entity.Role,
                IsActive = entity.IsActive
            };
        }

        private async Task SetMemberActiveCoreAsync(Guid memberId, bool isActive, CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            var member = await db.DecisionCommitteeMembers.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == memberId, ct)
                ?? throw new InvalidOperationException(MissingMemberMessage);
            var pendingCases = await db.DecisionCases.AsNoTracking()
                .Where(item => item.CommitteeId == member.CommitteeId && item.Status == DecisionCaseStatuses.Pending)
                .Select(item => new { item.Id, item.EvaluationCycleId })
                .ToListAsync(ct);
            var pendingCaseIds = pendingCases.Select(item => item.Id).ToList();
            var cycleIds = pendingCases
                .Where(item => item.EvaluationCycleId is Guid cycle && cycle != Guid.Empty)
                .Select(item => item.EvaluationCycleId!.Value)
                .Distinct()
                .ToList();

            await EvaluationCycleAggregationCoordinator.ExecuteManyAsync(db, cycleIds, async () =>
            {
                await DecisionCaseCoordinator.ExecuteManyAsync(db, pendingCaseIds, async () =>
                {
                    AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
                    var tracked = await db.DecisionCommitteeMembers
                        .FirstOrDefaultAsync(item => item.Id == memberId, ct)
                        ?? throw new InvalidOperationException(MissingMemberMessage);
                    tracked.IsActive = isActive;
                    await db.SaveChangesAsync(ct);
                });
            });
        }

        private async Task<DecisionCaseMinutesRecord> RecordMinutesCoreAsync(
            Guid caseId,
            string body,
            CancellationToken ct)
        {
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
            var text = NormalizeRequired(body, MissingMinutesMessage, 8000);
            await using var db = await _factory.CreateDbContextAsync(ct);
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);
            AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);

            return await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                AccessGuard.RequirePermission(PermissionKeys.CommitteeDecide);
                var decisionCase = await db.DecisionCases.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == caseId, ct)
                    ?? throw new InvalidOperationException(MissingCaseMessage);
                await EnsureWritableCycleAsync(db, decisionCase.EvaluationCycleId, ct);

                var entity = new DecisionCaseMinutes
                {
                    Id = Guid.NewGuid(),
                    CaseId = caseId,
                    Body = text,
                    RecordedAt = DateTime.UtcNow,
                    RecordedBy = AuthSession.ActorName
                };
                db.DecisionCaseMinutes.Add(entity);
                await db.SaveChangesAsync(ct);
                return new DecisionCaseMinutesRecord
                {
                    Id = entity.Id,
                    CaseId = entity.CaseId,
                    Body = entity.Body,
                    RecordedAt = entity.RecordedAt,
                    RecordedBy = entity.RecordedBy
                };
            });
        }

        private async Task<DecisionCommittee> ResolveCommitteeAsync(
            PersonnelDbContext db,
            Guid committeeId,
            CancellationToken ct)
        {
            if (committeeId != Guid.Empty)
            {
                return await db.DecisionCommittees.AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == committeeId, ct)
                    ?? throw new InvalidOperationException(MissingCommitteeMessage);
            }

            return await db.DecisionCommittees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Code == DefaultCommitteeCode && item.IsActive, ct)
                ?? throw new InvalidOperationException(MissingCommitteeMessage);
        }

        /// <summary>
        /// Close writes Approved or Rejected only. A tied or abstain-heavy tally stays Pending
        /// until the closer uses Return. Short quorum never closes the case.
        /// </summary>
        private static string ResolveCloseStatus(VoteTally tally, int minApproveVotes)
        {
            if (tally.ApproveVoteCount >= minApproveVotes && tally.ApproveVoteCount > tally.RejectVoteCount)
                return DecisionCaseStatuses.Approved;
            if (tally.RejectVoteCount > tally.ApproveVoteCount)
                return DecisionCaseStatuses.Rejected;
            return DecisionCaseStatuses.Returned;
        }

        private static async Task<VoteTally> TallyAsync(
            PersonnelDbContext db,
            DecisionCase decisionCase,
            CancellationToken ct)
        {
            var members = await db.DecisionCommitteeMembers.AsNoTracking()
                .Where(item => item.CommitteeId == decisionCase.CommitteeId)
                .ToListAsync(ct);
            var activeIds = members.Where(item => item.IsActive).Select(item => item.EmployeeId).ToHashSet();
            var conflicted = await db.DecisionCaseConflicts.AsNoTracking()
                .Where(item => item.CaseId == decisionCase.Id)
                .Select(item => item.MemberEmployeeId)
                .ToListAsync(ct);
            var conflictedIds = conflicted.ToHashSet();
            var votes = await db.DecisionCaseVotes.AsNoTracking()
                .Where(item => item.CaseId == decisionCase.Id)
                .ToListAsync(ct);

            var eligible = votes.Where(item =>
                    activeIds.Contains(item.MemberEmployeeId)
                    && !conflictedIds.Contains(item.MemberEmployeeId)
                    && item.MemberEmployeeId != decisionCase.EmployeeId)
                .ToList();

            return new VoteTally(
                eligible.Count,
                eligible.Count(item => item.Vote == DecisionCaseVotes.Approve),
                eligible.Count(item => item.Vote == DecisionCaseVotes.Reject));
        }

        private async Task<CaseReadAccess> ResolveReadAccessAsync(
            PersonnelDbContext db,
            DecisionCase decisionCase,
            CancellationToken ct)
        {
            var currentEmployeeId = AuthSession.Current?.EmployeeId;
            var isSubject = currentEmployeeId is Guid self && self == decisionCase.EmployeeId;
            var closed = !string.Equals(decisionCase.Status, DecisionCaseStatuses.Pending, StringComparison.Ordinal);

            if (isSubject)
                return closed ? CaseReadAccess.OutcomeOnly : CaseReadAccess.None;

            if (PermissionRuntime.Has(PermissionKeys.CommitteeDecide))
            {
                if (currentEmployeeId is Guid decideId
                    && await HasConflictAsync(db, decisionCase.Id, decideId, ct))
                    return CaseReadAccess.None;
                return CaseReadAccess.Full;
            }

            if (!PermissionRuntime.Has(PermissionKeys.CommitteeVote) || currentEmployeeId is not Guid memberId)
                return CaseReadAccess.None;

            var member = await db.DecisionCommitteeMembers.AsNoTracking()
                .FirstOrDefaultAsync(
                    item => item.CommitteeId == decisionCase.CommitteeId && item.EmployeeId == memberId,
                    ct);
            if (member == null || !member.IsActive)
                return CaseReadAccess.None;
            if (await HasConflictAsync(db, decisionCase.Id, memberId, ct))
                return CaseReadAccess.None;
            return CaseReadAccess.Full;
        }

        private static Task<bool> HasConflictAsync(
            PersonnelDbContext db,
            Guid caseId,
            Guid memberEmployeeId,
            CancellationToken ct)
            => db.DecisionCaseConflicts.AsNoTracking()
                .AnyAsync(item => item.CaseId == caseId && item.MemberEmployeeId == memberEmployeeId, ct);

        private static void RequireCommitteeScreen()
        {
            if (!CanOpenScreen)
                throw new UnauthorizedAccessException(ReadDeniedMessage);
        }

        /// <returns>True when a Decide holder records the conflict on behalf of the member.</returns>
        private static bool RequireConflictActor(Guid memberEmployeeId)
        {
            var actorId = AuthSession.Current?.EmployeeId;
            if (actorId is Guid self && self == memberEmployeeId)
            {
                if (PermissionRuntime.Has(PermissionKeys.CommitteeVote)
                    || PermissionRuntime.Has(PermissionKeys.CommitteeDecide))
                    return false;
            }

            if (PermissionRuntime.Has(PermissionKeys.CommitteeDecide))
                return true;

            AccessGuard.RequirePermission(PermissionKeys.CommitteeVote);
            throw new InvalidOperationException(ConflictSelfOnlyMessage);
        }

        private static void EnsureDecideHolderIsNotSubject(Guid caseEmployeeId)
        {
            if (AuthSession.Current?.EmployeeId == caseEmployeeId)
                throw new InvalidOperationException(DecideHolderSubjectMessage);
        }

        private async Task EnsureCloserMayActAsync(
            PersonnelDbContext db,
            DecisionCase decisionCase,
            CancellationToken ct)
        {
            EnsureDecideHolderIsNotSubject(decisionCase.EmployeeId);
            if (AuthSession.Current?.EmployeeId is Guid actorId
                && await HasConflictAsync(db, decisionCase.Id, actorId, ct))
                throw new InvalidOperationException(DecideHolderConflictMessage);
        }

        private async Task ExecuteCycleThenCaseAsync(
            PersonnelDbContext db,
            Guid caseId,
            Func<Task> action)
        {
            await ExecuteCycleThenCaseAsync(db, caseId, async () =>
            {
                await action();
                return true;
            });
        }

        private async Task<T> ExecuteCycleThenCaseAsync<T>(
            PersonnelDbContext db,
            Guid caseId,
            Func<Task<T>> action)
        {
            var cycleId = await db.DecisionCases.AsNoTracking()
                .Where(item => item.Id == caseId)
                .Select(item => item.EvaluationCycleId)
                .FirstOrDefaultAsync();
            if (cycleId is Guid id && id != Guid.Empty)
            {
                return await EvaluationCycleAggregationCoordinator.ExecuteAsync(db, id, () =>
                    DecisionCaseCoordinator.ExecuteAsync(db, caseId, action));
            }

            return await DecisionCaseCoordinator.ExecuteAsync(db, caseId, action);
        }

        private static async Task EnsureWritableCycleAsync(
            PersonnelDbContext db,
            Guid? cycleId,
            CancellationToken ct)
        {
            if (cycleId is not Guid id || id == Guid.Empty)
                return;

            var cycle = await db.EvaluationCycles.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == id, ct)
                ?? throw new InvalidOperationException(MissingCycleMessage);
            if (EvaluationCycleStatuses.IsClosed(cycle.Status))
                throw new InvalidOperationException(ClosedCycleMessage);
            if (string.Equals(cycle.LifecycleStatus, EvaluationCycleLifecycleStatuses.Finalized, StringComparison.Ordinal))
                throw new InvalidOperationException(FinalizedCycleMessage);
        }

        private static void EnsurePending(DecisionCase decisionCase)
        {
            if (!string.Equals(decisionCase.Status, DecisionCaseStatuses.Pending, StringComparison.Ordinal))
                throw new InvalidOperationException(CaseNotPendingMessage);
        }

        private async Task<DecisionCommitteeRecord> MapCommitteeAsync(
            PersonnelDbContext db,
            DecisionCommittee committee,
            CancellationToken ct)
        {
            var members = await db.DecisionCommitteeMembers.AsNoTracking()
                .Where(item => item.CommitteeId == committee.Id)
                .ToListAsync(ct);
            var names = await LoadEmployeeNamesAsync(db, members.Select(item => item.EmployeeId), ct);
            return MapCommittee(committee, members, names);
        }

        private static DecisionCommitteeRecord MapCommittee(
            DecisionCommittee committee,
            IReadOnlyList<DecisionCommitteeMember> members,
            IReadOnlyDictionary<Guid, string> names)
            => new()
            {
                Id = committee.Id,
                Code = committee.Code,
                Title = committee.Title,
                Quorum = committee.Quorum,
                MinApproveVotes = committee.MinApproveVotes,
                IsActive = committee.IsActive,
                Members = members
                    .Where(item => item.CommitteeId == committee.Id)
                    .Select(item => new DecisionCommitteeMemberRecord
                    {
                        Id = item.Id,
                        CommitteeId = item.CommitteeId,
                        EmployeeId = item.EmployeeId,
                        EmployeeName = names.TryGetValue(item.EmployeeId, out var name) ? name : string.Empty,
                        Role = item.Role,
                        IsActive = item.IsActive
                    })
                    .ToList()
            };

        private async Task<DecisionCaseRecord> MapCaseAsync(
            PersonnelDbContext db,
            DecisionCase decisionCase,
            CaseReadAccess access,
            CancellationToken ct)
        {
            var committee = await db.DecisionCommittees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == decisionCase.CommitteeId, ct);
            var employee = await db.Employees.AsNoTracking()
                .FirstOrDefaultAsync(item => item.EmployeeId == decisionCase.EmployeeId, ct);

            if (access == CaseReadAccess.OutcomeOnly)
            {
                return new DecisionCaseRecord
                {
                    Id = decisionCase.Id,
                    CommitteeId = decisionCase.CommitteeId,
                    CommitteeTitle = committee?.Title ?? string.Empty,
                    EmployeeId = decisionCase.EmployeeId,
                    EmployeeName = employee == null ? string.Empty : employee.FirstName + " " + employee.LastName,
                    EvaluationCycleId = decisionCase.EvaluationCycleId,
                    AggregateId = decisionCase.AggregateId,
                    CaseType = decisionCase.CaseType,
                    Status = decisionCase.Status,
                    OpenedAt = decisionCase.OpenedAt,
                    ClosedAt = decisionCase.ClosedAt,
                    OutcomeOnly = true
                };
            }

            var conflicts = await db.DecisionCaseConflicts.AsNoTracking()
                .Where(item => item.CaseId == decisionCase.Id)
                .OrderBy(item => item.DeclaredAt)
                .ToListAsync(ct);
            var votes = await db.DecisionCaseVotes.AsNoTracking()
                .Where(item => item.CaseId == decisionCase.Id)
                .OrderBy(item => item.VotedAt)
                .ToListAsync(ct);
            var minutes = await db.DecisionCaseMinutes.AsNoTracking()
                .Where(item => item.CaseId == decisionCase.Id)
                .OrderBy(item => item.RecordedAt)
                .ToListAsync(ct);
            var nameIds = conflicts.Select(item => item.MemberEmployeeId)
                .Concat(votes.Select(item => item.MemberEmployeeId))
                .Append(decisionCase.EmployeeId);
            var names = await LoadEmployeeNamesAsync(db, nameIds, ct);
            var tally = await TallyAsync(db, decisionCase, ct);

            return new DecisionCaseRecord
            {
                Id = decisionCase.Id,
                CommitteeId = decisionCase.CommitteeId,
                CommitteeTitle = committee?.Title ?? string.Empty,
                EmployeeId = decisionCase.EmployeeId,
                EmployeeName = employee == null ? string.Empty : employee.FirstName + " " + employee.LastName,
                EvaluationCycleId = decisionCase.EvaluationCycleId,
                AggregateId = decisionCase.AggregateId,
                CaseType = decisionCase.CaseType,
                Status = decisionCase.Status,
                OpenedAt = decisionCase.OpenedAt,
                OpenedBy = decisionCase.OpenedBy,
                ClosedAt = decisionCase.ClosedAt,
                Quorum = committee?.Quorum ?? DefaultQuorum,
                MinApproveVotes = committee?.MinApproveVotes ?? DefaultMinApproveVotes,
                EligibleVoteCount = tally.EligibleVoteCount,
                ApproveVoteCount = tally.ApproveVoteCount,
                Conflicts = conflicts.Select(item => new DecisionCaseConflictRecord
                {
                    Id = item.Id,
                    CaseId = item.CaseId,
                    MemberEmployeeId = item.MemberEmployeeId,
                    MemberName = names.TryGetValue(item.MemberEmployeeId, out var name) ? name : string.Empty,
                    Reason = item.Reason,
                    DeclaredAt = item.DeclaredAt
                }).ToList(),
                Votes = votes.Select(item => new DecisionCaseVoteRecord
                {
                    Id = item.Id,
                    CaseId = item.CaseId,
                    MemberEmployeeId = item.MemberEmployeeId,
                    MemberName = names.TryGetValue(item.MemberEmployeeId, out var name) ? name : string.Empty,
                    Vote = item.Vote,
                    Reason = item.Reason,
                    VotedAt = item.VotedAt
                }).ToList(),
                Minutes = minutes.Select(item => new DecisionCaseMinutesRecord
                {
                    Id = item.Id,
                    CaseId = item.CaseId,
                    Body = item.Body,
                    RecordedAt = item.RecordedAt,
                    RecordedBy = item.RecordedBy
                }).ToList()
            };
        }

        private static async Task<Dictionary<Guid, string>> LoadEmployeeNamesAsync(
            PersonnelDbContext db,
            IEnumerable<Guid> ids,
            CancellationToken ct)
        {
            var unique = ids.Where(item => item != Guid.Empty).Distinct().ToList();
            if (unique.Count == 0)
                return new Dictionary<Guid, string>();

            return await db.Employees.AsNoTracking()
                .Where(item => unique.Contains(item.EmployeeId))
                .ToDictionaryAsync(
                    item => item.EmployeeId,
                    item => item.FirstName + " " + item.LastName,
                    ct);
        }

        private static string NormalizeToken(string? value)
            => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();

        private static string NormalizeRequired(string? value, string missingMessage, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(missingMessage);
            var trimmed = value.Trim();
            if (trimmed.Length > maxLength)
                throw new InvalidOperationException(missingMessage);
            return trimmed;
        }

        private static string? NormalizeOptional(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;
            var trimmed = value.Trim();
            return trimmed.Length > maxLength ? trimmed[..maxLength] : trimmed;
        }

        private readonly record struct VoteTally(int EligibleVoteCount, int ApproveVoteCount, int RejectVoteCount);

        private enum CaseReadAccess
        {
            None,
            OutcomeOnly,
            Full
        }
    }
}
