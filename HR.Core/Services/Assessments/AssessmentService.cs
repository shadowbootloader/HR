using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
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
            ["self-sliders"] = "خودارزیابی"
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

        private async Task SeedCatalogCoreAsync()
        {
            var actor = AuthSession.ActorName;
            await EnsureDefinitionAsync(ManagerAssessmentSeed.Code, ManagerAssessmentSeed.Create, actor);
            foreach (var definition in PersonalityAssessmentCatalog.All())
                await EnsureDefinitionAsync(definition.Code, () => definition, actor);

            var self = await Db.Assessments
                .Include(item => item.Levels)
                .FirstOrDefaultAsync(item => item.Code == SelfAssessmentCatalog.Code);
            if (self == null && Db.Assessments.Local.All(item => item.Code != SelfAssessmentCatalog.Code))
                Db.Assessments.Add(ToEntity(SelfAssessmentCatalog.Create(), actor));
            else if (self != null)
                SelfAssessmentCatalog.ApplyStoredLevels(self);

            var knownCodes = CategoryByCode.Keys.ToArray();
            var knownRows = await Db.Assessments.Where(item => knownCodes.Contains(item.Code)).ToListAsync();
            foreach (var row in knownRows.Concat(Db.Assessments.Local).Distinct())
            {
                if (CategoryByCode.TryGetValue(row.Code, out var category) && row.Category != category)
                    row.Category = category;
                if (row.Version < 1)
                    row.Version = 1;
            }

            var unversioned = await Db.Assessments.Where(item => item.Version < 1).ToListAsync();
            foreach (var row in unversioned)
                row.Version = 1;

            if (Db.ChangeTracker.HasChanges())
                await Db.SaveChangesAsync();
        }

        private async Task EnsureDefinitionAsync(string code, Func<AssessmentRecord> create, string actor)
        {
            if (await Db.Assessments.AnyAsync(item => item.Code == code))
                return;
            if (Db.Assessments.Local.Any(item => item.Code == code))
                return;
            Db.Assessments.Add(ToEntity(create(), actor));
        }

        public static bool LoadsStoredLevels(string? assessmentCode)
            => string.Equals(assessmentCode, SelfAssessmentCatalog.Code, StringComparison.OrdinalIgnoreCase);

        public async Task RecordSelfAssessmentAsync(Guid employeeId, SelfAssessmentScores scores, DateTime? when = null)
        {
            AccessGuard.RequirePeopleManagement();
            await using var operation = Enter();

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                if (!await Db.Assessments.AnyAsync(item => item.Code == SelfAssessmentCatalog.Code && item.IsActive))
                    throw new InvalidOperationException("آزمون پیدا نشد.");

                var attempt = SelfAssessmentCatalog.ToAttempt(employeeId, scores, when ?? DateTime.UtcNow);
                var latest = await Db.AssessmentAttempts
                    .Include(item => item.Answers).ThenInclude(answer => answer.Question)
                    .Where(item => item.EmployeeId == employeeId && item.Assessment.Code == SelfAssessmentCatalog.Code)
                    .OrderByDescending(item => item.SubmittedAt)
                    .FirstOrDefaultAsync();

                if (latest == null || !SameScores(latest, attempt))
                    await SaveAttemptAsync(attempt);

                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardTrackedAssessmentState(includeCatalog: false, includeAssignments: false);
                throw;
            }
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
                .Where(item => item.IsActive && item.Code != SelfAssessmentCatalog.Code)
                .OrderBy(item => item.Title)
                .ToListAsync();
            return rows.Select(ToRecord).ToList();
        }

        public async Task<AssessmentRecord?> GetByCodeAsync(string code)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var row = await Query().FirstOrDefaultAsync(item => item.Code == code);
            return row == null ? null : ToRecord(row);
        }

        public async Task AssignAsync(Guid employeeId, string assessmentCode, DateTime dueDate)
        {
            AccessGuard.RequirePeopleManagement();
            await using var operation = Enter();
            var assessment = await Db.Assessments.FirstOrDefaultAsync(item => item.Code == assessmentCode && item.IsActive)
                ?? throw new InvalidOperationException("آزمون پیدا نشد.");
            if (!await Db.Employees.AnyAsync(item => item.EmployeeId == employeeId && !item.IsDeleted))
                throw new InvalidOperationException("کارمند یافت نشد.");

            await ExecuteWriteAsync(includeCatalog: false, includeAssignments: true, async () =>
            {
                var existing = await Db.AssessmentAssignments.FirstOrDefaultAsync(item => item.EmployeeId == employeeId && item.AssessmentId == assessment.AssessmentId);
                if (existing == null)
                {
                    Db.AssessmentAssignments.Add(new AssessmentAssignment
                    {
                        AssignmentId = Guid.NewGuid(),
                        EmployeeId = employeeId,
                        AssessmentId = assessment.AssessmentId,
                        DueDate = dueDate.Date,
                        AssignedAt = DateTime.UtcNow,
                        AssignedBy = AuthSession.ActorName
                    });
                }
                else
                {
                    var submitted = await Db.AssessmentAttempts.AnyAsync(attempt =>
                        attempt.EmployeeId == employeeId && attempt.AssessmentId == assessment.AssessmentId && attempt.SubmittedAt != null);
                    if (!submitted)
                        throw new InvalidOperationException("این آزمون همین حالا برای این کارمند در انتظار است و دوباره اختصاص داده نمی‌شود.");
                    existing.DueDate = dueDate.Date;
                }

                await Db.SaveChangesAsync();
            });
        }

        public async Task<IReadOnlyList<AttemptSummary>> PendingAsync(Guid employeeId, DateTime? today = null)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var day = (today ?? DateTime.Today).Date;
            var rows = await Db.AssessmentAssignments.AsNoTracking()
                .Where(item => item.EmployeeId == employeeId && !item.Employee.IsDeleted)
                .Select(item => new
                {
                    item.DueDate,
                    Code = item.Assessment.Code,
                    item.Assessment.Title,
                    Done = item.Assessment.Attempts.Any(attempt => attempt.EmployeeId == employeeId && attempt.SubmittedAt != null)
                })
                .ToListAsync();

            return rows.Where(item => !item.Done).Select(item => new AttemptSummary
            {
                AssessmentCode = item.Code,
                Title = item.Title,
                EmployeeId = employeeId,
                SubmittedAt = null,
                Status = item.DueDate.Date < day ? "Overdue" : "Pending",
                LevelLabel = item.DueDate.ToString("yyyy/MM/dd")
            }).ToList();
        }

        public async Task<AssessmentRecord> CreateAsync(AssessmentRecord draft)
        {
            AccessGuard.RequirePeopleManagement();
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

        public async Task<Guid> SaveAttemptAsync(AttemptSave save)
        {
            AccessGuard.RequirePeopleManagement();
            if (save.EmployeeId == Guid.Empty)
                throw new InvalidOperationException("کارمند آزمون مشخص نیست.");

            await using var operation = Enter();
            if (!await Db.Employees.AnyAsync(employee => employee.EmployeeId == save.EmployeeId && !employee.IsDeleted))
                throw new InvalidOperationException("کارمند انتخاب‌شده وجود ندارد.");

            IQueryable<Assessment> assessed = Db.Assessments
                .Include(item => item.Questions).ThenInclude(question => question.Options);
            if (LoadsStoredLevels(save.AssessmentCode))
                assessed = assessed.Include(item => item.Levels);

            var assessment = await assessed
                .FirstOrDefaultAsync(item => item.Code == save.AssessmentCode && item.IsActive)
                ?? throw new InvalidOperationException("آزمون پیدا نشد.");

            var scored = AssessmentAttemptScorer.Score(assessment, save.Answers);
            var attempt = new AssessmentAttempt
            {
                AttemptId = Guid.NewGuid(),
                AssessmentId = assessment.AssessmentId,
                EmployeeId = save.EmployeeId,
                Status = "Completed",
                StartedAt = save.StartedAt == default ? DateTime.UtcNow : save.StartedAt,
                SubmittedAt = save.SubmittedAt == default ? DateTime.UtcNow : save.SubmittedAt,
                TotalScore = scored.TotalScore,
                LevelLabel = scored.LevelLabel,
                Summary = scored.Summary,
                AssessmentVersion = assessment.Version < 1 ? 1 : assessment.Version,
                AssessmentTitleSnapshot = assessment.Title,
                AssessmentCategorySnapshot = assessment.Category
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

            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                Db.AssessmentAttempts.Add(attempt);
                await Db.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                DiscardAttempt(attempt);
                throw;
            }

            return attempt.AttemptId;
        }

        private void DiscardAttempt(AssessmentAttempt attempt)
        {
            foreach (var answer in attempt.Answers.ToList())
            {
                var answerEntry = Db.Entry(answer);
                if (answerEntry.State != EntityState.Detached)
                    answerEntry.State = EntityState.Detached;
            }

            var attemptEntry = Db.Entry(attempt);
            if (attemptEntry.State != EntityState.Detached)
                attemptEntry.State = EntityState.Detached;
        }

        private void DiscardTrackedAssessmentState(bool includeCatalog, bool includeAssignments)
        {
            foreach (var entry in Db.ChangeTracker.Entries().ToList())
            {
                if (entry.Entity is AssessmentAttempt or AssessmentAnswer)
                {
                    entry.State = EntityState.Detached;
                    continue;
                }

                if (includeCatalog && entry.Entity is Assessment or AssessmentDimension or AssessmentLevel
                    or AssessmentQuestion or AssessmentOption)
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
            await using var operation = Enter();
            var query = Db.AssessmentAttempts
                .AsNoTracking()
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
            var rows = await Db.AssessmentAttempts.AsNoTracking()
                .Where(item => !item.Employee.IsDeleted
                    && item.SubmittedAt != null
                    && item.TotalScore != null
                    && item.Assessment.Code != SelfAssessmentCatalog.Code)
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
            var rows = await Db.AssessmentAttempts
                .AsNoTracking()
                .Where(item => !item.Employee.IsDeleted && item.Assessment.Code != SelfAssessmentCatalog.Code)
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
                Version = record.Version < 1 ? 1 : record.Version
            };

            foreach (var dimension in record.Dimensions)
            {
                assessment.Dimensions.Add(new AssessmentDimension
                {
                    DimensionId = Guid.NewGuid(),
                    Key = dimension.Key,
                    Title = dimension.Title,
                    Weight = dimension.Weight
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
                Dimensions = entity.Dimensions.Select(item => new DimensionRecord
                {
                    Key = item.Key,
                    Title = item.Title,
                    Weight = item.Weight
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
