using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تصمیم‌های نمایش و ثبت بدون پاسخ روی مرکز آزمون، بدون وابستگی به WPF.
    /// </summary>
    public static class AssessmentNonResponseUi
    {
        public const string SuccessMessage = "ثبت شد.";
        public const string UnknownEvaluationTypeLabel = "نوع ارزیابی نامشخص";
        public const string SelfLabel = "خودارزیابی";
        public const string ManagerLabel = "ارزیابی مدیر";
        public const string PeerLabel = "ارزیابی همتا";
        public const string ThreeSixtyLabel = "۳۶۰ درجه";
        public const string TechnicalExamLabel = "آزمون تخصصی";

        public static string EvaluationTypeLabel(string? evaluationType)
        {
            var type = evaluationType?.Trim() ?? string.Empty;
            if (string.Equals(type, EvaluationTypes.Self, StringComparison.OrdinalIgnoreCase))
                return SelfLabel;
            if (string.Equals(type, EvaluationTypes.Manager, StringComparison.OrdinalIgnoreCase))
                return ManagerLabel;
            if (string.Equals(type, EvaluationTypes.Peer, StringComparison.OrdinalIgnoreCase))
                return PeerLabel;
            if (string.Equals(type, EvaluationTypes.ThreeSixty, StringComparison.OrdinalIgnoreCase))
                return ThreeSixtyLabel;
            if (string.Equals(type, EvaluationTypes.TechnicalExam, StringComparison.OrdinalIgnoreCase))
                return TechnicalExamLabel;
            return UnknownEvaluationTypeLabel;
        }

        public static string FormatListRow(string title, string dispositionLabel, DateTime recordedAt, string? evaluationType)
            => title + " · " + EvaluationTypeLabel(evaluationType) + " · " + dispositionLabel + " · " + recordedAt.ToString("yyyy/MM/dd");

        public static string ConfirmMessage(string dispositionLabel, string assessmentTitle, string? notice)
        {
            var text = "ثبت «" + dispositionLabel + "» برای آزمون «" + assessmentTitle + "» انجام شود؟";
            if (!string.IsNullOrWhiteSpace(notice))
                text += "\n" + notice.Trim();
            return text;
        }

        public static Guid? ChosenEvaluator(bool pickerVisible, bool choseNoAssessor, Guid? chosenAssessorId, Guid? preparedEvaluator)
        {
            if (!pickerVisible)
                return preparedEvaluator;
            return choseNoAssessor ? null : chosenAssessorId;
        }

        public static bool ShouldRefreshAfterSave(Guid savedEmployeeId, Guid? selectedEmployeeId)
            => selectedEmployeeId == savedEmployeeId;
    }
}
