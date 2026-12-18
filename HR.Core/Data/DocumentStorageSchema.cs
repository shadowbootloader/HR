using System;

namespace HR.Data
{
    /// <summary>
    /// Schema version this build accepts for <see cref="Entities.DocumentStorageControl"/>.
    /// Version 1 is the only accepted value. This type does not open a database connection,
    /// run a migration, or turn <c>FeatureEnabled</c> on.
    /// </summary>
    public static class DocumentStorageSchema
    {
        public const int SupportedVersion = 1;

        public const string SchemaVersionCheckName = "CK_DocumentStorageControl_SchemaVersion";

        public static readonly string SchemaVersionCheckSql = "[SchemaVersion] = " + SupportedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// Fails closed unless <paramref name="schemaVersion"/> is exactly <see cref="SupportedVersion"/>.
        /// Null, zero, negative values, and every other version are rejected.
        /// </summary>
        public static void RequireSupportedVersion(int? schemaVersion)
        {
            if (schemaVersion is not SupportedVersion)
            {
                throw new InvalidOperationException(
                    "DocumentStorageControl.SchemaVersion must equal 1. Any other value, including null, fails closed.");
            }
        }
    }
}
