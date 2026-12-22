namespace HR.Services.Auth
{
    public sealed class AuthLockTimeoutException : InvalidOperationException
    {
        public AuthLockTimeoutException(string resource, string message)
            : base(message)
        {
            Resource = resource;
        }

        public string Resource { get; }
    }

    public sealed class AuthLockDeadlockException : InvalidOperationException
    {
        public AuthLockDeadlockException(string resource, string message, Exception? innerException = null)
            : base(message, innerException)
        {
            Resource = resource;
        }

        public string Resource { get; }
    }

    public sealed class AuthLockParameterException : InvalidOperationException
    {
        public AuthLockParameterException(string resource, string message)
            : base(message)
        {
            Resource = resource;
        }

        public string Resource { get; }
    }

    internal sealed class HardDeleteLinkedSetChangedException : Exception
    {
        public HardDeleteLinkedSetChangedException()
            : base("Hard-delete linked AppUser set changed during re-verify.")
        {
        }
    }

    internal sealed class RoleCatalogRetryableException : InvalidOperationException
    {
        public RoleCatalogRetryableException(string message)
            : base(message)
        {
        }
    }
}
