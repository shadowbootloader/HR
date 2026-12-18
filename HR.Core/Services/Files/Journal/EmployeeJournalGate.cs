using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Files;

internal enum EmployeeJournalKind
{
    Legacy,
    Journal,
    Blocked
}

internal readonly record struct EmployeeJournalDecision(EmployeeJournalKind Kind, Guid? OpenGroupId)
{
    public static EmployeeJournalDecision Legacy { get; } = new(EmployeeJournalKind.Legacy, null);
}

internal static class EmployeeJournalGate
{
    public const string OpenGroupMessage =
        "یک عملیات فایل برای این شخص هنوز باز است. این ذخیره اعمال نشد و پس از پایان عملیات باز می‌توان آن را دوباره انجام داد.";

    public static EmployeeJournalDecision Decide(int? schemaVersion, bool? featureEnabled, Guid? openGroupId)
    {
        if (schemaVersion.HasValue)
            DocumentStorageSchema.RequireSupportedVersion(schemaVersion);

        if (openGroupId.HasValue)
            return new EmployeeJournalDecision(EmployeeJournalKind.Blocked, openGroupId);

        if (featureEnabled == true)
            return new EmployeeJournalDecision(EmployeeJournalKind.Journal, null);

        return EmployeeJournalDecision.Legacy;
    }

    public static async Task<EmployeeJournalDecision> DecideAsync(
        PersonnelDbContext db,
        Guid employeeId,
        CancellationToken cancellationToken = default)
    {
        var control = await db.DocumentStorageControls.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == 1, cancellationToken);
        var ownerId = employeeId.ToString("N");
        var openGroupId = await db.DocumentOperationGroups.AsNoTracking()
            .Where(group => group.Open
                && group.OwnerKind == DocumentOperationOwnerKind.Employee
                && group.OwnerId == ownerId)
            .Select(group => (Guid?)group.GroupId)
            .FirstOrDefaultAsync(cancellationToken);

        return Decide(control?.SchemaVersion, control?.FeatureEnabled, openGroupId);
    }
}
