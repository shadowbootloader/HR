using HR.Data.Entities;

namespace HR.Services.Assessments
{
    public static class AggregationPolicyScopes
    {
        public const string All = "All";
    }

    /// <summary>
    /// پیش‌نویس انتشار یک نسخه سیاست تجمیع. نسخه منتشرشده ویرایش نمی‌شود.
    /// </summary>
    public sealed class AggregationPolicyDraft
    {
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string EvaluationTypeScope { get; set; } = AggregationPolicyScopes.All;
        public int MinPeerCount { get; set; }
        public decimal MinCoveragePercent { get; set; }
        public string MissingSourcePolicy { get; set; } = string.Empty;
        public string LateResponsePolicy { get; set; } = string.Empty;
        public decimal? DisagreementThreshold { get; set; }
        public IReadOnlyList<AggregationPolicySourceWeightDraft> Sources { get; set; }
            = Array.Empty<AggregationPolicySourceWeightDraft>();

        /// <summary>
        /// تأیید صریح انتشار با حداقل همتای ۱ یا ۲. پیش‌فرض نادرست است.
        /// سیاست بدون منبع همتا به این تأیید نیاز ندارد.
        /// </summary>
        public bool ConfirmLowPeerCount { get; set; }

        /// <summary>
        /// پیش‌نویس شروع توصیه‌شده: خود ۲۰، مدیر ۵۰، همتا ۳۰، شکست در منبع ناقص،
        /// رد پاسخ دیرهنگام، حداقل سه همتا، پوشش صفر، بدون آستانه اختلاف.
        /// هیچ مسیری این پیش‌نویس را خودکار منتشر نمی‌کند.
        /// </summary>
        public static AggregationPolicyDraft CreateStartingDraft(string code, string title)
            => new()
            {
                Code = code ?? string.Empty,
                Title = title ?? string.Empty,
                EvaluationTypeScope = AggregationPolicyScopes.All,
                MinPeerCount = 3,
                MinCoveragePercent = 0m,
                MissingSourcePolicy = AggregationMissingSourcePolicies.Fail,
                LateResponsePolicy = AggregationLateResponsePolicies.Reject,
                DisagreementThreshold = null,
                Sources = new[]
                {
                    new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Self, WeightPercent = 20m },
                    new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Manager, WeightPercent = 50m },
                    new AggregationPolicySourceWeightDraft { EvaluationType = EvaluationTypes.Peer, WeightPercent = 30m }
                }
            };
    }

    public sealed class AggregationPolicySourceWeightDraft
    {
        public string EvaluationType { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
    }

    /// <summary>
    /// انتشار با حداقل همتای ۱ یا ۲ بدون تأیید صریح رد می‌شود.
    /// صفحه منابع انسانی همین متن را نشان می‌دهد و با تأیید دوباره می‌فرستد.
    /// </summary>
    public sealed class LowPeerCountConfirmationRequiredException : InvalidOperationException
    {
        public LowPeerCountConfirmationRequiredException(string message)
            : base(message)
        {
        }
    }

    public sealed class AggregationPolicyVersionRecord
    {
        public Guid PolicyId { get; set; }
        public Guid VersionId { get; set; }
        public string Code { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public bool IsActive { get; set; }
        public int VersionNumber { get; set; }
        public string EvaluationTypeScope { get; set; } = AggregationPolicyScopes.All;
        public int MinPeerCount { get; set; }
        public decimal MinCoveragePercent { get; set; }
        public string MissingSourcePolicy { get; set; } = string.Empty;
        public string LateResponsePolicy { get; set; } = string.Empty;
        public decimal? DisagreementThreshold { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? PublishedBy { get; set; }
        public bool IsImmutable { get; set; }
        public IReadOnlyList<AggregationPolicySourceWeightRecord> Sources { get; set; }
            = Array.Empty<AggregationPolicySourceWeightRecord>();
    }

    public sealed class AggregationPolicySourceWeightRecord
    {
        public Guid Id { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
    }
}
