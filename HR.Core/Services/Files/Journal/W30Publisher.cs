using System.Security.Cryptography;
using System.Text.Json;

namespace HR.Services.Files;

internal enum W30PublishStatus
{
    Published,
    AlreadyMatched,
    NeedsManualAttention,
    RetryableFailure,
    LostLease,
    OwnSidecarPending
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

    /// <summary>
    /// Renews the current lease. The bool is true immediately before a filesystem call.
    /// A false result means renewal failed and no later SQL state update may run.
    /// Renewal is not what makes the rename safe. The attempt name and no-overwrite move are.
    /// </summary>
    public Func<bool, CancellationToken, Task<bool>>? MaintainLease { get; init; }
}

internal interface IW30Publisher
{
    W30PublishResult Publish(W30PublishRequest request);

    Task<W30PublishResult> PublishAsync(W30PublishRequest request, CancellationToken cancellationToken)
        => Task.FromResult(Publish(request));
}

/// <summary>
/// W30 publication: same-directory attempt file, flush, hash, and a no-overwrite rename.
/// This phase does not delete a committed file, a staged source, or a final path.
/// </summary>
internal sealed class W30Publisher : IW30Publisher
{
    /// <summary>
    /// Test hook invoked once per written chunk so a slow copy can be simulated.
    /// Production leaves it unset. It does not choose the publication call.
    /// </summary>
    internal Action? DuringCopy { get; set; }

    public W30PublishResult Publish(W30PublishRequest request)
        => PublishAsync(request, CancellationToken.None).GetAwaiter().GetResult();

    public Task<W30PublishResult> PublishAsync(W30PublishRequest request, CancellationToken cancellationToken)
        => PublishCoreAsync(request, cancellationToken);

    internal static string AttemptFileName(Guid itemId, long leaseVersion)
        => $"{itemId:N}.{leaseVersion}.partial";

    internal static string SidecarPartialPath(string finalFull, long leaseVersion)
        => finalFull + ".meta.json." + leaseVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".partial";

    private async Task<W30PublishResult> PublishCoreAsync(W30PublishRequest request, CancellationToken cancellationToken)
    {
        try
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
                return await FinishExistingAsync(request, finalFull, cancellationToken).ConfigureAwait(false);

            var attemptName = AttemptFileName(request.ItemId, request.LeaseVersion);
            var attemptFull = Path.Combine(directory, attemptName);
            if (string.Equals(Path.GetFullPath(attemptFull), Path.GetFullPath(finalFull), StringComparison.OrdinalIgnoreCase))
                return Attention("Attempt file name collided with the final path.");

            var source = ResolveSource(request.Storage, request.SourceRelativePath);
            try
            {
                if (!await PrepareAttemptAsync(attemptFull, source, request, cancellationToken).ConfigureAwait(false))
                    return Failure("Attempt file is open in another handle.");
            }
            catch (LeaseLostException)
            {
                return Lost();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Failure(ex.Message);
            }

            string attemptHash;
            try
            {
                attemptHash = await HashFileAsync(attemptFull, request, cancellationToken).ConfigureAwait(false);
            }
            catch (LeaseLostException)
            {
                return Lost();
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
                await MaintainAsync(request, beforeFilesystem: true, cancellationToken).ConfigureAwait(false);
                MoveWithoutReplace(attemptFull, finalFull);
            }
            catch (LeaseLostException)
            {
                return Lost();
            }
            catch (IOException) when (File.Exists(finalFull))
            {
                return await FinishExistingAsync(request, finalFull, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return Failure(ex.Message);
            }

            return await FinishExistingAsync(request, finalFull, cancellationToken).ConfigureAwait(false);
        }
        catch (LeaseLostException)
        {
            return Lost();
        }
    }

    private async Task<W30PublishResult> FinishExistingAsync(
        W30PublishRequest request,
        string finalFull,
        CancellationToken cancellationToken)
    {
        string hash;
        try
        {
            hash = await HashFileAsync(finalFull, request, cancellationToken).ConfigureAwait(false);
        }
        catch (LeaseLostException)
        {
            return Lost();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }

        if (!HashEquals(hash, request.ContentHash))
            return Attention("Bytes at the stored final path do not match the journal content hash.");

        var sidecar = await WriteSidecarAsync(request, finalFull, cancellationToken).ConfigureAwait(false);
        if (sidecar.Status is W30PublishStatus.NeedsManualAttention
            or W30PublishStatus.RetryableFailure
            or W30PublishStatus.OwnSidecarPending
            or W30PublishStatus.LostLease)
            return sidecar;
        return new W30PublishResult(W30PublishStatus.Published, null);
    }

