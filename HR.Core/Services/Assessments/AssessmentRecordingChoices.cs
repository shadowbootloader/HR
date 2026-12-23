using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// تصمیم‌های انتخاب چرخه و نوع ارزیاب، بدون وابستگی به WPF.
    /// </summary>
    public static class AssessmentRecordingChoices
    {
        public static string DefaultEvaluationType(Guid? selectedEmployeeId, Guid? signedInEmployeeId)
            => selectedEmployeeId != null
                && signedInEmployeeId != null
                && selectedEmployeeId == signedInEmployeeId
                ? EvaluationTypes.Self
                : EvaluationTypes.Manager;

        public static bool ShouldApplyLoad(
            int loadGeneration,
            int latestGeneration,
            Guid? loadEmployeeId,
            Guid? selectedEmployeeId)
            => loadGeneration == latestGeneration && loadEmployeeId == selectedEmployeeId;

        public static Guid? CycleToRestore(Guid? currentCycleId, IReadOnlyCollection<Guid> openCycleIds)
            => currentCycleId is Guid id && openCycleIds.Contains(id) ? id : null;

        public static bool ShouldShowCycleHint(int openCycleCount, Guid? selectedCycleId)
            => openCycleCount > 0 && selectedCycleId == null;
    }
}
