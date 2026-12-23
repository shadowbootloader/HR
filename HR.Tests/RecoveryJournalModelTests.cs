using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Data.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace HR.Tests;

public class RecoveryJournalModelTests
{
    private static readonly Type[] OperationalOwners =
    {
        typeof(Employee),
        typeof(Department),
        typeof(InterviewRecord),
        typeof(Document)
    };

    [Fact]
    public void Model_describes_the_five_approved_journal_tables()
    {
        using var db = CreateContext();
        var model = db.GetService<IDesignTimeModel>().Model;

        var tableNames = model.GetEntityTypes().Select(entity => entity.GetTableName()).ToList();
        Assert.Contains("DocumentStorageControl", tableNames);
        Assert.Contains("DocumentOperationGroup", tableNames);
        Assert.Contains("DocumentOperationItem", tableNames);
        Assert.Contains("DocumentOperationAlert", tableNames);
        Assert.Contains("DocumentOperationAudit", tableNames);
        Assert.DoesNotContain("DocumentRecoveryAlert", tableNames);
        Assert.DoesNotContain("DocumentRecoveryAudit", tableNames);

        var control = Require(model, typeof(DocumentStorageControl));
        Assert.Equal("DocumentStorageControl", control.GetTableName());
        var schemaVersion = control.FindProperty(nameof(DocumentStorageControl.SchemaVersion))!;
        Assert.False(schemaVersion.IsNullable);
        Assert.Equal(1, schemaVersion.GetDefaultValue());
        var featureEnabled = control.FindProperty(nameof(DocumentStorageControl.FeatureEnabled))!;
        Assert.False(featureEnabled.IsNullable);
        Assert.Equal(false, featureEnabled.GetDefaultValue());
        Assert.Contains(control.GetCheckConstraints(), constraint => constraint.Name == "CK_DocumentStorageControl_Singleton" && constraint.Sql == "[Id] = 1");
        Assert.Contains(
            control.GetCheckConstraints(),
            constraint => constraint.Name == DocumentStorageSchema.SchemaVersionCheckName
                && constraint.Sql == "[SchemaVersion] = 1");
        var seed = Assert.Single(control.GetSeedData());
        Assert.Equal(1, seed["Id"]);
        Assert.Equal(1, seed["SchemaVersion"]);
        Assert.Equal(false, seed["FeatureEnabled"]);

        var group = Require(model, typeof(DocumentOperationGroup));
        Assert.Equal("DocumentOperationGroup", group.GetTableName());
        Assert.Equal(128, group.FindProperty(nameof(DocumentOperationGroup.IdempotencyKey))!.GetMaxLength());
        Assert.False(group.FindProperty(nameof(DocumentOperationGroup.IdempotencyKey))!.IsNullable);
        Assert.Equal(32, group.FindProperty(nameof(DocumentOperationGroup.OwnerId))!.GetMaxLength());
        Assert.Equal(true, group.FindProperty(nameof(DocumentOperationGroup.Open))!.GetDefaultValue());
        Assert.Equal(0L, group.FindProperty(nameof(DocumentOperationGroup.LeaseVersion))!.GetDefaultValue());
        Assert.True(group.FindProperty(nameof(DocumentOperationGroup.LeaseOwner))!.IsNullable);
        Assert.True(group.FindProperty(nameof(DocumentOperationGroup.LeaseUntil))!.IsNullable);
        var rowVersion = group.FindProperty(nameof(DocumentOperationGroup.RowVersion))!;
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);
        Assert.Contains(group.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == nameof(DocumentOperationGroup.IdempotencyKey)));
        var ownerLock = group.GetIndexes().Single(index => index.GetDatabaseName() == "UX_DocumentOperationGroup_Owner_Open");
        Assert.True(ownerLock.IsUnique);
        Assert.Equal("[Open] = 1", ownerLock.GetFilter());
        Assert.Equal(
            new[] { nameof(DocumentOperationGroup.OwnerKind), nameof(DocumentOperationGroup.OwnerId) },
            ownerLock.Properties.Select(property => property.Name).ToArray());
        Assert.DoesNotContain(
            group.GetIndexes(),
            index => index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(DocumentOperationGroup.Open) }));
        Assert.Contains(group.GetIndexes(), index => index.GetDatabaseName() == "IX_DocumentOperationGroup_Claim");
        Assert.Contains(group.GetCheckConstraints(), constraint => constraint.Name == "CK_DocumentOperationGroup_OwnerKind");

        var item = Require(model, typeof(DocumentOperationItem));
        Assert.Equal(500, item.FindProperty(nameof(DocumentOperationItem.FinalRelativePath))!.GetMaxLength());
        Assert.True(item.FindProperty(nameof(DocumentOperationItem.FinalRelativePath))!.IsNullable);
        Assert.Equal(64, item.FindProperty(nameof(DocumentOperationItem.ContentHash))!.GetMaxLength());
        Assert.True(item.FindProperty(nameof(DocumentOperationItem.ContentHash))!.IsNullable);
        Assert.Equal(0, item.FindProperty(nameof(DocumentOperationItem.AttemptCount))!.GetDefaultValue());
        Assert.Contains(item.GetCheckConstraints(), constraint => constraint.Sql.Contains("N'Promote'", StringComparison.Ordinal) && constraint.Sql.Contains("N'PhysicalDelete'", StringComparison.Ordinal));
        var stateConstraint = item.GetCheckConstraints().Single(constraint => constraint.Name == "CK_DocumentOperationItem_State");
        foreach (var state in new[]
        {
            "AwaitingPromotion",
            "Promoted",
            "ReferenceSwitched",
            "DeletionCommitted",
            "Completed",
            "NeedsManualAttention"
        })
        {
            Assert.Contains("N'" + state + "'", stateConstraint.Sql, StringComparison.Ordinal);
        }
        var groupFk = item.GetForeignKeys().Single(fk => fk.PrincipalEntityType.ClrType == typeof(DocumentOperationGroup));
        Assert.Equal(DeleteBehavior.Cascade, groupFk.DeleteBehavior);
        Assert.Contains(
            item.GetIndexes(),
            index => index.IsUnique && index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(DocumentOperationItem.GroupId), nameof(DocumentOperationItem.Slot) }));
        Assert.Contains(
            item.GetIndexes(),
            index => index.Properties.Select(property => property.Name).SequenceEqual(new[] { nameof(DocumentOperationItem.GroupId), nameof(DocumentOperationItem.State) }));

        var alert = Require(model, typeof(DocumentOperationAlert));
        Assert.Equal("DocumentOperationAlert", alert.GetTableName());
        Assert.Equal(1000, alert.FindProperty(nameof(DocumentOperationAlert.Summary))!.GetMaxLength());
        Assert.True(alert.FindProperty(nameof(DocumentOperationAlert.ResolvedAt))!.IsNullable);
        Assert.Contains(alert.GetIndexes(), index => index.Properties.Any(property => property.Name == nameof(DocumentOperationAlert.ResolvedAt)));
        Assert.All(
            alert.GetForeignKeys(),
            fk => Assert.Equal(DeleteBehavior.NoAction, fk.DeleteBehavior));

        var audit = Require(model, typeof(DocumentOperationAudit));
        Assert.Equal("DocumentOperationAudit", audit.GetTableName());
        Assert.True(audit.FindProperty(nameof(DocumentOperationAudit.ItemId))!.IsNullable);
        Assert.Equal(40, audit.FindProperty(nameof(DocumentOperationAudit.Action))!.GetMaxLength());
        Assert.True(audit.FindProperty(nameof(DocumentOperationAudit.Reason))!.IsNullable);
        Assert.Contains(audit.GetCheckConstraints(), constraint => constraint.Name == "CK_DocumentOperationAudit_Action");
        Assert.Contains(
            audit.GetForeignKeys(),
            fk => fk.PrincipalEntityType.ClrType == typeof(DocumentOperationGroup) && fk.DeleteBehavior == DeleteBehavior.NoAction);

        foreach (var journal in new[] { control, group, item, alert, audit })
        {
            Assert.DoesNotContain(
                journal.GetForeignKeys(),
                fk => OperationalOwners.Contains(fk.PrincipalEntityType.ClrType));
            Assert.DoesNotContain(
                journal.GetReferencingForeignKeys(),
                fk => OperationalOwners.Contains(fk.DeclaringEntityType.ClrType));
        }
    }

    [Fact]
    public void Snapshot_matches_the_runtime_model()
    {
        using var db = CreateContext();
        var differ = db.GetService<IMigrationsModelDiffer>();
        var initializer = db.GetService<IModelRuntimeInitializer>();
        var snapshot = initializer.Initialize(new PersonnelDbContextModelSnapshot().Model);
        var current = db.GetService<IDesignTimeModel>().Model;
        var differences = differ.GetDifferences(snapshot.GetRelationalModel(), current.GetRelationalModel());
        Assert.Empty(differences);
    }

    [Fact]
    public void Migration_script_creates_and_drops_only_the_journal_tables()
    {
        using var db = CreateContext();
        var migrationId = Assert.Single(db.Database.GetMigrations());
        Assert.EndsWith("_JournalSchema", migrationId, StringComparison.Ordinal);

        var migrator = db.GetService<IMigrator>();
        var up = migrator.GenerateScript(fromMigration: null, toMigration: migrationId);
        var down = migrator.GenerateScript(fromMigration: migrationId, toMigration: Migration.InitialDatabase);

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
        Assert.Contains("CK_DocumentStorageControl_SchemaVersion", up);
        Assert.Contains("[SchemaVersion] = 1", up);
        Assert.Contains("UX_DocumentOperationGroup_Owner_Open", up);
        Assert.Contains("[Open] = 1", up);
        Assert.Contains("[FeatureEnabled] bit NOT NULL DEFAULT CAST(0 AS bit)", up);
        Assert.Contains("INSERT INTO [DocumentStorageControl] ([Id], [FeatureEnabled], [SchemaVersion])", up);
        Assert.Contains("VALUES (1, CAST(0 AS bit), 1)", up);
        Assert.DoesNotContain("DocumentRecoveryAlert", up);
        Assert.DoesNotContain("DocumentRecoveryAudit", up);
        Assert.DoesNotContain("DocumentRecoveryAlert", down);
        Assert.DoesNotContain("DocumentRecoveryAudit", down);
        Assert.DoesNotContain("CREATE TABLE [Employee]", up);
        Assert.DoesNotContain("CREATE TABLE [Department]", up);
        Assert.DoesNotContain("CREATE TABLE [InterviewRecord]", up);
        Assert.DoesNotContain("CREATE TABLE [Document]", up);
        Assert.DoesNotContain("ALTER TABLE [Employee]", up);
        Assert.DoesNotContain("ALTER TABLE [Department]", up);
        Assert.DoesNotContain("ALTER TABLE [InterviewRecord]", up);
        Assert.DoesNotContain("ALTER TABLE [Document]", up);
        Assert.DoesNotContain("DROP TABLE [Employee]", down);
        Assert.DoesNotContain("DROP TABLE [Department]", down);
        Assert.DoesNotContain("DROP TABLE [InterviewRecord]", down);
        Assert.DoesNotContain("DROP TABLE [Document]", down);
        Assert.DoesNotContain("REFERENCES [Employee]", up);
        Assert.DoesNotContain("REFERENCES [Department]", up);
        Assert.DoesNotContain("REFERENCES [InterviewRecord]", up);
        Assert.DoesNotContain("REFERENCES [Document]", up);
    }

    [Fact]
    public void Startup_does_not_apply_migrations()
    {
        var app = ReadRepoFile(Path.Combine("HR", "App.xaml.cs"));
        var composition = ReadRepoFile(Path.Combine("HR", "Composition", "AppComposition.cs"));
        Assert.DoesNotContain("Migrate", app, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureCreated", app, StringComparison.Ordinal);
        Assert.DoesNotContain("Migrate", composition, StringComparison.Ordinal);
        Assert.DoesNotContain("EnsureCreated", composition, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Server=.;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True")]
    [InlineData("Server=.;Initial Catalog=personnel;Trusted_Connection=True;TrustServerCertificate=True")]
    [InlineData("Server=.;Trusted_Connection=True;TrustServerCertificate=True")]
    public void Guard_rejects_the_personnel_database(string connectionString)
    {
        Assert.Throws<InvalidOperationException>(() =>
            RecoverySqlGuard.EnsureIsolated(connectionString, ".", "LOCAL"));
    }

    private static IEntityType Require(IModel model, Type clrType)
        => model.FindEntityType(clrType) ?? throw new InvalidOperationException(clrType.Name);

    private static string ReadRepoFile(string relativePath)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);
            dir = dir.Parent;
        }

        throw new FileNotFoundException(relativePath);
    }

    private static PersonnelDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseSqlServer(
                "Server=127.0.0.1,1;Database=HR_Recovery_ModelOnly;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1;Pooling=false",
                sql => sql.UseHierarchyId())
            .AddInterceptors(new RejectConnectionInterceptor())
            .Options;
        return new PersonnelDbContext(options);
    }

    private sealed class RejectConnectionInterceptor : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
            => throw new InvalidOperationException("A journal model test attempted a SQL connection.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("A journal model test attempted a SQL connection.");
    }
}