    private async Task<W30PublishResult> WriteSidecarAsync(
        W30PublishRequest request,
        string finalFull,
        CancellationToken cancellationToken)
    {
        var sidecar = finalFull + ".meta.json";
        if (File.Exists(sidecar))
        {
            if (SidecarMatches(sidecar, request))
                return new W30PublishResult(W30PublishStatus.AlreadyMatched, null);
            return Attention("Sidecar fields do not match the journal item.");
        }

        var partial = SidecarPartialPath(finalFull, request.LeaseVersion);
        try
        {
            await MaintainAsync(request, beforeFilesystem: true, cancellationToken).ConfigureAwait(false);
            if (File.Exists(partial))
            {
                if (!await RecoverOwnSidecarPartialAsync(partial, request, cancellationToken).ConfigureAwait(false))
                    return PendingSidecar();
            }
            else
            {
                await WriteSidecarPartialAsync(partial, request, cancellationToken).ConfigureAwait(false);
            }

            await MaintainAsync(request, beforeFilesystem: true, cancellationToken).ConfigureAwait(false);
            MoveWithoutReplace(partial, sidecar);
            return new W30PublishResult(W30PublishStatus.Published, null);
        }
        catch (LeaseLostException)
        {
            return Lost();
        }
        catch (IOException) when (File.Exists(sidecar))
        {
            if (SidecarMatches(sidecar, request))
                return new W30PublishResult(W30PublishStatus.AlreadyMatched, null);
            return Attention("Sidecar fields do not match the journal item.");
        }
        catch (IOException) when (File.Exists(partial) && !File.Exists(sidecar))
        {
            return PendingSidecar();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure(ex.Message);
        }
    }

    /// <summary>
    /// Exclusive-open this lease's sidecar partial only. Reuse it when the bytes match the
    /// journal sidecar. Otherwise delete-on-close that handle's file and write the same name again.
    /// Returns false when the partial is still open in another handle.
    /// </summary>
    private async Task<bool> RecoverOwnSidecarPartialAsync(
        string partial,
        W30PublishRequest request,
        CancellationToken cancellationToken)
    {
        FileStream stream;
        try
        {
            stream = new FileStream(partial, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        bool matches;
        using (stream)
        {
            using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var json = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            matches = SidecarJsonMatches(json, request);
        }

        if (matches)
            return true;

        DeleteOwnAttempt(partial);
        await WriteSidecarPartialAsync(partial, request, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private static async Task WriteSidecarPartialAsync(
        string partial,
        W30PublishRequest request,
        CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(new SidecarDocument
        {
            OriginalFileName = request.OriginalFileName,
            ContentType = request.ContentType,
            Sha256 = request.ContentHash,
            SizeBytes = request.SizeBytes
        });
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        await using var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private async Task<bool> PrepareAttemptAsync(
        string attemptFull,
        string source,
        W30PublishRequest request,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(attemptFull))
        {
            if (string.IsNullOrEmpty(source))
                throw new FileNotFoundException("Staged source is missing.", request.SourceRelativePath);
            await WriteAttemptAsync(attemptFull, source, request, cancellationToken).ConfigureAwait(false);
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

        long length;
        string hash;
        using (stream)
        {
            length = stream.Length;
            using var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920];
            while (true)
            {
                var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                    break;
                incremental.AppendData(buffer.AsSpan(0, read));
                await MaintainAsync(request, beforeFilesystem: false, cancellationToken).ConfigureAwait(false);
            }

            hash = Convert.ToHexString(incremental.GetHashAndReset()).ToLowerInvariant();
        }

        if (length == request.SizeBytes && HashEquals(hash, request.ContentHash))
            return true;

        DeleteOwnAttempt(attemptFull);
        if (string.IsNullOrEmpty(source))
            throw new FileNotFoundException("Staged source is missing.", request.SourceRelativePath);
        await WriteAttemptAsync(attemptFull, source, request, cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task WriteAttemptAsync(
        string attemptFull,
        string source,
        W30PublishRequest request,
        CancellationToken cancellationToken)
    {
        await MaintainAsync(request, beforeFilesystem: true, cancellationToken).ConfigureAwait(false);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(attemptFull, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            DuringCopy?.Invoke();
            await MaintainAsync(request, beforeFilesystem: false, cancellationToken).ConfigureAwait(false);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        output.Flush(flushToDisk: true);
        if (request.SizeBytes > 0 && output.Length != request.SizeBytes)
            throw new IOException("Attempt file length does not match the journal size.");
    }

    private async Task<string> HashFileAsync(string path, W30PublishRequest request, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var incremental = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                break;
            incremental.AppendData(buffer.AsSpan(0, read));
            await MaintainAsync(request, beforeFilesystem: false, cancellationToken).ConfigureAwait(false);
        }

        return Convert.ToHexString(incremental.GetHashAndReset()).ToLowerInvariant();
    }

    private static async Task MaintainAsync(W30PublishRequest request, bool beforeFilesystem, CancellationToken cancellationToken)
    {
        if (request.MaintainLease == null)
            return;
        var held = await request.MaintainLease(beforeFilesystem, cancellationToken).ConfigureAwait(false);
        if (!held)
            throw new LeaseLostException();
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
            return SidecarJsonMatches(File.ReadAllText(path), request);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool SidecarJsonMatches(string json, W30PublishRequest request)
    {
        try
        {
            var document = JsonSerializer.Deserialize<SidecarDocument>(json);
            if (document == null)
                return false;
            return HashEquals(document.Sha256, request.ContentHash)
                   && string.Equals(document.OriginalFileName, request.OriginalFileName, StringComparison.Ordinal)
                   && string.Equals(document.ContentType, request.ContentType, StringComparison.OrdinalIgnoreCase)
                   && document.SizeBytes == request.SizeBytes;
        }
        catch (JsonException)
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

    private static W30PublishResult Lost()
        => new(W30PublishStatus.LostLease, "Lease renewal failed. No further journal state was saved.");

    private static W30PublishResult PendingSidecar()
        => new(W30PublishStatus.OwnSidecarPending, "Same-lease sidecar partial is not ready to replace.");

    private sealed class LeaseLostException : Exception;

    private sealed class SidecarDocument
    {
        public string OriginalFileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
    }
}
