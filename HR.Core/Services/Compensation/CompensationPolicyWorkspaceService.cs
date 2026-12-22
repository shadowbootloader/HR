using System.Globalization;
using HR.Data;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Compensation
{
    /// <summary>
    /// منطق صفحه سیاست‌های حقوق و مزایا. هر عملیات زمینه را از کارخانه می‌سازد.
    /// </summary>
    public sealed class CompensationPolicyWorkspaceService
    {
        public const string MissingNameMessage = CompensationPolicyService.MissingNameMessage;
        public const string InvalidAmountMessage = "مبلغ باید عددی و نامنفی باشد.";
        public const string InvalidPercentMessage = "درصد باید عددی باشد.";
        public const string InvalidMultiplierMessage = "ضریب باید عددی و بزرگ‌تر از صفر باشد.";
        public const string InvalidPriorityMessage = CompensationPolicyService.InvalidPriorityMessage;
        public const string MissingEmployeeMessage = "کارمند را برای شبیه‌سازی انتخاب کنید.";

        private readonly IDbContextFactory<PersonnelDbContext> _factory;
        private readonly CompensationPolicyService _policies;

        public CompensationPolicyWorkspaceService(IDbContextFactory<PersonnelDbContext> factory)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _policies = new CompensationPolicyService(factory);
        }

        public static bool CanManage => PermissionRuntime.Has(PermissionKeys.CompensationWrite);

        public static string? ValidateDraft(CompensationPolicyFormDraft? draft)
        {
            if (draft == null || string.IsNullOrWhiteSpace(draft.Name))
                return MissingNameMessage;
            if (!TryParseDecimal(draft.AmountText, out var amount) || amount < 0m)
                return InvalidAmountMessage;
            if (!TryParseDecimal(draft.PercentageText, out _))
                return InvalidPercentMessage;
            if (!TryParseDecimal(draft.MultiplierText, out var multiplier) || multiplier <= 0m)
                return InvalidMultiplierMessage;
            if (!int.TryParse(NormalizeDigits(draft.PriorityText), NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority)
                || priority < 0)
                return InvalidPriorityMessage;
            return null;
        }

        public async Task<CompensationPoliciesSnapshot> LoadAsync()
        {
            AccessGuard.RequireAuthenticated();
            if (!PermissionRuntime.Has(PermissionKeys.CompensationRead) && !EmployeeReadAccess.IsSelfScoped)
                throw new UnauthorizedAccessException(CompensationPolicyService.CompensationDeniedMessage);

            if (CanManage)
                await _policies.EnsureDefaultRulesAsync();

            var rules = await _policies.ListRulesAsync(includeInactive: true);
            var logs = await _policies.ListLogsAsync();

            await using var db = await _factory.CreateDbContextAsync();
            await EmployeeReadAccess.EnsureLiveSessionAsync(db);

            var employeesQuery = db.Employees.AsNoTracking().Where(item => !item.IsDeleted);
            if (!EmployeeReadAccess.CanReadDirectory)
            {
                var selfId = AuthSession.Current?.EmployeeId ?? Guid.Empty;
                employeesQuery = employeesQuery.Where(item => item.EmployeeId == selfId);
            }

            var employees = await employeesQuery
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .Select(item => new CompensationEmployeeOption
                {
                    EmployeeId = item.EmployeeId,
                    Label = (item.FirstName + " " + item.LastName).Trim()
                })
                .ToListAsync();

            return new CompensationPoliciesSnapshot
            {
                Rules = rules.Select(ToListItem).ToList(),
                Logs = logs,
                Employees = employees,
                ActiveRuleCount = rules.Count(item => item.IsActive),
                EmployeeCount = employees.Count
            };
        }

        public Task<CompensationPolicyRuleRecord> SaveAsync(CompensationPolicyFormDraft draft)
        {
            AccessGuard.RequirePermission(PermissionKeys.CompensationWrite);
            var error = ValidateDraft(draft);
            if (error != null)
                throw new InvalidOperationException(error);

            TryParseDecimal(draft.AmountText, out var amount);
            TryParseDecimal(draft.PercentageText, out var percentage);
            TryParseDecimal(draft.MultiplierText, out var multiplier);
            int.TryParse(NormalizeDigits(draft.PriorityText), NumberStyles.Integer, CultureInfo.InvariantCulture, out var priority);

            return _policies.SaveRuleAsync(new CompensationPolicyRuleRecord
            {
                Id = draft.Id,
                Name = draft.Name,
                RuleType = string.IsNullOrWhiteSpace(draft.RuleType)
                    ? HR.Data.Entities.CompensationRuleTypes.CustomFormula
                    : draft.RuleType,
                CalculationMode = string.IsNullOrWhiteSpace(draft.CalculationMode)
                    ? HR.Data.Entities.CompensationCalculationModes.FixedAmount
                    : draft.CalculationMode,
                ElementTitle = string.IsNullOrWhiteSpace(draft.ElementTitle) ? draft.Name : draft.ElementTitle,
                Amount = amount,
                Percentage = percentage,
                Multiplier = multiplier,
                Priority = priority,
                TiersJson = draft.TiersJson,
                Formula = draft.Formula,
                Description = draft.Description,
                IsActive = draft.IsActive,
                FilterMinGrade = draft.FilterMinGrade,
                FilterMaxGrade = draft.FilterMaxGrade,
                FilterJobFamily = draft.FilterJobFamily,
                FilterPositionTitleContains = draft.FilterPositionTitleContains,
                EffectiveFrom = DateTime.UtcNow.Date
            });
        }

        public Task<CompensationPolicyRuleRecord> SetActiveAsync(Guid id, bool isActive)
            => _policies.SetActiveAsync(id, isActive);

        public Task<bool> DeleteAsync(Guid id)
            => _policies.DeleteRuleAsync(id);

        public Task<CompensationCalculationResult> SimulateAsync(Guid employeeId, CompensationEmployeeState? overlay = null)
        {
            if (employeeId == Guid.Empty)
                throw new InvalidOperationException(MissingEmployeeMessage);
            return _policies.SimulateAsync(employeeId, overlay);
        }

        public Task<int> ReevaluateAsync()
            => _policies.ReevaluateAffectedAsync();

        public Task<IReadOnlyList<CompensationAdjustmentLogRecord>> LoadLogsAsync(Guid? employeeId = null)
            => _policies.ListLogsAsync(employeeId);

        private static CompensationPolicyListItem ToListItem(CompensationPolicyRuleRecord rule)
            => new()
            {
                Id = rule.Id,
                Name = rule.Name,
                RuleTypeLabel = CompensationUiLabels.RuleType(rule.RuleType),
                ModeLabel = CompensationUiLabels.CalculationMode(rule.CalculationMode),
                AmountLabel = rule.CalculationMode == HR.Data.Entities.CompensationCalculationModes.PercentageOfBase
                    ? rule.Percentage.ToString("0.##", CultureInfo.InvariantCulture) + "٪"
                    : rule.CalculationMode == HR.Data.Entities.CompensationCalculationModes.Multiplier
                        ? "×" + rule.Multiplier.ToString("0.###", CultureInfo.InvariantCulture)
                        : CompensationUiLabels.Money(rule.Amount),
                PriorityLabel = rule.Priority.ToString(CultureInfo.InvariantCulture),
                StatusLabel = rule.IsActive ? "فعال" : "غیرفعال",
                IsActive = rule.IsActive,
                Rule = rule
            };

        private static bool TryParseDecimal(string? text, out decimal value)
        {
            var normalized = NormalizeDigits(text);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                value = 0m;
                return true;
            }

            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private static string NormalizeDigits(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var chars = text.Trim().ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '۰' and <= '۹')
                    chars[i] = (char)('0' + (chars[i] - '۰'));
                else if (chars[i] is >= '٠' and <= '٩')
                    chars[i] = (char)('0' + (chars[i] - '٠'));
            }

            return new string(chars).Replace(",", "").Replace("٬", "");
        }
    }
}
