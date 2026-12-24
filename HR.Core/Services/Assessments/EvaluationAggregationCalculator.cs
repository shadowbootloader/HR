using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تجمیع قطعی نمره عملکرد از روی نسخه سیاست، تاریخ پایان چرخه، تلاش‌ها و تخصیص‌ها.
    /// بدون پایگاه، ساعت، نشست یا ثبت رویداد.
    /// <para>
    /// ترتیب حذف هر تلاش، اولین دلیل منطبق:
    /// نتیجه تکمیل‌نشده، ارسال‌نشده، بدون نمره، محور غیرعملکرد، نرمال‌نشدن به ۱۰۰،
    /// نمره نامعتبر، نوع خالی، نوع ناشناخته، نوع خارج از سیاست،
    /// خودارزیابی غیرمعتبر (ارزیاب دیگری، یا بدون ارزیاب و بدون حساب خود فرد)،
    /// ارزیاب برابر ارزیابی‌شونده، همتا بدون ارزیاب، پاسخ دیرهنگام، جایگزینی با نتیجه تازه‌تر.
    /// خودارزیابی نامعتبر پیش از جایگزینی حذف می‌شود تا ردیف تازه‌ترِ نامعتبر نتیجه معتبر قبلی را کنار نزند.
    /// جایگزینی آخر است تا تلاش نامعتبر تازه نتیجه معتبر قبلی را کنار نزند.
    /// </para>
    /// <para>
    /// <see cref="AggregationAttemptInput.ValidUntil"/> در این محاسبه خوانده نمی‌شود.
    /// نتیجه یک چرخه نباید به روز اجرای محاسبه وابسته باشد.
    /// </para>
    /// <para>
    /// پاسخ دیرهنگام: همان مرز تاریخ بررسی «چرخه پایان یافته» هنگام ذخیره نتیجه در
    /// <c>AssessmentAttemptPersistence.RequireCycleOpenForRecordingAsync</c>
    /// یعنی <c>submittedAt.Date &gt; cycleEndDate.Date</c>. روز پایان هنوز دیرهنگام نیست.
    /// بررسی ذخیره تاریخ محلی امروز را با تاریخ پایان چرخه مقایسه می‌کند.
    /// در مسیر آزمون، <c>AssessmentTestShellPage</c> زمان تکمیل را با <c>DateTime.Now</c> می‌گذارد
    /// و <c>EmployeeAssessmentCenterPage</c> همان مقدار را ذخیره می‌کند؛ <c>DateTime.UtcNow</c> فقط پشتیبان است.
    /// فراخوان باید مقدار ذخیره‌شده را بدون تبدیل منطقه زمانی بدهد.
    /// </para>
    /// <para>
    /// وقتی سیاست <c>Fail</c> نمره کل را خالی می‌گذارد، سهم وزن همه مؤلفه‌ها خالی می‌ماند
    /// چون سهمی از یک جمع ناموجود تعریف نمی‌شود. مؤلفه‌های منبع ناقص با
    /// <c>Included = false</c> و دلیل ناقص بودن منبع دیده می‌شوند.
    /// </para>
    /// </summary>
    public static class EvaluationAggregationCalculator
    {
        public const string NotCompletedCode = "NotCompletedResult";
        public const string NotCompletedLabel = "نتیجه تکمیل‌شده نیست.";
        public const string NotSubmittedCode = "NotSubmitted";
        public const string NotSubmittedLabel = "نتیجه ارسال نشده است.";
        public const string NoScoreCode = "NoScore";
        public const string NoScoreLabel = "نمره ثبت نشده است.";
        public const string AxisNotPerformanceCode = "AxisNotPerformance";
        public const string AxisNotPerformanceLabel = "محور ارزیابی عملکرد نیست.";
        public const string NotNormalizedCode = "NotNormalizedTo100";
        public const string NotNormalizedLabel = "نمره به مقیاس ۰ تا ۱۰۰ نرمال نشده است.";
        public const string ScoreInvalidCode = "ScoreInvalid";
        public const string ScoreInvalidLabel = "نمره نامعتبر است یا خارج از بازه ۰ تا ۱۰۰ است.";
        public const string BlankTypeCode = "BlankEvaluationType";
        public const string BlankTypeLabel = "نوع ارزیابی خالی است.";
        public const string UnknownTypeCode = "UnknownEvaluationType";
        public const string UnknownTypeLabel = "نوع ارزیابی ناشناخته است.";
        public const string TypeNotInPolicyCode = "TypeNotInPolicy";
        public const string TypeNotInPolicyLabel = "نوع ارزیابی در سیاست تجمیع نیست.";
        public const string SelfEnteredBySomeoneElseCode = "SelfEnteredBySomeoneElse";
        public const string SelfEnteredBySomeoneElseLabel = "خودارزیابی توسط شخص دیگری ثبت شده است.";
        public const string SelfNoRecordedAssessorCode = "SelfNoRecordedAssessor";
        public const string SelfNoRecordedAssessorLabel =
            "خودارزیابی ارزیاب ثبت‌شده ندارد و باید دوباره انجام شود.";
        public const string AssessorIsSubjectCode = "AssessorIsSubject";
        public const string AssessorIsSubjectLabel = "ارزیاب همان کارمند ارزیابی‌شونده است.";
        public const string PeerAssessorUnknownCode = "PeerAssessorUnknown";
        public const string PeerAssessorUnknownLabel = "ارزیاب همتا نامشخص است.";
        public const string LateRejectedCode = "LateRejected";
        public const string LateRejectedLabel = "پاسخ پس از تاریخ پایان چرخه ارسال شده است.";
        public const string ReplacedByNewerCode = "ReplacedByNewer";
        public const string ReplacedByNewerLabel = "با نتیجه تازه‌تر جایگزین شده است.";
        public const string SourceMissingCode = "SourceMissing";
        public const string SourceMissingLabel = "منبع ارزیابی ناقص است.";

        public const string MissingNoValidResultCode = "NoValidResult";
        public const string MissingNoValidResultLabel = "منبع نتیجه معتبری ندارد.";
        public const string MissingPeerMinimumCode = "PeerBelowMinimum";
        public const string MissingPeerMinimumLabel = "تعداد ارزیاب همتا کمتر از حداقل است.";
        public const string MissingCoverageCode = "CoverageBelowMinimum";
        public const string MissingCoverageLabel = "پوشش منبع کمتر از حداقل است.";

        public static EvaluationAggregationResult Compute(
            AggregationPolicyVersionRecord policy,
            DateTime cycleEndDate,
            IReadOnlyList<AggregationAttemptInput> attempts,
            IReadOnlyList<AggregationAssignmentInput> assignments,
            IReadOnlyCollection<Guid> subjectAccountIds)
        {
            ArgumentNullException.ThrowIfNull(policy);
            ArgumentNullException.ThrowIfNull(attempts);
            ArgumentNullException.ThrowIfNull(assignments);
            ArgumentNullException.ThrowIfNull(subjectAccountIds);

            AggregationPolicyRules.Validate(AggregationPolicyRules.ToDraft(policy));
            var ownAccounts = subjectAccountIds as HashSet<Guid> ?? new HashSet<Guid>(subjectAccountIds);

            var sources = CanonicalSources(policy);
            var sourceSet = new HashSet<string>(sources.Select(item => item.EvaluationType), StringComparer.Ordinal);
            var lateReject = string.Equals(
                policy.LateResponsePolicy,
                AggregationLateResponsePolicies.Reject,
                StringComparison.Ordinal);

            var classified = new List<ClassifiedAttempt>(attempts.Count);
            foreach (var attempt in attempts)
            {
                ArgumentNullException.ThrowIfNull(attempt);
                classified.Add(Classify(attempt, sourceSet, lateReject, cycleEndDate, ownAccounts));
            }

            ApplyLatestWins(classified);

            var included = classified.Where(item => item.ExcludeCode == null).ToList();
            var sourceResults = new List<EvaluationAggregationSourceResult>(sources.Count);
            var availableScores = new List<decimal>();
            var missingAny = false;

            foreach (var source in sources)
            {
                var sourceIncluded = included
                    .Where(item => item.CanonicalType == source.EvaluationType)
                    .ToList();
                var expected = CountExpected(assignments, source.EvaluationType);
                var validCount = sourceIncluded.Count;
                var coverage = CoveragePercent(validCount, expected);
                var score = sourceIncluded.Count == 0 ? (decimal?)null : ScoreSource(source.EvaluationType, sourceIncluded);
                var peerAssessors = source.EvaluationType == EvaluationTypes.Peer
                    ? CountDistinctPeerAssessors(sourceIncluded)
                    : 0;

                var reasons = new List<string>();
                var labels = new List<string>();
                if (validCount == 0)
                {
                    reasons.Add(MissingNoValidResultCode);
                    labels.Add(MissingNoValidResultLabel);
                }

                if (source.EvaluationType == EvaluationTypes.Peer && peerAssessors < policy.MinPeerCount)
                {
                    reasons.Add(MissingPeerMinimumCode);
                    labels.Add(MissingPeerMinimumLabel);
                }

                if (coverage < policy.MinCoveragePercent)
                {
                    reasons.Add(MissingCoverageCode);
                    labels.Add(MissingCoverageLabel);
                }

                var missing = reasons.Count > 0;
                if (missing)
                    missingAny = true;
                else if (score is decimal present)
                    availableScores.Add(present);

                sourceResults.Add(new EvaluationAggregationSourceResult
                {
                    EvaluationType = source.EvaluationType,
                    Score = missing ? null : score,
                    ValidResponseCount = validCount,
                    ExpectedResponseCount = expected,
                    CoveragePercent = coverage,
                    Missing = missing,
                    MissingReasonCodes = reasons,
                    MissingReasonLabels = labels
                });
            }

            var missingPolicy = policy.MissingSourcePolicy;
            var failBlocks = missingAny && missingPolicy == AggregationMissingSourcePolicies.Fail;
            var presentSources = sourceResults.Where(item => !item.Missing).ToList();
            decimal? total = null;
            var publishable = false;
            Dictionary<string, decimal>? effectiveWeights = null;

            if (!failBlocks && presentSources.Count > 0)
            {
                effectiveWeights = EffectiveWeights(sources, sourceResults);
                decimal weighted = 0m;
                foreach (var source in presentSources)
                    weighted += effectiveWeights[source.EvaluationType] * source.Score!.Value / 100m;
                // Drop the 28-digit division residue so a true midpoint is not rounded down.
                weighted = decimal.Round(weighted, 10, MidpointRounding.AwayFromZero);
                total = decimal.Round(weighted, 2, MidpointRounding.AwayFromZero);
                publishable = true;
            }

            var missingTypes = new HashSet<string>(
                sourceResults.Where(item => item.Missing).Select(item => item.EvaluationType),
                StringComparer.Ordinal);

            var components = classified
                .OrderBy(item => SourceOrder(item.CanonicalType ?? item.RawType))
                .ThenBy(item => item.Attempt.AttemptId)
                .Select(item => ToComponent(item, missingTypes, effectiveWeights, included, failBlocks || total == null))
                .ToList();

            var disagreement = false;
            if (policy.DisagreementThreshold is decimal threshold && availableScores.Count >= 2)
            {
                var spread = availableScores.Max() - availableScores.Min();
                disagreement = spread > threshold;
            }

            var distinctPeers = CountDistinctPeerAssessors(
                included.Where(item => item.CanonicalType == EvaluationTypes.Peer).ToList());

            ApplySelfMissingReasons(classified, sourceResults, included);
            var warnings = BuildWarnings(classified, sourceResults, included, total != null);

            return new EvaluationAggregationResult
            {
                TotalScore = total,
                IsPublishable = publishable,
                HasDisagreement = disagreement,
                DistinctValidPeerAssessorCount = distinctPeers,
                EffectiveWeights = effectiveWeights ?? new Dictionary<string, decimal>(StringComparer.Ordinal),
                WarningCodes = warnings.Codes,
                WarningLabels = warnings.Labels,
                Sources = sourceResults,
                Components = components
            };
        }

        /// <summary>
        /// مرز تاریخ همان بررسی پایان چرخه هنگام ذخیره نتیجه است:
        /// روز ارسال بعد از روز پایان چرخه دیرهنگام است.
        /// مقدار ارسال باید همان زمان ذخیره‌شده باشد و تبدیل نشود.
        /// </summary>
        public static bool IsLate(DateTime submittedAt, DateTime cycleEndDate)
            => submittedAt.Date > cycleEndDate.Date;

        private static ClassifiedAttempt Classify(
            AggregationAttemptInput attempt,
            HashSet<string> sourceSet,
            bool lateReject,
            DateTime cycleEndDate,
            HashSet<Guid> ownAccounts)
        {
            var rawType = attempt.EvaluationType;
            var classified = new ClassifiedAttempt
            {
                Attempt = attempt,
                RawType = rawType ?? string.Empty,
                RawScore = TryRawScore(attempt.TotalScore)
            };

            if (!AssessmentResponseDispositions.IsCompletedResult(attempt.ResponseDisposition))
                return Exclude(classified, NotCompletedCode, NotCompletedLabel);
            if (attempt.SubmittedAt == null)
                return Exclude(classified, NotSubmittedCode, NotSubmittedLabel);
            if (attempt.TotalScore == null)
                return Exclude(classified, NoScoreCode, NoScoreLabel);
            if (EvaluationAxes.Normalize(attempt.EvaluationAxis) != EvaluationAxes.Performance)
                return Exclude(classified, AxisNotPerformanceCode, AxisNotPerformanceLabel);
            if (!attempt.NormalizeTo100)
                return Exclude(classified, NotNormalizedCode, NotNormalizedLabel);

            var score = attempt.TotalScore.Value;
            if (double.IsNaN(score) || double.IsInfinity(score) || score < 0d || score > 100d)
                return Exclude(classified, ScoreInvalidCode, ScoreInvalidLabel);

            classified.RawScore = (decimal)score;

            if (string.IsNullOrWhiteSpace(rawType))
                return Exclude(classified, BlankTypeCode, BlankTypeLabel);
            if (!AggregationPolicyRules.TryCanonicalSourceType(rawType, out var canonical))
                return Exclude(classified, UnknownTypeCode, UnknownTypeLabel);

            classified.CanonicalType = canonical;
            if (!sourceSet.Contains(canonical))
                return Exclude(classified, TypeNotInPolicyCode, TypeNotInPolicyLabel);

            if (canonical == EvaluationTypes.Self)
            {
                var selfAssessor = NormalizeAssessor(attempt.EvaluatorEmployeeId);
                if (selfAssessor is Guid namedSelf && namedSelf != attempt.EmployeeId)
                    return Exclude(classified, SelfEnteredBySomeoneElseCode, SelfEnteredBySomeoneElseLabel);
                if (selfAssessor == null)
                {
                    var recorder = attempt.RecordedByUserId is Guid recorded && recorded != Guid.Empty
                        ? recorded
                        : (Guid?)null;
                    if (recorder == null || !ownAccounts.Contains(recorder.Value))
                        return Exclude(classified, SelfNoRecordedAssessorCode, SelfNoRecordedAssessorLabel);
                }
            }

            var assessor = NormalizeAssessor(attempt.EvaluatorEmployeeId);
            if (canonical is EvaluationTypes.Manager or EvaluationTypes.Peer or EvaluationTypes.ThreeSixty
                && assessor is Guid named
                && named == attempt.EmployeeId)
            {
                return Exclude(classified, AssessorIsSubjectCode, AssessorIsSubjectLabel);
            }

            if (canonical == EvaluationTypes.Peer && assessor == null)
                return Exclude(classified, PeerAssessorUnknownCode, PeerAssessorUnknownLabel);

            if (lateReject && IsLate(attempt.SubmittedAt.Value, cycleEndDate))
                return Exclude(classified, LateRejectedCode, LateRejectedLabel);

            classified.AssessorKey = AssessorGroupKey(canonical, assessor);
            return classified;
        }

        private static void ApplyLatestWins(List<ClassifiedAttempt> classified)
        {
            var groups = classified
                .Where(item => item.ExcludeCode == null)
                .GroupBy(item => (
                    item.CanonicalType,
                    item.Attempt.AssessmentId,
                    item.Attempt.ProjectId,
                    item.AssessorKey));

            foreach (var group in groups)
            {
                var ordered = group
                    .OrderByDescending(item => item.Attempt.SubmittedAt)
                    .ThenByDescending(item => item.Attempt.AttemptId)
                    .ToList();
                for (var i = 1; i < ordered.Count; i++)
                    Exclude(ordered[i], ReplacedByNewerCode, ReplacedByNewerLabel);
            }
        }

        private static decimal ScoreSource(string evaluationType, List<ClassifiedAttempt> included)
        {
            if (evaluationType == EvaluationTypes.Self)
            {
                return included
                    .OrderBy(item => item.Attempt.AttemptId)
                    .Average(item => item.RawScore!.Value);
            }

            var assessorAverages = included
                .GroupBy(item => item.AssessorKey)
                .OrderBy(group => group.Key)
                .Select(group => group
                    .OrderBy(item => item.Attempt.AttemptId)
                    .Average(item => item.RawScore!.Value))
                .ToList();
            return assessorAverages.Average();
        }

        private static int CountExpected(IReadOnlyList<AggregationAssignmentInput> assignments, string evaluationType)
        {
            var count = 0;
            foreach (var assignment in assignments)
            {
                ArgumentNullException.ThrowIfNull(assignment);
                if (AssignmentStatuses.Normalize(assignment.Status) == AssignmentStatuses.Cancelled)
                    continue;
                if (EvaluationAxes.Normalize(assignment.EvaluationAxis) != EvaluationAxes.Performance)
                    continue;
                if (string.IsNullOrWhiteSpace(assignment.EvaluationType))
                    continue;
                if (!AggregationPolicyRules.TryCanonicalSourceType(assignment.EvaluationType, out var canonical))
                    continue;
                if (canonical == evaluationType)
                    count++;
            }

            return count;
        }

        private static decimal CoveragePercent(int validCount, int expected)
        {
            if (expected <= 0)
                return validCount > 0 ? 100m : 0m;
            var raw = validCount * 100m / expected;
            return raw > 100m ? 100m : raw;
        }

        private static Dictionary<string, decimal> EffectiveWeights(
            IReadOnlyList<CanonicalSource> sources,
            IReadOnlyList<EvaluationAggregationSourceResult> results)
        {
            var present = results.Where(item => !item.Missing).Select(item => item.EvaluationType).ToHashSet(StringComparer.Ordinal);
            var remaining = sources.Where(item => present.Contains(item.EvaluationType)).Sum(item => item.WeightPercent);
            var map = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var source in sources)
            {
                if (!present.Contains(source.EvaluationType))
                    continue;
                map[source.EvaluationType] = remaining == 100m
                    ? source.WeightPercent
                    : source.WeightPercent * 100m / remaining;
            }

            return map;
        }

        private static EvaluationAggregationComponent ToComponent(
            ClassifiedAttempt item,
            HashSet<string> missingTypes,
            Dictionary<string, decimal>? effectiveWeights,
            List<ClassifiedAttempt> included,
            bool noTotal)
        {
            var typeLabel = item.CanonicalType ?? item.RawType;
            if (item.ExcludeCode != null)
            {
                return new EvaluationAggregationComponent
                {
                    AttemptId = item.Attempt.AttemptId,
                    EvaluationType = typeLabel,
                    RawScore = item.RawScore,
                    WeightApplied = null,
                    Included = false,
                    ExcludeReasonCode = item.ExcludeCode,
                    ExcludeReasonLabel = item.ExcludeLabel
                };
            }

            if (item.CanonicalType != null && missingTypes.Contains(item.CanonicalType))
            {
                return new EvaluationAggregationComponent
                {
                    AttemptId = item.Attempt.AttemptId,
                    EvaluationType = item.CanonicalType,
                    RawScore = item.RawScore,
                    WeightApplied = null,
                    Included = false,
                    ExcludeReasonCode = SourceMissingCode,
                    ExcludeReasonLabel = SourceMissingLabel
                };
            }

            decimal? weight = null;
            if (!noTotal && effectiveWeights != null && item.CanonicalType != null)
                weight = ComponentShare(item, effectiveWeights[item.CanonicalType], included);

            return new EvaluationAggregationComponent
            {
                AttemptId = item.Attempt.AttemptId,
                EvaluationType = item.CanonicalType ?? typeLabel,
                RawScore = item.RawScore,
                WeightApplied = weight,
                Included = true,
                ExcludeReasonCode = null,
                ExcludeReasonLabel = null
            };
        }

        private static decimal ComponentShare(
            ClassifiedAttempt item,
            decimal sourceWeight,
            List<ClassifiedAttempt> included)
        {
            var sourceRows = included.Where(row => row.CanonicalType == item.CanonicalType).ToList();
            if (item.CanonicalType == EvaluationTypes.Self)
                return sourceWeight / sourceRows.Count;

            var assessorRows = sourceRows.Where(row => row.AssessorKey == item.AssessorKey).ToList();
            var assessorCount = sourceRows.Select(row => row.AssessorKey).Distinct().Count();
            return sourceWeight / assessorCount / assessorRows.Count;
        }

        private static int CountDistinctPeerAssessors(List<ClassifiedAttempt> peerIncluded)
            => peerIncluded
                .Select(item => item.AssessorKey)
                .Where(key => key.HasValue)
                .Select(key => key!.Value)
                .Distinct()
                .Count();

        private static List<CanonicalSource> CanonicalSources(AggregationPolicyVersionRecord policy)
        {
            var list = new List<CanonicalSource>();
            foreach (var source in policy.Sources ?? Array.Empty<AggregationPolicySourceWeightRecord>())
            {
                AggregationPolicyRules.TryCanonicalSourceType(source.EvaluationType, out var canonical);
                list.Add(new CanonicalSource(canonical, source.WeightPercent));
            }

            return list
                .OrderBy(item => SourceOrder(item.EvaluationType))
                .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                .ToList();
        }

        private static ClassifiedAttempt Exclude(ClassifiedAttempt item, string code, string label)
        {
            item.ExcludeCode = code;
            item.ExcludeLabel = label;
            return item;
        }

        private static decimal? TryRawScore(double? score)
        {
            if (score is not double value)
                return null;
            if (double.IsNaN(value) || double.IsInfinity(value))
                return null;
            try
            {
                return (decimal)value;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        private static Guid? NormalizeAssessor(Guid? value)
            => value is Guid id && id != Guid.Empty ? id : null;

        private static Guid? AssessorGroupKey(string canonical, Guid? assessor)
        {
            if (canonical == EvaluationTypes.Self)
                return null;
            return assessor;
        }

        private static void ApplySelfMissingReasons(
            List<ClassifiedAttempt> classified,
            List<EvaluationAggregationSourceResult> sourceResults,
            List<ClassifiedAttempt> included)
        {
            var self = sourceResults.FirstOrDefault(item => item.EvaluationType == EvaluationTypes.Self);
            if (self == null || !self.Missing)
                return;
            if (included.Any(item => item.CanonicalType == EvaluationTypes.Self))
                return;

            var reasons = self.MissingReasonCodes.ToList();
            var labels = self.MissingReasonLabels.ToList();
            if (classified.Any(item => item.ExcludeCode == SelfNoRecordedAssessorCode)
                && !reasons.Contains(SelfNoRecordedAssessorCode))
            {
                reasons.Add(SelfNoRecordedAssessorCode);
                labels.Add(SelfNoRecordedAssessorLabel);
            }

            if (classified.Any(item => item.ExcludeCode == SelfEnteredBySomeoneElseCode)
                && !reasons.Contains(SelfEnteredBySomeoneElseCode))
            {
                reasons.Add(SelfEnteredBySomeoneElseCode);
                labels.Add(SelfEnteredBySomeoneElseLabel);
            }

            self.MissingReasonCodes = reasons;
            self.MissingReasonLabels = labels;
        }

        private static (IReadOnlyList<string> Codes, IReadOnlyList<string> Labels) BuildWarnings(
            List<ClassifiedAttempt> classified,
            List<EvaluationAggregationSourceResult> sourceResults,
            List<ClassifiedAttempt> included,
            bool hasTotal)
        {
            var codes = new List<string>();
            var labels = new List<string>();
            if (!hasTotal)
                return (codes, labels);

            var self = sourceResults.FirstOrDefault(item => item.EvaluationType == EvaluationTypes.Self);
            if (self is not { Missing: true })
                return (codes, labels);
            if (included.Any(item => item.CanonicalType == EvaluationTypes.Self))
                return (codes, labels);

            if (classified.Any(item => item.ExcludeCode == SelfNoRecordedAssessorCode))
            {
                codes.Add(SelfNoRecordedAssessorCode);
                labels.Add(SelfNoRecordedAssessorLabel);
            }

            if (classified.Any(item => item.ExcludeCode == SelfEnteredBySomeoneElseCode))
            {
                codes.Add(SelfEnteredBySomeoneElseCode);
                labels.Add(SelfEnteredBySomeoneElseLabel);
            }

            return (codes, labels);
        }

        private static int SourceOrder(string? evaluationType)
        {
            if (string.IsNullOrEmpty(evaluationType))
                return EvaluationTypes.All.Length + 1;
            for (var i = 0; i < EvaluationTypes.All.Length; i++)
            {
                if (string.Equals(EvaluationTypes.All[i], evaluationType, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return EvaluationTypes.All.Length;
        }

        private sealed class ClassifiedAttempt
        {
            public AggregationAttemptInput Attempt { get; init; } = null!;
            public string RawType { get; init; } = string.Empty;
            public string? CanonicalType { get; set; }
            public decimal? RawScore { get; set; }
            public Guid? AssessorKey { get; set; }
            public string? ExcludeCode { get; set; }
            public string? ExcludeLabel { get; set; }
        }

        private readonly record struct CanonicalSource(string EvaluationType, decimal WeightPercent);
    }
}
