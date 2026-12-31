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
        public const string UnrecordedAssessorLabel = "ارزیاب ثبت نشده";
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
        public const string RestrictedAssessmentDetailsLabel =
            "جزئیات ارزیابی محدود است و فقط برای نقش دارای مجوز توسعه شغلی نمایش داده می‌شود.";
        public const string MissingPromotionAttemptIndependentLabel =
            "تلاش آزمون جانشینی ثبت نشده؛ سطح دستی به آن وابسته نیست.";

        public static string AssessorTypeLabel(string? stored, Guid? evaluatorEmployeeId = null)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return UnknownAssessorTypeLabel;

            var value = stored.Trim();
            if (!EvaluationTypes.IsDefined(value))
                return UnknownAssessorTypeLabel;

            if (value == EvaluationTypes.Self && !HasRecordedAssessor(evaluatorEmployeeId))
                return UnrecordedAssessorLabel;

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

        public static bool HasRecordedAssessor(Guid? evaluatorEmployeeId)
            => evaluatorEmployeeId is Guid id && id != Guid.Empty;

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
            int potentialEvidenceCount,
            IReadOnlySet<Guid>? competencyLinkedAttemptIds = null,
            IReadOnlyList<TalentPublishedAggregateReference>? publishedAggregates = null)
        {
            competencyLinkedAttemptIds ??= new HashSet<Guid>();
            var publishedByCycle = IndexPublishedAggregates(publishedAggregates);
            var employeeAttempts = attempts.Where(item => item.EmployeeId == employeeId).ToList();

            var performanceAttempts = employeeAttempts
                .Where(item => EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Performance)
                .OrderBy(item => item.SubmittedAt)
                .ThenBy(item => item.AttemptId)
                .ToList();

            var countedPerformance = performanceAttempts
                .GroupBy(item => item.EvaluationCycleId ?? item.AttemptId)
                .Select(group => group.OrderByDescending(item => item.SubmittedAt).ThenByDescending(item => item.AttemptId).First())
                .ToList();

            var potentialAttempts = employeeAttempts
                .Where(item => EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.Potential)
                .ToList();

            var contributingGeneral = employeeAttempts
                .Where(item => EvaluationAxes.Normalize(item.Axis) == EvaluationAxes.General
                    && competencyLinkedAttemptIds.Contains(item.AttemptId))
                .ToList();

            var countedRows = countedPerformance
                .Concat(potentialAttempts)
                .Concat(contributingGeneral)
                .GroupBy(item => item.AttemptId)
                .Select(group => group.First())
                .Select(item => ToCounted(item, cycleTitles, MatchPublishedAggregate(item, publishedByCycle)))
                .ToList();

            var usedPublishedAggregates = countedPerformance
                .Select(item => MatchPublishedAggregate(item, publishedByCycle))
                .Where(item => item != null)
                .Select(item => item!)
                .ToList();

            var validAttemptCount = performanceAttempts
                .Concat(potentialAttempts)
                .Concat(contributingGeneral)
                .GroupBy(item => item.AttemptId)
                .Count();

            var missing = new List<string>();
            if (validCycleCount < options.MinValidCycles || !performanceScore.HasValue)
                missing.Add(NineBoxTalentService.InsufficientPerformanceReason);
            if (!potentialScore.HasValue || potentialEvidenceCount <= 0)
                missing.Add(NineBoxTalentService.InsufficientPotentialReason);
            if (countedPerformance.Any(item => item.EvaluationCycleId == null)
                || potentialAttempts.Any(item => item.EvaluationCycleId == null)
                || contributingGeneral.Any(item => item.EvaluationCycleId == null))
                missing.Add("چرخه ارزیابی");
            if (countedRows.Count == 0)
                missing.Add("تلاش ارزیابی");

            var uncountedCycles = performanceAttempts
                .GroupBy(item => item.EvaluationCycleId ?? item.AttemptId)
                .Where(group => group.Count() > 1
                    && MatchPublishedAggregate(group.First(), publishedByCycle) == null)
                .Select(group => CycleLabel(group.First().EvaluationCycleId, cycleTitles))
                .Distinct()
                .ToList();
            var uncountedNotice = uncountedCycles.Count == 0
                ? null
                : "تلاش‌های معتبر دیگری در چرخه «" + string.Join("»، «", uncountedCycles) + "» در محاسبه لحاظ نشده‌اند.";

            var comparable = employeeAttempts
                .Select(item => new ComparableTalentScore
                {
                    EmployeeId = item.EmployeeId,
                    AttemptId = item.AttemptId,
                    AssessmentId = item.AssessmentId,
                    EvaluationCycleId = item.EvaluationCycleId,
                    Axis = item.Axis,
                    EvaluationType = item.EvaluationType,
                    EvaluatorEmployeeId = item.EvaluatorEmployeeId,
                    NormalizeTo100 = item.NormalizeTo100,
                    TotalScore = item.TotalScore,
                    SubmittedAt = item.SubmittedAt
                })
                .ToList();
            var hasDifference = TryFindSelfManagerDifference(comparable, employeeId, out var differenceWarning);

            var missingLabel = missing.Count == 0 ? NoMissingInputsLabel : string.Join(" · ", missing);
            var cycleLabels = countedRows.Select(item => item.CycleLabel).Distinct().ToList();
            var cardSummary = "عملکرد: " + CareerDevelopmentUiLabels.ToPersianDigits(countedPerformance.Count) + " چرخه لحاظ‌شده"
                + " · استعداد: " + CareerDevelopmentUiLabels.ToPersianDigits(potentialAttempts.Count) + " آزمون"
                + " · شایستگی: " + CareerDevelopmentUiLabels.ToPersianDigits(
                    potentialAttempts.Count(item => competencyLinkedAttemptIds.Contains(item.AttemptId)) + contributingGeneral.Count)
                + (cycleLabels.Count == 0 ? string.Empty : " · چرخه‌ها: " + string.Join("، ", cycleLabels));

            var detail = new List<string> { "عملکرد:" };
            if (countedPerformance.Count == 0)
                detail.Add("تلاش ثبت نشده");
            else
                detail.AddRange(countedPerformance.Select(item => FormatAttemptLine(
                    item,
                    cycleTitles,
                    MatchPublishedAggregate(item, publishedByCycle)?.Score)));
            detail.Add("استعداد:");
            if (potentialAttempts.Count == 0 && contributingGeneral.Count == 0)
                detail.Add("تلاش ثبت نشده");
            else
            {
                detail.AddRange(potentialAttempts.Select(item => FormatAttemptLine(item, cycleTitles)));
                detail.AddRange(contributingGeneral.Select(item => "شایستگی · " + FormatAttemptLine(item, cycleTitles)));
            }

            detail.Add("تلاش معتبر: " + CareerDevelopmentUiLabels.ToPersianDigits(validAttemptCount)
                + " · لحاظ‌شده: " + CareerDevelopmentUiLabels.ToPersianDigits(countedRows.Count));
            detail.Add("ناقص: " + missingLabel);

            return new TalentResultBasisSnapshot
            {
                AttemptId = null,
                AttemptLabel = countedRows.Count == 0 ? MissingAttemptLabel : CareerDevelopmentUiLabels.ToPersianDigits(countedRows.Count) + " تلاش لحاظ‌شده",
                EvaluationCycleId = null,
                CycleLabel = cycleLabels.Count == 0 ? MissingCycleLabel : string.Join("، ", cycleLabels),
                AssessorType = null,
                AssessorTypeLabel = countedRows.Count == 0
                    ? UnknownAssessorTypeLabel
                    : string.Join("، ", countedRows.Select(item => item.AssessorTypeLabel).Distinct()),
                ValidAttemptCount = validAttemptCount,
                MissingInputs = missing,
                MissingInputsLabel = missingLabel,
                HasUncountedAttempts = uncountedNotice != null,
                UncountedAttemptsNotice = uncountedNotice,
                HasSelfManagerDifference = hasDifference,
                SelfManagerDifferenceWarning = hasDifference ? differenceWarning : null,
                SummaryLabel = string.Join(" · ", detail),
                CardSummaryLabel = cardSummary,
                CountedAttempts = countedRows,
                PublishedAggregates = usedPublishedAggregates
            };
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
            if (scoped.Count == 0)
                missing.Add(MissingPromotionAttemptIndependentLabel);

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
                EvaluatorEmployeeId = item.EvaluatorEmployeeId,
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
                CardSummaryLabel = ManualReadinessNote + " چرخه: " + cycleLabel,
                CountedAttempts = snapshot.CountedAttempts
            };
        }

        public static TalentResultBasisSnapshot BuildRestrictedReadinessBasis(
            Guid? planCycleId,
            string? planCycleTitle,
            string readinessLevel)
        {
            var missing = new List<string>();
            if (string.Equals(ReadinessLevels.Normalize(readinessLevel), ReadinessLevels.NotYetAssessed, StringComparison.Ordinal))
                missing.Add("سطح آمادگی ارزیابی‌نشده");
            if (!planCycleId.HasValue)
                missing.Add("چرخه ارزیابی");

            var cycleLabel = planCycleId.HasValue
                ? (string.IsNullOrWhiteSpace(planCycleTitle) ? planCycleId.Value.ToString("N")[..8] : planCycleTitle)
                : MissingCycleLabel;
            var missingLabel = missing.Count == 0 ? NoMissingInputsLabel : string.Join(" · ", missing);

            return new TalentResultBasisSnapshot
            {
                AttemptId = null,
                AttemptLabel = RestrictedAssessmentDetailsLabel,
                EvaluationCycleId = planCycleId,
                CycleLabel = cycleLabel,
                AssessorType = null,
                AssessorTypeLabel = RestrictedAssessmentDetailsLabel,
                ValidAttemptCount = 0,
                MissingInputs = missing,
                MissingInputsLabel = missingLabel,
                HasUncountedAttempts = false,
                UncountedAttemptsNotice = null,
                HasSelfManagerDifference = false,
                SelfManagerDifferenceWarning = null,
                SummaryLabel = ManualReadinessNote + " چرخه: " + cycleLabel + " · " + RestrictedAssessmentDetailsLabel,
                CardSummaryLabel = ManualReadinessNote + " چرخه: " + cycleLabel,
                CountedAttempts = Array.Empty<TalentCountedAttempt>()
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
                    && string.Equals(item.EvaluationType!.Trim(), evaluationType, StringComparison.Ordinal)
                    && (evaluationType != EvaluationTypes.Self || HasRecordedAssessor(item.EvaluatorEmployeeId)))
                .OrderByDescending(item => item.SubmittedAt)
                .ThenByDescending(item => item.AttemptId)
                .FirstOrDefault();

        private static string FormatAttemptLine(
            TalentBasisAttempt item,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            double? countedScore = null)
            => item.AttemptId.ToString("N")[..8]
                + " · " + CycleLabel(item.EvaluationCycleId, cycleTitles)
                + " · " + AssessorTypeLabel(item.EvaluationType, item.EvaluatorEmployeeId)
                + " · " + FormatScoreOrMissing(countedScore ?? item.TotalScore);

        private static TalentCountedAttempt ToCounted(
            TalentBasisAttempt item,
            IReadOnlyDictionary<Guid, string> cycleTitles,
            TalentPublishedAggregateReference? published = null)
            => new()
            {
                AttemptId = item.AttemptId,
                AssessmentId = item.AssessmentId,
                EvaluationCycleId = item.EvaluationCycleId,
                CycleLabel = CycleLabel(item.EvaluationCycleId, cycleTitles),
                AssessorType = IsKnownAssessorType(item.EvaluationType) ? item.EvaluationType!.Trim() : null,
                AssessorTypeLabel = AssessorTypeLabel(item.EvaluationType, item.EvaluatorEmployeeId),
                Axis = EvaluationAxes.Normalize(item.Axis),
                Score = published?.Score ?? item.TotalScore,
                AggregateId = published?.AggregateId,
                PolicyVersionId = published?.PolicyVersionId
            };

        private static IReadOnlyDictionary<Guid, TalentPublishedAggregateReference> IndexPublishedAggregates(
            IReadOnlyList<TalentPublishedAggregateReference>? publishedAggregates)
        {
            if (publishedAggregates == null || publishedAggregates.Count == 0)
                return new Dictionary<Guid, TalentPublishedAggregateReference>();

            return publishedAggregates
                .GroupBy(item => item.EvaluationCycleId)
                .ToDictionary(group => group.Key, group => group.First());
        }

        private static TalentPublishedAggregateReference? MatchPublishedAggregate(
            TalentBasisAttempt item,
            IReadOnlyDictionary<Guid, TalentPublishedAggregateReference> publishedByCycle)
        {
            if (EvaluationAxes.Normalize(item.Axis) != EvaluationAxes.Performance)
                return null;
            if (!item.EvaluationCycleId.HasValue)
                return null;
            return publishedByCycle.TryGetValue(item.EvaluationCycleId.Value, out var published)
                ? published
                : null;
        }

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
            var assessorLabel = latest == null ? UnknownAssessorTypeLabel : AssessorTypeLabel(latest.EvaluationType, latest.EvaluatorEmployeeId);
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
                CardSummaryLabel = summary,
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
        public Guid? EvaluatorEmployeeId { get; init; }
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
        public string CardSummaryLabel { get; init; } = string.Empty;
        public IReadOnlyList<TalentCountedAttempt> CountedAttempts { get; init; } = Array.Empty<TalentCountedAttempt>();
        public IReadOnlyList<TalentPublishedAggregateReference> PublishedAggregates { get; init; }
            = Array.Empty<TalentPublishedAggregateReference>();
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
        public Guid? AggregateId { get; init; }
        public Guid? PolicyVersionId { get; init; }
    }

    public sealed class TalentPublishedAggregateReference
    {
        public Guid EvaluationCycleId { get; init; }
        public Guid AggregateId { get; init; }
        public Guid PolicyVersionId { get; init; }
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
        public Guid? EvaluatorEmployeeId { get; init; }
        public bool NormalizeTo100 { get; init; }
        public double TotalScore { get; init; }
        public DateTime SubmittedAt { get; init; }
    }
}
