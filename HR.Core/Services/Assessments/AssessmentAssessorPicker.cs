using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تصمیم‌های انتخاب ارزیاب روی صفحه ثبت، بدون وابستگی به WPF.
    /// </summary>
    public static class AssessmentAssessorPicker
    {
        public const string ChoiceRequiredMessage =
            "ارزیاب را انتخاب کنید یا گزینه بدون ارزیاب را برگزینید.";
        public const string NoAssessorNotice =
            "ارزیابی بدون ارزیاب ثبت می‌شود.";
        public const string OptionsDeniedMessage =
            "فهرست ارزیاب فقط برای مدیر و منابع انسانی است.";
        public const string OptionsSelfDeniedMessage =
            "نمی‌توانید فهرست ارزیاب را برای ارزیابی خودتان ببینید.";
        public const string NoAssessorLabel = "بدون ارزیاب";
        public const string SuggestedSuffix = "پیشنهادی";
        public const string RecordingAuditWarning =
            "نتیجه ذخیره شد، اما ثبت آن در گزارش رمزنگاری‌شده تأیید نشد.";
        public const string SelfAssessmentAuditWarning =
            "خودارزیابی ذخیره شد، اما ثبت آن در گزارش رمزنگاری‌شده تأیید نشد.";
        public const string ChosenAssessorNoLongerEligibleMessage =
            "ارزیاب انتخاب‌شده دیگر واجد شرایط نیست. دوباره انتخاب کنید.";
        public static string SelfEnteredForAnotherNotice { get; } =
            "خودارزیابی برای کارمند دیگر ثبت می‌شود؛ ارزیاب ذخیره نمی‌شود و نتیجه با برچسب «"
            + TalentResultBasis.UnrecordedAssessorLabel
            + "» نشان داده می‌شود.";

        public static bool ShouldShow(
            IEnumerable<string>? roles,
            Guid? selectedEmployeeId,
            Guid? signedInEmployeeId,
            string? evaluationType)
        {
            if (!AssessmentAssessorRules.IsHrOrAdmin(roles))
                return false;
            if (selectedEmployeeId is not Guid employeeId || employeeId == Guid.Empty)
                return false;
            if (signedInEmployeeId is Guid actor && actor == employeeId)
                return false;
            return EvaluationTypes.Normalize(evaluationType) != EvaluationTypes.Self;
        }

        public static bool ShouldApplyOptionsLoad(
            int loadGeneration,
            int latestGeneration,
            Guid? loadEmployeeId,
            Guid? selectedEmployeeId,
            string? loadEvaluationType,
            string? selectedEvaluationType)
            => loadGeneration == latestGeneration
                && loadEmployeeId == selectedEmployeeId
                && EvaluationTypes.Normalize(loadEvaluationType) == EvaluationTypes.Normalize(selectedEvaluationType);

        public static bool ChoiceStillValid(Guid? chosenEmployeeId, bool choseNoAssessor, IReadOnlyCollection<RecordingAssessorOption> options)
        {
            if (choseNoAssessor)
                return options.Any(item => item.IsNoAssessor);
            if (chosenEmployeeId is not Guid id || id == Guid.Empty)
                return false;
            return options.Any(item => item.EmployeeId == id);
        }

        public static string DisplayLabel(RecordingAssessorOption option)
        {
            ArgumentNullException.ThrowIfNull(option);
            if (option.IsNoAssessor)
                return NoAssessorLabel;

            var detail = FirstNonEmpty(option.Department, option.Position);
            var name = string.IsNullOrWhiteSpace(option.FullName) ? "بدون نام" : option.FullName.Trim();
            var label = string.IsNullOrWhiteSpace(detail) ? name : name + " — " + detail;
            return option.IsSuggested ? label + " (" + SuggestedSuffix + ")" : label;
        }

        public static bool MatchesSearch(RecordingAssessorOption option, string? term)
        {
            ArgumentNullException.ThrowIfNull(option);
            var query = term?.Trim() ?? string.Empty;
            if (query.Length == 0)
                return true;
            return Contains(option.FullName, query)
                || Contains(option.Department, query)
                || Contains(option.Position, query)
                || Contains(DisplayLabel(option), query);
        }

        public static IReadOnlyList<RecordingAssessorOption> FilterVisibleOptions(
            IReadOnlyList<RecordingAssessorOption> options,
            string? term,
            bool choiceMade,
            bool choseNoAssessor,
            Guid? chosenEmployeeId)
        {
            ArgumentNullException.ThrowIfNull(options);
            return options
                .Where(item => MatchesSearch(item, term)
                    || IsCurrentChoice(item, choiceMade, choseNoAssessor, chosenEmployeeId))
                .ToList();
        }

        public static RecordingAssessorOption? CurrentChoice(
            IReadOnlyList<RecordingAssessorOption> options,
            bool choiceMade,
            bool choseNoAssessor,
            Guid? chosenEmployeeId)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (!choiceMade)
                return null;
            return options.FirstOrDefault(item =>
                IsCurrentChoice(item, true, choseNoAssessor, chosenEmployeeId));
        }

        private static bool IsCurrentChoice(
            RecordingAssessorOption option,
            bool choiceMade,
            bool choseNoAssessor,
            Guid? chosenEmployeeId)
        {
            if (!choiceMade)
                return false;
            if (choseNoAssessor)
                return option.IsNoAssessor;
            return chosenEmployeeId is Guid id && id != Guid.Empty && option.EmployeeId == id;
        }

        public static string? StartRefusal(bool pickerVisible, bool hasChoice)
            => pickerVisible && !hasChoice ? ChoiceRequiredMessage : null;

        public static string? NoticeForChoice(bool pickerVisible, bool choseNoAssessor, string? existingNotice)
        {
            if (pickerVisible && choseNoAssessor)
                return NoAssessorNotice;
            return existingNotice;
        }

        public static bool IsChosenAssessorRefusal(string? serviceMessage)
            => serviceMessage is AssessmentAssessorRules.ManagerAssessorInvalidMessage
                or AssessmentAssessorRules.PeerAssessorInvalidMessage
                or AssessmentAssessorRules.CannotAssessSelfMessage
                or AssessmentAssessorRules.IneligibleAssessorMessage
                or AssessmentAssessorRules.SelfAssessorInvalidMessage
                or AssessmentAttemptPersistence.MissingEvaluatorMessage
                or ChosenAssessorNoLongerEligibleMessage;

        public static string MessageForChosenAssessorRefusal(bool pickerChosePerson, string serviceMessage)
            => pickerChosePerson && IsChosenAssessorRefusal(serviceMessage)
                ? ChosenAssessorNoLongerEligibleMessage
                : serviceMessage;

        private static bool Contains(string? value, string term)
            => !string.IsNullOrWhiteSpace(value)
                && value.Contains(term, StringComparison.OrdinalIgnoreCase);

        private static string? FirstNonEmpty(string? first, string? second)
        {
            if (!string.IsNullOrWhiteSpace(first) && first != "—")
                return first.Trim();
            if (!string.IsNullOrWhiteSpace(second) && second != "—")
                return second.Trim();
            return null;
        }
    }

    public sealed class RecordingAssessorOption
    {
        public Guid? EmployeeId { get; init; }
        public string FullName { get; init; } = string.Empty;
        public string? Department { get; init; }
        public string? Position { get; init; }
        public bool IsSuggested { get; init; }
        public bool IsNoAssessor { get; init; }
        public string DisplayLabel => AssessmentAssessorPicker.DisplayLabel(this);
    }

    public sealed class AttemptRecordingResult
    {
        public Guid AttemptId { get; init; }
        public string? AuditWarning { get; init; }
    }

    /// <summary>
    /// ورودی ممیزی خودارزیابی که هنوز تأیید نشده است.
    /// اگر فراخواننده تراکنش را در اختیار دارد، این مقدار را پس از commit بخواند و تأیید کند؛ نباید بی‌صدا از دست برود.
    /// </summary>
    public sealed class PendingRecordingAudit
    {
        public Guid AttemptId { get; init; }
        public Guid EmployeeId { get; init; }
        public string EvaluationType { get; init; } = EvaluationTypes.Self;
        public Guid? EvaluatorEmployeeId { get; init; }

        public AssessmentAttempt ToAttempt()
            => new()
            {
                AttemptId = AttemptId,
                EmployeeId = EmployeeId,
                EvaluationType = EvaluationType,
                EvaluatorEmployeeId = EvaluatorEmployeeId
            };
    }
}
