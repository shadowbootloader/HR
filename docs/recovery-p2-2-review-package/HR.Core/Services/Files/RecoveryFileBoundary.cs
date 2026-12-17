namespace HR.Services.Files;

/// <summary>
/// W30 publication and deletion are not part of this build.
/// The journal processor does not call these methods. A caller that does is told, not given a false success.
/// </summary>
public static class RecoveryFileBoundary
{
    public const string NotInThisBuild =
        "W30 filesystem publication and deletion are not implemented in this build.";

    public static void Publish(string attemptPath, string finalRelativePath)
        => throw new NotSupportedException(NotInThisBuild);

    public static void Delete(string relativePath)
        => throw new NotSupportedException(NotInThisBuild);
}
