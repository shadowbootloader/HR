using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace HR.Tests;

public class RecoveryJournalModelTests
{
    [Fact]
    public void Model_describes_the_five_journal_tables()
    {
        using var db = CreateContext();
        var model = db.GetService<IDesignTimeModel>().Model;

        var control = Require(model, typeof(DocumentStorageControl));
        Assert.Equal("DocumentStorageControl", control.GetTableName());
        Assert.Equal(1, control.FindProperty(nameof(DocumentStorageControl.SchemaVersion))!.GetDefaultValue());
        Assert.Equal(false, control.FindProperty(nameof(DocumentStorageControl.FeatureEnabled))!.GetDefaultValue());
        Assert.Contains(control.GetCheckConstraints(), c => c.Name == "CK_DocumentStorageControl_Singleton");
        var seed = Assert.Single(control.GetSeedData());
        Assert.Equal(1, seed["Id"]);
        Assert.Equal(1, seed["SchemaVersion"]);
        Assert.Equal(false, seed["FeatureEnabled"]);

        var group = Require(model, typeof(DocumentOperationGroup));
        Assert.Equal("DocumentOperationGroup", group.GetTableName());
        Assert.Equal(128, group.FindProperty(nameof(DocumentOperationGroup.IdempotencyKey))!.GetMaxLength());
        Assert.False(group.FindProperty(nameof(DocumentOperationGroup.IdempotencyKey))!.IsNullable);
        Assert.Equal(true, group.FindProperty(nameof(DocumentOperationGroup.Open))!.GetDefaultValue());
        Assert.Equal(0L, group.FindProperty(nameof(DocumentOperationGroup.LeaseVersion))!.GetDefaultValue());
        Assert.True(group.FindProperty(nameof(DocumentOperationGroup.LeaseOwner))!.IsNullable);
        Assert.True(group.FindProperty(nameof(DocumentOperationGroup.LeaseUntil))!.IsNullable);
        var rowVersion = group.FindProperty(nameof(DocumentOperationGroup.RowVersion))!;
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);
        Assert.Contains(group.GetIndexes(), i => i.IsUnique && i.Properties.Any(p => p.Name == nameof(DocumentOperationGroup.IdempotencyKey)));
        var ownerLock = group.GetIndexes().Single(i => i.GetDatabaseName() == "UX_DocumentOperationGroup_Owner_Open");
        Assert.True(ownerLock.IsUnique);
        Assert.Equal("[Open] = 1", ownerLock.GetFilter());
        Assert.Contains(group.GetIndexes(), i => i.GetDatabaseName() == "IX_DocumentOperationGroup_Claim");
        Assert.Contains(group.GetCheckConstraints(), c => c.Name == "CK_DocumentOperationGroup_OwnerKind");
        Assert.DoesNotContain(group.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(Employee));

        var item = Require(model, typeof(DocumentOperationItem));
        Assert.Equal(500, item.FindProperty(nameof(DocumentOperationItem.FinalRelativePath))!.GetMaxLength());
        Assert.True(item.FindProperty(nameof(DocumentOperationItem.FinalRelativePath))!.IsNullable);
        Assert.Equal(64, item.FindProperty(nameof(DocumentOperationItem.ContentHash))!.GetMaxLength());
        Assert.True(item.FindProperty(nameof(DocumentOperationItem.ContentHash))!.IsNullable);
        Assert.Equal(0, item.FindProperty(nameof(DocumentOperationItem.AttemptCount))!.GetDefaultValue());
        Assert.Contains(item.GetCheckConstraints(), c => c.Name == "CK_DocumentOperationItem_Kind");
        Assert.Contains(item.GetCheckConstraints(), c => c.Name == "CK_DocumentOperationItem_State");
        var groupFk = item.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(DocumentOperationGroup));
        Assert.Equal(DeleteBehavior.Cascade, groupFk.DeleteBehavior);
        Assert.Contains(item.GetIndexes(), i => i.IsUnique && i.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(DocumentOperationItem.GroupId), nameof(DocumentOperationItem.Slot) }));

        var alert = Require(model, typeof(DocumentOperationAlert));
        Assert.Equal(1000, alert.FindProperty(nameof(DocumentOperationAlert.Summary))!.GetMaxLength());
        Assert.True(alert.FindProperty(nameof(DocumentOperationAlert.ResolvedAt))!.IsNullable);
        Assert.Contains(alert.GetIndexes(), i => i.Properties.Any(p => p.Name == nameof(DocumentOperationAlert.ResolvedAt)));

        var audit = Require(model, typeof(DocumentOperationAudit));
        Assert.True(audit.FindProperty(nameof(DocumentOperationAudit.ItemId))!.IsNullable);
        Assert.Equal(40, audit.FindProperty(nameof(DocumentOperationAudit.Action))!.GetMaxLength());
        Assert.True(audit.FindProperty(nameof(DocumentOperationAudit.Reason))!.IsNullable);
        Assert.Contains(audit.GetCheckConstraints(), c => c.Name == "CK_DocumentOperationAudit_Action");
        Assert.Contains(audit.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(DocumentOperationGroup) && fk.DeleteBehavior == DeleteBehavior.NoAction);
    }

    [Fact]
    public void Migration_script_creates_and_drops_only_the_journal_tables()
    {
        using var db = CreateContext();
        var migrator = db.GetService<IMigrator>();
        var up = migrator.GenerateScript(fromMigration: null, toMigration: "20261216222427_JournalSchema");
        var down = migrator.GenerateScript(fromMigration: "20261216222427_JournalSchema", toMigration: Migration.InitialDatabase);

        foreach (var table in new[]
        {
            "DocumentStorageControl",
            "DocumentOperationGroup",
            "DocumentOperationItem",
            "DocumentOperationAlert",
            "DocumentOperationAudit"
        })
        {
            Assert.Contains($"CREATE TABLE [{table}]", up);
            Assert.Contains($"DROP TABLE [{table}]", down);
        }

        Assert.Contains("CK_DocumentStorageControl_Singleton", up);
        Assert.Contains("UX_DocumentOperationGroup_Owner_Open", up);
        Assert.Contains("[Open] = 1", up);
        Assert.Contains("[FeatureEnabled]", up);
        Assert.DoesNotContain("CREATE TABLE [Employee]", up);
        Assert.DoesNotContain("CREATE TABLE [Document]", up);
        Assert.DoesNotContain("DROP TABLE [Employee]", down);
        Assert.DoesNotContain("DROP TABLE [Document]", down);
        Assert.DoesNotContain("DROP TABLE [Department]", down);
    }

    [Theory]
    [InlineData("Server=.;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True")]
    [InlineData("Server=.;Initial Catalog=personnel;Trusted_Connection=True;TrustServerCertificate=True")]
    [InlineData("Server=.;Trusted_Connection=True;TrustServerCertificate=True")]
    public void Guard_rejects_the_personnel_database(string connectionString)
    {
        var error = Assert.Throws<InvalidOperationException>(() => RecoverySqlGuard.EnsureIsolated(connectionString));
        Assert.Contains("Personnel", error.Message);
    }

    private static IEntityType Require(IModel model, Type clrType)
        => model.FindEntityType(clrType) ?? throw new InvalidOperationException(clrType.Name);

    private static PersonnelDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1433;Database=HR_Recovery_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1",
                sql => sql.UseHierarchyId())
            .Options;
        return new PersonnelDbContext(options);
    }
}
