using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HR.Data
{
    /// <summary>
    /// Used only by <c>dotnet ef</c> to build the model. The application does not call this type,
    /// and startup does not migrate. The catalog is not Personnel and is not an operational database.
    /// </summary>
    public sealed class PersonnelDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PersonnelDbContext>
    {
        public PersonnelDbContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(
                    "Server=127.0.0.1,1;Database=HR_Recovery_DesignTime;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=1",
                    sql => sql.UseHierarchyId())
                .Options;
            return new PersonnelDbContext(options);
        }
    }
}
