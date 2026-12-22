using System.Text.Json;
using HR.Data.Entities;

namespace HR.Services.Files;

internal sealed class EmployeeJournalPlan
{
    public DocumentOperationGroup? Group { get; init; }
    public bool RequiresActiveFile { get; init; }
    public IReadOnlyList<Guid> RemovePersonFileIds { get; init; } = Array.Empty<Guid>();
    public IReadOnlyList<PersonFile> InsertPersonFiles { get; init; } = Array.Empty<PersonFile>();
}

/// <summary>
/// Builds the primary-commit journal. Staged addresses are removed from the rows that will be saved.
/// A new PersonFile is not inserted until the reference transaction.
/// </summary>
internal static class EmployeeJournalPlanner
{
    public static EmployeeJournalPlan PlanCreate(Employee employee, FileStorageService storage, string idempotencyKey)
    {
        EnsureCertificateOwnerIds(employee);
        var items = new List<DocumentOperationItem>();
        var kept = new List<PersonFile>();
        foreach (var file in employee.PersonFiles.ToList())
        {
            if (IsBlank(file.FileAddress))
                continue;
            if (JournalPaths.IsStaged(file.FileAddress))
            {
                items.Add(CreatePromoteItem(employee, storage, file, targetPersonFileId: null, pendingDeletePath: null));
                continue;
            }

            JournalPaths.RejectStagedAddress(file.FileAddress);
            if (file.PersonFileId == Guid.Empty)
                file.PersonFileId = Guid.NewGuid();
            file.EmployeeId = employee.EmployeeId;
            kept.Add(file);
        }

        employee.PersonFiles.Clear();
        foreach (var file in kept)
            employee.PersonFiles.Add(file);

        return Finish(employee.EmployeeId, idempotencyKey, items, Array.Empty<Guid>(), Array.Empty<PersonFile>());
    }

    public static EmployeeJournalPlan PlanUpdate(
        Guid employeeId,
        IReadOnlyList<PersonFile> existingFiles,
        Employee incoming,
        FileStorageService storage,
        string idempotencyKey)
    {
        EnsureCertificateOwnerIds(incoming);
        var incomingFiles = incoming.PersonFiles?.ToList() ?? new List<PersonFile>();
        var usedExisting = new HashSet<Guid>();
        var staged = new List<PersonFile>();
        var inserts = new List<PersonFile>();

        foreach (var file in incomingFiles)
        {
            if (IsBlank(file.FileAddress))
                continue;
            if (JournalPaths.IsStaged(file.FileAddress))
            {
                staged.Add(file);
                continue;
            }

            JournalPaths.RejectStagedAddress(file.FileAddress);
            var match = existingFiles.FirstOrDefault(current =>
                !usedExisting.Contains(current.PersonFileId)
                && SamePath(current.FileAddress, file.FileAddress));
            if (match != null)
            {
                usedExisting.Add(match.PersonFileId);
                continue;
            }

            if (file.PersonFileId == Guid.Empty)
                file.PersonFileId = Guid.NewGuid();
            file.EmployeeId = employeeId;
            inserts.Add(file);
        }

        var unpaired = existingFiles.Where(file => !usedExisting.Contains(file.PersonFileId)).ToList();
        var items = new List<DocumentOperationItem>();
        foreach (var stage in staged)
        {
            var pair = unpaired.FirstOrDefault(file => file.FileTypeId == stage.FileTypeId);
            if (pair != null)
            {
                unpaired.Remove(pair);
                usedExisting.Add(pair.PersonFileId);
                items.Add(CreatePromoteItem(incoming, storage, stage, pair.PersonFileId, pair.FileAddress));
                continue;
            }

            items.Add(CreatePromoteItem(incoming, storage, stage, targetPersonFileId: null, pendingDeletePath: null));
        }

        foreach (var omitted in unpaired)
        {
            if (IsBlank(omitted.FileAddress))
                continue;
            items.Add(CreatePhysicalDeleteItem(omitted));
        }

        // The PersonFile row and its bytes stay until a later phase completes the delete item.
        // The omission is journaled here so the primary commit cannot drop it silently.
        return Finish(employeeId, idempotencyKey, items, Array.Empty<Guid>(), inserts);
    }

