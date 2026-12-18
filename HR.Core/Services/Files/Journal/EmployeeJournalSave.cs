namespace HR.Services.Files;

internal static class EmployeeJournalSave
{
    public const string SavedButFileInactive = "رکورد ذخیره شد و فایل جدید هنوز فعال نیست.";

    public static async Task RunAsync(
        Func<Task> primaryCommit,
        Func<Task<JournalPassResult>>? onePass,
        bool requireActiveFiles)
    {
        await primaryCommit();
        if (onePass == null)
            return;

        var result = await onePass();
        if (requireActiveFiles && !result.FilesActive)
            throw new InvalidOperationException(SavedButFileInactive);
    }
}
