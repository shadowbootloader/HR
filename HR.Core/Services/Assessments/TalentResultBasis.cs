using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Explainability for 9-box and readiness results. Does not change scores, placement, or readiness.
    /// </summary>
    public static class TalentResultBasis
    {
        /// <summary>
        /// Strong self/manager gap on the 0–100 normalized score scale.
        /// 20 points is the width of the medium 9-box band (60 inclusive to 80 exclusive).
        /// </summary>
        public const double SelfManagerScoreDifferenceThreshold = 20;

        public const string UnknownAssessorTypeLabel = "نامشخص";
        public const string MissingAttemptLabel = "تلاش ثبت نشده";
        public const string MissingCycleLabel = "چرخه ثبت نشده";
        public const string ManualReadinessNote = "سطح آمادگی به‌صورت دستی ثبت شده و از نمره آزمون محاسبه نمی‌شود.";
        public const string PromotionSuccessionNotComputedNote =
            "آمادگی ارتقا و جانشین‌پروری به‌صورت سطح محاسبه‌شده جداگانه وجود ندارد؛ قالب آزمون promotion-succession فقط نمره و برچسب سطح آزمون را نگه می‌دارد.";
        public const string UncountedAttemptsNotice =
            "تلاش‌های معتبر دیگری در این چرخه در محاسبه لحاظ نشده‌اند.";
        public const string SelfManagerDifferenceWarning =
            "اختلاف زیاد بین نمره خودارزیابی و ارزیابی مدیر.";
        public const string NoMissingInputsLabel = "ندارد";
        public const string PromotionSuccessionCode = "promotion-succession";

        public static string AssessorTypeLabel(string? stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return UnknownAssessorTypeLabel;

            var value = stored.Trim();
            if (!EvaluationTypes.IsDefined(value))
                return UnknownAssessorTypeLabel;

            return value switch
            {
                EvaluationTypes.Self => "خودارزیابی",
                EvaluationTypes.Manager => "ارزیابی مدیر",
                EvaluationTypes.Peer => "ارزیابی همتا",
                EvaluationTypes.ThreeSixty => "۳۶۰ درجه",
                EvaluationTypes.TechnicalExam => "آزمون تخصصی",
                _ => UnknownAssessorTypeLabel
            };
        }

        public static bool IsKnownAssessorType(string? stored)
            => !string.IsNullOrWhiteSpace(stored) && EvaluationTypes.IsDefined(stored.Trim());

        public static bool ScoresAreComparable(
            Guid assessmentIdA,
            bool normalizeTo100A,
            Guid assessmentIdB,
            bool normalizeTo100B)
        {
            if (assessmentIdA == assessmentIdB)
                return normalizeTo100A && normalizeTo100B;
            return normalizeTo100A && normalizeTo100B;
        }

        public static bool HasStrongSelfManagerDifference(double selfScore, double managerScore)
            => Math.Abs(selfScore - managerScore) >= SelfManagerScoreDifferenceThreshold;

        public static string FormatScoreOrMissing(double? score)
            => CareerDevelopmentUiLabels.FormatScore(score);

        public static bool TryFindSelfManagerDifference(
            IReadOnlyList<ComparableTalentScore> scores,
            Guid employeeId,
            out string? warning)
        {
            warning = null;
            var relevant = scores
                .Where(item => item.EmployeeId == employeeId && item.EvaluationCycleId.HasValue)
                .ToList();
            if (relevant.Count == 0)
                return false;

            foreach (var group in relevant.GroupBy(item => (item.EvaluationCycleId!.Value, item.AssessmentId)))
            {
                if (TryDifferenceInGroup(group, out warning))
                    return true;
            }

            foreach (var group in relevant.GroupBy(item => (item.EvaluationCycleId!.Value, Axis: EvaluationAxes.Normalize(item.Axis))))
            {
                var assessmentIds = group.Select(item => item.AssessmentId).Distinct().ToList();
                if (assessmentIds.Count < 2)
                    continue;
                if (TryDifferenceInGroup(group, out warning))
                    return true;
            }

            return false;
        }

        public static TalentResultBasisSnapshot BuildNineBoxBasis(
            Guid employeeId,
            IReadOnlyList<TalentBasisAttempt> attempts,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            NineBoxOptions options,
            int validCycleCount,
            double? performanceScore,
            double? potentialScore,
            int potentialEvidenceCount)
        {
            var performanceAttempts = attempts
                .Where(item => item.EmployeeId == employeeId
                    && EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Performance)
                .OrderBy(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToList();

            var counted = performanceAttempts
                .GroupBy(item => item.EvaluationCycleId ?? item.AttemptId)
                .Select(group => group.OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.AttemptId).First())
                .ToList();

            var potentialAttempts = attempts
                .Where(item => item.EmployeeId == employeeId
                    && EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Potential)
                .ToList();

            var validAttemptCount = attempts.Count(item => item.EmployeeId == employeeId
                && (EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Performance
                    || EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Potential
                    || EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.General));

            var countedRows = counted
                .Concat(potentialAttempts)
                .GroupBy(item => item.AttemptId)
                .Select(group => group.First())
                .Select(item => ToCounted(item, cycleTitles))
                .ToList();

            var latest = counted
                .Concat(potentialAttempts)
                .OrderByDescending(item => item.SubmittedAt)
                .ThenByDescending(item => item.AttemptId)
                .FirstOrDefault();

            var missing = new List<string>();
            if (validCycleCount < options.MinValidCycles || !performanceScore.HasValue)
                missing.Add(NineBoxTalentService.InsufficientPerformanceReason);
            if (!potentialScore.HasValue || potentialEvidenceCount <= 0)
                missing.Add(NineBoxTalentService.InsufficientPotentialReason);
            if (counted.Any(item => item.EvaluationCycleId == null) || potentialAttempts.Any(item => item.EvaluationCycleId == null))
                missing.Add("چرخه ارزیابی");
            if (latest == null)
                missing.Add("تلاش ارزیابی");

            var hasUncounted = performanceAttempts
                .GroupBy(item => item.EvaluationCycleId ?? item.AttemptId)
                .Any(group => group.Count() > 1);

            var comparable = attempts
                .Where(item => item.EmployeeId == employeeId)
                .Select(item => new ComparableTalentScore
                {
                    EmployeeId = item.EmployeeId,
                    AttemptId = item.AttemptId,
                    AssessmentId = item.AssessmentId,
                    EvaluationCycleId = item.EvaluationCycleId,
                    Axis = item.Axis,
                    EvaluationType = item.EvaluationType,
                    NormalizeTo100 = item.NormalizeTo100,
                    TotalScore = item.TotalScore,
                    SubmittedAt = item.SubmittedAt
                })
                .ToList();
            var hasDifference = TryFindSelfManagerDifference(comparable, employeeId, out var differenceWarning);

            return Complete(
                latest,
                cycleTitles,
                validAttemptCount,
                missing,
                hasUncounted,
                hasDifference ? differenceWarning : null,
                countedRows);
        }

        public static TalentResultBasisSnapshot BuildReadinessBasis(
            Guid employeeId,
            Guid? planCycleId,
            string? planCycleTitle,
            string readinessLevel,
            IReadOnlyList<TalentBasisAttempt> promotionAttempts,
            IReadOnlyDictionary<Guid, string> cycleTitles)
        {
            var scoped = promotionAttempts
                .Where(item => item.EmployeeId == employeeId)
                .Where(item => !planCycleId.HasValue || item.EvaluationCycleId == planCycleId)
                .ToList();

            var latest = scoped
                .OrderByDescending(item => item.SubmittedAt)
                .ThenByDescending(item => item.AttemptId)
                .FirstOrDefault();

            var missing = new List<string>();
            if (string.Equals(ReadinessLevels.Normalize(readinessLevel), ReadinessLevels.NotYetAssessed, StringComparison.Ordinal))
                missing.Add("سطح آمادگی ارزیابی‌نشده");
            if (!planCycleId.HasValue)
                missing.Add("چرخه ارزیابی");

            var hasUncounted = scoped
                .Where(item => item.EvaluationCycleId.HasValue)
                .GroupBy(item => item.EvaluationCycleId!.Value)
                .Any(group => group.Count() > 1);

            var comparable = scoped.Select(item => new ComparableTalentScore
            {
                EmployeeId = item.EmployeeId,
                AttemptId = item.AttemptId,
                AssessmentId = item.AssessmentId,
                EvaluationCycleId = item.EvaluationCycleId,
                Axis = item.Axis,
                EvaluationType = item.EvaluationType,
                NormalizeTo100 = item.NormalizeTo100,
                TotalScore = item.TotalScore,
                SubmittedAt = item.SubmittedAt
            }).ToList();
            var hasDifference = TryFindSelfManagerDifference(comparable, employeeId, out var differenceWarning);

            var snapshot = Complete(
                latest,
                cycleTitles,
                scoped.Count,
                missing,
                hasUncounted,
                hasDifference ? differenceWarning : null,
                scoped.Select(item => ToCounted(item, cycleTitles)).ToList());

            var cycleLabel = planCycleId.HasValue
                ? (string.IsNullOrWhiteSpace(planCycleTitle) ? planCycleId.Value.ToString("N")[..8] : planCycleTitle)
                : MissingCycleLabel;

            return new TalentResultBasisSnapshot
            {
                AttemptId = snapshot.AttemptId,
                AttemptLabel = latest == null
                    ? MissingAttemptLabel + " · سطح دستی"
                    : snapshot.AttemptLabel + " · سطح دستی، بدون استفاده در محاسبه",
                EvaluationCycleId = planCycleId,
                CycleLabel = cycleLabel,
                AssessorType = snapshot.AssessorType,
                AssessorTypeLabel = latest == null ? UnknownAssessorTypeLabel : snapshot.AssessorTypeLabel,
                ValidAttemptCount = snapshot.ValidAttemptCount,
                MissingInputs = snapshot.MissingInputs,
                MissingInputsLabel = snapshot.MissingInputsLabel,
                HasUncountedAttempts = snapshot.HasUncountedAttempts,
                UncountedAttemptsNotice = snapshot.HasUncountedAttempts
                    ? "چند تلاش معتبر آزمون جانشینی در این چرخه وجود دارد و سطح آمادگی از آن‌ها محاسبه نشده است."
                    : null,
                HasSelfManagerDifference = snapshot.HasSelfManagerDifference,
                SelfManagerDifferenceWarning = snapshot.SelfManagerDifferenceWarning,
                SummaryLabel = ManualReadinessNote + " " + snapshot.SummaryLabel,
                CountedAttempts = snapshot.CountedAttempts
            };
        }

        private static bool TryDifferenceInGroup(IEnumerable<ComparableTalentScore> group, out string? warning)
        {
            warning = null;
            var rows = group.ToList();
            var self = LatestOfType(rows, EvaluationTypes.Self);
            var manager = LatestOfType(rows, EvaluationTypes.Manager);
            if (self == null || manager == null)
                return false;
            if (!ScoresAreComparable(self.AssessmentId, self.NormalizeTo100, manager.AssessmentId, manager.NormalizeTo100))
                return false;
            if (!HasStrongSelfManagerDifference(self.TotalScore, manager.TotalScore))
                return false;

            warning = SelfManagerDifferenceWarning
                + " خودارزیابی: " + FormatScoreOrMissing(self.TotalScore)
                + " · مدیر: " + FormatScoreOrMissing(manager.TotalScore);
            return true;
        }

        private static ComparableTalentScore? LatestOfType(IReadOnlyList<ComparableTalentScore> rows, string evaluationType)
            => rows
                .Where(item => IsKnownAssessorType(item.EvaluationType)
                    && string.Equals(item.EvaluationType!.Trim(), evaluationType, StringComparison.Ordinal))
                .OrderByDescending(item => item.SubmittedAt)
                .ThenByDescending(item => item.AttemptId)
                .FirstOrDefault();

        private static TalentCountedAttempt ToCounted(TalentBasisAttempt item, IReadOnlyDictionary<Guid, string> cycleTitles)
            => new()
            {
                AttemptId = item.AttemptId,
                AssessmentId = item.AssessmentId,
                EvaluationCycleId = item.EvaluationCycleId,
                CycleLabel = CycleLabel(item.EvaluationCycleId, cycleTitles),
                AssessorType = IsKnownAssessorType(item.EvaluationType) ? item.EvaluationType!.Trim() : null,
                AssessorTypeLabel = AssessorTypeLabel(item.EvaluationType),
                Axis = EvaluationAxes.Normalize(item.Axis),
                Score = item.TotalScore
            };

        private static TalentResultBasisSnapshot Complete(
            TalentBasisAttempt? latest,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            int validAttemptCount,
            IReadOnlyList<string> missing,
            bool hasUncounted,
            string? differenceWarning,
            IReadOnlyList<TalentCountedAttempt> counted)
        {
            var missingLabel = missing.Count == 0 ? NoMissingInputsLabel : string.Join(" · ", missing);
            var attemptLabel = latest == null
                ? MissingAttemptLabel
                : latest.AttemptId.ToString("N")[..8] + " · " + FormatScoreOrMissing(latest.TotalScore);
            var cycleLabel = latest == null
                ? MissingCycleLabel
                : CycleLabel(latest.EvaluationCycleId, cycleTitles);
            var assessorLabel = latest == null ? UnknownAssessorTypeLabel : AssessorTypeLabel(latest.EvaluationType);
            var summary = "تلاش: " + attemptLabel
                + " · چرخه: " + cycleLabel
                + " · ارزیاب: " + assessorLabel
                + " · تلاش معتبر: " + CareerDevelopmentUiLabels.ToPersianDigits(validAttemptCount)
                + " · ناقص: " + missingLabel;

            return new TalentResultBasisSnapshot
            {
                AttemptId = latest?.AttemptId,
                AttemptLabel = attemptLabel,
                EvaluationCycleId = latest?.EvaluationCycleId,
                CycleLabel = cycleLabel,
                AssessorType = latest != null && IsKnownAssessorType(latest.EvaluationType) ? latest.EvaluationType!.Trim() : null,
                AssessorTypeLabel = assessorLabel,
                ValidAttemptCount = validAttemptCount,
                MissingInputs = missing,
                MissingInputsLabel = missingLabel,
                HasUncountedAttempts = hasUncounted,
                UncountedAttemptsNotice = hasUncounted ? UncountedAttemptsNotice : null,
                HasSelfManagerDifference = differenceWarning != null,
                SelfManagerDifferenceWarning = differenceWarning,
                SummaryLabel = summary,
                CountedAttempts = counted
            };
        }

        private static string CycleLabel(Guid? cycleId, IReadOnlyDictionary<Guid, string> cycleTitles)
        {
            if (!cycleId.HasValue)
                return MissingCycleLabel;
            return cycleTitles.TryGetValue(cycleId.Value, out var title) && !string.IsNullOrWhiteSpace(title)
                ? title
                : cycleId.Value.ToString("N")[..8];
        }
    }

    public sealed class TalentBasisAttempt
    {
        public Guid AttemptId { get; init; }
        public Guid EmployeeId { get; init; }
        public Guid AssessmentId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public DateTime SubmittedAt { get; init; }
        public double TotalScore { get; init; }
        public string Axis { get; init; } = string.Empty;
        public string? EvaluationType { get; init; }
        public bool NormalizeTo100 { get; init; }
        public string AssessmentCode { get; init; } = string.Empty;
    }

    public sealed class TalentResultBasisSnapshot
    {
        public Guid? AttemptId { get; init; }
        public string AttemptLabel { get; init; } = TalentResultBasis.MissingAttemptLabel;
        public Guid? EvaluationCycleId { get; init; }
        public string CycleLabel { get; init; } = TalentResultBasis.MissingCycleLabel;
        public string? AssessorType { get; init; }
        public string AssessorTypeLabel { get; init; } = TalentResultBasis.UnknownAssessorTypeLabel;
        public int ValidAttemptCount { get; init; }
        public IReadOnlyList<string> MissingInputs { get; init; } = Array.Empty<string>();
        public string MissingInputsLabel { get; init; } = TalentResultBasis.NoMissingInputsLabel;
        public bool HasUncountedAttempts { get; init; }
        public string? UncountedAttemptsNotice { get; init; }
        public bool HasSelfManagerDifference { get; init; }
        public string? SelfManagerDifferenceWarning { get; init; }
        public string SummaryLabel { get; init; } = string.Empty;
        public IReadOnlyList<TalentCountedAttempt> CountedAttempts { get; init; } = Array.Empty<TalentCountedAttempt>();
    }

    public sealed class TalentCountedAttempt
    {
        public Guid AttemptId { get; init; }
        public Guid AssessmentId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string CycleLabel { get; init; } = TalentResultBasis.MissingCycleLabel;
        public string? AssessorType { get; init; }
        public string AssessorTypeLabel { get; init; } = TalentResultBasis.UnknownAssessorTypeLabel;
        public string Axis { get; init; } = string.Empty;
        public double Score { get; init; }
    }

    public sealed class ComparableTalentScore
    {
        public Guid EmployeeId { get; init; }
        public Guid AttemptId { get; init; }
        public Guid AssessmentId { get; init; }
        public Guid? EvaluationCycleId { get; init; }
        public string Axis { get; init; } = string.Empty;
        public string? EvaluationType { get; init; }
        public bool NormalizeTo100 { get; init; }
        public double TotalScore { get; init; }
        public DateTime SubmittedAt { get; init; }
    }
}
