namespace HR.Services.Files;

internal static class EmployeeJournalSave
{
    public const string SavedButFileInactive = "رکورد ذخیره شد و فایل جدید هنوز فعال نیست.";

    public const string SavedButDeletionPending =
        "رکورد ذخیره شد و ارجاع فایل جدید فعال است، اما این شخص تا پایان حذف در انتظار مسدود می‌ماند.";

    public const string SavedButDeletePending =
        "رکورد ذخیره شد، اما حذف فایل در انتظار است و این شخص تا پایان آن مسدود می‌ماند.";

    public static async Task RunAsync(
        Func<Task> primaryCommit,
        Func<Task<JournalPassResult>>? onePass,
        bool requireActiveFiles)
    {
        await primaryCommit();
        if (onePass == null)
            return;

        ThrowIfIncomplete(await onePass(), requireActiveFiles);
    }

    public static void ThrowIfIncomplete(JournalPassResult result, bool requireActiveFiles)
    {
        if (result.DeletionPending && result.ReferenceActive)
            throw new InvalidOperationException(SavedButDeletionPending);
        if (requireActiveFiles && !result.FilesActive)
            throw new InvalidOperationException(SavedButFileInactive);
        if (result.DeletionPending)
            throw new InvalidOperationException(SavedButDeletePending);
    }
}
