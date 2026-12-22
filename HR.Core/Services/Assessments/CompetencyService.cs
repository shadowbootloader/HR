using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// کاتالوگ شایستگی. بذر فقط با <see cref="SeedDefaultsAsync"/> صریح است و خواندن هیچ ردیفی نمی‌سازد.
    /// نوشتن به نقش مدیر یا منابع انسانی نیاز دارد.
    /// </summary>
    public sealed class CompetencyService : IDisposable
    {
        public static readonly IReadOnlyList<(string Code, string Title, string Category, string Description)> DefaultCatalog =
        [
            ("leadership", "رهبری", "مدیریتی", "هدایت افراد و تصمیم‌گیری مسئولانه"),
            ("communication", "ارتباطات", "میان‌فردی", "انتقال روشن پیام و گوش دادن مؤثر"),
            ("teamwork", "کار تیمی", "میان‌فردی", "همکاری سازنده برای رسیدن به هدف مشترک"),
            ("problem-solving", "حل مسئله", "تحلیلی", "شناخت مسئله و انتخاب راه‌حل عملی"),
            ("technical-execution", "اجرای فنی", "تخصصی", "انجام کار تخصصی با کیفیت و دقت"),
            ("planning", "برنامه‌ریزی", "مدیریتی", "اولویت‌بندی کار و پیگیری زمان‌بندی"),
            ("accountability", "پاسخ‌گویی", "عمومی", "پذیرش مسئولیت نتیجه کار و پیگیری تا حصول اطمینان"),
            ("learning-agility", "چابکی یادگیری", "عمومی", "یادگیری سریع از تجربه و انتقال آن به موقعیت تازه"),
            ("ethics-fairness", "اخلاق و انصاف", "عمومی", "رعایت انصاف، صداقت حرفه‌ای و حدود اختیار"),
            ("attention-detail", "دقت عملیاتی", "تخصصی", "راستی‌آزمایی جزئیات و پیشگیری از خطای قابل اجتناب"),
            ("documentation", "مستندسازی", "تخصصی", "ثبت دقیق شواهد، تصمیم‌ها و استانداردهای کار"),
            ("empathy", "همدلی حرفه‌ای", "میان‌فردی", "درک اثر تصمیم بر دیگران بدون خروج از نقش"),
            ("conflict-management", "مدیریت تعارض", "میان‌فردی", "تشخیص ریشه اختلاف و رسیدن به توافق قابل اجرا"),
            ("stakeholder-management", "مدیریت ذی‌نفعان", "میان‌فردی", "هماهنگی انتظارات ذی‌نفعان با اولویت‌های کار"),
            ("delegation", "تفویض اختیار", "مدیریتی", "واگذاری کار با حدود مسئولیت و پیگیری روشن"),
            ("talent-development", "توسعه کارکنان", "مدیریتی", "بازخورد مشخص، هدف‌گذاری و حمایت از رشد افراد"),
            ("organizational-justice", "عدالت سازمانی", "مدیریتی", "توزیع منصفانه فرصت، امکانات و بار کاری"),
            ("knowledge-sharing", "انتقال دانش", "عمومی", "اشتراک دانش حیاتی و کاهش وابستگی تک‌نفره"),
            ("decision-making", "تصمیم‌گیری", "مدیریتی", "انتخاب مسئولانه با دید سیستمی و شواهد کافی"),
            ("adaptability", "سازگاری حرفه‌ای", "عمومی", "تنظیم رفتار و روش کار با ابهام و تغییر اولویت"),
            ("org-stewardship", "تعهد، امانت‌داری و مسئولیت‌پذیری سازمانی", "عمومی", "پایبندی قابل مشاهده به تعهد تحویل، محرمانگی، مراقبت از منابع سازمان و اعلام شفاف ریسک؛ بدون برچسب شخصیتی یا قضاوت وفاداری")
        ];

        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        private PersonnelDbContext Db => _operation.Value ?? _owned
            ?? throw new InvalidOperationException("زمینه شایستگی در دسترس نیست.");

        public CompetencyService(PersonnelDbContext? db = null)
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

        public CompetencyService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public async Task<IReadOnlyList<CompetencyRecord>> ListAsync(bool includeInactive = false, string? category = null)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var query = Db.Competencies.AsNoTracking().AsQueryable();
            if (!includeInactive)
                query = query.Where(item => item.IsActive);
            if (!string.IsNullOrWhiteSpace(category))
            {
                var filter = category.Trim();
                query = query.Where(item => item.Category == filter);
            }

            var rows = await query.OrderBy(item => item.Title).ThenBy(item => item.Code).ToListAsync();
            return rows.Select(ToRecord).ToList();
        }

        public async Task<CompetencyRecord?> GetByCodeAsync(string code)
        {
            AccessGuard.RequireAuthenticated();
            await using var operation = Enter();
            var normalized = NormalizeCode(code);
            if (normalized.Length == 0)
                return null;

            var row = await Db.Competencies.AsNoTracking()
                .FirstOrDefaultAsync(item => item.Code == normalized);
            return row == null ? null : ToRecord(row);
        }

        public async Task<CompetencyRecord> CreateAsync(CompetencyRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            var code = RequireNormalizedCode(draft.Code);
            var title = RequireTitle(draft.Title);
            var category = RequireCategory(draft.Category);

            await using var operation = Enter();
            CompetencyRecord? created = null;
            await ExecuteWriteAsync(async () =>
            {
                if (await CodeTakenAsync(code, excludeId: null))
                    throw new InvalidOperationException("این شناسه شایستگی قبلاً ثبت شده است.");

                var entity = new Competency
                {
                    Id = draft.Id == Guid.Empty ? Guid.NewGuid() : draft.Id,
                    Code = code,
                    Title = title,
                    Category = category,
                    Description = TrimToNull(draft.Description),
                    IsActive = draft.IsActive,
                    CreatedAt = DateTime.UtcNow,
                    CreatedBy = AuthSession.ActorName
                };
                Db.Competencies.Add(entity);
                await Db.SaveChangesAsync();
                created = ToRecord(entity);
            });
            return created!;
        }

        public async Task<CompetencyRecord> UpdateAsync(CompetencyRecord draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            ArgumentNullException.ThrowIfNull(draft);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException("شناسه شایستگی مشخص نیست.");

            var code = RequireNormalizedCode(draft.Code);
            var title = RequireTitle(draft.Title);
            var category = RequireCategory(draft.Category);

            await using var operation = Enter();
            CompetencyRecord? updated = null;
            await ExecuteWriteAsync(async () =>
            {
                var entity = await Db.Competencies.FirstOrDefaultAsync(item => item.Id == draft.Id)
                    ?? throw new InvalidOperationException("شایستگی پیدا نشد.");
                if (await CodeTakenAsync(code, entity.Id))
                    throw new InvalidOperationException("این شناسه شایستگی قبلاً ثبت شده است.");

                entity.Code = code;
                entity.Title = title;
                entity.Category = category;
                entity.Description = TrimToNull(draft.Description);
                entity.IsActive = draft.IsActive;
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                updated = ToRecord(entity);
            });
            return updated!;
        }

        public async Task<CompetencyRecord> SetActiveAsync(Guid id, bool isActive)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException("شناسه شایستگی مشخص نیست.");

            await using var operation = Enter();
            CompetencyRecord? updated = null;
            await ExecuteWriteAsync(async () =>
            {
                var entity = await Db.Competencies.FirstOrDefaultAsync(item => item.Id == id)
                    ?? throw new InvalidOperationException("شایستگی پیدا نشد.");
                entity.IsActive = isActive;
                StampUpdated(entity);
                await Db.SaveChangesAsync();
                updated = ToRecord(entity);
            });
            return updated!;
        }

        /// <summary>
        /// بذر صریح شایستگی‌های پایه. خواندن کاتالوگ این مسیر را صدا نمی‌زند.
        /// ردیف موجود با همان کد بازنویسی نمی‌شود.
        /// </summary>
        public async Task SeedDefaultsAsync()
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            await using var operation = Enter();
            await ExecuteWriteAsync(async () =>
            {
                var actor = AuthSession.ActorName;
                var now = DateTime.UtcNow;
                foreach (var item in DefaultCatalog)
                {
                    if (await Db.Competencies.AnyAsync(row => row.Code == item.Code))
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
            });
        }

        public void Dispose()
        {
            if (_ownsContext) _owned?.Dispose();
        }

        private async Task<bool> CodeTakenAsync(string code, Guid? excludeId)
        {
            var query = Db.Competencies.Where(item => item.Code == code);
            if (excludeId != null)
                query = query.Where(item => item.Id != excludeId.Value);
            return await query.AnyAsync();
        }

        private static void StampUpdated(Competency entity)
        {
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = AuthSession.ActorName;
        }

        private static string RequireNormalizedCode(string? code)
        {
            var normalized = NormalizeCode(code);
            if (normalized.Length == 0)
                throw new InvalidOperationException("شناسه شایستگی الزامی است.");
            if (normalized.Length > 64)
                throw new InvalidOperationException("شناسه شایستگی بیش از حد طولانی است.");
            return normalized;
        }

        private static string NormalizeCode(string? code)
            => string.IsNullOrWhiteSpace(code) ? string.Empty : code.Trim().ToLowerInvariant();

        private static string RequireTitle(string? title)
        {
            if (string.IsNullOrWhiteSpace(title))
                throw new InvalidOperationException("عنوان شایستگی الزامی است.");
            return title.Trim();
        }

        private static string RequireCategory(string? category)
        {
            if (string.IsNullOrWhiteSpace(category))
                throw new InvalidOperationException("دسته شایستگی الزامی است.");
            return category.Trim();
        }

        private static string? TrimToNull(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static CompetencyRecord ToRecord(Competency entity)
            => new()
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = entity.Title,
                Category = entity.Category,
                Description = entity.Description,
                IsActive = entity.IsActive,
                CreatedAt = entity.CreatedAt,
                CreatedBy = entity.CreatedBy,
                UpdatedAt = entity.UpdatedAt,
                UpdatedBy = entity.UpdatedBy
            };

        private async Task ExecuteWriteAsync(Func<Task> write)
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
                DiscardTracked();
                throw;
            }
        }

        private void DiscardTracked()
        {
            foreach (var entry in Db.ChangeTracker.Entries().ToList())
            {
                if (entry.Entity is Competency)
                    entry.State = EntityState.Detached;
            }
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
            private readonly CompetencyService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(CompetencyService owner, PersonnelDbContext db)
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
