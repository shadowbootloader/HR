using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HR.Tests;

/// <summary>
/// SQLite cannot emit the SQL Server journal check text or filtered indexes.
/// Offline test contexts keep the journal tables and neutralize that DDL.
/// Production SQL Server mappings stay unchanged.
/// </summary>
internal static class SqliteJournalModel
{
    public static void Adapt(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var check in entity.GetCheckConstraints().ToList())
            {
                var flags = System.Reflection.BindingFlags.Instance
                    | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic;
                var sql = check.GetType().GetField("<Sql>k__BackingField", flags);
                sql!.SetValue(check, "1=1");
            }

            foreach (var index in entity.GetIndexes())
            {
                if (index.GetFilter() != null)
                    index.SetFilter(null);
            }

            foreach (var property in entity.GetProperties())
            {
                if (property.GetComputedColumnSql() != null)
                    property.SetComputedColumnSql(null);
                if (property.Name == "RowVersion" && property.ClrType == typeof(byte[]))
                    property.SetDefaultValue(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 });
            }
        }
    }
}
