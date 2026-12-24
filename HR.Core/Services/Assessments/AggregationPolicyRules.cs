using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// اعتبارسنجی پیش‌نویس سیاست تجمیع. ماشین‌حساب قواعد مشترک را می‌پذیرد.
    /// انتشار علاوه بر آن قواعد فقط‌انتشار را هم اعمال می‌کند.
    /// </summary>
    public static class AggregationPolicyRules
    {
        public const int CodeMaxLength = 64;
        public const int TitleMaxLength = 200;
        public const int MaxDecimalPlaces = 4;

        public const string MissingCodeMessage = "شناسه سیاست تجمیع الزامی است.";
        public const string CodeTooLongMessage = "شناسه سیاست تجمیع بیش از حد طولانی است.";
        public const string MissingTitleMessage = "عنوان سیاست تجمیع الزامی است.";
        public const string TitleTooLongMessage = "عنوان سیاست تجمیع بیش از حد طولانی است.";
        public const string InvalidScopeMessage = "دامنه نوع ارزیابی باید «همه» باشد.";
        public const string MissingSourcesMessage = "حداقل یک منبع ارزیابی لازم است.";
        public const string BlankSourceTypeMessage = "نوع منبع ارزیابی الزامی است.";
        public const string UnknownSourceTypeMessage = "نوع منبع ارزیابی معتبر نیست.";
        public const string DuplicateSourceMessage = "هر منبع ارزیابی فقط یک بار مجاز است.";
        public const string WeightOutOfRangeMessage = "وزن هر منبع باید بیشتر از صفر و حداکثر ۱۰۰ باشد.";
        public const string WeightDecimalsMessage = "وزن منبع حداکثر چهار رقم اعشار دارد.";
        public const string WeightSumMessage = "جمع وزن منابع باید دقیقاً برابر ۱۰۰ باشد.";
        public const string CoverageOutOfRangeMessage = "حداقل پوشش باید بین ۰ تا ۱۰۰ باشد.";
        public const string CoverageDecimalsMessage = "حداقل پوشش حداکثر چهار رقم اعشار دارد.";
        public const string ThresholdOutOfRangeMessage = "آستانه اختلاف باید خالی یا بین ۰ تا ۱۰۰ باشد.";
        public const string ThresholdDecimalsMessage = "آستانه اختلاف حداکثر چهار رقم اعشار دارد.";
        public const string InvalidMissingSourcePolicyMessage = "سیاست منبع ناقص معتبر نیست.";
        public const string InvalidLateResponsePolicyMessage = "سیاست پاسخ دیرهنگام معتبر نیست.";
        public const string PeerMinCountRequiredMessage = "اگر منبع همتا فهرست شده باشد، حداقل تعداد همتا باید دست‌کم ۱ باشد.";
        public const string PeerMinCountMustBeZeroMessage = "اگر منبع همتا فهرست نشده باشد، حداقل تعداد همتا باید صفر باشد.";
        public const string SkipPublishRefusedMessage =
            "سیاست «رد کردن منبع ناقص» برای نسخه تازه قابل انتشار نیست. از شکست یا توزیع دوباره وزن استفاده کنید.";
        public const string LowPeerCountWarningMessage =
            "با حداقل یک یا دو همتا، کارمند می‌تواند میانگین نمره همتایان را از نمره کل و بقیه نمره‌های خودش حساب کند. برای انتشار این نسخه باید این هشدار را تأیید کنید.";

        public static AggregationPolicyDraft Normalize(AggregationPolicyDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            var sources = draft.Sources ?? Array.Empty<AggregationPolicySourceWeightDraft>();
            return new AggregationPolicyDraft
            {
                Code = TrimOrEmpty(draft.Code),
                Title = TrimOrEmpty(draft.Title),
                EvaluationTypeScope = TrimOrEmpty(draft.EvaluationTypeScope),
                MinPeerCount = draft.MinPeerCount,
                MinCoveragePercent = draft.MinCoveragePercent,
                MissingSourcePolicy = TrimOrEmpty(draft.MissingSourcePolicy),
                LateResponsePolicy = TrimOrEmpty(draft.LateResponsePolicy),
                DisagreementThreshold = draft.DisagreementThreshold,
                ConfirmLowPeerCount = draft.ConfirmLowPeerCount,
                Sources = sources.Select(item => new AggregationPolicySourceWeightDraft
                {
                    EvaluationType = item == null ? string.Empty : TrimOrEmpty(item.EvaluationType),
                    WeightPercent = item?.WeightPercent ?? 0m
                }).ToList()
            };
        }

        public static void Validate(AggregationPolicyDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            var prepared = Normalize(draft);

            if (prepared.Code.Length == 0)
                throw new InvalidOperationException(MissingCodeMessage);
            if (prepared.Code.Length > CodeMaxLength)
                throw new InvalidOperationException(CodeTooLongMessage);
            if (prepared.Title.Length == 0)
                throw new InvalidOperationException(MissingTitleMessage);
            if (prepared.Title.Length > TitleMaxLength)
                throw new InvalidOperationException(TitleTooLongMessage);
            if (!string.Equals(prepared.EvaluationTypeScope, AggregationPolicyScopes.All, StringComparison.Ordinal))
                throw new InvalidOperationException(InvalidScopeMessage);
            if (prepared.Sources.Count == 0)
                throw new InvalidOperationException(MissingSourcesMessage);

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            decimal weightSum = 0m;
            var hasPeer = false;
            foreach (var source in prepared.Sources)
            {
                if (source.EvaluationType.Length == 0)
                    throw new InvalidOperationException(BlankSourceTypeMessage);
                if (!TryCanonicalSourceType(source.EvaluationType, out var canonical))
                    throw new InvalidOperationException(UnknownSourceTypeMessage);
                if (!seen.Add(canonical))
                    throw new InvalidOperationException(DuplicateSourceMessage);
                if (source.WeightPercent <= 0m || source.WeightPercent > 100m)
                    throw new InvalidOperationException(WeightOutOfRangeMessage);
                if (HasMoreThanMaxDecimals(source.WeightPercent))
                    throw new InvalidOperationException(WeightDecimalsMessage);
                weightSum += source.WeightPercent;
                if (canonical == EvaluationTypes.Peer)
                    hasPeer = true;
            }

            if (weightSum != 100m)
                throw new InvalidOperationException(WeightSumMessage);
            if (prepared.MinCoveragePercent < 0m || prepared.MinCoveragePercent > 100m)
                throw new InvalidOperationException(CoverageOutOfRangeMessage);
            if (HasMoreThanMaxDecimals(prepared.MinCoveragePercent))
                throw new InvalidOperationException(CoverageDecimalsMessage);
            if (prepared.DisagreementThreshold is decimal threshold)
            {
                if (threshold < 0m || threshold > 100m)
                    throw new InvalidOperationException(ThresholdOutOfRangeMessage);
                if (HasMoreThanMaxDecimals(threshold))
                    throw new InvalidOperationException(ThresholdDecimalsMessage);
            }

            if (!IsDefinedMissingSourcePolicy(prepared.MissingSourcePolicy))
                throw new InvalidOperationException(InvalidMissingSourcePolicyMessage);
            if (!IsDefinedLateResponsePolicy(prepared.LateResponsePolicy))
                throw new InvalidOperationException(InvalidLateResponsePolicyMessage);

            if (hasPeer)
            {
                if (prepared.MinPeerCount < 1)
                    throw new InvalidOperationException(PeerMinCountRequiredMessage);
            }
            else if (prepared.MinPeerCount != 0)
            {
                throw new InvalidOperationException(PeerMinCountMustBeZeroMessage);
            }
        }

        /// <summary>
        /// قواعد فقط انتشار. ماشین‌حساب همچنان نسخه‌های ذخیره‌شده با <c>Skip</c> را می‌پذیرد.
        /// </summary>
        public static void ValidateForPublish(AggregationPolicyDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            Validate(draft);
            var prepared = Normalize(draft);
            if (string.Equals(prepared.MissingSourcePolicy, AggregationMissingSourcePolicies.Skip, StringComparison.Ordinal))
                throw new InvalidOperationException(SkipPublishRefusedMessage);

            if (ListsPeer(prepared) && prepared.MinPeerCount is 1 or 2 && !draft.ConfirmLowPeerCount)
                throw new LowPeerCountConfirmationRequiredException(LowPeerCountWarningMessage);
        }

        public static bool ListsPeer(AggregationPolicyDraft draft)
        {
            ArgumentNullException.ThrowIfNull(draft);
            foreach (var source in draft.Sources ?? Array.Empty<AggregationPolicySourceWeightDraft>())
            {
                if (source != null && TryCanonicalSourceType(source.EvaluationType, out var canonical)
                    && canonical == EvaluationTypes.Peer)
                {
                    return true;
                }
            }

            return false;
        }

        public static string NormalizeCode(string? code)
        {
            var trimmed = TrimOrEmpty(code);
            return trimmed.Length == 0 ? string.Empty : trimmed.ToUpperInvariant();
        }

        public static AggregationPolicyDraft ToDraft(AggregationPolicyVersionRecord version)
        {
            ArgumentNullException.ThrowIfNull(version);
            return new AggregationPolicyDraft
            {
                Code = version.Code,
                Title = version.Title,
                EvaluationTypeScope = version.EvaluationTypeScope,
                MinPeerCount = version.MinPeerCount,
                MinCoveragePercent = version.MinCoveragePercent,
                MissingSourcePolicy = version.MissingSourcePolicy,
                LateResponsePolicy = version.LateResponsePolicy,
                DisagreementThreshold = version.DisagreementThreshold,
                Sources = (version.Sources ?? Array.Empty<AggregationPolicySourceWeightRecord>())
                    .Select(item => new AggregationPolicySourceWeightDraft
                    {
                        EvaluationType = item.EvaluationType,
                        WeightPercent = item.WeightPercent
                    })
                    .ToList()
            };
        }

        public static bool TryCanonicalSourceType(string? raw, out string canonical)
        {
            canonical = string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
                return false;
            var trimmed = raw.Trim();
            foreach (var item in EvaluationTypes.All)
            {
                if (string.Equals(item, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    canonical = item;
                    return true;
                }
            }

            return false;
        }

        public static bool HasMoreThanMaxDecimals(decimal value)
            => value != decimal.Round(value, MaxDecimalPlaces, MidpointRounding.AwayFromZero);

        private static bool IsDefinedMissingSourcePolicy(string value)
            => value is AggregationMissingSourcePolicies.Fail
                or AggregationMissingSourcePolicies.Skip
                or AggregationMissingSourcePolicies.Redistribute;

        private static bool IsDefinedLateResponsePolicy(string value)
            => value is AggregationLateResponsePolicies.Reject
                or AggregationLateResponsePolicies.AcceptUntilClose;

        private static string TrimOrEmpty(string? value)
            => string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
    }
}
