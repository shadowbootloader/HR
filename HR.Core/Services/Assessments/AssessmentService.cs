using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// قرارداد بازگشت زمینهٔ قرضی:
    /// اگر این سرویس تراکنش را شروع کرده باشد، شکست همان تراکنش را برمی‌گرداند و موجودیت‌های آزمونی ردیابی‌شده را جدا می‌کند تا <c>SaveChanges</c> بعدی درج مسموم را تکرار نکند.
    /// اگر فراخوان از قبل تراکنش داشته باشد، سرویس به آن می‌پیوندد و آن را commit یا rollback نمی‌کند. در شکست، موجودیت‌هایی را که خودش افزوده جدا می‌کند؛ rollback با فراخوان است.
    /// پس از ذخیرهٔ موفق داخل تراکنش فراخوان، موجودیت‌ها تا commit، پاک‌سازی پس از rollback، یا Dispose زمینه ردیابی می‌مانند.
    /// تعریف آزمون (<see cref="Assessment"/>) کاتالوگ نسخه‌پذیر در همین ردیف است. تلاش (<see cref="AssessmentAttempt"/>) تصویر نمره، سطح، پاسخ، نسخه، عنوان و دسته را نگه می‌دارد.
    /// تاریخچه عنوان، دسته و نسخه را از تصویر منجمد تلاش می‌خواند و فقط برای ردیف‌های قدیمیِ خالی به تعریف زنده برمی‌گردد.
    /// </summary>
    public sealed class AssessmentService : IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه آزمون در دسترس نیست.");

        public AssessmentService(PersonnelDbContext? db = null)
        {
            if (db == null)
            {
                _owned = new PersonnelDbContext();
                _ownsContext = true;
            }
            else
            {
                _owned = db;
            }
        }

        public AssessmentService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static readonly IReadOnlyDictionary<string, string> CategoryByCode = new Dictionary<string, string>
        {
            ["big-five-short"] = "شخصیتی",
            ["mbti-style"] = "شخصیتی",
            ["disc-short"] = "شخصیتی",
            ["eq-short"] = "شخصیتی",
            ["riasec-short"] = "رغبت شغلی",
            ["manager-eval"] = "مهارتی",
            ["self-sliders"] = "خودارزیابی",
            ["technical-work-sample"] = "تخصصی",
            ["sjt-workplace"] = "موقعیتی",
            ["problem-solving-rca"] = "تحلیلی",
            ["ocean-workstyle"] = "شخصیتی",
            ["eq-role"] = "شخصیتی",
            ["attention-accuracy"] = "عملیاتی",
            ["communication-roleplay"] = "مهارتی",
            ["manager-assessment-center"] = "مدیریتی",
            ["star-interview"] = "مصاحبه",
            ["competency-rubric-5"] = "شایستگی",
            ["performance-4d"] = "عملکرد",
            ["potential-growth"] = "استعداد",
            ["manager-360-justice"] = "مدیریتی",
            ["promotion-succession"] = "جانشینی",
            ["role-criticality-risk"] = "بحرانیت",
            ["probation-onboarding"] = "استقرار",
            ["employee-360"] = "۳۶۰ درجه",
            ["training-idp-kirkpatrick"] = "توسعه",
            ["commitment-stewardship"] = "رفتاری",
            ["meyer-allen-retention"] = "ماندگاری"
        };

        /// <summary>
        /// بذر صریح کاتالوگ. فقط مدیر، یا زمینهٔ راه‌اندازی <see cref="AssessmentCatalogBootstrap"/>، مجاز است.
        /// سؤال‌ها و گزینه‌های تعریف موجود بازنویسی نمی‌شوند تا شناسه سؤال پاسخ‌های ذخیره‌شده عوض نشود.
        /// </summary>
        public async Task SeedCatalogAsync()
        {
            AssessmentCatalogBootstrap.RequireSeedAuthorization();
            await using var operation = Enter();
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, SeedCatalogCoreAsync);
        }

        /// <summary>
        /// مسیر سریع: فقط وقتی درست است که اجرای بذر قدیمی هیچ تغییری ندهد.
        /// سؤال، گزینه یا بُعد حذف‌شدهٔ یک آزمون موجود ناقص حساب نمی‌شود، چون بذر قدیمی آن را برنمی‌گرداند.
        /// </summary>
        public static async Task<bool> IsSeededCatalogCompleteAsync(PersonnelDbContext db)
        {
            ArgumentNullException.ThrowIfNull(db);

            var competencyCodes = CompetencyService.DefaultCatalog.Select(item => item.Code).ToArray();
            var presentCompetencies = await db.Competencies.AsNoTracking()
                .Where(item => competencyCodes.Contains(item.Code))
                .Select(item => item.Code)
                .ToListAsync();
            if (presentCompetencies.Count < competencyCodes.Length)
                return false;

            var requiredCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ManagerAssessmentSeed.Code, SelfAssessmentCatalog.Code };
            foreach (var definition in PersonalityAssessmentCatalog.All())
                requiredCodes.Add(definition.Code);
            foreach (var definition in DefaultAssessmentsCatalog.All())
                requiredCodes.Add(definition.Code);

            var assessments = await db.Assessments.AsNoTracking()
                .Where(item => requiredCodes.Contains(item.Code))
                .Select(item => new { item.AssessmentId, item.Code, item.Category, item.Version, item.EvaluationAxis, item.IsActive, item.LevelComparisonBasis })
                .ToListAsync();
            var byCode = assessments
                .GroupBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
            if (requiredCodes.Any(code => !byCode.ContainsKey(code)))
                return false;

            if (await db.Assessments.AsNoTracking().AnyAsync(item => item.Version < 1))
                return false;

            foreach (var pair in CategoryByCode)
            {
                if (!byCode.TryGetValue(pair.Key, out var row) || row.Category != pair.Value || row.Version < 1)
                    return false;
            }

            var self = assessments
                .Where(item => string.Equals(item.Code, SelfAssessmentCatalog.Code, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(item => item.IsActive)
                .ThenByDescending(item => item.Version)
                .FirstOrDefault();
            if (self == null || self.LevelComparisonBasis != LevelComparisonBasis.UnroundedScore)
                return false;

            var selfLevels = await db.AssessmentLevels.AsNoTracking()
                .Where(level => level.AssessmentId == self.AssessmentId)
                .Select(level => new { level.Label, level.MinScore, level.MaxScore, level.MinInclusive, level.MaxInclusive, level.ColorHex })
                .ToListAsync();
            foreach (var band in SelfAssessmentCatalog.LevelBands())
            {
                var matches = selfLevels.Where(level => level.Label == band.Label).ToList();
                if (matches.Count != 1)
                    return false;
                var stored = matches[0];
                if (stored.MinScore != band.MinScore
                    || stored.MaxScore != band.MaxScore
                    || stored.MinInclusive != band.MinInclusive
                    || stored.MaxInclusive != band.MaxInclusive
                    || stored.ColorHex != band.ColorHex)
                    return false;
            }

            var definitions = DefaultAssessmentsCatalog.All()
                .ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
            foreach (var definition in definitions.Values)
            {
                if (!byCode.TryGetValue(definition.Code, out var row))
                    return false;
                var axis = EvaluationAxes.Normalize(definition.EvaluationAxis);
                if (!string.Equals(row.EvaluationAxis, axis, StringComparison.Ordinal))
                    return false;
            }

            var defaultIds = assessments
                .Where(item => definitions.ContainsKey(item.Code))
                .Select(item => item.AssessmentId)
                .ToList();
            var missingLink = await db.AssessmentDimensions.AsNoTracking()
                .AnyAsync(dimension => defaultIds.Contains(dimension.AssessmentId) && dimension.CompetencyId == null);
            if (missingLink)
            {
                // بعضی ابعاد اصلاً شایستگی ندارند. فقط وقتی ناقص است که کاتالوگ برای همان کلید شایستگی خواسته باشد.
                var openDimensions = await db.AssessmentDimensions.AsNoTracking()
                    .Where(dimension => defaultIds.Contains(dimension.AssessmentId) && dimension.CompetencyId == null)
                    .Select(dimension => new { dimension.AssessmentId, dimension.Key })
                    .ToListAsync();
                var idToCode = assessments.ToDictionary(item => item.AssessmentId, item => item.Code);
                foreach (var dimension in openDimensions)
                {
                    if (!idToCode.TryGetValue(dimension.AssessmentId, out var code))
                        continue;
                    if (!definitions.TryGetValue(code, out var definition))
                        continue;
                    var source = definition.Dimensions.FirstOrDefault(item =>
                        string.Equals(item.Key, dimension.Key, StringComparison.OrdinalIgnoreCase));
                    if (source?.CompetencyCode != null)
                        return false;
                }
            }

            return true;
        }

        private async Task SeedCatalogCoreAsync()
        {
            var actor = AuthSession.ActorName;
            var existingAssessmentCodes = (await Db.Assessments.AsNoTracking()
                    .Select(item => item.Code)
                    .ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            await EnsureDefaultCompetenciesAsync(actor);
            var competencyIds = await LoadCompetencyIdsAsync();

            EnsureDefinition(ManagerAssessmentSeed.Code, ManagerAssessmentSeed.Create, actor, existingAssessmentCodes);
            foreach (var definition in PersonalityAssessmentCatalog.All())
                EnsureDefinition(definition.Code, () => definition, actor, existingAssessmentCodes);

            var self = await Db.Assessments
                .Include(item => item.Levels)
                .Where(item => item.Code == SelfAssessmentCatalog.Code)
                .OrderByDescending(item => item.IsActive)
                .ThenByDescending(item => item.Version)
                .FirstOrDefaultAsync();
            if (self == null && Db.Assessments.Local.All(item => item.Code != SelfAssessmentCatalog.Code))
                Db.Assessments.Add(ToEntity(SelfAssessmentCatalog.Create(), actor));
            else if (self != null)
                SelfAssessmentCatalog.ApplyStoredLevels(self);

            foreach (var definition in DefaultAssessmentsCatalog.All())
            {
                DefaultAssessmentsCatalog.ResolveCompetencyLinks(definition, competencyIds);
                EnsureDefinition(definition.Code, () => definition, actor, existingAssessmentCodes);
            }

            var knownCodes = CategoryByCode.Keys.ToArray();
            var knownRows = await Db.Assessments
                .Include(item => item.Dimensions)
                .Where(item => knownCodes.Contains(item.Code))
                .ToListAsync();
            foreach (var row in knownRows.Concat(Db.Assessments.Local).Distinct())
            {
                if (CategoryByCode.TryGetValue(row.Code, out var category) && row.Category != category)
                    row.Category = category;
                if (row.Version < 1)
                    row.Version = 1;
            }

            await AlignDefaultCatalogMetadataAsync(competencyIds);

            var unversioned = await Db.Assessments.Where(item => item.Version < 1).ToListAsync();
            foreach (var row in unversioned)
                row.Version = 1;

            if (Db.ChangeTracker.HasChanges())
                await Db.SaveChangesAsync();
        }

        private void EnsureDefinition(
            string code,
            Func<AssessmentRecord> create,
            string actor,
            HashSet<string> existingCodes)
        {
            if (!existingCodes.Add(code))
                return;
            if (Db.Assessments.Local.Any(item => item.Code == code))
                return;
            Db.Assessments.Add(ToEntity(create(), actor));
        }

        private async Task EnsureDefaultCompetenciesAsync(string actor)
        {
            var now = DateTime.UtcNow;
            var existingCodes = (await Db.Competencies.AsNoTracking()
                    .Select(row => row.Code)
                    .ToListAsync())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in CompetencyService.DefaultCatalog)
            {
                if (!existingCodes.Add(item.Code))
                    continue;
                if (Db.Competencies.Local.Any(row => row.Code == item.Code))
                    continue;

                Db.Competencies.Add(new Competency
                {
                    Id = Guid.NewGuid(),
                    Code = item.Code,
                    Title = item.Title,
                    Category = item.Category,
                    Description = item.Description,
                    IsActive = true,
                    CreatedAt = now,
                    CreatedBy = actor
                });
            }

            if (Db.ChangeTracker.HasChanges())
                await Db.SaveChangesAsync();
        }

        private async Task<Dictionary<string, Guid>> LoadCompetencyIdsAsync()
        {
            var rows = await Db.Competencies.AsNoTracking().Select(item => new { item.Code, item.Id }).ToListAsync();
            var map = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
                map[row.Code] = row.Id;
            foreach (var local in Db.Competencies.Local)
                map[local.Code] = local.Id;
            return map;
        }

        private async Task AlignDefaultCatalogMetadataAsync(IReadOnlyDictionary<string, Guid> competencyIds)
        {
            var definitions = DefaultAssessmentsCatalog.All()
                .ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
            var codes = definitions.Keys.ToArray();
            var rows = await Db.Assessments
                .Include(item => item.Dimensions)
                .Where(item => codes.Contains(item.Code))
                .ToListAsync();

            foreach (var row in rows.Concat(Db.Assessments.Local.Where(item => definitions.ContainsKey(item.Code))).Distinct())
            {
                if (!definitions.TryGetValue(row.Code, out var definition))
                    continue;

                var axis = EvaluationAxes.Normalize(definition.EvaluationAxis);
                if (!string.Equals(row.EvaluationAxis, axis, StringComparison.Ordinal))
                    row.EvaluationAxis = axis;

                foreach (var dimension in row.Dimensions)
                {
                    if (dimension.CompetencyId != null)
                        continue;
                    var source = definition.Dimensions.FirstOrDefault(item =>
                        string.Equals(item.Key, dimension.Key, StringComparison.OrdinalIgnoreCase));
                    if (source?.CompetencyCode == null)
                        continue;
                    if (competencyIds.TryGetValue(source.CompetencyCode, out var competencyId))
                        dimension.CompetencyId = competencyId;
                }
            }
        }

        public static bool LoadsStoredLevels(string? assessmentCode)
            => string.Equals(assessmentCode, SelfAssessmentCatalog.Code, StringComparison.OrdinalIgnoreCase);

        public string? LastRecordingAuditWarning { get; private set; }

        public StoredAttemptResult? LastSavedAttempt { get; private set; }

        /// <summary>
        /// پس از بازگشایی تخصیص تمام‌شده، اگر ارزیاب ذخیره‌شده دیگر واجد شرایط نباشد این پیام گذاشته می‌شود.
        /// در شروع هر <see cref="AssignAsync"/> پاک می‌شود و فقط پس از commit نوشته می‌شود.
        /// </summary>
        public string? LastAssignmentNotice { get; private set; }

        /// <summary>
        /// وقتی <see cref="RecordSelfAssessmentAsync"/> به تراکنش فراخوان می‌پیوندد، ممیزی اینجا می‌ماند تا مالک تراکنش پس از commit آن را تأیید کند.
        /// اگر فراخواننده‌ای بیرون از <c>EmployeeService</c> و <c>EmployeeInterviewAtomicService</c> تراکنش را در اختیار دارد، باید این عضو را پس از commit بخواند و تأیید کند؛ نباید بی‌صدا از دست برود.
        /// </summary>
        public PendingRecordingAudit? PendingRecordingAudit { get; private set; }

        public async Task<string?> RecordSelfAssessmentAsync(Guid employeeId, SelfAssessmentScores scores, DateTime? when = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            await using var operation = Enter();
            LastRecordingAuditWarning = null;
            PendingRecordingAudit = null;

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            Guid? committedAttemptId = null;
            try
            {
                if (!await Db.Assessments.AnyAsync(item =>
                        item.Code == SelfAssessmentCatalog.Code
                        && item.IsActive
                        && item.Status != AssessmentStatuses.Draft
                        && item.Status != AssessmentStatuses.Retired))
                    throw new InvalidOperationException("آزمون پیدا نشد.");

                var attempt = SelfAssessmentCatalog.ToAttempt(employeeId, scores, when ?? DateTime.UtcNow);
                var latest = await Db.AssessmentAttempts
                    .Include(item => item.Answers).ThenInclude(answer => answer.Question)
                    .Where(item => item.EmployeeId == employeeId && item.Assessment.Code == SelfAssessmentCatalog.Code)
                    .WhereCompletedResult()
                    .OrderByDescending(item => item.SubmittedAt)
                    .FirstOrDefaultAsync();

                Guid? savedAttemptId = null;
                if (latest == null || !SameScores(latest, attempt))
                    savedAttemptId = await SaveAttemptAsync(attempt);

                if (transaction != null) await transaction.CommitAsync();
                committedAttemptId = savedAttemptId;
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardTrackedAssessmentState(includeCatalog: false, includeAssignments: false);
                throw;
            }

            if (committedAttemptId is Guid savedId)
            {
                var pending = new PendingRecordingAudit
                {
                    AttemptId = savedId,
                    EmployeeId = employeeId,
                    EvaluationType = EvaluationTypes.Self,
                    EvaluatorEmployeeId = AuthSession.Current?.EmployeeId == employeeId ? employeeId : null
                };
                if (ownsTransaction)
                {
                    LastRecordingAuditWarning = await AssessmentAssessorRules.ConfirmPendingRecordingAuditAsync(pending);
                }
                else
                {
                    PendingRecordingAudit = pending;
                }
            }

            return LastRecordingAuditWarning;
        }

        private static bool SameScores(AssessmentAttempt latest, AttemptSave incoming)
        {
            if (latest.Answers.Count != incoming.Answers.Count) return false;
            foreach (var answer in incoming.Answers)
            {
                var stored = latest.Answers.FirstOrDefault(item => item.Question.Code == answer.QuestionCode);
                if (stored == null || stored.NumericValue != answer.NumericValue) return false;
            }

            return true;
        }

        public async Task<IReadOnlyList<AssessmentRecord>> ListAsync()
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var rows = await Query()
                .Where(item => item.IsActive
                    && item.Status != AssessmentStatuses.Draft
                    && item.Status != AssessmentStatuses.Retired
                    && item.Code != SelfAssessmentCatalog.Code)
                .OrderBy(item => item.Title)
                .ToListAsync();
            return rows.Select(ToRecord).ToList();
        }

        public async Task<AssessmentRecord?> GetByCodeAsync(string code)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var rows = await Query().Where(item => item.Code == code).ToListAsync();
            var row = SelectCurrentDefinition(rows);
            return row == null ? null : ToRecord(row);
        }

        public async Task AssignAsync(Guid employeeId, string assessmentCode, DateTime dueDate)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            LastAssignmentNotice = null;
            await using var operation = Enter();
            var assessment = await FindAssignableAsync(assessmentCode);
            if (!await Db.Employees.AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
                throw new InvalidOperationException("کارمند یافت نشد.");

            string? pendingNotice = null;
            try
            {
                await ExecuteWriteAsync(includeCatalog: false, includeAssignments: true, async () =>
                {
                    pendingNotice = null;
                    var rows = await Db.AssessmentAssignments
                        .Where(item => item.EmployeeId == employeeId && item.AssessmentId == assessment.AssessmentId)
                        .ToListAsync();
                    var legacySelf = rows.FirstOrDefault(AssessmentAssignmentMatching.IsLegacySelf);
                    if (legacySelf != null)
                    {
                        var completedSelf = await HasCompletedSelfAttemptAsync(employeeId, assessment.AssessmentId);
                        if (AssignmentStatuses.IsOpen(legacySelf.Status) && !completedSelf)
                            throw new InvalidOperationException("این آزمون همین حالا برای این کارمند در انتظار است و دوباره اختصاص داده نمی‌شود.");

                        pendingNotice = await ReopenAssignmentAsync(legacySelf, employeeId, dueDate);
                    }
                    else
                    {
                        var unscoped = rows
                            .Where(item => item.EvaluationCycleId == null && item.ProjectId == null)
                            .ToList();
                        if (unscoped.Count == 1 && !AssignmentStatuses.IsOpen(unscoped[0].Status))
                        {
                            pendingNotice = await ReopenAssignmentAsync(unscoped[0], employeeId, dueDate);
                        }
                        else
                        {
                            Db.AssessmentAssignments.Add(new AssessmentAssignment
                            {
                                AssignmentId = Guid.NewGuid(),
                                EmployeeId = employeeId,
                                AssessmentId = assessment.AssessmentId,
                                DueDate = dueDate.Date,
                                AssignedAt = DateTime.UtcNow,
                                AssignedBy = AuthSession.ActorName,
                                EvaluationType = EvaluationTypes.Self,
                                Status = AssignmentStatuses.Assigned
                            });
                        }
                    }

                    await Db.SaveChangesAsync();
                });
            }
            catch (Exception ex)
            {
                LastAssignmentNotice = null;
                WriteAssignmentRefusalAudit(employeeId, ex);
                throw;
            }

            if (Db.Database.CurrentTransaction == null)
                LastAssignmentNotice = pendingNotice;
        }

        public async Task<IReadOnlyList<AttemptSummary>> PendingAsync(Guid employeeId, DateTime? today = null)
        {
            AccessGuard.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            var day = (today ?? DateTime.Today).Date;
            var assignments = await Db.AssessmentAssignments.AsNoTracking()
                .Include(item => item.Assessment)
                .Where(item => item.EmployeeId == employeeId && !item.Employee.IsDeleted)
                .ToListAsync();
            var attempts = await Db.AssessmentAttempts.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId
                    && item.SubmittedAt != null
                    && item.ResponseDisposition == null)
                .ToListAsync();

            return assignments
                .Where(item => AssessmentAssignmentMatching.IsOutstanding(item, attempts))
                .Select(item => new AttemptSummary
                {
                    AssessmentCode = item.Assessment.Code,
                    Title = item.Assessment.Title,
                    EmployeeId = employeeId,
                    SubmittedAt = null,
                    Status = item.DueDate.Date < day ? "Overdue" : "Pending",
                    LevelLabel = item.DueDate.ToString("yyyy/MM/dd")
                }).ToList();
        }

        public Task<AssessmentRecord> CreateAsync(AssessmentRecord draft)
            => EncryptedAudit.WatchAsync("Assessments.Catalog", "Create", "Assessment", () => CreateCoreAsync(draft));

        private async Task<AssessmentRecord> CreateCoreAsync(AssessmentRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            LevelComparisonBasisRules.RequireDefined(draft.LevelComparisonBasis);
            if (string.IsNullOrWhiteSpace(draft.Title))
                throw new InvalidOperationException("عنوان آزمون الزامی است.");
            if (draft.Questions.Count == 0)
                throw new InvalidOperationException("حداقل یک سؤال لازم است. متن سؤال از پیش ساخته نمی‌شود.");
            if (draft.Questions.Any(question => string.IsNullOrWhiteSpace(question.Text)))
                throw new InvalidOperationException("متن همه سؤال‌ها الزامی است.");

            await using var operation = Enter();
            draft.Code = string.IsNullOrWhiteSpace(draft.Code) ? "a-" + Guid.NewGuid().ToString("N") : draft.Code.Trim();
            if (await Db.Assessments.AnyAsync(item => item.Code == draft.Code))
                throw new InvalidOperationException("این شناسه آزمون قبلاً ثبت شده است.");

            AssessmentRecord? created = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                if (draft.Levels.Count == 0)
                {
                    draft.Levels.Add(new LevelRecord { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه", ColorHex = "#FB7185" });
                    draft.Levels.Add(new LevelRecord { MinScore = 50, MaxScore = 74.99, Label = "قابل قبول", ColorHex = "#FBBF24" });
                    draft.Levels.Add(new LevelRecord { MinScore = 75, MaxScore = 100, Label = "قوی", ColorHex = "#34D399" });
                }

                var entity = ToEntity(draft, AuthSession.ActorName);
                Db.Assessments.Add(entity);
                await Db.SaveChangesAsync();
                created = ToRecord(entity);
            });
            return created!;
        }

        public async Task<AssessmentRecord> CreateDraftAsync(AssessmentRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(draft);
            LevelComparisonBasisRules.RequireDefined(draft.LevelComparisonBasis);
            if (string.IsNullOrWhiteSpace(draft.Title))
                throw new InvalidOperationException("عنوان آزمون الزامی است.");
            if (draft.Questions.Any(question => string.IsNullOrWhiteSpace(question.Text)))
                throw new InvalidOperationException("متن همه سؤال‌ها الزامی است.");

            await using var operation = Enter();
            draft.Code = string.IsNullOrWhiteSpace(draft.Code) ? "a-" + Guid.NewGuid().ToString("N") : draft.Code.Trim();
            if (await Db.Assessments.AnyAsync(item => item.Code == draft.Code))
                throw new InvalidOperationException("این شناسه آزمون قبلاً ثبت شده است.");

            AssessmentRecord? created = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var entity = ToEntity(draft, AuthSession.ActorName);
                PreserveDraftWeights(entity, draft);
                entity.Status = AssessmentStatuses.Draft;
                entity.IsActive = false;
                entity.PublishedAt = null;
                entity.RetiredAt = null;
                entity.Version = 1;
                entity.ParentAssessmentId = null;
                Db.Assessments.Add(entity);
                await Db.SaveChangesAsync();
                created = ToRecord(entity);
            });
            return created!;
        }

        public async Task<AssessmentRecord> UpdateDraftAsync(Guid assessmentId, AssessmentRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(draft);
            LevelComparisonBasisRules.RequireDefined(draft.LevelComparisonBasis);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");
            if (string.IsNullOrWhiteSpace(draft.Title))
                throw new InvalidOperationException("عنوان آزمون الزامی است.");
            if (draft.Questions.Any(question => string.IsNullOrWhiteSpace(question.Text)))
                throw new InvalidOperationException("متن همه سؤال‌ها الزامی است.");

            await using var operation = Enter();
            AssessmentRecord? updated = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var entity = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (!AssessmentStatuses.IsDraft(entity.Status))
                    throw new InvalidOperationException("فقط پیش‌نویس آزمون قابل ویرایش است.");

                ApplyMetadata(entity, draft);
                await ReplaceGraphAsync(entity, draft);
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                updated = ToRecord(entity);
            });
            return updated!;
        }

        public async Task<AssessmentRecord> PublishAsync(Guid assessmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");

            await using var operation = Enter();
            AssessmentRecord? published = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var entity = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (!AssessmentStatuses.IsDraft(entity.Status))
                    throw new InvalidOperationException("فقط پیش‌نویس آزمون قابل انتشار است.");

                ValidateForPublish(entity);

                var siblings = await Db.Assessments
                    .Where(item => item.Code == entity.Code && item.AssessmentId != entity.AssessmentId)
                    .ToListAsync();
                foreach (var sibling in siblings.Where(item => AssessmentStatuses.IsPublished(item.Status) && item.IsActive))
                {
                    sibling.Status = AssessmentStatuses.Retired;
                    sibling.IsActive = false;
                    sibling.RetiredAt = DateTime.UtcNow;
                    StampUpdated(sibling);
                }

                entity.Status = AssessmentStatuses.Published;
                entity.IsActive = true;
                entity.PublishedAt = DateTime.UtcNow;
                entity.RetiredAt = null;
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                published = ToRecord(entity);
            });
            return published!;
        }

        public async Task<AssessmentRecord> CreateNewVersionAsync(Guid assessmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");

            await using var operation = Enter();
            AssessmentRecord? created = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var source = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (!AssessmentStatuses.IsPublished(source.Status))
                    throw new InvalidOperationException("نسخه جدید فقط از آزمون منتشرشده ساخته می‌شود.");

                if (await Db.Assessments.AnyAsync(item => item.Code == source.Code && item.Status == AssessmentStatuses.Draft))
                    throw new InvalidOperationException("برای این آزمون پیش‌نویس نسخه جدید از قبل وجود دارد.");

                var nextVersion = source.Version < 1 ? 2 : source.Version + 1;
                if (await Db.Assessments.AnyAsync(item => item.Code == source.Code && item.Version == nextVersion))
                    throw new InvalidOperationException("این نسخه آزمون قبلاً ثبت شده است.");

                var clone = CloneGraph(source, AuthSession.ActorName);
                clone.Code = source.Code;
                clone.Version = nextVersion;
                clone.ParentAssessmentId = source.AssessmentId;
                clone.Status = AssessmentStatuses.Draft;
                clone.IsActive = false;
                clone.PublishedAt = null;
                clone.RetiredAt = null;
                Db.Assessments.Add(clone);
                await Db.SaveChangesAsync();
                created = ToRecord(clone);
            });
            return created!;
        }

        public async Task<AssessmentRecord> RetireAsync(Guid assessmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");

            await using var operation = Enter();
            AssessmentRecord? retired = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var entity = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (AssessmentStatuses.IsRetired(entity.Status))
                    throw new InvalidOperationException("این آزمون همین حالا بازنشسته است.");
                if (AssessmentStatuses.IsDraft(entity.Status))
                    throw new InvalidOperationException("پیش‌نویس آزمون بازنشسته نمی‌شود.");

                entity.Status = AssessmentStatuses.Retired;
                entity.IsActive = false;
                entity.RetiredAt = DateTime.UtcNow;
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                retired = ToRecord(entity);
            });
            return retired!;
        }

        public async Task<AssessmentRecord> ReactivateAsync(Guid assessmentId)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");

            await using var operation = Enter();
            AssessmentRecord? reactivated = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var entity = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (!AssessmentStatuses.IsRetired(entity.Status))
                    throw new InvalidOperationException("فقط آزمون بازنشسته قابل فعال‌سازی دوباره است.");

                var otherLive = await Db.Assessments.AnyAsync(item =>
                    item.Code == entity.Code
                    && item.AssessmentId != entity.AssessmentId
                    && item.IsActive
                    && item.Status != AssessmentStatuses.Draft
                    && item.Status != AssessmentStatuses.Retired);
                if (otherLive)
                    throw new InvalidOperationException("نسخه منتشرشده دیگری از این آزمون فعال است.");

                entity.Status = AssessmentStatuses.Published;
                entity.IsActive = true;
                entity.RetiredAt = null;
                entity.PublishedAt ??= DateTime.UtcNow;
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                reactivated = ToRecord(entity);
            });
            return reactivated!;
        }

        public async Task<AssessmentRecord> CloneAsync(Guid assessmentId, string newCode)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (assessmentId == Guid.Empty)
                throw new InvalidOperationException("شناسه آزمون مشخص نیست.");
            if (string.IsNullOrWhiteSpace(newCode))
                throw new InvalidOperationException("شناسه آزمون جدید الزامی است.");

            var code = newCode.Trim();
            await using var operation = Enter();
            AssessmentRecord? cloned = null;
            await ExecuteWriteAsync(includeCatalog: true, includeAssignments: false, async () =>
            {
                var source = await LoadTrackedGraphAsync(assessmentId)
                    ?? throw new InvalidOperationException("آزمون پیدا نشد.");
                if (await Db.Assessments.AnyAsync(item => item.Code == code))
                    throw new InvalidOperationException("این شناسه آزمون قبلاً ثبت شده است.");

                var clone = CloneGraph(source, AuthSession.ActorName);
                clone.Code = code;
                clone.Version = 1;
                clone.ParentAssessmentId = null;
                clone.Status = AssessmentStatuses.Draft;
                clone.IsActive = false;
                clone.PublishedAt = null;
                clone.RetiredAt = null;
                Db.Assessments.Add(clone);
                await Db.SaveChangesAsync();
                cloned = ToRecord(clone);
            });
            return cloned!;
        }

        public Task<IReadOnlyList<RecordingAssessorOption>> ListRecordingAssessorOptionsAsync(
            Guid employeeId,
            string? evaluationType,
            int? projectId = null)
            => EncryptedAudit.WatchAsync(
                "Assessments.Attempt",
                "ListRecordingAssessorOptions",
                "AssessmentAttempt",
                () => ListRecordingAssessorOptionsCoreAsync(employeeId, evaluationType, projectId),
                employeeId.ToString());

        private async Task<IReadOnlyList<RecordingAssessorOption>> ListRecordingAssessorOptionsCoreAsync(
            Guid employeeId,
            string? evaluationType,
            int? projectId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            AssessmentAccess.RequireRecordAttempt(employeeId, evaluationType);
            return await AssessmentAssessorRules.ListRecordingAssessorOptionsAsync(Db, employeeId, evaluationType, projectId);
        }

        public Task<RecordingAssessorDecision> PrepareRecordingAssessorAsync(
            Guid employeeId,
            string? evaluationType,
            int? projectId = null)
            => EncryptedAudit.WatchAsync(
                "Assessments.Attempt",
                "PrepareRecordingAssessor",
                "AssessmentAttempt",
                () => PrepareRecordingAssessorCoreAsync(employeeId, evaluationType, projectId),
                employeeId.ToString());

        private async Task<RecordingAssessorDecision> PrepareRecordingAssessorCoreAsync(
            Guid employeeId,
            string? evaluationType,
            int? projectId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            if (!await Db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            AssessmentAccess.RequireRecordAttempt(employeeId, evaluationType);
            return await AssessmentAssessorRules.PrepareRecordingAssessorAsync(Db, employeeId, evaluationType, projectId);
        }

        public Task EnsureRecordingAllowedAsync(
            Guid employeeId,
            string assessmentCode,
            Guid? evaluationCycleId,
            string? evaluationType,
            Guid? evaluatorEmployeeId,
            int? projectId = null)
            => EncryptedAudit.WatchAsync(
                "Assessments.Attempt",
                "EnsureRecordingAllowed",
                "AssessmentAttempt",
                () => EnsureRecordingAllowedCoreAsync(
                    employeeId, assessmentCode, evaluationCycleId, evaluationType, evaluatorEmployeeId, projectId),
                employeeId.ToString());

        private async Task EnsureRecordingAllowedCoreAsync(
            Guid employeeId,
            string assessmentCode,
            Guid? evaluationCycleId,
            string? evaluationType,
            Guid? evaluatorEmployeeId,
            int? projectId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            if (!await Db.Employees.AnyAsync(employee => employee.EmployeeId == employeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var context = new AttemptExecutionContext
            {
                ProjectId = projectId,
                EvaluatorEmployeeId = evaluatorEmployeeId,
                EvaluationType = EvaluationTypes.Normalize(evaluationType),
                EvaluationCycleId = evaluationCycleId
            };
            AssessmentAccess.RequireRecordAttempt(employeeId, context.EvaluationType);
            await AssessmentAttemptPersistence.ValidateContextAsync(
                Db, context, employeeId, requireActiveProjectMembership: context.ProjectId != null, forRecording: true);
            context = await AssessmentAssessorRules.ApplyRecordingRulesAsync(Db, employeeId, context);

            var assessment = await AssessmentAttemptPersistence.LoadAssignableAsync(Db, assessmentCode);
            await AssessmentAttemptPersistence.EnsureAttemptAllowedAsync(
                Db, assessment, employeeId, context, DateTime.UtcNow);
        }

        public Task<Guid> SaveAttemptAsync(AttemptSave save)
            => EncryptedAudit.WatchOutcomeAsync(
                "Assessments.Attempt",
                "SaveAttempt",
                "AssessmentAttempt",
                async () =>
                {
                    var outcome = await SaveAttemptCoreAsync(save);
                    return (outcome.AttemptId, !outcome.Replayed);
                },
                save?.EmployeeId.ToString());

        private async Task<(Guid AttemptId, bool Replayed)> SaveAttemptCoreAsync(AttemptSave save)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            if (save.EmployeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            LastRecordingAuditWarning = null;
            LastSavedAttempt = null;
            if (!await Db.Employees.AnyAsync(employee => employee.EmployeeId == save.EmployeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var context = new AttemptExecutionContext
            {
                EvaluatorEmployeeId = save.EvaluatorEmployeeId,
                EvaluationType = EvaluationTypes.Normalize(save.EvaluationType),
                EvaluationCycleId = save.EvaluationCycleId
            };
            AssessmentAccess.RequireRecordAttempt(save.EmployeeId, context.EvaluationType);
            var replay = await AssessmentAttemptPersistence.ResolveReplayAsync(Db, save, context, invokeLookupHook: true);
            if (replay != null)
            {
                LastSavedAttempt = replay;
                return (replay.AttemptId, true);
            }

            AssessmentAttempt attempt;
            var submittedAt = save.SubmittedAt == default ? DateTime.UtcNow : save.SubmittedAt;
            try
            {
                await AssessmentAttemptPersistence.ValidateContextAsync(
                    Db, context, save.EmployeeId, requireActiveProjectMembership: false, forRecording: true);
                context = await AssessmentAssessorRules.ApplyRecordingRulesAsync(Db, save.EmployeeId, context);

                var assessment = await AssessmentAttemptPersistence.LoadAssignableAsync(Db, save.AssessmentCode);
                attempt = await AssessmentAttemptPersistence.BuildAttemptAsync(
                    Db, assessment, save, context, submittedAt);
            }
            catch (Exception)
            {
                var recovered = await AssessmentAttemptPersistence.ResolveReplayAsync(Db, save, context);
                if (recovered != null)
                {
                    LastSavedAttempt = recovered;
                    return (recovered.AttemptId, true);
                }
                throw;
            }

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                Db.AssessmentAttempts.Add(attempt);
                await AssessmentAttemptPersistence.CompleteMatchingAssignmentAsync(Db, attempt);
                await Db.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch (Exception)
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardAttempt(attempt);
                DiscardTrackedAssessmentState(includeCatalog: false, includeAssignments: true);
                var recovered = await AssessmentAttemptPersistence.ResolveReplayAsync(Db, save, context);
                if (recovered != null)
                {
                    LastSavedAttempt = recovered;
                    return (recovered.AttemptId, true);
                }
                throw;
            }

            if (ownsTransaction)
                LastRecordingAuditWarning = await AssessmentAssessorRules.ConfirmCommittedRecordingAuditAsync(attempt);

            LastSavedAttempt = AssessmentAttemptPersistence.ToStoredResult(attempt);
            return (attempt.AttemptId, false);
        }

        public Task<NonResponseSummary> RecordNonResponseAsync(NonResponseSave save)
            => EncryptedAudit.WatchOutcomeAsync(
                "Assessments.Attempt",
                "RecordNonResponse",
                "AssessmentAttempt",
                async () =>
                {
                    var outcome = await RecordNonResponseCoreAsync(save);
                    return (outcome.Row, !outcome.Replayed);
                },
                save?.EmployeeId.ToString());

        private async Task<(NonResponseSummary Row, bool Replayed)> RecordNonResponseCoreAsync(NonResponseSave save)
        {
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            ArgumentNullException.ThrowIfNull(save);
            if (save.EmployeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.AssessmentsWrite);
            LastRecordingAuditWarning = null;
            if (!await Db.Employees.AnyAsync(employee => employee.EmployeeId == save.EmployeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            var disposition = AssessmentResponseDispositions.RequireDefined(save.Disposition);
            var context = new AttemptExecutionContext
            {
                ProjectId = save.ProjectId,
                EvaluatorEmployeeId = save.EvaluatorEmployeeId,
                EvaluationType = EvaluationTypes.Normalize(save.EvaluationType),
                EvaluationCycleId = save.EvaluationCycleId
            };
            AssessmentAccess.RequireRecordAttempt(save.EmployeeId, context.EvaluationType);

            var replay = await AssessmentAttemptPersistence.ResolveNonResponseReplayAsync(Db, save, context, disposition);
            if (replay.Kind == NonResponseReplayKind.Visible && replay.Row != null)
                return (replay.Row, true);

            AssessmentAttempt attempt;
            var recordedAt = save.RecordedAt == default ? DateTime.UtcNow : save.RecordedAt;
            try
            {
                await AssessmentAttemptPersistence.ValidateContextAsync(
                    Db, context, save.EmployeeId, requireActiveProjectMembership: context.ProjectId != null, forRecording: true);
                context = await AssessmentAssessorRules.ApplyRecordingRulesAsync(Db, save.EmployeeId, context);

                var assessment = await AssessmentAttemptPersistence.LoadAssignableAsync(Db, save.AssessmentCode);
                await AssessmentAttemptPersistence.EnsureNonResponseRecordingAllowedAsync(
                    Db, assessment, save.EmployeeId, context);

                if (replay.Kind == NonResponseReplayKind.HiddenExact)
                    return (AssessmentAttemptPersistence.ToCallerOnlySummary(save, disposition), true);

                var latest = await AssessmentAttemptPersistence.FindLatestNonResponseAsync(
                    Db, assessment.AssessmentId, save.EmployeeId, context);
                if (latest != null
                    && string.Equals(latest.ResponseDisposition, disposition, StringComparison.Ordinal)
                    && !await AssessmentAttemptPersistence.HasCompletedResultAfterAsync(
                        Db, assessment.AssessmentId, save.EmployeeId, context, latest.StartedAt))
                {
                    if (!await AssessmentNonResponseAccess.CanSeeAsync(Db, latest.EmployeeId, latest.EvaluationType))
                        return (AssessmentAttemptPersistence.ToCallerOnlySummary(save, disposition), true);
                    return (AssessmentAttemptPersistence.ToNonResponseSummary(latest), true);
                }

                attempt = await AssessmentAttemptPersistence.BuildNonResponseAttemptAsync(
                    Db, assessment, save, context, recordedAt);
            }
            catch (Exception)
            {
                var recovered = await AssessmentAttemptPersistence.ResolveNonResponseReplayAsync(Db, save, context, disposition);
                if (recovered.Kind == NonResponseReplayKind.Visible && recovered.Row != null)
                    return (recovered.Row, true);
                throw;
            }

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                Db.AssessmentAttempts.Add(attempt);
                await Db.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch (Exception)
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardAttempt(attempt);
                DiscardTrackedAssessmentState(includeCatalog: false, includeAssignments: false);
                var recovered = await AssessmentAttemptPersistence.ResolveNonResponseReplayAsync(Db, save, context, disposition);
                if (recovered.Kind == NonResponseReplayKind.Visible && recovered.Row != null)
                    return (recovered.Row, true);
                if (recovered.Kind == NonResponseReplayKind.HiddenExact)
                    return (AssessmentAttemptPersistence.ToCallerOnlySummary(save, disposition), true);
                throw;
            }

            if (ownsTransaction)
                LastRecordingAuditWarning = await AssessmentAssessorRules.ConfirmCommittedRecordingAuditAsync(attempt);

            var visible = false;
            try
            {
                visible = await AssessmentNonResponseAccess.CanSeeAsync(Db, attempt.EmployeeId, attempt.EvaluationType);
            }
            catch (Exception)
            {
                visible = false;
            }

            if (!visible)
                return (AssessmentAttemptPersistence.ToCallerOnlySummary(save, disposition), false);

            await Db.Entry(attempt).Reference(item => item.Assessment).LoadAsync();
            return (AssessmentAttemptPersistence.ToNonResponseSummary(attempt), false);
        }

        public async Task<IReadOnlyList<NonResponseSummary>> ListNonResponsesAsync(Guid employeeId)
        {
            AccessGuard.RequireAuthenticated();
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            await AssessmentNonResponseAccess.RequireListAccessAsync(Db, employeeId);
            if (AssessmentNonResponseAccess.IsAssessedEmployee(employeeId))
                return Array.Empty<NonResponseSummary>();

            var rows = await Db.AssessmentAttempts.AsNoTracking()
                .Include(item => item.Assessment)
                .Where(item => item.EmployeeId == employeeId
                    && !item.Employee.IsDeleted
                    && item.ResponseDisposition != null)
                .OrderByDescending(item => item.StartedAt)
                .ThenByDescending(item => item.AttemptId)
                .ToListAsync();

            var visible = new List<NonResponseSummary>();
            foreach (var row in rows)
            {
                if (!await AssessmentNonResponseAccess.CanSeeAsync(Db, row.EmployeeId, row.EvaluationType))
                    continue;
                visible.Add(AssessmentAttemptPersistence.ToNonResponseSummary(row));
            }

            return visible;
        }

        private static void WriteAssignmentRefusalAudit(Guid employeeId, Exception exception)
        {
            EncryptedAudit.Write(new EncryptedAuditWrite
            {
                Level = exception is UnauthorizedAccessException ? "Warning" : "Error",
                Category = "Assessments.Assignment",
                Operation = "Assign",
                EntityType = "AssessmentAssignment",
                EntityId = employeeId.ToString(),
                Outcome = exception is UnauthorizedAccessException ? "denied" : "failure",
                Message = exception.Message,
                Exception = exception,
                ActorUser = AuthSession.Current?.Username,
                ActorRole = AuthSession.Current?.RoleLabel
            });
        }

        private void DiscardAttempt(AssessmentAttempt attempt)
            => AssessmentAttemptPersistence.DiscardAttemptGraph(Db, attempt);

        private void DiscardTrackedAssessmentState(bool includeCatalog, bool includeAssignments)
        {
            foreach (var entry in Db.ChangeTracker.Entries().ToList())
            {
                if (entry.Entity is AssessmentAttempt or AssessmentAnswer or AttemptDimensionScore)
                {
                    entry.State = EntityState.Detached;
                    continue;
                }

                if (includeCatalog && entry.Entity is Assessment or AssessmentDimension or AssessmentLevel
                    or AssessmentQuestion or AssessmentOption or Competency)
                {
                    entry.State = EntityState.Detached;
                    continue;
                }

                if (includeAssignments && entry.Entity is AssessmentAssignment)
                    entry.State = EntityState.Detached;
            }
        }

        /// <summary>
        /// شکست نوشتن: اگر سرویس مالک تراکنش باشد rollback می‌کند؛ در هر دو حالت موجودیت‌های همین عملیات را از tracker جدا می‌کند.
        /// </summary>
        private async Task ExecuteWriteAsync(bool includeCatalog, bool includeAssignments, Func<Task> write)
        {
            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                await write();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardTrackedAssessmentState(includeCatalog, includeAssignments);
                throw;
            }
        }

        public async Task<IReadOnlyList<AttemptSummary>> HistoryAsync(Guid employeeId, bool includeSelfAssessment = false)
        {
            AccessGuard.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            var query = Db.AssessmentAttempts
                .AsNoTracking()
                .WhereCompletedResult()
                .Where(item => item.EmployeeId == employeeId && !item.Employee.IsDeleted);
            if (!includeSelfAssessment)
                query = query.Where(item => item.Assessment.Code != SelfAssessmentCatalog.Code);

            var rows = await query
                .OrderByDescending(item => item.SubmittedAt)
                .Select(item => new AttemptHistoryRow
                {
                    AttemptId = item.AttemptId,
                    EmployeeId = item.EmployeeId,
                    AssessmentCode = item.Assessment.Code,
                    TitleSnapshot = item.AssessmentTitleSnapshot,
                    LiveTitle = item.Assessment.Title,
                    CategorySnapshot = item.AssessmentCategorySnapshot,
                    LiveCategory = item.Assessment.Category,
                    VersionSnapshot = item.AssessmentVersion,
                    LiveVersion = item.Assessment.Version,
                    TotalScore = item.TotalScore,
                    LevelLabel = item.LevelLabel,
                    Status = item.Status,
                    SubmittedAt = item.SubmittedAt
                })
                .ToListAsync();
            return rows.Select(ToAttemptSummary).ToList();
        }

        public async Task<IReadOnlyDictionary<Guid, double>> ScoreAveragesAsync()
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var query = Db.AssessmentAttempts.AsNoTracking()
                .WhereCompletedResult()
                .Where(item => !item.Employee.IsDeleted
                    && item.SubmittedAt != null
                    && item.TotalScore != null
                    && item.Assessment.Code != SelfAssessmentCatalog.Code);
            if (!EmployeeReadAccess.CanReadDirectory)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                if (selfId == null)
                    return new Dictionary<Guid, double>();
                query = query.Where(item => item.EmployeeId == selfId.Value);
            }

            var rows = await query
                .Select(item => new { item.EmployeeId, item.TotalScore })
                .ToListAsync();
            return rows
                .GroupBy(item => item.EmployeeId)
                .ToDictionary(group => group.Key, group => group.Average(item => item.TotalScore!.Value));
        }

        public async Task<IReadOnlyList<AttemptSummary>> RecentAsync(int take)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var query = Db.AssessmentAttempts
                .AsNoTracking()
                .WhereCompletedResult()
                .Where(item => !item.Employee.IsDeleted && item.Assessment.Code != SelfAssessmentCatalog.Code);
            if (!EmployeeReadAccess.CanReadDirectory)
            {
                var selfId = AuthSession.Current?.EmployeeId;
                if (selfId == null)
                    return Array.Empty<AttemptSummary>();
                query = query.Where(item => item.EmployeeId == selfId.Value);
            }

            var rows = await query
                .OrderByDescending(item => item.SubmittedAt)
                .Take(take)
                .Select(item => new AttemptHistoryRow
                {
                    AttemptId = item.AttemptId,
                    EmployeeId = item.EmployeeId,
                    AssessmentCode = item.Assessment.Code,
                    TitleSnapshot = item.AssessmentTitleSnapshot,
                    LiveTitle = item.Assessment.Title,
                    CategorySnapshot = item.AssessmentCategorySnapshot,
                    LiveCategory = item.Assessment.Category,
                    VersionSnapshot = item.AssessmentVersion,
                    LiveVersion = item.Assessment.Version,
                    TotalScore = item.TotalScore,
                    LevelLabel = item.LevelLabel,
                    Status = item.Status,
                    SubmittedAt = item.SubmittedAt
                })
                .ToListAsync();
            return rows.Select(ToAttemptSummary).ToList();
        }

        private IQueryable<Assessment> Query()
            => Db.Assessments
                .AsNoTracking()
                .Include(item => item.Dimensions)
                .Include(item => item.Levels)
                .Include(item => item.Questions).ThenInclude(question => question.Options);

        private async Task<bool> HasCompletedSelfAttemptAsync(Guid employeeId, Guid assessmentId)
            => await Db.AssessmentAttempts.AnyAsync(attempt =>
                attempt.EmployeeId == employeeId
                && attempt.AssessmentId == assessmentId
                && attempt.SubmittedAt != null
                && attempt.ResponseDisposition == null
                && attempt.EvaluationCycleId == null
                && attempt.ProjectId == null
                && attempt.EvaluationType == EvaluationTypes.Self);

        private async Task<string?> ReopenAssignmentAsync(
            AssessmentAssignment existing,
            Guid employeeId,
            DateTime dueDate)
        {
            string? pendingNotice = null;
            var storedAssessor = existing.EvaluatorEmployeeId;
            if (storedAssessor is Guid stored && stored != Guid.Empty)
            {
                var eligibility = await AssessmentAssessorRules.EvaluateAssignmentAssessorAsync(
                    Db, employeeId, existing.EvaluationType, stored, existing.ProjectId);
                if (eligibility.Outcome != AssignmentAssessorOutcome.Kept
                    || eligibility.EvaluatorEmployeeId != stored)
                {
                    var wouldCollide = await Db.AssessmentAssignments.AnyAsync(item =>
                        item.AssignmentId != existing.AssignmentId
                        && item.EmployeeId == existing.EmployeeId
                        && item.AssessmentId == existing.AssessmentId
                        && item.EvaluationCycleId == existing.EvaluationCycleId
                        && item.EvaluationType == existing.EvaluationType
                        && item.EvaluatorEmployeeId == null
                        && item.ProjectId == existing.ProjectId);
                    if (!wouldCollide)
                    {
                        existing.EvaluatorEmployeeId = null;
                        pendingNotice = AssessmentAssessorRules.StoredAssessorNoLongerEligibleNotice;
                    }
                }
            }

            existing.DueDate = dueDate.Date;
            existing.Status = AssignmentStatuses.Assigned;
            existing.CompletedAttemptId = null;
            existing.AssignedAt = DateTime.UtcNow;
            existing.AssignedBy = AuthSession.ActorName;
            return pendingNotice;
        }

        private async Task<Assessment> FindAssignableAsync(string assessmentCode, IQueryable<Assessment>? source = null)
        {
            var query = source ?? Db.Assessments;
            var rows = await query.Where(item => item.Code == assessmentCode).ToListAsync();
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

        private static Assessment? SelectCurrentDefinition(IReadOnlyList<Assessment> rows)
        {
            if (rows.Count == 0) return null;
            return rows
                .OrderByDescending(item => item.IsActive
                    && !AssessmentStatuses.IsDraft(item.Status)
                    && !AssessmentStatuses.IsRetired(item.Status))
                .ThenByDescending(item => AssessmentStatuses.IsDraft(item.Status))
                .ThenByDescending(item => item.Version)
                .First();
        }

        private Task<Assessment?> LoadTrackedGraphAsync(Guid assessmentId)
            => Db.Assessments
                .Include(item => item.Dimensions)
                .Include(item => item.Levels)
                .Include(item => item.Questions).ThenInclude(question => question.Options)
                .FirstOrDefaultAsync(item => item.AssessmentId == assessmentId);

        private static void ApplyMetadata(Assessment entity, AssessmentRecord draft)
        {
            entity.Title = draft.Title.Trim();
            entity.Description = draft.Description;
            entity.Category = string.IsNullOrWhiteSpace(draft.Category) ? "عمومی" : draft.Category.Trim();
            entity.ScoringMode = string.IsNullOrWhiteSpace(draft.ScoringMode) ? "weightedSum" : draft.ScoringMode;
            entity.NormalizeTo100 = draft.NormalizeTo100;
            entity.EstimatedMinutes = draft.EstimatedMinutes;
            entity.QuestionsPerPage = draft.QuestionsPerPage <= 0 ? 2 : draft.QuestionsPerPage;
            entity.LevelComparisonBasis = draft.LevelComparisonBasis;
            entity.EvaluationAxis = EvaluationAxes.Normalize(draft.EvaluationAxis);
        }

        private async Task ReplaceGraphAsync(Assessment entity, AssessmentRecord draft)
        {
            foreach (var question in entity.Questions.ToList())
            {
                foreach (var option in question.Options.ToList())
                    Db.AssessmentOptions.Remove(option);
                Db.AssessmentQuestions.Remove(question);
            }

            foreach (var dimension in entity.Dimensions.ToList())
                Db.AssessmentDimensions.Remove(dimension);
            foreach (var level in entity.Levels.ToList())
                Db.AssessmentLevels.Remove(level);

            await Db.SaveChangesAsync();

            foreach (var question in entity.Questions.ToList())
            {
                foreach (var option in question.Options.ToList())
                    Db.Entry(option).State = EntityState.Detached;
                Db.Entry(question).State = EntityState.Detached;
            }

            foreach (var dimension in entity.Dimensions.ToList())
                Db.Entry(dimension).State = EntityState.Detached;
            foreach (var level in entity.Levels.ToList())
                Db.Entry(level).State = EntityState.Detached;

            entity.Questions.Clear();
            entity.Dimensions.Clear();
            entity.Levels.Clear();

            var built = ToEntity(draft, entity.CreatedBy);
            PreserveDraftWeights(built, draft);
            foreach (var dimension in built.Dimensions)
            {
                dimension.AssessmentId = entity.AssessmentId;
                entity.Dimensions.Add(dimension);
            }

            foreach (var level in built.Levels)
            {
                level.AssessmentId = entity.AssessmentId;
                entity.Levels.Add(level);
            }

            foreach (var question in built.Questions)
            {
                question.AssessmentId = entity.AssessmentId;
                entity.Questions.Add(question);
            }

            foreach (var dimension in entity.Dimensions)
                Db.Entry(dimension).State = EntityState.Added;
            foreach (var level in entity.Levels)
                Db.Entry(level).State = EntityState.Added;
            foreach (var question in entity.Questions)
            {
                Db.Entry(question).State = EntityState.Added;
                foreach (var option in question.Options)
                    Db.Entry(option).State = EntityState.Added;
            }
        }

        private static void PreserveDraftWeights(Assessment entity, AssessmentRecord draft)
        {
            var incoming = draft.Questions.OrderBy(item => item.SortOrder).ToList();
            var stored = entity.Questions.OrderBy(item => item.SortOrder).ToList();
            var count = Math.Min(incoming.Count, stored.Count);
            for (var i = 0; i < count; i++)
                stored[i].Weight = incoming[i].Weight;
        }

        private static Assessment CloneGraph(Assessment source, string? createdBy)
        {
            var clone = ToEntity(ToRecord(source), createdBy);
            clone.AssessmentId = Guid.NewGuid();
            return clone;
        }

        private static void ValidateForPublish(Assessment entity)
        {
            if (string.IsNullOrWhiteSpace(entity.Title))
                throw new InvalidOperationException("عنوان آزمون الزامی است.");
            if (entity.Questions.Count == 0)
                throw new InvalidOperationException("حداقل یک سؤال لازم است. متن سؤال از پیش ساخته نمی‌شود.");
            if (entity.Questions.Any(question => string.IsNullOrWhiteSpace(question.Text)))
                throw new InvalidOperationException("متن همه سؤال‌ها الزامی است.");
            if (entity.Questions.Any(question => question.CountsTowardTotal && question.Weight <= 0))
                throw new InvalidOperationException("وزن سؤال‌های نمره‌دار باید بزرگ‌تر از صفر باشد.");
            if (entity.Dimensions.Any(dimension => string.IsNullOrWhiteSpace(dimension.Key) || dimension.Weight < 0))
                throw new InvalidOperationException("ابعاد آزمون وزن یا شناسه نامعتبر دارند.");
            if (entity.Levels.Count == 0)
                throw new InvalidOperationException("حداقل یک سطح نمره لازم است.");
            if (entity.Levels.Any(level => string.IsNullOrWhiteSpace(level.Label) || level.MinScore > level.MaxScore))
                throw new InvalidOperationException("سطح‌های نمره آزمون نامعتبر هستند.");

            foreach (var question in entity.Questions)
            {
                var type = question.QuestionType ?? string.Empty;
                var needsOptions = type.Contains("Choice", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(type, "SingleChoice", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(type, "MultiChoice", StringComparison.OrdinalIgnoreCase);
                if (!needsOptions) continue;
                if (question.Options.Count == 0)
                    throw new InvalidOperationException($"سؤال «{question.Code}» باید حداقل یک گزینه داشته باشد.");
                if (question.Options.Any(option => string.IsNullOrWhiteSpace(option.Text)))
                    throw new InvalidOperationException($"متن گزینه‌های سؤال «{question.Code}» الزامی است.");
            }
        }

        private static void StampUpdated(Assessment entity)
        {
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = AuthSession.ActorName;
        }

        public static Assessment ToEntity(AssessmentRecord record, string? createdBy)
        {
            LevelComparisonBasisRules.RequireDefined(record.LevelComparisonBasis);
            var assessment = new Assessment
            {
                AssessmentId = record.AssessmentId == Guid.Empty ? Guid.NewGuid() : record.AssessmentId,
                Code = record.Code,
                Title = record.Title.Trim(),
                Description = record.Description,
                Category = string.IsNullOrWhiteSpace(record.Category) ? "عمومی" : record.Category.Trim(),
                ScoringMode = string.IsNullOrWhiteSpace(record.ScoringMode) ? "weightedSum" : record.ScoringMode,
                NormalizeTo100 = record.NormalizeTo100,
                EstimatedMinutes = record.EstimatedMinutes,
                QuestionsPerPage = record.QuestionsPerPage <= 0 ? 2 : record.QuestionsPerPage,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = createdBy,
                LevelComparisonBasis = record.LevelComparisonBasis,
                Version = record.Version < 1 ? 1 : record.Version,
                Status = AssessmentStatuses.Published,
                ParentAssessmentId = record.ParentAssessmentId,
                PublishedAt = DateTime.UtcNow,
                EvaluationAxis = EvaluationAxes.Normalize(record.EvaluationAxis)
            };

            foreach (var dimension in record.Dimensions)
            {
                assessment.Dimensions.Add(new AssessmentDimension
                {
                    DimensionId = Guid.NewGuid(),
                    Key = dimension.Key,
                    Title = dimension.Title,
                    Weight = dimension.Weight,
                    CompetencyId = dimension.CompetencyId
                });
            }

            foreach (var level in record.Levels)
            {
                assessment.Levels.Add(new AssessmentLevel
                {
                    LevelId = Guid.NewGuid(),
                    MinScore = level.MinScore,
                    MaxScore = level.MaxScore,
                    MinInclusive = level.MinInclusive,
                    MaxInclusive = level.MaxInclusive,
                    Label = level.Label,
                    ColorHex = level.ColorHex
                });
            }

            var order = 1;
            foreach (var question in record.Questions.OrderBy(item => item.SortOrder))
            {
                var entity = new AssessmentQuestion
                {
                    QuestionId = Guid.NewGuid(),
                    Code = string.IsNullOrWhiteSpace(question.Code) ? "q" + order : question.Code,
                    SortOrder = question.SortOrder == 0 ? order : question.SortOrder,
                    QuestionType = question.QuestionType,
                    Text = question.Text.Trim(),
                    HelpText = question.HelpText,
                    IsRequired = question.IsRequired,
                    CountsTowardTotal = question.CountsTowardTotal,
                    Weight = question.Weight <= 0 ? 1 : question.Weight,
                    DimensionKey = question.DimensionKey,
                    MinValue = question.MinValue,
                    MaxValue = question.MaxValue,
                    MinLabel = question.MinLabel,
                    MaxLabel = question.MaxLabel
                };
                var optionOrder = 1;
                foreach (var option in question.Options)
                {
                    entity.Options.Add(new AssessmentOption
                    {
                        OptionId = Guid.NewGuid(),
                        Code = string.IsNullOrWhiteSpace(option.Code) ? optionOrder.ToString() : option.Code,
                        Text = option.Text.Trim(),
                        Score = option.Score,
                        SortOrder = option.SortOrder == 0 ? optionOrder : option.SortOrder
                    });
                    optionOrder++;
                }

                assessment.Questions.Add(entity);
                order++;
            }

            return assessment;
        }

        private static IEnumerable<AssessmentLevel> OrderLevels(Assessment entity)
        {
            if (!string.Equals(entity.Code, SelfAssessmentCatalog.Code, StringComparison.OrdinalIgnoreCase))
                return entity.Levels;

            return entity.Levels
                .OrderBy(item => item.MinScore)
                .ThenBy(item => item.MaxScore)
                .ThenBy(item => item.Label, StringComparer.Ordinal);
        }

        public static AssessmentRecord ToRecord(Assessment entity)
        {
            return new AssessmentRecord
            {
                AssessmentId = entity.AssessmentId,
                Code = entity.Code,
                Title = entity.Title,
                Description = entity.Description,
                Category = entity.Category,
                ScoringMode = entity.ScoringMode,
                NormalizeTo100 = entity.NormalizeTo100,
                EstimatedMinutes = entity.EstimatedMinutes,
                QuestionsPerPage = entity.QuestionsPerPage,
                LevelComparisonBasis = entity.LevelComparisonBasis,
                Version = entity.Version < 1 ? 1 : entity.Version,
                Status = AssessmentStatuses.Normalize(entity.Status),
                ParentAssessmentId = entity.ParentAssessmentId,
                EvaluationAxis = EvaluationAxes.Normalize(entity.EvaluationAxis),
                Dimensions = entity.Dimensions.Select(item => new DimensionRecord
                {
                    Key = item.Key,
                    Title = item.Title,
                    Weight = item.Weight,
                    CompetencyId = item.CompetencyId
                }).ToList(),
                Levels = OrderLevels(entity).Select(item => new LevelRecord
                {
                    MinScore = item.MinScore,
                    MaxScore = item.MaxScore,
                    MinInclusive = item.MinInclusive,
                    MaxInclusive = item.MaxInclusive,
                    Label = item.Label,
                    ColorHex = item.ColorHex
                }).ToList(),
                Questions = entity.Questions.OrderBy(item => item.SortOrder).Select(item => new QuestionRecord
                {
                    Code = item.Code,
                    SortOrder = item.SortOrder,
                    QuestionType = item.QuestionType,
                    Text = item.Text,
                    HelpText = item.HelpText,
                    IsRequired = item.IsRequired,
                    CountsTowardTotal = item.CountsTowardTotal,
                    Weight = item.Weight,
                    DimensionKey = item.DimensionKey,
                    MinValue = item.MinValue,
                    MaxValue = item.MaxValue,
                    MinLabel = item.MinLabel,
                    MaxLabel = item.MaxLabel,
                    Options = item.Options.OrderBy(option => option.SortOrder).Select(option => new OptionRecord
                    {
                        Code = option.Code,
                        Text = option.Text,
                        Score = option.Score,
                        SortOrder = option.SortOrder
                    }).ToList()
                }).ToList()
            };
        }

        private static AttemptSummary ToAttemptSummary(AttemptHistoryRow row)
            => new()
            {
                AttemptId = row.AttemptId,
                EmployeeId = row.EmployeeId,
                AssessmentCode = row.AssessmentCode,
                Title = string.IsNullOrWhiteSpace(row.TitleSnapshot) ? row.LiveTitle : row.TitleSnapshot,
                Category = string.IsNullOrWhiteSpace(row.CategorySnapshot) ? row.LiveCategory : row.CategorySnapshot,
                Version = row.VersionSnapshot is > 0 ? row.VersionSnapshot.Value : (row.LiveVersion < 1 ? 1 : row.LiveVersion),
                TotalScore = row.TotalScore,
                LevelLabel = row.LevelLabel,
                Status = row.Status,
                SubmittedAt = row.SubmittedAt
            };

        public void Dispose()
        {
            if (_ownsContext) _owned?.Dispose();
        }

        private sealed class AttemptHistoryRow
        {
            public Guid AttemptId { get; set; }
            public Guid EmployeeId { get; set; }
            public string AssessmentCode { get; set; } = string.Empty;
            public string? TitleSnapshot { get; set; }
            public string LiveTitle { get; set; } = string.Empty;
            public string? CategorySnapshot { get; set; }
            public string LiveCategory { get; set; } = string.Empty;
            public int? VersionSnapshot { get; set; }
            public int LiveVersion { get; set; }
            public double? TotalScore { get; set; }
            public string? LevelLabel { get; set; }
            public string? Status { get; set; }
            public DateTime? SubmittedAt { get; set; }
        }

        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }

        private sealed class OperationScope : IAsyncDisposable
        {
            private readonly AssessmentService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(AssessmentService owner, PersonnelDbContext db)
            {
                _owner = owner;
                _db = db;
            }

            public static OperationScope None { get; } = new();

            public async ValueTask DisposeAsync()
            {
                if (_owner == null || _db == null)
                    return;

                _owner._operation.Value = null;
                await _db.DisposeAsync();
            }
        }
    }
}
