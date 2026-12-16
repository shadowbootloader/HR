using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HR.Data
{
    /// <summary>
    /// Used only by <c>dotnet ef</c> to build the model. The application does not call this type.
    /// </summary>
    public sealed class PersonnelDesignTimeDbContextFactory : IDesignTimeDbContextFactory<PersonnelDbContext>
    {
        public PersonnelDbContext CreateDbContext(string[] args)
        {
            var options = new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(
                    "Server=.;Database=PersonnelDesignTime;Trusted_Connection=True;TrustServerCertificate=True",
                    sql => sql.UseHierarchyId())
                .Options;
            return new PersonnelDbContext(options);
        }
    }
}
