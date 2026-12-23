using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HR.Tests;

/// <summary>
/// In-memory stand-in for <see cref="PersonnelDbContext"/>. SQL Server <c>hierarchyid</c>
/// is stored as text so employee-read authorization can be exercised without SQL Server.
/// </summary>
internal class OfflinePersonnelDbContext : PersonnelDbContext
{
    private static readonly ValueConverter<HierarchyId, string> RequiredHierarchy = new(
        value => value.ToString(),
        value => HierarchyId.Parse(value));

    private static readonly ValueConverter<HierarchyId?, string?> OptionalHierarchy = new(
        value => value == null ? null : value.ToString(),
        value => string.IsNullOrEmpty(value) ? null : HierarchyId.Parse(value));

    public OfflinePersonnelDbContext(DbContextOptions<PersonnelDbContext> options)
        : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<Employee>().Property(e => e.IssueNode).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<Employee>().Property(e => e.BirthNode).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<Employee>().Property(e => e.ResidenceNode).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<Geo>().Property(e => e.Node).HasConversion(RequiredHierarchy);
        modelBuilder.Entity<Geo>().Property(e => e.Level).HasComputedColumnSql(null);
        modelBuilder.Entity<Education>().Property(e => e.EducationLocationNode).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<RelatedPerson>().Property(e => e.IssueCity).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<RelatedPerson>().Property(e => e.BirthCity).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<ForeignTravel>().Property(e => e.GeoOrigin).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<ForeignTravel>().Property(e => e.GeoDestination).HasConversion(OptionalHierarchy);
        modelBuilder.Entity<ForeignRelative>().Property(e => e.GeoLocation).HasConversion(OptionalHierarchy);
        SqliteJournalModel.Adapt(modelBuilder);
        // SQLite supports partial unique indexes. Keep the active-membership lock so
        // reassignment after RemoveMemberAsync can insert a new active row.
        modelBuilder.Entity<ProjectMember>()
            .HasIndex(e => new { e.ProjectId, e.EmployeeId, e.RoleTitle })
            .IsUnique()
            .HasFilter("[IsActive] = 1")
            .HasDatabaseName("UX_ProjectMember_Active");
        // Adapt() strips index filters. The draft/approved uniqueness indexes would then
        // collapse to a single unique DepartmentId and block a second version row.
        var chart = modelBuilder.Entity<OrgChartVersion>().Metadata;
        foreach (var name in new[] { "UX_OrgChartVersion_DepartmentDraft", "UX_OrgChartVersion_DepartmentApproved" })
        {
            var index = chart.GetIndexes().FirstOrDefault(item => item.GetDatabaseName() == name);
            if (index != null)
                chart.RemoveIndex(index);
        }
    }
}

internal static class OfflinePersonnelStore
{
    public static OfflinePersonnelDbContext Create()
    {
        var options = new DbContextOptionsBuilder<PersonnelDbContext>()
            .UseInMemoryDatabase("employee-read-" + Guid.NewGuid().ToString("N"))
            .Options;
        return new OfflinePersonnelDbContext(options);
    }
}
