using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HR.Data.Entities;

namespace HR.Services.Compensation
{
    /// <summary>
    /// محاسبه شفاف و قطعی اجزای حقوق. قوانین غیرفعال و خارج از بازه اثر نادیده گرفته می‌شوند.
    /// ترتیب اجرا بر اساس Priority صعودی و سپس نام است.
    /// </summary>
    public sealed class CompensationPolicyEngine : ICompensationPolicyEngine
    {
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public CompensationCalculationResult Evaluate(
            CompensationEmployeeState state,
            IReadOnlyList<CompensationPolicyRule> rules,
            DateTime asOf)
        {
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(rules);

            var applicable = rules
                .Where(rule => IsApplicable(rule, state, asOf))
                .OrderBy(rule => rule.Priority)
                .ThenBy(rule => rule.Name, StringComparer.Ordinal)
                .ToList();

            var lines = new List<CompensationLineItem>();
            decimal baseSalary = 0m;
            decimal additive = 0m;
            decimal multiplier = 1m;

            foreach (var rule in applicable)
            {
                if (rule.RuleType == CompensationRuleTypes.BaseSalaryByPosition)
                {
                    var amount = ComputeAmount(rule, state, baseSalary <= 0m ? state.CurrentSalary : baseSalary, state.Grade);
                    if (amount < 0m)
                        amount = 0m;
                    baseSalary = RoundRial(amount);
                    ReplaceLine(lines, ToLine(rule, state, baseSalary, BaseExplanation(rule, state, baseSalary)));
                    continue;
                }

                if (rule.RuleType == CompensationRuleTypes.PerformanceMultiplier
                    && rule.CalculationMode == CompensationCalculationModes.Multiplier)
                {
                    var factor = ResolveMultiplier(rule, state);
                    if (factor <= 0m)
                        factor = 1m;
                    multiplier *= factor;
                    var projected = RoundRial((baseSalary + additive) * (factor - 1m));
                    lines.Add(ToLine(rule, state, projected, PerformanceExplanation(rule, state, factor)));
                    continue;
                }

                var basis = baseSalary > 0m ? baseSalary : state.CurrentSalary;
                if (rule.RuleType == CompensationRuleTypes.CustomFormula)
                {
                    var formulaAmount = RoundRial(EvaluateFormula(rule.Formula, state, basis));
                    if (formulaAmount == 0m)
                        continue;
                    additive += formulaAmount;
                    lines.Add(ToLine(rule, state, formulaAmount, AllowanceExplanation(rule, state, formulaAmount, basis)));
                    continue;
                }

                var lineAmount = RoundRial(ComputeAmount(rule, state, basis, MetricFor(rule, state)));
                if (lineAmount == 0m)
                    continue;

                additive += lineAmount;
                lines.Add(ToLine(rule, state, lineAmount, AllowanceExplanation(rule, state, lineAmount, basis)));
            }

            if (baseSalary <= 0m && state.CurrentSalary > 0m)
            {
                baseSalary = RoundRial(state.CurrentSalary);
                lines.Insert(0, new CompensationLineItem
                {
                    ElementCode = CompensationElementCodes.BaseSalary,
                    ElementTitle = "حقوق پایه",
                    Amount = baseSalary,
                    RuleName = "حقوق ثبت‌شده پرونده",
                    Explanation = "قانون پایه فعالی منطبق نبود؛ حقوق فعلی پرونده به‌عنوان پایه استفاده شد."
                });
            }

            var total = RoundRial((baseSalary + additive) * multiplier);
            var previous = state.CurrentTotalPackage > 0m ? state.CurrentTotalPackage : state.CurrentSalary;
            var result = new CompensationCalculationResult
            {
                EmployeeId = state.EmployeeId,
                BaseSalary = baseSalary,
                TotalPackage = total,
                PreviousTotal = previous,
                Delta = total - previous,
                Lines = lines,
                BreakdownText = BuildBreakdownText(lines, total, previous),
                Fingerprint = Fingerprint(state, applicable, total)
            };
            return result;
        }