    private static DocumentOperationItem CreatePhysicalDeleteItem(PersonFile existing)
    {
        if (JournalPaths.IsStaged(existing.FileAddress))
            throw new InvalidOperationException("An omitted file still has a staged address. The save was not applied.");

        var normalized = JournalPaths.Normalize(existing.FileAddress);
        if (normalized.Length is < 1 or > 500)
            throw new InvalidOperationException("Omitted file address cannot be journaled. The save was not applied.");

        var pending = JournalPaths.TryCanonicalize(existing.FileAddress, out var canonical)
            ? canonical
            : normalized;
        if (existing.PersonFileId == Guid.Empty)
            existing.PersonFileId = Guid.NewGuid();

        return new DocumentOperationItem
        {
            ItemId = Guid.NewGuid(),
            Kind = DocumentOperationKind.PhysicalDelete,
            State = DocumentOperationState.DeletionCommitted,
            Slot = JournalSlots.ForPersonFile(existing.PersonFileId, null, null),
            PendingDeletePath = pending,
            CreatedAt = DateTime.UtcNow
        };
    }

    private static EmployeeJournalPlan Finish(
        Guid employeeId,
        string idempotencyKey,
        List<DocumentOperationItem> items,
        IReadOnlyList<Guid> removals,
        IReadOnlyList<PersonFile> inserts)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
            throw new InvalidOperationException("Journal idempotency key must be 1 to 128 characters.");

        DocumentOperationGroup? group = null;
        if (items.Count > 0)
        {
            group = new DocumentOperationGroup
            {
                GroupId = Guid.NewGuid(),
                IdempotencyKey = idempotencyKey,
                OwnerKind = DocumentOperationOwnerKind.Employee,
                OwnerId = employeeId.ToString("N"),
                Open = true,
                LeaseVersion = 0,
                CreatedAt = DateTime.UtcNow
            };
            foreach (var item in items)
            {
                item.GroupId = group.GroupId;
                item.Group = group;
                group.Items.Add(item);
            }
        }

