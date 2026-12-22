using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Assessments
{
    /// <summary>
    /// منطق صفحه مدیریت شایستگی‌ها: فهرست، فیلتر، اعتبارسنجی فرم و اتصال به <see cref="CompetencyService"/>.
    /// هر عملیات زمینه را از <see cref="IDbContextFactory{TContext}"/> می‌سازد.
    /// </summary>
    public sealed class CompetenciesWorkspaceService
    {
        public const string MissingCodeMessage = "شناسه شایستگی الزامی است.";
        public const string CodeTooLongMessage = "شناسه شایستگی بیش از حد طولانی است.";
        public const string MissingTitleMessage = "عنوان شایستگی الزامی است.";
        public const string MissingCategoryMessage = "دسته شایستگی الزامی است.";
        public const string MissingIdMessage = "شناسه شایستگی مشخص نیست.";
        public const int MaxCodeLength = 64;

        private readonly IDbContextFactory<PersonnelDbContext> _factory;

        public CompetenciesWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.CompetenciesWrite);

        public static string? ValidateDraft(CompetencyFormDraft? draft)
        {
            if (draft == null)
                return MissingCodeMessage;
            if (string.IsNullOrWhiteSpace(draft.Code))
                return MissingCodeMessage;
            if (draft.Code.Trim().Length > MaxCodeLength)
                return CodeTooLongMessage;
            if (string.IsNullOrWhiteSpace(draft.Title))
                return MissingTitleMessage;
            if (string.IsNullOrWhiteSpace(draft.Category))
                return MissingCategoryMessage;
            return null;
        }

        public async Task<CompetenciesListSnapshot> LoadListAsync(CompetencyListFilter? filter = null)
        {
            AccessGuard.RequireAuthenticated();
            filter ??= new CompetencyListFilter();

            using var competencies = new CompetencyService(_factory);
            var all = await competencies.ListAsync(includeInactive: true);
            var filtered = ApplyFilter(all, filter).ToList();
            var canManage = CanManage;

            return new CompetenciesListSnapshot
            {
                CanManage = canManage,
                CatalogIsEmpty = all.Count == 0,
                Metrics = BuildMetrics(all),
                Competencies = filtered.Select(item => ToRow(item, canManage)).ToList(),
                Categories = BuildCategoryOptions(all),
                CategoryChoices = BuildCategoryChoices(all)
            };
        }

        public async Task<CompetencyRecord> CreateAsync(CompetencyFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            using var competencies = new CompetencyService(_factory);
            return await competencies.CreateAsync(ToRecord(draft, Guid.Empty));
        }

        public async Task<CompetencyRecord> UpdateAsync(CompetencyFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);
            if (draft.Id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            using var competencies = new CompetencyService(_factory);
            return await competencies.UpdateAsync(ToRecord(draft, draft.Id));
        }

        public async Task<CompetencyRecord> SetActiveAsync(Guid id, bool isActive)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            if (id == Guid.Empty)
                throw new InvalidOperationException(MissingIdMessage);

            using var competencies = new CompetencyService(_factory);
            return await competencies.SetActiveAsync(id, isActive);
        }

        public async Task SeedDefaultsAsync()
        {
            AccessGuard.RequirePermission(PermissionKeys.CompetenciesWrite);
            using var competencies = new CompetencyService(_factory);
            await competencies.SeedDefaultsAsync();
        }

        private static IEnumerable<CompetencyRecord> ApplyFilter(IReadOnlyList<CompetencyRecord> rows, CompetencyListFilter filter)
        {
            IEnumerable<CompetencyRecord> query = rows;
            var status = NormalizeStatus(filter.Status);
            if (status == true)
                query = query.Where(item => item.IsActive);
            else if (status == false)
                query = query.Where(item => !item.IsActive);

            if (!string.IsNullOrWhiteSpace(filter.Category) &&
                !string.Equals(filter.Category.Trim(), CompetencyUiLabels.AllFilter, StringComparison.Ordinal))
            {
                var category = filter.Category.Trim();
                query = query.Where(item => string.Equals(item.Category, category, StringComparison.Ordinal));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchText))
            {
                var term = filter.SearchText.Trim();
                query = query.Where(item =>
                    Contains(item.Code, term) ||
                    Contains(item.Title, term) ||
                    Contains(item.Category, term) ||
                    Contains(item.Description, term));
            }

            return query
                .OrderByDescending(item => item.IsActive)
                .ThenBy(item => item.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(item => item.Code, StringComparer.OrdinalIgnoreCase);
        }

        private static CompetencyListMetrics BuildMetrics(IReadOnlyList<CompetencyRecord> rows)
            => new()
            {
                Total = rows.Count,
                Active = rows.Count(item => item.IsActive),
                Inactive = rows.Count(item => !item.IsActive),
                CategoryCount = rows
                    .Select(item => item.Category)
                    .Where(item => !string.IsNullOrWhiteSpace(item))
                    .Distinct(StringComparer.Ordinal)
                    .Count()
            };

        private static IReadOnlyList<CompetencyCategoryOption> BuildCategoryOptions(IReadOnlyList<CompetencyRecord> rows)
        {
            var options = new List<CompetencyCategoryOption>
            {
                new() { Name = CompetencyUiLabels.AllFilter, Count = rows.Count }
            };

            options.AddRange(rows
                .GroupBy(item => item.Category, StringComparer.Ordinal)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new CompetencyCategoryOption
                {
                    Name = group.Key,
                    Count = group.Count()
                }));
            return options;
        }

        private static IReadOnlyList<string> BuildCategoryChoices(IReadOnlyList<CompetencyRecord> rows)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in CompetencyService.DefaultCatalog)
                names.Add(item.Category);
            foreach (var item in rows)
            {
                if (!string.IsNullOrWhiteSpace(item.Category))
                    names.Add(item.Category);
            }

            return names.OrderBy(item => item, StringComparer.Ordinal).ToList();
        }

        private static CompetencyListRow ToRow(CompetencyRecord item, bool canManage)
        {
            var category = CompetencyUiLabels.CategoryTone(item.Category);
            return new CompetencyListRow
            {
                Id = item.Id,
                Code = item.Code,
                Title = item.Title,
                Category = item.Category,
                Description = item.Description,
                DescriptionPreview = CompetencyUiLabels.Preview(item.Description),
                IsActive = item.IsActive,
                StatusLabel = CompetencyUiLabels.Status(item.IsActive),
                StatusForeground = item.IsActive ? "#00E5D4" : "#FBBF24",
                StatusBackground = item.IsActive ? "#0C2A33" : "#422006",
                StatusBorder = item.IsActive ? "#00E5D4" : "#FBBF24",
                CategoryForeground = category.Foreground,
                CategoryBackground = category.Background,
                CategoryBorder = category.Border,
                ToggleActionLabel = CompetencyUiLabels.ToggleAction(item.IsActive),
                CanManage = canManage
            };
        }

        private static CompetencyRecord ToRecord(CompetencyFormDraft draft, Guid id)
            => new()
            {
                Id = id,
                Code = draft.Code,
                Title = draft.Title,
                Category = draft.Category,
                Description = draft.Description,
                IsActive = draft.IsActive
            };

        private static bool? NormalizeStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status) ||
                string.Equals(status.Trim(), CompetencyUiLabels.AllFilter, StringComparison.Ordinal))
                return null;
            if (string.Equals(status.Trim(), CompetencyUiLabels.ActiveFilter, StringComparison.Ordinal))
                return true;
            if (string.Equals(status.Trim(), CompetencyUiLabels.InactiveFilter, StringComparison.Ordinal))
                return false;
            return null;
        }

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value) &&
               value.Contains(term, StringComparison.OrdinalIgnoreCase);
    }
}
