using Microsoft.EntityFrameworkCore;

namespace HR.Data
{
    /// <summary>
    /// Dispose notification so transaction-scoped process gates can be released
    /// without a Data-to-Auth compile-time dependency.
    /// </summary>
    internal static class DbContextLifetime
    {
        internal static event Action<DbContext>? Disposed;

        internal static void NotifyDisposed(DbContext context)
            => Disposed?.Invoke(context);
    }
}