        public static bool IsApplicable(CompensationPolicyRule rule, CompensationEmployeeState state, DateTime asOf)
        {
            if (!rule.IsActive)
                return false;
            if (rule.EffectiveFrom.Date > asOf.Date)
                return false;
            if (rule.EffectiveTo is DateTime until && until.Date < asOf.Date)
                return false;
            if (rule.FilterJobProfileId is Guid profileId && state.JobProfileId != profileId)
                return false;
            if (rule.FilterDepartmentId is short departmentId && state.DepartmentId != departmentId)
                return false;
            if (rule.FilterMinGrade is int minGrade && state.Grade < minGrade)
                return false;
            if (rule.FilterMaxGrade is int maxGrade && state.Grade > maxGrade)
                return false;
            if (rule.FilterCooperationTypeId is byte cooperation && state.CooperationTypeId != cooperation)
                return false;
            if (!string.IsNullOrWhiteSpace(rule.FilterEmploymentStatus)
                && !string.Equals(rule.FilterEmploymentStatus, state.EmploymentStatus, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.IsNullOrWhiteSpace(rule.FilterJobFamily)
                && !string.Equals(rule.FilterJobFamily, state.JobFamily, StringComparison.OrdinalIgnoreCase))
                return false;
            if (!string.IsNullOrWhiteSpace(rule.FilterPositionTitleContains)
                && (state.PositionTitle ?? string.Empty).IndexOf(rule.FilterPositionTitleContains.Trim(), StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            return true;
        }

        private static decimal ComputeAmount(
            CompensationPolicyRule rule,
            CompensationEmployeeState state,
            decimal baseSalary,
            decimal metric)
        {
            return rule.CalculationMode switch
            {
                CompensationCalculationModes.FixedAmount => rule.RuleType == CompensationRuleTypes.TenureBonus
                    ? rule.Amount * Math.Max(state.TenureYears, 0)
                    : rule.Amount,
                CompensationCalculationModes.PercentageOfBase => baseSalary * rule.Percentage / 100m,
                CompensationCalculationModes.Multiplier => baseSalary * (rule.Multiplier <= 0m ? 1m : rule.Multiplier) - baseSalary,
                CompensationCalculationModes.Tiered => ComputeTiered(rule, metric, baseSalary),
                _ => rule.Amount
            };
        }

        private static decimal ComputeTiered(CompensationPolicyRule rule, decimal metric, decimal baseSalary)
        {
            var tier = MatchTier(rule.TiersJson, metric);
            if (tier == null)
                return 0m;
            if (tier.Amount != 0m)
            {
                return rule.RuleType == CompensationRuleTypes.TenureBonus
                    ? tier.Amount * Math.Max(metric, 0m)
                    : tier.Amount;
            }

            if (tier.Percentage != 0m)
                return baseSalary * tier.Percentage / 100m;
            if (tier.Multiplier != 0m && tier.Multiplier != 1m)
                return baseSalary * tier.Multiplier - baseSalary;
            return 0m;
        }

        private static decimal ResolveMultiplier(CompensationPolicyRule rule, CompensationEmployeeState state)
        {
            if (rule.CalculationMode == CompensationCalculationModes.Tiered)
            {
                var tier = MatchTier(rule.TiersJson, state.EvaluationScore);
                if (tier == null)
                    return 1m;
                if (tier.Multiplier > 0m)
                    return tier.Multiplier;
                if (tier.Percentage != 0m)
                    return 1m + tier.Percentage / 100m;
                return 1m;
            }

            if (rule.Multiplier > 0m)
                return rule.Multiplier;
            if (rule.Percentage != 0m)
                return 1m + rule.Percentage / 100m;
            return 1m;
        }

        private static decimal MetricFor(CompensationPolicyRule rule, CompensationEmployeeState state)
            => rule.RuleType switch
            {
                CompensationRuleTypes.TenureBonus => state.TenureYears,
                CompensationRuleTypes.PerformanceMultiplier => state.EvaluationScore,
                CompensationRuleTypes.EducationAllowance => state.EducationDegreeId,
                CompensationRuleTypes.BaseSalaryByPosition => state.Grade,
                _ => state.Grade
            };

        internal static CompensationTier? MatchTier(string? json, decimal metric)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;

            List<CompensationTier>? tiers;
            try
            {
                tiers = JsonSerializer.Deserialize<List<CompensationTier>>(json, JsonOptions);
            }
            catch (JsonException)
            {
                return null;
            }

            if (tiers == null || tiers.Count == 0)
                return null;

            return tiers
                .Where(tier => metric >= tier.Min && (tier.Max == null || metric <= tier.Max.Value))
                .OrderByDescending(tier => tier.Min)
                .FirstOrDefault();
        }

        internal static decimal EvaluateFormula(string? formula, CompensationEmployeeState state, decimal baseSalary)
        {
            if (string.IsNullOrWhiteSpace(formula))
                return 0m;
            var parser = new FormulaParser(formula, state, baseSalary);
            return parser.Parse();
        }

        private static CompensationLineItem ToLine(
            CompensationPolicyRule rule,
            CompensationEmployeeState state,
            decimal amount,
            string explanation)
            => new()
            {
                ElementCode = string.IsNullOrWhiteSpace(rule.ElementCode) ? rule.RuleType : rule.ElementCode,
                ElementTitle = string.IsNullOrWhiteSpace(rule.ElementTitle) ? rule.Name : rule.ElementTitle,
                Amount = amount,
                RuleId = rule.Id,
                RuleName = rule.Name,
                RuleType = rule.RuleType,
                CalculationMode = rule.CalculationMode,
                Explanation = explanation,
                IsDeduction = amount < 0m
            };

        private static void ReplaceLine(List<CompensationLineItem> lines, CompensationLineItem line)
        {
            var index = lines.FindIndex(item => item.ElementCode == line.ElementCode);
            if (index >= 0)
                lines[index] = line;
            else
                lines.Add(line);
        }

        private static string BaseExplanation(CompensationPolicyRule rule, CompensationEmployeeState state, decimal amount)
            => $"قانون «{rule.Name}» حقوق پایه را {CompensationUiLabels.Money(amount)} تعیین کرد (سطح شغل {state.Grade.ToString(CultureInfo.InvariantCulture)}).";

        private static string AllowanceExplanation(CompensationPolicyRule rule, CompensationEmployeeState state, decimal amount, decimal basis)
            => $"قانون «{rule.Name}» ({CompensationUiLabels.RuleType(rule.RuleType)}) مبلغ {CompensationUiLabels.Money(amount)} را بر پایه {CompensationUiLabels.Money(basis)} محاسبه کرد.";

        private static string PerformanceExplanation(CompensationPolicyRule rule, CompensationEmployeeState state, decimal factor)
            => $"قانون «{rule.Name}» ضریب عملکرد {factor.ToString("0.###", CultureInfo.InvariantCulture)} را بر اساس امتیاز {state.EvaluationScore.ToString("0.##", CultureInfo.InvariantCulture)} اعمال کرد.";

        private static string BuildBreakdownText(IReadOnlyList<CompensationLineItem> lines, decimal total, decimal previous)
        {
            var builder = new StringBuilder();
            foreach (var line in lines)
            {
                builder.Append(line.ElementTitle);
                builder.Append(": ");
                builder.Append(CompensationUiLabels.Money(line.Amount));
                builder.Append(" — ");
                builder.Append(line.Explanation);
                builder.AppendLine();
            }

            builder.Append("جمع کل: ");
            builder.Append(CompensationUiLabels.Money(total));
            builder.Append(" (تغییر نسبت به قبل: ");
            builder.Append(CompensationUiLabels.Money(total - previous));
            builder.Append(')');
            return builder.ToString();
        }

        private static string Fingerprint(
            CompensationEmployeeState state,
            IReadOnlyList<CompensationPolicyRule> rules,
            decimal total)
        {
            var builder = new StringBuilder();
            builder.Append(state.EmployeeId).Append('|')
                .Append(state.JobProfileId).Append('|')
                .Append(state.OrgPositionId).Append('|')
                .Append(state.Grade).Append('|')
                .Append(state.DepartmentId).Append('|')
                .Append(state.TenureYears).Append('|')
                .Append(state.EducationDegreeId).Append('|')
                .Append(state.EvaluationScore.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(state.CooperationTypeId).Append('|')
                .Append(state.EmploymentStatus).Append('|')
                .Append(state.PositionTitle).Append('|')
                .Append(total.ToString(CultureInfo.InvariantCulture));
            foreach (var rule in rules)
            {
                builder.Append('|').Append(rule.Id)
                    .Append(':').Append(rule.Priority)
                    .Append(':').Append(rule.Amount.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(rule.Percentage.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(rule.Multiplier.ToString(CultureInfo.InvariantCulture))
                    .Append(':').Append(rule.UpdatedAt?.Ticks ?? rule.CreatedAt.Ticks);
            }

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
            return Convert.ToHexString(hash);
        }

        private static decimal RoundRial(decimal value)
            => Math.Round(value, 0, MidpointRounding.AwayFromZero);

        private sealed class FormulaParser
        {
            private readonly string _text;
            private readonly CompensationEmployeeState _state;
            private readonly decimal _baseSalary;
            private int _index;

            public FormulaParser(string text, CompensationEmployeeState state, decimal baseSalary)
            {
                _text = text;
                _state = state;
                _baseSalary = baseSalary;
            }

            public decimal Parse()
            {
                var value = ParseExpression();
                SkipWhite();
                if (_index < _text.Length)
                    throw new InvalidOperationException("فرمول سفارشی نامعتبر است.");
                return value;
            }

            private decimal ParseExpression()
            {
                var value = ParseTerm();
                while (true)
                {
                    SkipWhite();
                    if (Match('+'))
                        value += ParseTerm();
                    else if (Match('-'))
                        value -= ParseTerm();
                    else
                        return value;
                }
            }

            private decimal ParseTerm()
            {
                var value = ParseFactor();
                while (true)
                {
                    SkipWhite();
                    if (Match('*'))
                        value *= ParseFactor();
                    else if (Match('/'))
                    {
                        var divisor = ParseFactor();
                        if (divisor == 0m)
                            throw new InvalidOperationException("تقسیم بر صفر در فرمول سفارشی مجاز نیست.");
                        value /= divisor;
                    }
                    else
                        return value;
                }
            }

            private decimal ParseFactor()
            {
                SkipWhite();
                if (Match('('))
                {
                    var value = ParseExpression();
                    SkipWhite();
                    if (!Match(')'))
                        throw new InvalidOperationException("پرانتز فرمول سفارشی بسته نشده است.");
                    return value;
                }

                if (Match('-'))
                    return -ParseFactor();

                if (_index < _text.Length && (char.IsDigit(_text[_index]) || _text[_index] == '.'))
                    return ParseNumber();

                var ident = ParseIdentifier();
                return ident switch
                {
                    "BASE" => _baseSalary,
                    "YEARS" => _state.TenureYears,
                    "LEVEL" => _state.Grade,
                    "SCORE" => _state.EvaluationScore,
                    "DEGREE" => _state.EducationDegreeId,
                    _ => throw new InvalidOperationException("شناسه فرمول سفارشی شناخته نشد: " + ident)
                };
            }

            private decimal ParseNumber()
            {
                var start = _index;
                while (_index < _text.Length && (char.IsDigit(_text[_index]) || _text[_index] == '.'))
                    _index++;
                var raw = _text[start.._index];
                if (!decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                    throw new InvalidOperationException("عدد فرمول سفارشی نامعتبر است.");
                return value;
            }

            private string ParseIdentifier()
            {
                var start = _index;
                while (_index < _text.Length && (char.IsLetter(_text[_index]) || _text[_index] == '_'))
                    _index++;
                if (start == _index)
                    throw new InvalidOperationException("فرمول سفارشی نامعتبر است.");
                return _text[start.._index].ToUpperInvariant();
            }

            private void SkipWhite()
            {
                while (_index < _text.Length && char.IsWhiteSpace(_text[_index]))
                    _index++;
            }

            private bool Match(char expected)
            {
                if (_index < _text.Length && _text[_index] == expected)
                {
                    _index++;
                    return true;
                }

                return false;
            }
        }
    }
}
