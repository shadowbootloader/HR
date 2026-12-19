using HR.Data.Entities;
using HR.Services.Data;

namespace HR.Services.Auth
{
    /// <summary>
    /// Read-side authorization for employee files. Writes stay on <see cref="AccessGuard"/>.
    /// Viewer receives a reduced field set; HR and Admin keep the full file.
    /// </summary>
    public static class EmployeeReadAccess
    {
        public const string SignInRequiredMessage = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";
        public const string FullFileRequiredMessage = "نقش بیننده به پرونده کامل کارمند دسترسی ندارد.";

        public static bool CanReadFullEmployeeFile
            => AppRoles.CanManagePeople(AuthSession.Current?.Roles);

        public static void RequireAuthenticated()
        {
            if (AuthSession.Current == null)
                throw new UnauthorizedAccessException(SignInRequiredMessage);
        }

        public static void RequireFullEmployeeFile()
        {
            RequireAuthenticated();
            if (!CanReadFullEmployeeFile)
                throw new UnauthorizedAccessException(FullFileRequiredMessage);
        }

        public static void Apply(Employee? employee)
        {
            if (employee == null || CanReadFullEmployeeFile)
                return;

            Redact(employee, new HashSet<Guid>());
        }

        public static void Apply(IEnumerable<Employee>? employees)
        {
            if (employees == null || CanReadFullEmployeeFile)
                return;

            var visited = new HashSet<Guid>();
            foreach (var employee in employees)
                Redact(employee, visited);
        }

        public static void Apply(Department? department)
        {
            if (department == null || CanReadFullEmployeeFile)
                return;

            var visited = new HashSet<Guid>();
            Redact(department.Manager, visited);
            Redact(department.Deputy, visited);
            Redact(department.CashCustodian, visited);
        }

        public static void Apply(IEnumerable<Department>? departments)
        {
            if (departments == null || CanReadFullEmployeeFile)
                return;

            foreach (var department in departments)
                Apply(department);
        }

        public static void Apply(IEnumerable<InterviewRecord>? interviews)
        {
            if (interviews == null || CanReadFullEmployeeFile)
                return;

            foreach (var interview in interviews)
            {
                interview.Notes = null;
                interview.TranscriptPath = null;
                interview.AudioPath = null;
                Apply(interview.Employee);
            }
        }

        private static void Redact(Employee? employee, HashSet<Guid> visited)
        {
            if (employee == null)
                return;

            if (employee.EmployeeId != Guid.Empty && !visited.Add(employee.EmployeeId))
                return;

            employee.NationalCode = string.Empty;
            employee.BirthCertificateNumber = string.Empty;
            employee.InsuranceNumber = string.Empty;

            employee.BankAccounts = new List<BankAccount>();
            employee.BackgroundRecords = new List<BackgroundRecord>();
            employee.RelatedPersons = new List<RelatedPerson>();
            employee.ForeignRelatives = new List<ForeignRelative>();

            if (employee.PersonFiles != null)
            {
                employee.PersonFiles = employee.PersonFiles
                    .Where(IsPortrait)
                    .ToList();
            }

            if (employee.Courses != null)
            {
                foreach (var course in employee.Courses)
                {
                    course.CertificateFileId = null;
                    course.CertificateFile = null;
                }
            }

            if (employee.Languages != null)
            {
                foreach (var language in employee.Languages)
                    language.CertificateFileId = null;
            }

            if (employee.Educations != null)
            {
                foreach (var education in employee.Educations)
                {
                    education.CertificateFileId = null;
                    education.CertificateFile = null;
                }
            }

            if (employee.Supplement != null)
            {
                employee.Supplement.Salary = 0;
                employee.Supplement.BankAccountId = null;
                employee.Supplement.BankAccount = null;
                employee.Supplement.ResumeFileId = null;
                employee.Supplement.ResumeFile = null;
                Redact(employee.Supplement.DirectManager, visited);
            }
        }

        private static bool IsPortrait(PersonFile file)
        {
            var title = file.FileType?.Title;
            return !string.IsNullOrWhiteSpace(title)
                && title.Contains("عکس", StringComparison.Ordinal);
        }
    }
}