        return new EmployeeJournalPlan
        {
            Group = group,
            RequiresActiveFile = items.Any(item => item.Kind == DocumentOperationKind.Promote),
            RemovePersonFileIds = removals,
            InsertPersonFiles = inserts
        };
    }

    private static DocumentOperationItem CreatePromoteItem(
        Employee employee,
        FileStorageService storage,
        PersonFile staged,
        Guid? targetPersonFileId,
        string? pendingDeletePath)
    {
        var sourceRelative = JournalPaths.Normalize(staged.FileAddress);
        if (sourceRelative.Length > 500)
            throw new InvalidOperationException("Staged path is longer than 500 characters.");

        var sourceFull = storage.FullPath(sourceRelative);
        if (!File.Exists(sourceFull))
            throw new InvalidOperationException("Staged file is missing. The save was not applied.");

        var described = Describe(sourceFull, sourceRelative);
        var personFileId = targetPersonFileId ?? (staged.PersonFileId == Guid.Empty ? Guid.NewGuid() : staged.PersonFileId);
        var itemId = Guid.NewGuid();
        var extension = Path.GetExtension(sourceFull);
        extension = FoldExtension(extension);
        var finalPath = $"employees/{employee.EmployeeId:N}/{itemId:N}{extension}";
        if (!JournalPaths.TryCanonicalize(finalPath, out var canonical))
            throw new InvalidOperationException("Allocated final path is not canonical.");

        var linkedId = staged.PersonFileId == Guid.Empty ? personFileId : staged.PersonFileId;
        CaptureAndClearCertificate(employee, linkedId, out var kind, out var certificateOwner);

        return new DocumentOperationItem
        {
            ItemId = itemId,
            Kind = DocumentOperationKind.Promote,
            State = DocumentOperationState.AwaitingPromotion,
            Slot = JournalSlots.ForPersonFile(personFileId, kind, certificateOwner),
            StagedRelativePath = sourceRelative,
            FinalRelativePath = canonical,
            PendingDeletePath = string.IsNullOrWhiteSpace(pendingDeletePath) ? null : JournalPaths.Normalize(pendingDeletePath),
            ContentHash = described.Sha256,
            PreallocatedPersonFileId = targetPersonFileId.HasValue ? null : personFileId,
            FileTypeId = staged.FileTypeId,
            OriginalFileName = described.OriginalFileName,
            SizeBytes = described.SizeBytes,
            CreatedAt = DateTime.UtcNow
        };
    }

    private static void CaptureAndClearCertificate(Employee employee, Guid personFileId, out char? kind, out Guid? ownerId)
    {
        char? foundKind = null;
        Guid? foundOwner = null;
        var found = 0;

        foreach (var education in employee.Educations ?? Array.Empty<Education>())
        {
            if (education.CertificateFileId != personFileId)
                continue;
            found++;
            foundKind = 'e';
            foundOwner = education.EducationId;
            education.CertificateFileId = null;
        }
        foreach (var course in employee.Courses ?? Array.Empty<Course>())
        {
            if (course.CertificateFileId != personFileId)
                continue;
            found++;
            foundKind = 'c';
            foundOwner = course.CourseId;
            course.CertificateFileId = null;
        }
        foreach (var language in employee.Languages ?? Array.Empty<EmployeeLanguage>())
        {
            if (language.CertificateFileId != personFileId)
                continue;
            found++;
            foundKind = 'l';
            foundOwner = language.EmployeeLanguageId;
            language.CertificateFileId = null;
        }
        foreach (var software in employee.Softwares ?? Array.Empty<EmployeeSoftware>())
        {
            if (software.CertificateFileId != personFileId)
                continue;
            found++;
            foundKind = 's';
            foundOwner = software.EmployeeSoftwareId;
            software.CertificateFileId = null;
        }

        if (found > 1)
            throw new InvalidOperationException("One staged file is linked to more than one certificate.");
        kind = foundKind;
        ownerId = foundOwner;
    }

    private static void EnsureCertificateOwnerIds(Employee employee)
    {
        foreach (var education in employee.Educations ?? Array.Empty<Education>())
        {
            if (education.EducationId == Guid.Empty)
                education.EducationId = Guid.NewGuid();
        }
        foreach (var course in employee.Courses ?? Array.Empty<Course>())
        {
            if (course.CourseId == Guid.Empty)
                course.CourseId = Guid.NewGuid();
        }
        foreach (var language in employee.Languages ?? Array.Empty<EmployeeLanguage>())
        {
            if (language.EmployeeLanguageId == Guid.Empty)
                language.EmployeeLanguageId = Guid.NewGuid();
        }
        foreach (var software in employee.Softwares ?? Array.Empty<EmployeeSoftware>())
        {
            if (software.EmployeeSoftwareId == Guid.Empty)
                software.EmployeeSoftwareId = Guid.NewGuid();
        }
    }

    private static StoredDescription Describe(string fullPath, string relative)
    {
        var metaPath = fullPath + ".meta.json";
        string? original = null;
        if (File.Exists(metaPath))
        {
            try
            {
                var meta = JsonSerializer.Deserialize<MetaName>(File.ReadAllText(metaPath));
                original = meta?.OriginalFileName;
            }
            catch (JsonException)
            {
                original = null;
            }
        }

        original ??= Path.GetFileName(relative);
        return new StoredDescription(
            original,
            FileStorageService.ComputeHash(fullPath),
            new FileInfo(fullPath).Length);
    }

    private static string FoldExtension(string extension)
    {
        if (string.IsNullOrEmpty(extension))
            return string.Empty;
        var chars = extension.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= 'A' and <= 'Z')
                chars[i] = (char)(chars[i] + 32);
        }
        return new string(chars);
    }

    private static bool IsBlank(string? path)
        => string.IsNullOrWhiteSpace(path) || path.Trim() == "—";

    private static bool SamePath(string? left, string? right)
        => string.Equals(JournalPaths.Normalize(left ?? string.Empty), JournalPaths.Normalize(right ?? string.Empty), StringComparison.OrdinalIgnoreCase);

    private readonly record struct StoredDescription(string OriginalFileName, string Sha256, long SizeBytes);

    private sealed class MetaName
    {
        public string OriginalFileName { get; set; } = string.Empty;
    }
}
