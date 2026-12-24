namespace HR.Services.Assessments
{
    /// <summary>
    /// برچسب فارسی کدهای تجمیع. محاسبه و خواندن هر دو از همین نگاشت استفاده می‌کنند.
    /// </summary>
    public static class EvaluationAggregationLabels
    {
        public const string UnknownLabel = "دلیل ثبت‌شده نامشخص است.";
        public const string DisagreementCode = "Disagreement";
        public const string DisagreementLabel = "اختلاف نمره منابع از آستانه بیشتر است.";
        public const string OpenAppealCode = "OpenAppeal";
        public const string OpenAppealLabel = "روی یکی از تلاش‌های مشمول اعتراض باز وجود دارد.";
        public const string NoTotalCode = "NoTotal";
        public const string NoTotalLabel = "نمره کل قابل محاسبه نیست.";

        public static string LabelFor(string? code)
        {
            if (string.IsNullOrWhiteSpace(code))
                return UnknownLabel;

            return code.Trim() switch
            {
                EvaluationAggregationCalculator.NotCompletedCode => EvaluationAggregationCalculator.NotCompletedLabel,
                EvaluationAggregationCalculator.NotSubmittedCode => EvaluationAggregationCalculator.NotSubmittedLabel,
                EvaluationAggregationCalculator.NoScoreCode => EvaluationAggregationCalculator.NoScoreLabel,
                EvaluationAggregationCalculator.AxisNotPerformanceCode => EvaluationAggregationCalculator.AxisNotPerformanceLabel,
                EvaluationAggregationCalculator.NotNormalizedCode => EvaluationAggregationCalculator.NotNormalizedLabel,
                EvaluationAggregationCalculator.ScoreInvalidCode => EvaluationAggregationCalculator.ScoreInvalidLabel,
                EvaluationAggregationCalculator.BlankTypeCode => EvaluationAggregationCalculator.BlankTypeLabel,
                EvaluationAggregationCalculator.UnknownTypeCode => EvaluationAggregationCalculator.UnknownTypeLabel,
                EvaluationAggregationCalculator.TypeNotInPolicyCode => EvaluationAggregationCalculator.TypeNotInPolicyLabel,
                EvaluationAggregationCalculator.SelfEnteredBySomeoneElseCode => EvaluationAggregationCalculator.SelfEnteredBySomeoneElseLabel,
                EvaluationAggregationCalculator.SelfNoRecordedAssessorCode => EvaluationAggregationCalculator.SelfNoRecordedAssessorLabel,
                EvaluationAggregationCalculator.AssessorIsSubjectCode => EvaluationAggregationCalculator.AssessorIsSubjectLabel,
                EvaluationAggregationCalculator.PeerAssessorUnknownCode => EvaluationAggregationCalculator.PeerAssessorUnknownLabel,
                EvaluationAggregationCalculator.LateRejectedCode => EvaluationAggregationCalculator.LateRejectedLabel,
                EvaluationAggregationCalculator.ReplacedByNewerCode => EvaluationAggregationCalculator.ReplacedByNewerLabel,
                EvaluationAggregationCalculator.SourceMissingCode => EvaluationAggregationCalculator.SourceMissingLabel,
                EvaluationAggregationCalculator.MissingNoValidResultCode => EvaluationAggregationCalculator.MissingNoValidResultLabel,
                EvaluationAggregationCalculator.MissingPeerMinimumCode => EvaluationAggregationCalculator.MissingPeerMinimumLabel,
                EvaluationAggregationCalculator.MissingCoverageCode => EvaluationAggregationCalculator.MissingCoverageLabel,
                DisagreementCode => DisagreementLabel,
                OpenAppealCode => OpenAppealLabel,
                NoTotalCode => NoTotalLabel,
                _ => UnknownLabel
            };
        }

        public static IReadOnlyList<string> LabelsFor(IEnumerable<string>? codes)
            => (codes ?? Array.Empty<string>()).Select(LabelFor).ToList();
    }
}
