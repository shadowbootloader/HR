using HR.Data;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Data
{
    /// <summary>
    /// Keeps required employee child relationships intact on a borrowed tracker.
    /// Removing a required child from a collection severs a non-nullable FK, so
    /// update isolation must mark those orphans deleted before DetectChanges and
    /// reload the persisted graph after caller pending work is parked.
    /// </summary>
    internal static class EmployeeChildGraph
    {
        public static void StabilizeRemovedRequiredChildren(PersonnelDbContext db, Guid employeeId)
        {
            WithAutoDetectDisabled(db, () =>
            {
                var employee = db.Employees.Local.FirstOrDefault(item => item.EmployeeId == employeeId);
                if (employee == null)
                    return;

                Stabilize(db, employee.Educations, Tracked(db, (Education item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.Courses, Tracked(db, (Course item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.BankAccounts, Tracked(db, (BankAccount item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.RelatedPersons, Tracked(db, (RelatedPerson item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.Languages, Tracked(db, (EmployeeLanguage item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.Softwares, Tracked(db, (EmployeeSoftware item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.EmploymentHistories, Tracked(db, (EmploymentHistory item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.ForeignTravels, Tracked(db, (ForeignTravel item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.ForeignRelatives, Tracked(db, (ForeignRelative item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.OrganizationCooperations, Tracked(db, (OrganizationCooperation item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.OtherActivities, Tracked(db, (OtherActivity item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.SacrificeRecords, Tracked(db, (SacrificeRecord item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.HiringRecords, Tracked(db, (HiringRecord item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.Abilities, Tracked(db, (EmployeeAbility item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.WorkInterests, Tracked(db, (EmployeeWorkInterest item) => item.EmployeeId == employeeId));
                Stabilize(db, employee.ForeignCooperations, Tracked(db, (ForeignCooperation item) => item.EmployeeId == employeeId));

                foreach (var person in employee.RelatedPersons.ToList())
                {
                    Stabilize(
                        db,
                        person.ForeignCooperations,
                        Tracked(db, (ForeignCooperation item) => item.RelatedPersonId == person.RelatedPersonId));
                }
            });
        }

        public static void ReloadPersistedChildren(PersonnelDbContext db, Guid employeeId)
        {
            WithAutoDetectDisabled(db, () =>
            {
                foreach (var entry in db.ChangeTracker.Entries().ToList())
                {
                    if (entry.Entity is Employee or EmployeeSupplement or EmployeeSelfAssessment)
                        continue;
                    if (BelongsToEmployee(entry.Entity, employeeId))
                        entry.State = EntityState.Detached;
                }

                var employee = db.Employees.Local.FirstOrDefault(item => item.EmployeeId == employeeId);
                if (employee == null)
                    return;

                employee.Educations.Clear();
                employee.Courses.Clear();
                employee.BankAccounts.Clear();
                employee.PhoneNumbers.Clear();
                employee.RelatedPersons.Clear();
                employee.Languages.Clear();
                employee.Softwares.Clear();
                employee.EmploymentHistories.Clear();
                employee.Citizenships.Clear();
                employee.ForeignTravels.Clear();
                employee.ForeignRelatives.Clear();
                employee.ForeignCooperations.Clear();
                employee.OrganizationCooperations.Clear();
                employee.OtherActivities.Clear();
                employee.SacrificeRecords.Clear();
                employee.HiringRecords.Clear();
                employee.PersonFiles.Clear();
                employee.Addresses.Clear();
                employee.BackgroundRecords.Clear();
                employee.Abilities.Clear();
                employee.WorkInterests.Clear();
            });
        }

        private static void Stabilize<T>(PersonnelDbContext db, ICollection<T> current, IEnumerable<T> tracked)
            where T : class
        {
            var present = new HashSet<T>(current, ReferenceEqualityComparer.Instance);
            foreach (var child in tracked.ToList())
            {
                if (present.Contains(child))
                    continue;

                var entry = db.Entry(child);
                if (entry.State == EntityState.Detached)
                    continue;
                if (entry.State == EntityState.Added)
                    entry.State = EntityState.Detached;
                else if (entry.State != EntityState.Deleted)
                    entry.State = EntityState.Deleted;
            }
        }

        private static List<T> Tracked<T>(PersonnelDbContext db, Func<T, bool> predicate)
            where T : class
            => db.ChangeTracker.Entries<T>()
                .Where(entry => entry.State != EntityState.Detached && predicate(entry.Entity))
                .Select(entry => entry.Entity)
                .ToList();

        private static bool BelongsToEmployee(object entity, Guid employeeId) => entity switch
        {
            Employee employee => employee.EmployeeId == employeeId,
            EmployeeSupplement supplement => supplement.EmployeeId == employeeId,
            EmployeeSelfAssessment assessment => assessment.EmployeeId == employeeId,
            Education education => education.EmployeeId == employeeId,
            Course course => course.EmployeeId == employeeId,
            BankAccount account => account.EmployeeId == employeeId,
            PhoneNumber phone => phone.EmployeeId == employeeId,
            RelatedPerson person => person.EmployeeId == employeeId,
            EmployeeLanguage language => language.EmployeeId == employeeId,
            EmployeeSoftware software => software.EmployeeId == employeeId,
            EmploymentHistory history => history.EmployeeId == employeeId,
            Citizenship citizenship => citizenship.EmployeeId == employeeId,
            ForeignTravel travel => travel.EmployeeId == employeeId,
            ForeignRelative relative => relative.EmployeeId == employeeId,
            ForeignCooperation cooperation => cooperation.EmployeeId == employeeId,
            OrganizationCooperation cooperation => cooperation.EmployeeId == employeeId,
            OtherActivity activity => activity.EmployeeId == employeeId,
            SacrificeRecord sacrifice => sacrifice.EmployeeId == employeeId,
            HiringRecord hiring => hiring.EmployeeId == employeeId,
            PersonFile file => file.EmployeeId == employeeId,
            Address address => address.EmployeeId == employeeId,
            BackgroundRecord record => record.EmployeeId == employeeId,
            EmployeeAbility ability => ability.EmployeeId == employeeId,
            EmployeeWorkInterest interest => interest.EmployeeId == employeeId,
            _ => false
        };

        private static void WithAutoDetectDisabled(PersonnelDbContext db, Action action)
        {
            var previous = db.ChangeTracker.AutoDetectChangesEnabled;
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                action();
            }
            finally
            {
                db.ChangeTracker.AutoDetectChangesEnabled = previous;
            }
        }
    }
}
