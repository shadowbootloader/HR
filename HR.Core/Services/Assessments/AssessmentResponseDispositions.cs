namespace HR.Services.Assessments
{
    /// <summary>
    /// واژگان وضعیت پاسخ تلاش ارزیابی. مقدار خالی یعنی نتیجه تکمیل‌شده.
    /// هر مقدار غیرخالی دیگر، از جمله رشته خالی، نتیجه تکمیل‌شده نیست.
    /// </summary>
    public static class AssessmentResponseDispositions
    {
        public const string Missing = "Missing";
        public const string NoResponse = "NoResponse";
        public const string NotObservable = "NotObservable";
        public const string Declined = "Declined";

        public const string MissingLabel = "پاسخی دریافت نشده";
        public const string NoResponseLabel = "بدون پاسخ";
        public const string NotObservableLabel = "قابل مشاهده نبود";
        public const string DeclinedLabel = "از پاسخ خودداری شد";
        public const string UnknownLabel = "وضعیت پاسخ نامشخص";

        public const string NonResponseAttemptStatus = "NoResponse";

        public static readonly string[] All = { Missing, NoResponse, NotObservable, Declined };

        public static bool IsCompletedResult(string? stored)
            => stored == null;

        public static bool IsDefined(string? stored)
            => stored is Missing or NoResponse or NotObservable or Declined;

        public static bool IsNonResponse(string? stored)
            => stored != null;

        /// <summary>
        /// مقدار ذخیره‌شده را می‌خواند. <c>null</c> یعنی نتیجه تکمیل‌شده.
        /// مقدار تعریف‌شده همان ثابت است. هر مقدار دیگر، از جمله خالی، نامعتبر است.
        /// </summary>
        public static AssessmentResponseDispositionParse Parse(string? stored)
        {
            if (stored == null)
                return AssessmentResponseDispositionParse.Completed;
            if (IsDefined(stored))
                return AssessmentResponseDispositionParse.Known(stored);
            return AssessmentResponseDispositionParse.Unknown;
        }

        public static string RequireDefined(string? stored)
        {
            if (!IsDefined(stored))
                throw new InvalidOperationException(InvalidDispositionMessage);
            return stored!;
        }

        public static string Label(string? stored)
        {
            var parsed = Parse(stored);
            if (parsed.IsCompleted)
                return string.Empty;
            if (!parsed.IsKnown)
                return UnknownLabel;
            return parsed.Value switch
            {
                Missing => MissingLabel,
                NoResponse => NoResponseLabel,
                NotObservable => NotObservableLabel,
                Declined => DeclinedLabel,
                _ => UnknownLabel
            };
        }

        public const string InvalidDispositionMessage = "وضعیت پاسخ معتبر نیست.";
    }

    public readonly struct AssessmentResponseDispositionParse
    {
        private AssessmentResponseDispositionParse(bool isCompleted, bool isKnown, string? value)
        {
            IsCompleted = isCompleted;
            IsKnown = isKnown;
            Value = value;
        }

        public static AssessmentResponseDispositionParse Completed { get; } = new(true, true, null);
        public static AssessmentResponseDispositionParse Unknown { get; } = new(false, false, null);

        public static AssessmentResponseDispositionParse Known(string value) => new(false, true, value);

        public bool IsCompleted { get; }
        public bool IsKnown { get; }
        public string? Value { get; }
    }
}
