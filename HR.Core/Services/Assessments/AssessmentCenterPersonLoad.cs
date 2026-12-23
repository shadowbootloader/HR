namespace HR.Services.Assessments
{
    /// <summary>
    /// تصمیم بارگذاری آزمون یک نفر، بدون وابستگی به WPF.
    /// نتیجه یا خطای بار قبلی فقط وقتی اعمال می‌شود که هنوز همان نفر انتخاب شده باشد.
    /// </summary>
    public static class AssessmentCenterPersonLoad
    {
        public static bool ShouldApply(
            int loadGeneration,
            int latestGeneration,
            Guid? loadEmployeeId,
            Guid? selectedEmployeeId)
            => loadGeneration == latestGeneration && loadEmployeeId == selectedEmployeeId;
    }
}
