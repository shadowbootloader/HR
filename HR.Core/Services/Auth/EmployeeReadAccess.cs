using HR.Data;
using HR.Data.Entities;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Services.Auth
{
    /// <summary>
    /// Read-side authorization for employee files. Writes stay on <see cref="AccessGuard"/>.
    /// HR and Admin keep the full file. Viewer keeps directory access with sensitive fields removed.
    /// A signed-in user who is neither HR/Admin nor Viewer is self-scoped through <see cref="CurrentUser.EmployeeId"/>.
    /// </summary>
    public static class EmployeeReadAccess
    {
        public const string SignInRequiredMessage = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";
        public const string FullFileRequiredMessage = "نقش بیننده به پرونده کامل کارمند دسترسی ندارد.";
        public const string SessionExpiredMessage = "نشست شما منقضی شده است. دوباره وارد سامانه شوید.";
        public const string SessionRevokedMessage = "حساب کاربری غیرفعال است یا دیگر معتبر نیست. دوباره وارد سامانه شوید.";
        public const string SelfScopeDeniedMessage = "فقط پرونده خودتان قابل مشاهده است.";

        public static bool CanReadFullEmployeeFile
            => PermissionRuntime.Has(PermissionKeys.EmployeesSensitiveData);

        /// <summary>
        /// Viewer (and HR/Admin) may list other employees. Self-scoped accounts may not.
        /// </summary>
        public static bool CanReadDirectory
            => PermissionRuntime.Has(PermissionKeys.EmployeesRead);

        /// <summary>
        /// HR/Admin may read any employee explanation. Everyone else may read only their own employee id.
        /// Directory roles such as Viewer do not gain cross-employee score explanation from this check.
        /// </summary>
        public static bool CanReadEmployee(Guid employeeId)
        {
            var current = AuthSession.Current;
            if (current == null || employeeId == Guid.Empty)
                return false;
            if (AppRoles.CanManagePeople(current.Roles))
                return true;
            return current.EmployeeId == employeeId;
        }

        public static bool IsSelfScoped
        {
            get
            {
                var current = AuthSession.Current;
                return current != null && !CanReadDirectory;
            }
        }

        public static void RequireAuthenticated()
        {
            var current = AuthSession.Current;
            if (current == null)
            {
                var denied = new UnauthorizedAccessException(SignInRequiredMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied("EmployeeReadAccess.RequireAuthenticated", denied);
                throw denied;
            }

            if (AuthSession.IsExpired)
            {
                AuthSession.SignOut();
                var denied = new UnauthorizedAccessException(SessionExpiredMessage);
                HR.Services.Logging.EncryptedAudit.AccessDenied("EmployeeReadAccess.SessionExpired", denied);
                throw denied;
            }

            AuthSession.Touch();
        }

        public static async Task EnsureLiveSessionAsync(PersonnelDbContext db)
        {
            RequireAuthenticated();
            if (!AuthSession.StoreRefreshEnabled)
                return;

            var current = AuthSession.Current!;
            if (current.UserId == Guid.Empty)
                return;

            var user = await db.AppUsers
                .Include(item => item.Roles).ThenInclude(link => link.Role)
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.AppUserId == current.UserId);

            if (user == null || !user.IsActive)
            {
                AuthSession.SignOut();
                throw new UnauthorizedAccessException(SessionRevokedMessage);
            }

            AuthSession.ReplaceCurrent(AuthService.ToCurrent(user));
            AuthSession.Touch();
            try
            {
                await PermissionService.LoadCurrentFromKnownUserAsync(db, user);
            }
            catch (Exception)
            {
                // جدول مجوز ممکن است هنوز ساخته نشده باشد؛ پیش‌فرض نقش اعمال می‌شود.
            }
        }

        public static void RequireFullEmployeeFile()
        {
            RequireAuthenticated();
            if (!CanReadFullEmployeeFile)
                throw new UnauthorizedAccessException(FullFileRequiredMessage);
        }

        public static void RequireEmployeeRecord(Guid employeeId)
        {
            RequireAuthenticated();
            if (CanReadDirectory)
                return;

            if (IsSelfScoped && AuthSession.Current?.EmployeeId == employeeId)
                return;

            throw new UnauthorizedAccessException(SelfScopeDeniedMessage);
        }

        public static bool CanReadSensitiveFields(Guid employeeId)
        {
            if (CanReadFullEmployeeFile)
                return true;

            return IsSelfScoped && AuthSession.Current?.EmployeeId == employeeId;
        }

        public static bool AllowIncludeDeleted(bool includeDeleted)
            => includeDeleted && CanReadFullEmployeeFile;

        public static void Apply(Employee? employee)
        {
            if (employee == null)
                return;

            Redact(employee, new HashSet<Guid>());
        }

        public static void Apply(IEnumerable<Employee>? employees)
        {
            if (employees == null)
                return;

            var visited = new HashSet<Guid>();
            foreach (var employee in employees)
                Redact(employee, visited);
        }

        public static void Apply(Department? department)
        {
            if (department == null)
                return;

            var visited = new HashSet<Guid>();
            Redact(department.Manager, visited);
            Redact(department.Deputy, visited);
            Redact(department.CashCustodian, visited);
        }

        public static void Apply(IEnumerable<Department>? departments)
        {
            if (departments == null)
                return;

            foreach (var department in departments)
                Apply(department);
        }

        public static void Apply(IEnumerable<InterviewRecord>? interviews)
        {
            if (interviews == null)
                return;

            foreach (var interview in interviews)
            {
                if (!CanReadSensitiveFields(interview.EmployeeId))
                {
                    interview.Notes = null;
                    interview.TranscriptPath = null;
                    interview.AudioPath = null;
                }

                Apply(interview.Employee);
            }
        }

        public static IEnumerable<Employee> RestrictToVisibleEmployees(IEnumerable<Employee> employees)
        {
            if (CanReadDirectory)
                return employees;

            var selfId = AuthSession.Current?.EmployeeId;
            if (selfId == null)
                return Array.Empty<Employee>();

            return employees.Where(employee => employee.EmployeeId == selfId.Value);
        }

        public static IQueryable<Employee> RestrictToVisibleEmployees(IQueryable<Employee> employees)
        {
            ArgumentNullException.ThrowIfNull(employees);
            if (CanReadDirectory)
                return employees;

            var selfId = AuthSession.Current?.EmployeeId;
            if (selfId == null)
                return employees.Where(_ => false);

            var id = selfId.Value;
            return employees.Where(employee => employee.EmployeeId == id);
        }

        private static void Redact(Employee? employee, HashSet<Guid> visited)
        {
            if (employee == null)
                return;

            var firstVisit = employee.EmployeeId == Guid.Empty || visited.Add(employee.EmployeeId);

            if (CanReadSensitiveFields(employee.EmployeeId))
            {
                if (firstVisit)
                    Redact(employee.Supplement?.DirectManager, visited);
                return;
            }

            employee.NationalCode = string.Empty;
            employee.BirthCertificateNumber = string.Empty;
            employee.InsuranceNumber = string.Empty;
            employee.Email = string.Empty;
            employee.FatherName = string.Empty;
            employee.Description = null;
            employee.BirthDate = default;
            employee.IssueDate = default;
            employee.ChildrenCount = 0;
            employee.ReligionId = null;
            employee.DenominationId = null;
            employee.MilitaryStatusId = null;
            employee.ExemptionTypeId = null;
            employee.ExemptionReasonId = null;
            employee.IssueNode = null;
            employee.BirthNode = null;
            employee.ResidenceNode = null;

            employee.BankAccounts = new List<BankAccount>();
            employee.BackgroundRecords = new List<BackgroundRecord>();
            employee.RelatedPersons = new List<RelatedPerson>();
            employee.ForeignRelatives = new List<ForeignRelative>();
            employee.PhoneNumbers = new List<PhoneNumber>();
            employee.Addresses = new List<Address>();
            employee.Leaves = new List<LeaveRecord>();
            employee.PersonFiles = new List<PersonFile>();
            employee.SelfAssessment = null;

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
                if (firstVisit)
                    Redact(employee.Supplement.DirectManager, visited);
            }
        }
    }
}
