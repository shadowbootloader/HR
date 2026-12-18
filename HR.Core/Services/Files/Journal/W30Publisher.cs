using System.Security.Cryptography;
using System.Text.Json;

namespace HR.Services.Files;

internal enum W30PublishStatus
{
    Published,
    AlreadyMatched,
    NeedsManualAttention,
    RetryableFailure
}

internal sealed record W30PublishResult(W30PublishStatus Status, string? Error);

internal sealed class W30PublishRequest
{
    public required FileStorageService Storage { get; init; }
    public required Guid ItemId { get; init; }
    public required long LeaseVersion { get; init; }
    public required string FinalRelativePath { get; init; }
    public string? SourceRelativePath { get; init; }
    public required string ContentHash { get; init; }
    public required string OriginalFileName { get; init; }
    public required string ContentType { get; init; }
    public required long SizeBytes { get; init; }
}

internal interface IW30Publisher
{
    W30PublishResult Publish(W30PublishRequest request);
}

/// <summary>
/// W30 publication: same-directory attempt file, flush, hash, and a no-overwrite rename.
/// This phase does not delete a committed file, a staged source, or a final path.
/// </summary>
internal sealed class W30Publisher : IW30Publisher
{
    public W30PublishResult Publish(W30PublishRequest request)
    {
        if (!JournalPaths.TryCanonicalize(request.FinalRelativePath, out var canonical))
            return Attention("FinalRelativePath is not a v1 canonical path.");
        if (JournalPaths.IsStaged(canonical))
            return Attention("FinalRelativePath must not be a staged path.");

        var finalFull = request.Storage.FullPath(canonical);
        if (string.IsNullOrWhiteSpace(finalFull))
            return Failure("Final path could not be resolved under the store root.");

        var directory = Path.GetDirectoryName(finalFull);
        if (string.IsNullOrWhiteSpace(directory))
            return Failure("Final path has no directory.");

        Directory.CreateDirectory(directory);
        CleanupOlderAttempts(directory, request.ItemId, request.LeaseVersion);

        if (File.Exists(finalFull))
            return FinishExisting(request, finalFull, canonical);

        var attemptName = AttemptFileName(request.ItemId, request.LeaseVersion);
        var attemptFull = Path.Combine(directory, attemptName);
        if (string.Equals(Path.GetFullPath(attemptFull), Path.GetFullPath(finalFull), StringComparison.OrdinalIgnoreCase))
            return Attention("Attempt file name collided with the final path.");

        var source = ResolveSource(request.Storage, request.SourceRelativePath);
        try
        {
            if (!PrepareAttempt(attemptFull, source, request))
                return Failure("Attempt file is open in another handle.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }

        string attemptHash;
        try
        {
            attemptHash = FileStorageService.ComputeHash(attemptFull);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }

        if (!HashEquals(attemptHash, request.ContentHash))
        {
            DeleteOwnAttempt(attemptFull);
            return Failure("Attempt file hash does not match the journal content hash.");
        }

        try
        {
            MoveWithoutReplace(attemptFull, finalFull);
        }
        catch (IOException) when (File.Exists(finalFull))
        {
            return FinishExisting(request, finalFull, canonical);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }

        return FinishExisting(request, finalFull, canonical);
    }

    internal static string AttemptFileName(Guid itemId, long leaseVersion)
        => $"{itemId:N}.{leaseVersion}.partial";

    private static W30PublishResult FinishExisting(W30PublishRequest request, string finalFull, string canonical)
    {
        string hash;
        try
        {
            hash = FileStorageService.ComputeHash(finalFull);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }

        if (!HashEquals(hash, request.ContentHash))
            return Attention("Bytes at the stored final path do not match the journal content hash.");

        var sidecar = WriteSidecar(request, finalFull);
        if (sidecar.Status is W30PublishStatus.NeedsManualAttention or W30PublishStatus.RetryableFailure)
            return sidecar;
        return new W30PublishResult(W30PublishStatus.Published, null);
    }

    private static W30PublishResult WriteSidecar(W30PublishRequest request, string finalFull)
    {
        var sidecar = finalFull + ".meta.json";
        if (File.Exists(sidecar))
        {
            if (SidecarMatches(sidecar, request))
                return new W30PublishResult(W30PublishStatus.AlreadyMatched, null);
            return Attention("Sidecar fields do not match the journal item.");
        }

        var partial = sidecar + "." + request.LeaseVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".partial";
        try
        {
            var json = JsonSerializer.Serialize(new SidecarDocument
            {
                OriginalFileName = request.OriginalFileName,
                ContentType = request.ContentType,
                Sha256 = request.ContentHash,
                SizeBytes = request.SizeBytes
            });
            using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(json);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            MoveWithoutReplace(partial, sidecar);
            return new W30PublishResult(W30PublishStatus.Published, null);
        }
        catch (IOException) when (File.Exists(sidecar))
        {
            if (SidecarMatches(sidecar, request))
                return new W30PublishResult(W30PublishStatus.AlreadyMatched, null);
            return Attention("Sidecar fields do not match the journal item.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }
    }

    private static bool PrepareAttempt(string attemptFull, string source, W30PublishRequest request)
    {
        if (!File.Exists(attemptFull))
        {
            if (string.IsNullOrEmpty(source))
                throw new FileNotFoundException("Staged source is missing.", request.SourceRelativePath);
            WriteAttempt(attemptFull, source, request.SizeBytes);
            return true;
        }

        FileStream stream;
        try
        {
            stream = new FileStream(attemptFull, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        catch (IOException)
        {
            return false;
        }

        using (stream)
        {
            var length = stream.Length;
            var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            if (length == request.SizeBytes && HashEquals(hash, request.ContentHash))
                return true;
        }

        DeleteOwnAttempt(attemptFull);
        if (string.IsNullOrEmpty(source))
            throw new FileNotFoundException("Staged source is missing.", request.SourceRelativePath);
        WriteAttempt(attemptFull, source, request.SizeBytes);
        return true;
    }

    private static void WriteAttempt(string attemptFull, string source, long expectedLength)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(attemptFull, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        input.CopyTo(output);
        output.Flush(flushToDisk: true);
        if (expectedLength > 0 && output.Length != expectedLength)
            throw new IOException("Attempt file length does not match the journal size.");
    }

    private static void DeleteOwnAttempt(string attemptFull)
    {
        try
        {
            using (var stream = new FileStream(
                       attemptFull,
                       FileMode.Open,
                       FileAccess.Read,
                       FileShare.None,
                       4096,
                       FileOptions.DeleteOnClose))
            {
                _ = stream.Length;
            }
        }
        catch (IOException)
        {
            // The same-lease attempt stays in place for a later pass.
        }
    }

    private static void CleanupOlderAttempts(string directory, Guid itemId, long leaseVersion)
    {
        var prefix = itemId.ToString("N") + ".";
        foreach (var file in Directory.EnumerateFiles(directory, prefix + "*.partial"))
        {
            var name = Path.GetFileName(file);
            if (!TryReadAttemptVersion(name, itemId, out var version) || version >= leaseVersion)
                continue;
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None);
                _ = stream.Length;
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A stalled writer still holds the old attempt. Leave it.
            }
        }
    }

    internal static bool TryReadAttemptVersion(string fileName, Guid itemId, out long version)
    {
        version = 0;
        var expected = itemId.ToString("N") + ".";
        if (!fileName.StartsWith(expected, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(".partial", StringComparison.OrdinalIgnoreCase))
            return false;
        var middle = fileName[expected.Length..^".partial".Length];
        return long.TryParse(middle, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out version);
    }

    private static void MoveWithoutReplace(string source, string destination)
        => File.Move(source, destination, overwrite: false);

    private static string ResolveSource(FileStorageService storage, string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            return string.Empty;
        if (Path.IsPathRooted(relative) && File.Exists(relative))
            return relative;
        var full = storage.FullPath(relative);
        return File.Exists(full) ? full : string.Empty;
    }

    private static bool SidecarMatches(string path, W30PublishRequest request)
    {
        try
        {
            var document = JsonSerializer.Deserialize<SidecarDocument>(File.ReadAllText(path));
            if (document == null)
                return false;
            return HashEquals(document.Sha256, request.ContentHash)
                   && string.Equals(document.OriginalFileName, request.OriginalFileName, StringComparison.Ordinal)
                   && string.Equals(document.ContentType, request.ContentType, StringComparison.OrdinalIgnoreCase)
                   && document.SizeBytes == request.SizeBytes;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HashEquals(string? left, string? right)
        => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static W30PublishResult Attention(string error)
        => new(W30PublishStatus.NeedsManualAttention, error);

    private static W30PublishResult Failure(string error)
        => new(W30PublishStatus.RetryableFailure, error);

    private sealed class SidecarDocument
    {
        public string OriginalFileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
    }
}
