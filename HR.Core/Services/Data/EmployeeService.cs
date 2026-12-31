using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Compensation;
using HR.Services.Files;
using HR.Services.Logging;
using HR.Data.Entities;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HR.Services.Data
{
    public sealed class DirectManagerOption
    {
        public Guid EmployeeId { get; init; }
        public string Label { get; init; } = string.Empty;
    }

    public class EmployeeService : IEmployeeService, IDisposable
    {
        private readonly PersonnelDbContext? _owned;
        private readonly bool _ownsContext;
        private readonly IDbContextFactory<PersonnelDbContext>? _factory;
        private FileStorageService? _storage;
        private readonly AsyncLocal<PersonnelDbContext?> _operation = new();

        public string? LastSelfAssessmentAuditWarning { get; private set; }

        /// <summary>
        /// وقتی این سرویس به تراکنش فراخوان می‌پیوندد، ممیزی خودارزیابی اینجا می‌ماند تا مالک تراکنش پس از commit آن را تأیید کند.
        /// اگر فراخواننده‌ای بیرون از <see cref="EmployeeInterviewAtomicService"/> تراکنش را در اختیار دارد، باید این عضو را پس از commit بخواند و تأیید کند؛ نباید بی‌صدا از دست برود.
        /// </summary>
        public PendingRecordingAudit? PendingSelfAssessmentAudit { get; private set; }

        private PersonnelDbContext Db => _operation.Value ?? _owned!;

        private bool IsolateBorrowedTracker => _factory == null && !_ownsContext;

        private FileStorageService Storage => _storage ??= FileStorageService.Load();

        private DocumentLinkService Documents => new(Storage);

        // P0-6 lives in HR.Services.Auth; P0-7 lives in this namespace. HardDelete
        // must call the Auth tracker so last-admin park/rebase stays intact.
        private static class AuthBorrowedContextTracker
        {
            public static HashSet<Guid> CollectHardDeleteCandidates(PersonnelDbContext db, Guid employeeId)
                => HR.Services.Auth.BorrowedContextTracker.CollectHardDeleteCandidates(db, employeeId);

            public static void ThrowIfHardDeleteConflict(PersonnelDbContext db, Guid employeeId, IReadOnlyCollection<Guid> candidates)
                => HR.Services.Auth.BorrowedContextTracker.ThrowIfHardDeleteConflict(db, employeeId, candidates);

            public static HR.Services.Auth.BorrowedContextTracker.ChangeTrackerSnapshot Capture(PersonnelDbContext db)
                => HR.Services.Auth.BorrowedContextTracker.Capture(db);

            public static HR.Services.Auth.BorrowedContextTracker.CallerPendingChanges ParkExceptUsers(PersonnelDbContext db)
                => HR.Services.Auth.BorrowedContextTracker.ParkExceptUsers(db);

            public static Task RefreshTrackedEmployeeLinksAsync(PersonnelDbContext db, Guid employeeId, CancellationToken cancellationToken)
                => HR.Services.Auth.BorrowedContextTracker.RefreshTrackedEmployeeLinksAsync(db, employeeId, cancellationToken);
        }

        public EmployeeService(PersonnelDbContext db, bool ownsContext = false, FileStorageService? storage = null)
        {
            _owned = db;
            _ownsContext = ownsContext;
            _storage = storage;
        }

        public EmployeeService() : this(new PersonnelDbContext(), ownsContext: true)
        {
        }

        public EmployeeService(IDbContextFactory<PersonnelDbContext> factory, FileStorageService? storage = null)
        {
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            _storage = storage;
        }

        // ==================== خواندن ====================

        public async Task<List<Employee>> GetAllAsync(bool includeDeleted = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            includeDeleted = EmployeeReadAccess.AllowIncludeDeleted(includeDeleted);
            var query = Db.Employees
                .Include(e => e.Gender)
                .Include(e => e.MaritalStatus)
                .Include(e => e.Supplement)
                    .ThenInclude(s => s!.Department)
                .Include(e => e.Leaves)
                .Include(e => e.PersonFiles)
                    .ThenInclude(file => file.FileType)
                .AsQueryable();

            if (!includeDeleted)
                query = query.Where(e => !e.IsDeleted);

            var rows = await query
                .OrderBy(e => e.LastName)
                .ThenBy(e => e.FirstName)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();
            var visible = EmployeeReadAccess.RestrictToVisibleEmployees(rows).ToList();
            EmployeeReadAccess.Apply(visible);
            return visible;
        }

        /// <summary>
        /// فهرست صفحه کارکنان و مرکز آزمون. فقط فیلدهای دیده‌شده را می‌خواند و همان قواعد مشاهده و حذف حساس را نگه می‌دارد.
        /// </summary>
        public async Task<List<Employee>> GetRosterAsync(bool includeDeleted = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            includeDeleted = EmployeeReadAccess.AllowIncludeDeleted(includeDeleted);
            var today = DateTime.Today;
            var query = Db.Employees.AsNoTracking().AsQueryable();
            if (!includeDeleted)
                query = query.Where(e => !e.IsDeleted);

            var rows = await query
                .OrderBy(e => e.LastName)
                .ThenBy(e => e.FirstName)
                .Select(e => new
                {
                    e.EmployeeId,
                    e.FirstName,
                    e.LastName,
                    e.Email,
                    e.NationalCode,
                    e.IsDeleted,
                    GenderTitle = e.Gender != null ? e.Gender.Title : null,
                    PersonnelCode = e.Supplement != null ? e.Supplement.PersonnelCode : null,
                    PositionTitle = e.Supplement != null ? e.Supplement.PositionTitle : null,
                    HasSupplement = e.Supplement != null,
                    StartDate = e.Supplement != null ? e.Supplement.StartDate : (DateTime?)null,
                    EndDate = e.Supplement != null ? e.Supplement.EndDate : null,
                    DepartmentTitle = e.Supplement != null && e.Supplement.Department != null ? e.Supplement.Department.Title : null,
                    DepartmentLogo = e.Supplement != null && e.Supplement.Department != null ? e.Supplement.Department.LogoPath : null,
                    OnLeave = e.Leaves.Any(leave => !leave.IsCancelled && leave.StartDate.Date <= today && leave.EndDate.Date >= today),
                    PhotoPath = e.PersonFiles
                        .Where(file => file.FileType != null && file.FileType.Title.Contains("عکس") && file.FileAddress != null && file.FileAddress.Trim() != "" && file.FileAddress.Trim() != "—")
                        .OrderBy(file => file.PersonFileId)
                        .Select(file => file.FileAddress!.Trim())
                        .FirstOrDefault()
                })
                .ToListAsync();

            var employees = rows.Select(row =>
            {
                var employee = new Employee
                {
                    EmployeeId = row.EmployeeId,
                    FirstName = row.FirstName,
                    LastName = row.LastName,
                    Email = row.Email,
                    NationalCode = row.NationalCode,
                    IsDeleted = row.IsDeleted,
                    Gender = row.GenderTitle == null ? null! : new Gender { Title = row.GenderTitle },
                    Supplement = !row.HasSupplement ? null : new EmployeeSupplement
                    {
                        EmployeeId = row.EmployeeId,
                        PersonnelCode = row.PersonnelCode ?? "",
                        PositionTitle = row.PositionTitle ?? "",
                        StartDate = row.StartDate ?? default,
                        EndDate = row.EndDate,
                        Department = row.DepartmentTitle == null ? null : new Department
                        {
                            Title = row.DepartmentTitle,
                            LogoPath = row.DepartmentLogo
                        }
                    }
                };
                if (row.OnLeave)
                {
                    employee.Leaves.Add(new LeaveRecord
                    {
                        StartDate = today,
                        EndDate = today,
                        IsCancelled = false
                    });
                }
                if (!string.IsNullOrWhiteSpace(row.PhotoPath))
                {
                    employee.PersonFiles.Add(new PersonFile
                    {
                        FileAddress = row.PhotoPath,
                        FileType = new FileType { Title = "عکس" }
                    });
                }
                return employee;
            }).ToList();

            var visible = EmployeeReadAccess.RestrictToVisibleEmployees(employees).ToList();
            EmployeeReadAccess.Apply(visible);
            return visible;
        }

        public async Task<List<Employee>> GetDashboardRosterAsync()
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var rows = await Db.Employees
                .Include(e => e.Supplement)
                .Where(e => !e.IsDeleted)
                .AsNoTracking()
                .ToListAsync();
            var visible = EmployeeReadAccess.RestrictToVisibleEmployees(rows).ToList();
            EmployeeReadAccess.Apply(visible);
            return visible;
        }

        public async Task<List<Employee>> GetByDepartmentAsync(short departmentId, bool includeDeleted = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            includeDeleted = EmployeeReadAccess.AllowIncludeDeleted(includeDeleted);
            var query = Db.Employees
                .Include(e => e.Gender)
                .Include(e => e.MaritalStatus)
                .Include(e => e.Supplement)
                    .ThenInclude(s => s!.Department)
                .Include(e => e.Leaves)
                .Include(e => e.PersonFiles)
                    .ThenInclude(file => file.FileType)
                .Where(e => e.Supplement != null && e.Supplement.DepartmentId == departmentId);

            if (!includeDeleted)
                query = query.Where(e => !e.IsDeleted);

            var rows = await query
                .OrderBy(e => e.LastName)
                .ThenBy(e => e.FirstName)
                .AsNoTracking()
                .AsSplitQuery()
                .ToListAsync();
            var visible = EmployeeReadAccess.RestrictToVisibleEmployees(rows).ToList();
            EmployeeReadAccess.Apply(visible);
            return visible;
        }

        public async Task<Employee?> GetByIdAsync(Guid employeeId, bool includeDetails = true, bool includeDeleted = false)
        {
            EmployeeReadAccess.RequireAuthenticated();
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            EmployeeReadAccess.RequireEmployeeRecord(employeeId);
            includeDeleted = EmployeeReadAccess.AllowIncludeDeleted(includeDeleted);
            var query = Db.Employees.AsQueryable();

            if (includeDetails)
            {
                query = query
                    .Include(e => e.Gender)
                    .Include(e => e.MaritalStatus)
                    .Include(e => e.MilitaryStatus)
                    .Include(e => e.Religion)
                    .Include(e => e.Denomination)
                    .Include(e => e.Supplement)
                        .ThenInclude(s => s!.Department)
                    .Include(e => e.Supplement)
                        .ThenInclude(s => s!.DirectManager)
                    .Include(e => e.Supplement)
                        .ThenInclude(s => s!.InsuranceType)
                    .Include(e => e.Supplement)
                        .ThenInclude(s => s!.CooperationType)
                    .Include(e => e.Educations)
                        .ThenInclude(ed => ed.Degree)
                    .Include(e => e.Educations)
                        .ThenInclude(ed => ed.Status)
                    .Include(e => e.Courses)
                    .Include(e => e.BankAccounts)
                        .ThenInclude(b => b.Bank)
                    .Include(e => e.BankAccounts)
                        .ThenInclude(b => b.AccountType)
                    .Include(e => e.PhoneNumbers)
                        .ThenInclude(p => p.Type)
                    .Include(e => e.PhoneNumbers)
                        .ThenInclude(p => p.Status)
                    .Include(e => e.RelatedPersons)
                    .Include(e => e.Languages)
                        .ThenInclude(l => l.Language)
                    .Include(e => e.Languages)
                        .ThenInclude(l => l.ReadingLevel)
                    .Include(e => e.Languages)
                        .ThenInclude(l => l.WritingLevel)
                    .Include(e => e.Languages)
                        .ThenInclude(l => l.ComprehensionLevel)
                    .Include(e => e.Languages)
                        .ThenInclude(l => l.SpeakingLevel)
                    .Include(e => e.Softwares)
                        .ThenInclude(s => s.Software)
                    .Include(e => e.Softwares)
                        .ThenInclude(s => s.SkillLevel)
                    .Include(e => e.EmploymentHistories)
                    .Include(e => e.Citizenships)
                    .Include(e => e.ForeignTravels)
                    .Include(e => e.ForeignRelatives)
                    .Include(e => e.RelatedPersons).ThenInclude(r => r.ForeignCooperations)
                    .Include(e => e.OrganizationCooperations)
                    .Include(e => e.OtherActivities)
                    .Include(e => e.SacrificeRecords)
                    .Include(e => e.HiringRecords)
                    .Include(e => e.PersonFiles)
                    .Include(e => e.Addresses)
                    .Include(e => e.BackgroundRecords)
                    .Include(e => e.ExemptionType)
                    .Include(e => e.ExemptionReason)
                    .Include(e => e.SelfAssessment)
                    .Include(e => e.Leaves)
                    .Include(e => e.Abilities).ThenInclude(a => a.Ability)
                    .Include(e => e.Abilities).ThenInclude(a => a.SkillLevel)
                    .Include(e => e.WorkInterests).ThenInclude(w => w.InterestLevel)
                    .Include(e => e.PersonFiles).ThenInclude(p => p.FileType)
                    .Include(e => e.Citizenships).ThenInclude(c => c.Reason)
                    .Include(e => e.BackgroundRecords).ThenInclude(b => b.RecordType)
                    .Include(e => e.ForeignTravels).ThenInclude(t => t.TravelReason)
                    .Include(e => e.ForeignTravels).ThenInclude(t => t.TransportType)
                    .Include(e => e.ForeignRelatives).ThenInclude(f => f.AbroadReason)
                    .Include(e => e.RelatedPersons).ThenInclude(r => r.ForeignCooperations).ThenInclude(f => f.CenterType)
                    .Include(e => e.SacrificeRecords).ThenInclude(s => s.Relationship)
                    .Include(e => e.SacrificeRecords).ThenInclude(s => s.Type)
                    .Include(e => e.SacrificeRecords).ThenInclude(s => s.AmountUnit)
                    .Include(e => e.HiringRecords).ThenInclude(h => h.SectorType)
                    .Include(e => e.HiringRecords).ThenInclude(h => h.Result)
                    .Include(e => e.OrganizationCooperations).ThenInclude(o => o.SectorType);
            }

            var employee = await query
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId && (includeDeleted || !e.IsDeleted));
            EmployeeReadAccess.Apply(employee);
            return employee;
        }

        public async Task<Employee?> GetByNationalCodeAsync(string nationalCode)
        {
            EmployeeReadAccess.RequireFullEmployeeFile();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            EmployeeReadAccess.RequireFullEmployeeFile();
            var employee = await Db.Employees
                .Include(e => e.Supplement)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.NationalCode == nationalCode && !e.IsDeleted);
            EmployeeReadAccess.Apply(employee);
            return employee;
        }

        public async Task<Employee?> GetByPersonnelCodeAsync(string personnelCode)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var employee = await Db.Employees
                .Include(e => e.Supplement)
                .AsNoTracking()
                .FirstOrDefaultAsync(e => e.Supplement != null &&
                                          e.Supplement.PersonnelCode == personnelCode &&
                                          !e.IsDeleted);
            if (employee != null)
                EmployeeReadAccess.RequireEmployeeRecord(employee.EmployeeId);
            EmployeeReadAccess.Apply(employee);
            return employee;
        }

        public async Task<List<Employee>> SearchAsync(string term)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            if (string.IsNullOrWhiteSpace(term))
                return await GetAllAsync();

            term = term.Trim();
            var matchNationalCode = EmployeeReadAccess.CanReadFullEmployeeFile;

            var rows = await Db.Employees
                .Include(e => e.Gender)
                .Include(e => e.Supplement)
                    .ThenInclude(s => s!.Department)
                .Include(e => e.PersonFiles)
                    .ThenInclude(file => file.FileType)
                .Where(e => !e.IsDeleted &&
                       (e.FirstName.Contains(term) ||
                        e.LastName.Contains(term) ||
                        (matchNationalCode && e.NationalCode.Contains(term)) ||
                        (e.Supplement != null && e.Supplement.PersonnelCode.Contains(term)) ||
                        (e.FirstName + " " + e.LastName).Contains(term)))
                .OrderBy(e => e.LastName)
                .AsNoTracking()
                .ToListAsync();
            var visible = EmployeeReadAccess.RestrictToVisibleEmployees(rows).ToList();
            EmployeeReadAccess.Apply(visible);
            return visible;
        }

        public async Task<List<DirectManagerOption>> ListDirectManagerOptionsAsync(short departmentId, Guid? excludeEmployeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            if (!EmployeeReadAccess.CanReadDirectory)
                return new List<DirectManagerOption>();
            return await Db.EmployeeSupplements.AsNoTracking()
                .Where(item => item.DepartmentId == departmentId && !item.Employee.IsDeleted)
                .Where(item => excludeEmployeeId == null || item.EmployeeId != excludeEmployeeId)
                .OrderBy(item => item.Employee.LastName)
                .ThenBy(item => item.Employee.FirstName)
                .Select(item => new DirectManagerOption
                {
                    EmployeeId = item.EmployeeId,
                    Label = (item.Employee.FirstName + " " + item.Employee.LastName).Trim() + " — " + item.PersonnelCode
                })
                .ToListAsync();
        }

        public async Task<List<DirectManagerOption>> ListMatrixManagerOptionsAsync(Guid? excludeEmployeeId)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            if (!EmployeeReadAccess.CanReadDirectory)
                return new List<DirectManagerOption>();
            return await Db.Employees.AsNoTracking()
                .Where(item => !item.IsDeleted)
                .Where(item => excludeEmployeeId == null || item.EmployeeId != excludeEmployeeId)
                .OrderBy(item => item.LastName)
                .ThenBy(item => item.FirstName)
                .Select(item => new DirectManagerOption
                {
                    EmployeeId = item.EmployeeId,
                    Label = (item.FirstName + " " + item.LastName).Trim()
                        + (item.Supplement != null ? " — " + item.Supplement.PersonnelCode : string.Empty)
                })
                .ToListAsync();
        }

        // ==================== نوشتن ====================

        public async Task<Employee> CreateAsync(Employee employee)
        {
            await using var operation = Enter();
            ResetSelfAssessmentAuditState();
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            if (employee == null)
                throw new ArgumentNullException(nameof(employee));

            if (employee.EmployeeId == Guid.Empty)
                employee.EmployeeId = Guid.NewGuid();

            employee.IsDeleted = false;

            NormalizeForInsert(employee);
            await ValidateAsync(employee);

            var created = await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, async () =>
            {
                // FeatureEnabled stays false by default. Legacy keeps the P0-7
                // transaction, FileConsistencyScope, and document-link order.
                var decision = await EmployeeJournalGate.DecideAsync(Db, employee.EmployeeId);
                if (decision.Kind == EmployeeJournalKind.Blocked)
                {
                    await DrainOpenGroupAsync(decision.OpenGroupId);
                    throw new InvalidOperationException(EmployeeJournalGate.OpenGroupMessage);
                }

                if (decision.Kind == EmployeeJournalKind.Journal)
                {
                    if (await ReplayIdempotentGroupAsync(employee))
                        return employee;

                    var storage = FileStorageService.Load();
                    var plan = EmployeeJournalPlanner.PlanCreate(employee, storage, ResolveIdempotencyKey());
                    var processor = NewJournalProcessor(storage);
                    var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(Db);
                    await EmployeeJournalSave.RunAsync(
                        () => CommitCreateAsync(employee, plan, compensationReady),
                        plan.Group == null ? null : () => processor.PassAsync(plan.Group.GroupId),
                        plan.RequiresActiveFile);
                    return employee;
                }

                try
                {
                    // Join an ambient transaction when a caller (employee+interview unit of work)
                    // already owns the boundary. Standalone calls still begin, commit, and dispose.
                    var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(Db);
                    var ownsTransaction = Db.Database.CurrentTransaction == null;
                    using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                    await using var tx = ownsTransaction
                        ? await Db.Database.BeginTransactionAsync()
                        : null;
                    try
                    {
                        await EnsureUniqueCodesAsync(employee);
                        Db.Employees.Add(employee);
                        await Documents.SyncEmployeeAsync(Db, employee);
                        await Db.SaveChangesAsync();
                        if (employee.SelfAssessment != null)
                        {
                            var assessments = new AssessmentService(Db);
                            await assessments.RecordSelfAssessmentAsync(employee.EmployeeId, ToScores(employee.SelfAssessment));
                            PendingSelfAssessmentAudit = assessments.PendingRecordingAudit;
                            LastSelfAssessmentAuditWarning = assessments.LastRecordingAuditWarning;
                        }
                        if (compensationReady)
                            await CompensationAutoRecalc.AfterEmployeeChangeAsync(Db, employee.EmployeeId, CompensationTriggerReasons.ConditionChanged);
                        if (tx != null)
                            await tx.CommitAsync();
                        files.Succeed();
                        if (ownsTransaction)
                            await ConfirmSelfAssessmentAuditIfOwnedAsync();
                        return employee;
                    }
                    catch
                    {
                        if (tx != null)
                            await tx.RollbackAsync();
                        files.Fail();
                        throw;
                    }
                }
                catch (DbUpdateException ex)
                {
                    throw new InvalidOperationException(FormatDbError(ex), ex);
                }
            });
            EncryptedAudit.Info("Data.Employee", "Create", outcome: "success");
            return created;
        }

        private async Task CommitCreateAsync(Employee employee, EmployeeJournalPlan plan, bool compensationReady)
        {
            try
            {
                await using var tx = await Db.Database.BeginTransactionAsync();
                Db.Employees.Add(employee);
                if (plan.Group != null)
                    Db.DocumentOperationGroups.Add(plan.Group);
                await Db.SaveChangesAsync();
                if (employee.SelfAssessment != null)
                {
                    if (Db.Database.CurrentTransaction == null)
                        throw new InvalidOperationException("Self-assessment must join the employee transaction.");
                    var assessments = new AssessmentService(Db);
                    await assessments.RecordSelfAssessmentAsync(employee.EmployeeId, ToScores(employee.SelfAssessment));
                    PendingSelfAssessmentAudit = assessments.PendingRecordingAudit;
                    LastSelfAssessmentAuditWarning = assessments.LastRecordingAuditWarning;
                }
                if (compensationReady)
                    await CompensationAutoRecalc.AfterEmployeeChangeAsync(Db, employee.EmployeeId, CompensationTriggerReasons.ConditionChanged);
                await tx.CommitAsync();
                await ConfirmSelfAssessmentAuditIfOwnedAsync();
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatJournalDbError(ex), ex);
            }
        }

        public async Task<Employee> UpdateAsync(Employee employee)
        {
            await using var operation = Enter();
            ResetSelfAssessmentAuditState();
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            if (employee == null)
                throw new ArgumentNullException(nameof(employee));

            if (employee.EmployeeId == Guid.Empty)
                throw new InvalidOperationException("شناسه کارمند برای ویرایش نامعتبر است.");

            // Snapshot before borrowed-context isolation parks and reverts a tracked
            // Employee. UpdateCoreAsync copies from this payload, not from the parked instance.
            var payload = EmployeeUpdateGraph.Clone(employee);
            EmployeeChildGraph.StabilizeRemovedRequiredChildren(Db, payload.EmployeeId);
            var updated = await BorrowedContextTracker.ExecuteAsync(Db, IsolateBorrowedTracker, () =>
                UpdateCoreAsync(payload));
            EncryptedAudit.Info("Data.Employee", "Update", outcome: "success");
            return updated;
        }

        private async Task<Employee> UpdateCoreAsync(Employee employee)
        {
            // Park restores scalar pending values, not collection membership.
            // Keep the tracked Employee instance and reload persisted children from the database.
            EmployeeChildGraph.ReloadPersistedChildren(Db, employee.EmployeeId);
            var existing = await Db.Employees
                .Include(e => e.Supplement)
                .Include(e => e.Educations)
                .Include(e => e.Courses)
                .Include(e => e.BankAccounts)
                .Include(e => e.PhoneNumbers)
                .Include(e => e.RelatedPersons)
                .Include(e => e.Languages)
                .Include(e => e.Softwares)
                .Include(e => e.EmploymentHistories)
                .Include(e => e.Citizenships)
                .Include(e => e.ForeignTravels)
                .Include(e => e.ForeignRelatives)
                .Include(e => e.RelatedPersons).ThenInclude(r => r.ForeignCooperations)
                .Include(e => e.OrganizationCooperations)
                .Include(e => e.OtherActivities)
                .Include(e => e.SacrificeRecords)
                .Include(e => e.HiringRecords)
                .Include(e => e.BackgroundRecords)
                .Include(e => e.Addresses)
                .Include(e => e.PersonFiles)
                .Include(e => e.Abilities)
                .Include(e => e.WorkInterests)
                .Include(e => e.SelfAssessment)
                .FirstOrDefaultAsync(e => e.EmployeeId == employee.EmployeeId);

            if (existing == null)
                throw new InvalidOperationException("کارمند یافت نشد.");

            var decision = await EmployeeJournalGate.DecideAsync(Db, employee.EmployeeId);
            if (decision.Kind == EmployeeJournalKind.Blocked)
            {
                await DrainOpenGroupAsync(decision.OpenGroupId);
                throw new InvalidOperationException(EmployeeJournalGate.OpenGroupMessage);
            }

            var journal = decision.Kind == EmployeeJournalKind.Journal;
            if (journal && await ReplayIdempotentGroupAsync(existing))
                return existing;

            await ValidateAsync(employee);
            DetachLookups(employee);

            // فیلدهای اصلی (کلید و پرچم حذف نرم را دست نمی‌زنیم)
            var id = existing.EmployeeId;
            var wasDeleted = existing.IsDeleted;
            Db.Entry(existing).CurrentValues.SetValues(employee);
            existing.EmployeeId = id;
            existing.IsDeleted = wasDeleted;

            if (employee.Supplement != null)
            {
                employee.Supplement.EmployeeId = id;
                if (existing.Supplement == null)
                {
                    if (employee.Supplement.EmployeeSupplementId == Guid.Empty)
                        employee.Supplement.EmployeeSupplementId = Guid.NewGuid();
                    Db.EmployeeSupplements.Add(employee.Supplement);
                }
                else
                {
                    employee.Supplement.EmployeeSupplementId = existing.Supplement.EmployeeSupplementId;
                    employee.Supplement.EmployeeId = id;
                    Db.Entry(existing.Supplement).CurrentValues.SetValues(employee.Supplement);
                }
            }
            else if (existing.Supplement != null)
            {
                Db.EmployeeSupplements.Remove(existing.Supplement);
                existing.Supplement = null;
            }

            // وابسته‌های RelatedPerson قبل از خود RelatedPerson حذف می‌شوند.
            ReplaceChildren(existing.ForeignCooperations, employee.ForeignCooperations, id, (x, empId) => { x.EmployeeId = empId; if (x.ForeignCooperationId == Guid.Empty) x.ForeignCooperationId = Guid.NewGuid(); });
            ReplaceChildren(existing.Citizenships, employee.Citizenships, id, (x, empId) => { x.EmployeeId = empId; if (x.CitizenshipId == Guid.Empty) x.CitizenshipId = Guid.NewGuid(); });
            ReplaceChildren(existing.BackgroundRecords, employee.BackgroundRecords, id, (x, empId) => { x.EmployeeId = empId; if (x.BackgroundRecordId == Guid.Empty) x.BackgroundRecordId = Guid.NewGuid(); });
            ReplaceChildren(existing.Addresses, employee.Addresses, id, (x, empId) => { x.EmployeeId = empId; x.RelatedPersonId = null; if (x.AddressId == Guid.Empty) x.AddressId = Guid.NewGuid(); });
            ReplaceChildren(existing.PhoneNumbers, employee.PhoneNumbers, id, (x, empId) => { x.EmployeeId = empId; if (x.PhoneNumberId == Guid.Empty) x.PhoneNumberId = Guid.NewGuid(); });
            EmployeeJournalPlan? journalPlan = null;
            if (journal)
            {
                journalPlan = EmployeeJournalPlanner.PlanUpdate(
                    id,
                    existing.PersonFiles.ToList(),
                    employee,
                    FileStorageService.Load(),
                    ResolveIdempotencyKey());
                ApplyJournalPersonFiles(existing.PersonFiles, journalPlan, id);
            }
            else
            {
                ReplaceChildren(existing.PersonFiles, employee.PersonFiles, id, (x, empId) => { x.EmployeeId = empId; if (x.PersonFileId == Guid.Empty) x.PersonFileId = Guid.NewGuid(); });
            }
            foreach (var person in existing.RelatedPersons.ToList())
                Db.RemoveRange(person.ForeignCooperations);

            ReplaceChildren(existing.RelatedPersons, employee.RelatedPersons, id, (x, empId) => { x.EmployeeId = empId; if (x.RelatedPersonId == Guid.Empty) x.RelatedPersonId = Guid.NewGuid(); });

            ReplaceChildren(existing.Educations, employee.Educations, id, (x, empId) => { x.EmployeeId = empId; if (x.EducationId == Guid.Empty) x.EducationId = Guid.NewGuid(); });
            ReplaceChildren(existing.Courses, employee.Courses, id, (x, empId) => { x.EmployeeId = empId; if (x.CourseId == Guid.Empty) x.CourseId = Guid.NewGuid(); });
            ReplaceChildren(existing.BankAccounts, employee.BankAccounts, id, (x, empId) => { x.EmployeeId = empId; if (x.BankAccountId == Guid.Empty) x.BankAccountId = Guid.NewGuid(); });
            ReplaceChildren(existing.Languages, employee.Languages, id, (x, empId) => { x.EmployeeId = empId; if (x.EmployeeLanguageId == Guid.Empty) x.EmployeeLanguageId = Guid.NewGuid(); });
            ReplaceChildren(existing.Softwares, employee.Softwares, id, (x, empId) => { x.EmployeeId = empId; if (x.EmployeeSoftwareId == Guid.Empty) x.EmployeeSoftwareId = Guid.NewGuid(); });
            ReplaceChildren(existing.EmploymentHistories, employee.EmploymentHistories, id, (x, empId) => { x.EmployeeId = empId; if (x.EmploymentHistoryId == Guid.Empty) x.EmploymentHistoryId = Guid.NewGuid(); });
            ReplaceChildren(existing.ForeignTravels, employee.ForeignTravels, id, (x, empId) => { x.EmployeeId = empId; if (x.ForeignTravelId == Guid.Empty) x.ForeignTravelId = Guid.NewGuid(); });
            ReplaceChildren(existing.ForeignRelatives, employee.ForeignRelatives, id, (x, empId) => { x.EmployeeId = empId; if (x.ForeignRelativeId == Guid.Empty) x.ForeignRelativeId = Guid.NewGuid(); });
            ReplaceChildren(existing.OrganizationCooperations, employee.OrganizationCooperations, id, (x, empId) => { x.EmployeeId = empId; if (x.OrganizationCooperationId == Guid.Empty) x.OrganizationCooperationId = Guid.NewGuid(); });
            ReplaceChildren(existing.OtherActivities, employee.OtherActivities, id, (x, empId) => { x.EmployeeId = empId; if (x.OtherActivityId == Guid.Empty) x.OtherActivityId = Guid.NewGuid(); });
            ReplaceChildren(existing.SacrificeRecords, employee.SacrificeRecords, id, (x, empId) => { x.EmployeeId = empId; if (x.SacrificeRecordId == Guid.Empty) x.SacrificeRecordId = Guid.NewGuid(); });
            ReplaceChildren(existing.HiringRecords, employee.HiringRecords, id, (x, empId) => { x.EmployeeId = empId; if (x.HiringRecordId == Guid.Empty) x.HiringRecordId = Guid.NewGuid(); });
            ReplaceChildren(existing.Abilities, employee.Abilities, id, (x, empId) => { x.EmployeeId = empId; if (x.EmployeeAbilityId == Guid.Empty) x.EmployeeAbilityId = Guid.NewGuid(); });
            ReplaceChildren(existing.WorkInterests, employee.WorkInterests, id, (x, empId) => { x.EmployeeId = empId; if (x.EmployeeWorkInterestId == Guid.Empty) x.EmployeeWorkInterestId = Guid.NewGuid(); });

            if (employee.SelfAssessment != null)
            {
                if (existing.SelfAssessment == null)
                {
                    employee.SelfAssessment.EmployeeId = id;
                    if (employee.SelfAssessment.EmployeeSelfAssessmentId == Guid.Empty)
                        employee.SelfAssessment.EmployeeSelfAssessmentId = Guid.NewGuid();
                    Db.Set<EmployeeSelfAssessment>().Add(employee.SelfAssessment);
                }
                else
                {
                    employee.SelfAssessment.EmployeeSelfAssessmentId = existing.SelfAssessment.EmployeeSelfAssessmentId;
                    employee.SelfAssessment.EmployeeId = id;
                    Db.Entry(existing.SelfAssessment).CurrentValues.SetValues(employee.SelfAssessment);
                }
            }
            else if (existing.SelfAssessment != null)
            {
                Db.Set<EmployeeSelfAssessment>().Remove(existing.SelfAssessment);
                existing.SelfAssessment = null;
            }


            // لینک حساب بانکی به Supplement (حتی اگر خالی شد null شود)
            if (existing.Supplement != null)
            {
                existing.Supplement.BankAccountId = existing.BankAccounts.Count > 0
                    ? existing.BankAccounts.First().BankAccountId
                    : null;
            }

            if (journal)
            {
                var updateStorage = FileStorageService.Load();
                var updateProcessor = NewJournalProcessor(updateStorage);
                var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(Db);
                await EmployeeJournalSave.RunAsync(
                    () => CommitUpdateAsync(existing, journalPlan, compensationReady),
                    journalPlan?.Group == null ? null : () => updateProcessor.PassAsync(journalPlan.Group.GroupId),
                    journalPlan?.RequiresActiveFile == true);
                return existing;
            }

            try
            {
                var compensationReady = await CompensationAutoRecalc.IsSchemaReadyAsync(Db);
                var ownsTransaction = Db.Database.CurrentTransaction == null;
                using var files = FileConsistencyScope.EnterFor(Db, ownsTransaction);
                var attempts = ownsTransaction ? CompensationAutoRecalc.MaxLockSetAttempts : 1;
                for (var attempt = 1; attempt <= attempts; attempt++)
                {
                    await using var tx = ownsTransaction
                        ? await Db.Database.BeginTransactionAsync()
                        : null;
                    try
                    {
                        if (compensationReady)
                            await CompensationAutoRecalc.LockCurrentJobProfileForEmployeeSaveAsync(Db, existing.EmployeeId);
                        await EnsureUniqueCodesAsync(employee);
                        await Documents.SyncEmployeeAsync(Db, existing);
                        await Db.SaveChangesAsync();
                        if (existing.SelfAssessment != null)
                        {
                            var assessments = new AssessmentService(Db);
                            await assessments.RecordSelfAssessmentAsync(existing.EmployeeId, ToScores(existing.SelfAssessment));
                            PendingSelfAssessmentAudit = assessments.PendingRecordingAudit;
                            LastSelfAssessmentAuditWarning = assessments.LastRecordingAuditWarning;
                        }
                        if (compensationReady)
                            await CompensationAutoRecalc.AfterEmployeeChangeAsync(Db, existing.EmployeeId, CompensationTriggerReasons.ConditionChanged);
                        if (tx != null)
                            await tx.CommitAsync();
                        files.Succeed();
                        if (ownsTransaction)
                            await ConfirmSelfAssessmentAuditIfOwnedAsync();
                        break;
                    }
                    catch (Exception ex) when (ownsTransaction && CompensationAutoRecalc.IsLockSetChanged(ex))
                    {
                        if (tx != null)
                            await tx.RollbackAsync();
                        CompensationAutoRecalc.NoteLockSetRerun();
                        if (attempt == attempts)
                        {
                            files.Fail();
                            throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                        }
                    }
                    catch
                    {
                        if (tx != null)
                            await tx.RollbackAsync();
                        files.Fail();
                        throw;
                    }
                }
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatDbError(ex), ex);
            }

            return existing;
        }

        private async Task CommitUpdateAsync(Employee existing, EmployeeJournalPlan? plan, bool compensationReady)
        {
            try
            {
                for (var attempt = 1; attempt <= CompensationAutoRecalc.MaxLockSetAttempts; attempt++)
                {
                    await using var tx = await Db.Database.BeginTransactionAsync();
                    try
                    {
                        if (compensationReady)
                            await CompensationAutoRecalc.LockCurrentJobProfileForEmployeeSaveAsync(Db, existing.EmployeeId);
                        if (plan?.Group != null && Db.Entry(plan.Group).State == EntityState.Detached)
                            Db.DocumentOperationGroups.Add(plan.Group);
                        await Db.SaveChangesAsync();
                        if (existing.SelfAssessment != null)
                        {
                            if (Db.Database.CurrentTransaction == null)
                                throw new InvalidOperationException("Self-assessment must join the employee transaction.");
                            var assessments = new AssessmentService(Db);
                            await assessments.RecordSelfAssessmentAsync(existing.EmployeeId, ToScores(existing.SelfAssessment));
                            PendingSelfAssessmentAudit = assessments.PendingRecordingAudit;
                            LastSelfAssessmentAuditWarning = assessments.LastRecordingAuditWarning;
                        }
                        if (compensationReady)
                            await CompensationAutoRecalc.AfterEmployeeChangeAsync(Db, existing.EmployeeId, CompensationTriggerReasons.ConditionChanged);
                        await tx.CommitAsync();
                        await ConfirmSelfAssessmentAuditIfOwnedAsync();
                        break;
                    }
                    catch (Exception ex) when (CompensationAutoRecalc.IsLockSetChanged(ex))
                    {
                        await tx.RollbackAsync();
                        CompensationAutoRecalc.NoteLockSetRerun();
                        if (attempt == CompensationAutoRecalc.MaxLockSetAttempts)
                            throw new InvalidOperationException(CompensationAutoRecalc.LockSetChangedMessage);
                    }
                    catch
                    {
                        await tx.RollbackAsync();
                        throw;
                    }
                }
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatJournalDbError(ex), ex);
            }
        }

        private void ResetSelfAssessmentAuditState()
        {
            LastSelfAssessmentAuditWarning = null;
            PendingSelfAssessmentAudit = null;
        }

        private async Task ConfirmSelfAssessmentAuditIfOwnedAsync()
        {
            if (Db.Database.CurrentTransaction != null || PendingSelfAssessmentAudit == null)
                return;

            try
            {
                LastSelfAssessmentAuditWarning = await AssessmentAssessorRules.ConfirmPendingRecordingAuditAsync(
                    PendingSelfAssessmentAudit);
            }
            catch (Exception)
            {
                LastSelfAssessmentAuditWarning = AssessmentAssessorPicker.SelfAssessmentAuditWarning;
            }

            PendingSelfAssessmentAudit = null;
        }

        private static void DetachLookups(Employee employee)
        {
            employee.Gender = null!;
            employee.MaritalStatus = null!;
            employee.MilitaryStatus = null;
            employee.Religion = null;
            employee.Denomination = null;
            employee.ExemptionType = null;
            employee.ExemptionReason = null;
            employee.Supplement?.Department = null!;
            if (employee.Supplement != null) employee.Supplement.DirectManager = null;
            if (employee.Supplement != null) employee.Supplement.MatrixManager = null;
            employee.Supplement?.InsuranceType = null!;
            employee.Supplement?.CooperationType = null!;
            if (employee.Supplement != null) employee.Supplement.Employee = null!;
            if (employee.SelfAssessment != null) employee.SelfAssessment.Employee = null!;

            foreach (var file in employee.PersonFiles) file.FileType = null!;
            foreach (var edu in employee.Educations)
            {
                edu.Degree = null!;
                edu.Status = null!;
                edu.Employee = null!;
            }
            foreach (var bank in employee.BankAccounts)
            {
                bank.Bank = null!;
                bank.AccountType = null!;
                bank.Employee = null!;
            }
            foreach (var phone in employee.PhoneNumbers)
            {
                phone.Type = null!;
                phone.Status = null!;
                phone.Employee = null;
            }
            foreach (var language in employee.Languages)
            {
                language.Employee = null!;
                language.Language = null!;
                language.ReadingLevel = null!;
                language.WritingLevel = null!;
                language.ComprehensionLevel = null!;
                language.SpeakingLevel = null!;
            }
            foreach (var software in employee.Softwares)
            {
                software.Employee = null!;
                software.Software = null!;
                software.SkillLevel = null!;
            }
            foreach (var ability in employee.Abilities)
            {
                ability.Employee = null!;
                ability.Ability = null!;
                ability.SkillLevel = null!;
            }
            foreach (var person in employee.RelatedPersons)
            {
                person.Employee = null!;
                foreach (var cooperation in person.ForeignCooperations)
                {
                    cooperation.CenterType = null!;
                    cooperation.Employee = null;
                    cooperation.RelatedPerson = null;
                }
            }
        }

        private void ReplaceChildren<T>(
            ICollection<T> existing,
            ICollection<T>? incoming,
            Guid employeeId,
            Action<T, Guid> prepare) where T : class
        {
            foreach (var old in existing.ToList())
            {
                var state = Db.Entry(old).State;
                // Parked Added children are detached and were never inserted.
                // Marking them Deleted would cancel the payload clone insert of the same key.
                // Delete first: removing a required child from the collection severs a
                // non-nullable FK before EF can mark the orphan Deleted.
                if (state == EntityState.Detached)
                {
                    existing.Remove(old);
                    continue;
                }

                Db.Remove(old);
                existing.Remove(old);
            }

            if (incoming == null) return;
            foreach (var item in incoming)
            {
                prepare(item, employeeId);
                existing.Add(item);
                Db.Entry(item).State = EntityState.Added;
            }
        }

        public async Task<bool> SoftDeleteAsync(Guid employeeId)
        {
            await using var operation = Enter();
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            var employee = await Db.Employees.FindAsync(employeeId);
            if (employee == null) return false;

            employee.IsDeleted = true;
            await Db.SaveChangesAsync();
            EncryptedAudit.Info("Data.Employee", "SoftDelete", outcome: "success");
            return true;
        }

        public async Task<bool> HardDeleteAsync(Guid employeeId, CancellationToken cancellationToken = default)
        {
            await using var operation = Enter();
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);

            var db = Db;
            db.ChangeTracker.DetectChanges();
            var candidates = AuthBorrowedContextTracker.CollectHardDeleteCandidates(db, employeeId);
            AuthBorrowedContextTracker.ThrowIfHardDeleteConflict(db, employeeId, candidates);

            var ownsAtStart = db.Database.CurrentTransaction == null;
            var attempt = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attempt++;
                try
                {
                    return await HardDeleteOnceAsync(db, employeeId, Documents, cancellationToken);
                }
                catch (HardDeleteLinkedSetChangedException) when (ownsAtStart && attempt < AuthLockCatalog.HardDeleteRetryLimit)
                {
                    AuthConcurrency.ReleaseOwnedProcessGates(db);
                }
                catch (Exception ex) when (ownsAtStart && attempt < AuthLockCatalog.OwnedRetryLimit &&
                                           AuthConcurrency.IsRetryableOwnedFailure(ex))
                {
                    AuthConcurrency.ReleaseOwnedProcessGates(db);
                }
            }
        }

        private static async Task<bool> HardDeleteOnceAsync(
            PersonnelDbContext db,
            Guid employeeId,
            DocumentLinkService documents,
            CancellationToken cancellationToken)
        {
            db.ChangeTracker.DetectChanges();
            var candidates = AuthBorrowedContextTracker.CollectHardDeleteCandidates(db, employeeId);
            AuthBorrowedContextTracker.ThrowIfHardDeleteConflict(db, employeeId, candidates);

            var snapshot = AuthBorrowedContextTracker.Capture(db);
            var parked = AuthBorrowedContextTracker.ParkExceptUsers(db);
            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? tx = null;
            FileConsistencyScope? files = null;
            var began = false;
            try
            {
                var joined = db.Database.CurrentTransaction != null;
                if (joined && AuthConcurrency.LedgerHoldsAnyAppUserLock(db))
                    throw new InvalidOperationException(AuthConcurrency.LockOrderViolationMessage);

                if (!joined)
                {
                    tx = await db.Database.BeginTransactionAsync(cancellationToken);
                    began = true;
                }

                // Own the filesystem journal only when this call owns the SQL
                // transaction. A caller-owned transaction stays Pending until
                // CompleteCallerOwned after the caller commits or rolls back.
                files = FileConsistencyScope.EnterFor(db, ownsTransaction: began);

                await AuthConcurrency.AcquireEmployeeAsync(db, employeeId, cancellationToken);

                var linkedIds = await AuthConcurrency.DiscoverLinkedUserIdsAsync(db, employeeId, cancellationToken);
                var discovered = candidates.Concat(linkedIds).Distinct().ToList();
                AuthBorrowedContextTracker.ThrowIfHardDeleteConflict(db, employeeId, discovered);

                await AuthConcurrency.AcquireAppUsersAscendingAsync(
                    db, linkedIds, AuthLockCatalog.DefaultTimeoutMs, cancellationToken);

                var verified = await AuthConcurrency.DiscoverLinkedUserIdsAsync(db, employeeId, cancellationToken);
                if (!SameIdSet(linkedIds, verified))
                {
                    snapshot.Restore(db);
                    if (tx != null)
                        await tx.RollbackAsync(cancellationToken);
                    files.Fail();
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    if (!began)
                        throw new InvalidOperationException(AuthConcurrency.HardDeleteSetChangedMessage);
                    throw new HardDeleteLinkedSetChangedException();
                }

                AuthBorrowedContextTracker.ThrowIfHardDeleteConflict(db, employeeId, verified);
                parked.ParkUsers(db);

                await EmployeeHardDeleteBlockers.ThrowIfBlockedAsync(db, employeeId, cancellationToken);

                var employee = await db.Employees
                    .Include(e => e.Supplement)
                    .Include(e => e.SelfAssessment)
                    .Include(e => e.Educations)
                    .Include(e => e.Courses)
                    .Include(e => e.BankAccounts)
                    .Include(e => e.PhoneNumbers)
                    .Include(e => e.Languages)
                    .Include(e => e.Softwares)
                    .Include(e => e.EmploymentHistories)
                    .Include(e => e.Citizenships)
                    .Include(e => e.ForeignTravels)
                    .Include(e => e.ForeignRelatives)
                    .Include(e => e.ForeignCooperations)
                    .Include(e => e.Leaves)
                    .Include(e => e.RelatedPersons).ThenInclude(r => r.ForeignCooperations)
                    .Include(e => e.OrganizationCooperations)
                    .Include(e => e.OtherActivities)
                    .Include(e => e.SacrificeRecords)
                    .Include(e => e.HiringRecords)
                    .Include(e => e.BackgroundRecords)
                    .Include(e => e.PersonFiles)
                    .Include(e => e.Addresses)
                    .Include(e => e.Abilities)
                    .Include(e => e.WorkInterests)
                    .Include(e => e.RelatedPersons)
                    .FirstOrDefaultAsync(e => e.EmployeeId == employeeId, cancellationToken);

                if (employee == null)
                {
                    if (tx != null)
                        await tx.CommitAsync(cancellationToken);
                    files.Succeed();
                    parked.Restore(db);
                    if (began)
                        AuthConcurrency.ReleaseOwnedProcessGates(db);
                    return false;
                }

                var managedDepartments = await db.Departments
                    .Where(d => d.ManagerEmployeeId == employeeId
                             || d.DeputyEmployeeId == employeeId
                             || d.CashCustodianEmployeeId == employeeId)
                    .ToListAsync(cancellationToken);
                foreach (var department in managedDepartments)
                {
                    if (department.ManagerEmployeeId == employeeId) department.ManagerEmployeeId = null;
                    if (department.DeputyEmployeeId == employeeId) department.DeputyEmployeeId = null;
                    if (department.CashCustodianEmployeeId == employeeId) department.CashCustodianEmployeeId = null;
                }

                var directReports = await db.EmployeeSupplements
                    .Where(item => item.DirectManagerEmployeeId == employeeId)
                    .ToListAsync(cancellationToken);
                foreach (var report in directReports)
                    report.DirectManagerEmployeeId = null;

                await documents.RemoveEmployeeAsync(db, employeeId);

                var attempts = await db.AssessmentAttempts
                    .Where(attempt => attempt.EmployeeId == employeeId)
                    .Include(attempt => attempt.Answers)
                    .ToListAsync(cancellationToken);
                db.RemoveRange(attempts.SelectMany(attempt => attempt.Answers));
                db.RemoveRange(attempts);
                db.RemoveRange(employee.Leaves);
                db.RemoveRange(employee.ForeignCooperations);
                db.RemoveRange(employee.RelatedPersons.SelectMany(p => p.ForeignCooperations));
                db.RemoveRange(employee.Citizenships);
                db.RemoveRange(employee.BackgroundRecords);
                db.RemoveRange(employee.Addresses);
                db.RemoveRange(employee.PhoneNumbers);
                db.RemoveRange(employee.PersonFiles);
                db.RemoveRange(employee.Educations);
                db.RemoveRange(employee.Courses);
                db.RemoveRange(employee.BankAccounts);
                db.RemoveRange(employee.Languages);
                db.RemoveRange(employee.Softwares);
                db.RemoveRange(employee.EmploymentHistories);
                db.RemoveRange(employee.ForeignTravels);
                db.RemoveRange(employee.ForeignRelatives);
                db.RemoveRange(employee.OrganizationCooperations);
                db.RemoveRange(employee.OtherActivities);
                db.RemoveRange(employee.SacrificeRecords);
                db.RemoveRange(employee.HiringRecords);
                db.RemoveRange(employee.Abilities);
                db.RemoveRange(employee.WorkInterests);
                db.RemoveRange(employee.RelatedPersons);
                if (employee.Supplement != null) db.Remove(employee.Supplement);
                if (employee.SelfAssessment != null) db.Remove(employee.SelfAssessment);
                db.Employees.Remove(employee);
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                }
                catch (Exception ex) when (EmployeeHardDeleteBlockers.IsForeignKeyFailure(ex))
                {
                    throw new EmployeeHardDeleteBlockedException(
                        EmployeeHardDeleteBlockers.RaceRefusalMessage,
                        ex);
                }
                await AuthBorrowedContextTracker.RefreshTrackedEmployeeLinksAsync(db, employeeId, cancellationToken);
                if (tx != null)
                    await tx.CommitAsync(cancellationToken);
                files.Succeed();
                parked.RebaseHardDeleteRestore(db, verified);
                if (began)
                    AuthConcurrency.ReleaseOwnedProcessGates(db);
                return true;
            }
            catch (HardDeleteLinkedSetChangedException)
            {
                throw;
            }
            catch
            {
                snapshot.Restore(db);
                if (tx != null)
                {
                    try { await tx.RollbackAsync(cancellationToken); }
                    catch (Exception) { }
                }

                files?.Fail();
                if (began)
                    AuthConcurrency.ReleaseOwnedProcessGates(db);
                throw;
            }
            finally
            {
                files?.Dispose();
                if (tx != null)
                    await tx.DisposeAsync();
            }
        }

        private static bool SameIdSet(IReadOnlyCollection<Guid> left, IReadOnlyCollection<Guid> right)
        {
            if (left.Count != right.Count)
                return false;
            var set = left.ToHashSet();
            return right.All(set.Contains);
        }

        public async Task<bool> RestoreAsync(Guid employeeId)
        {
            await using var operation = Enter();
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            var employee = await Db.Employees.FindAsync(employeeId);
            if (employee == null) return false;

            employee.IsDeleted = false;
            await Db.SaveChangesAsync();
            EncryptedAudit.Info("Data.Employee", "Restore", outcome: "success");
            return true;
        }

        // ==================== بررسی تکراری بودن ====================

        public async Task<bool> ExistsNationalCodeAsync(string nationalCode, Guid? excludeId = null)
        {
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
            // Unique index IX_Employee_NationalCode includes soft-deleted rows.
            var query = Db.Employees.Where(e => e.NationalCode == nationalCode);
            if (excludeId.HasValue)
                query = query.Where(e => e.EmployeeId != excludeId.Value);

            return await query.AnyAsync();
        }

        public async Task<bool> ExistsPersonnelCodeAsync(string personnelCode, Guid? excludeId = null)
        {
            EmployeeReadAccess.RequireAuthenticated();
            await using var operation = Enter();
            await EmployeeReadAccess.EnsureLiveSessionAsync(Db);
            var query = Db.EmployeeSupplements
                .Where(s => s.PersonnelCode == personnelCode);

            if (excludeId.HasValue)
                query = query.Where(s => s.EmployeeId != excludeId.Value);

            return await query.AnyAsync();
        }

        // ==================== کمکی Create ====================

        private static void NormalizeForInsert(Employee employee)
        {
            if (employee.Supplement != null)
            {
                if (employee.Supplement.EmployeeSupplementId == Guid.Empty)
                    employee.Supplement.EmployeeSupplementId = Guid.NewGuid();

                employee.Supplement.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.Educations)
            {
                if (item.EducationId == Guid.Empty) item.EducationId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.Courses)
            {
                if (item.CourseId == Guid.Empty) item.CourseId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.BankAccounts)
            {
                if (item.BankAccountId == Guid.Empty) item.BankAccountId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.PhoneNumbers)
            {
                if (item.PhoneNumberId == Guid.Empty) item.PhoneNumberId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.RelatedPersons)
            {
                if (item.RelatedPersonId == Guid.Empty) item.RelatedPersonId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.Languages)
            {
                if (item.EmployeeLanguageId == Guid.Empty) item.EmployeeLanguageId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.Softwares)
            {
                if (item.EmployeeSoftwareId == Guid.Empty) item.EmployeeSoftwareId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.EmploymentHistories)
            {
                if (item.EmploymentHistoryId == Guid.Empty) item.EmploymentHistoryId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.Citizenships)
            {
                if (item.CitizenshipId == Guid.Empty) item.CitizenshipId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.ForeignTravels)
            {
                if (item.ForeignTravelId == Guid.Empty) item.ForeignTravelId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.ForeignRelatives)
            {
                if (item.ForeignRelativeId == Guid.Empty) item.ForeignRelativeId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.ForeignCooperations)
            {
                if (item.ForeignCooperationId == Guid.Empty) item.ForeignCooperationId = Guid.NewGuid();
                if (item.RelatedPersonId == null) item.EmployeeId = employee.EmployeeId;
                else item.EmployeeId = null;
            }

            foreach (var person in employee.RelatedPersons)
            {
                foreach (var cooperation in person.ForeignCooperations)
                {
                    if (cooperation.ForeignCooperationId == Guid.Empty)
                        cooperation.ForeignCooperationId = Guid.NewGuid();
                    cooperation.EmployeeId = null;
                    cooperation.RelatedPersonId = person.RelatedPersonId;
                }
            }

            foreach (var item in employee.OrganizationCooperations)
            {
                if (item.OrganizationCooperationId == Guid.Empty) item.OrganizationCooperationId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.OtherActivities)
            {
                if (item.OtherActivityId == Guid.Empty) item.OtherActivityId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.SacrificeRecords)
            {
                if (item.SacrificeRecordId == Guid.Empty) item.SacrificeRecordId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.HiringRecords)
            {
                if (item.HiringRecordId == Guid.Empty) item.HiringRecordId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            foreach (var item in employee.BackgroundRecords)
            {
                if (item.BackgroundRecordId == Guid.Empty) item.BackgroundRecordId = Guid.NewGuid();
                item.EmployeeId = employee.EmployeeId;
            }

            if (employee.Supplement != null &&
                employee.Supplement.BankAccountId == null &&
                employee.BankAccounts.Count > 0)
            {
                employee.Supplement.BankAccountId = employee.BankAccounts.First().BankAccountId;
            }
        }

        private async Task ValidateAsync(Employee employee)
        {
            if (string.IsNullOrWhiteSpace(employee.FirstName))
                throw new InvalidOperationException("نام الزامی است.");

            if (string.IsNullOrWhiteSpace(employee.LastName))
                throw new InvalidOperationException("نام خانوادگی الزامی است.");

            if (!NationalCode.IsValid(employee.NationalCode))
                throw new InvalidOperationException("کد ملی نامعتبر است.");

            var problem = EmployeeValidator.Validate(employee, DateTime.Today);
            if (problem != null)
                throw new InvalidOperationException(problem);

            await EnsureUniqueCodesAsync(employee);

            if (employee.GenderId == 0)
                throw new InvalidOperationException("جدول Gender خالی است یا مقدار جنسیت نامعتبر است.");

            if (employee.MaritalStatusId == 0)
                throw new InvalidOperationException("جدول MaritalStatus خالی است یا وضعیت تأهل نامعتبر است.");

            if (employee.GenderId == 2)
            {
                if (employee.MilitaryStatusId != null || employee.ExemptionTypeId != null || employee.ExemptionReasonId != null)
                    throw new InvalidOperationException("برای جنسیت با شناسه ۲، نظام‌وظیفه و معافیت باید خالی باشد.");
            }
            else if (employee.GenderId == 1)
            {
                if (employee.MilitaryStatusId == null)
                    throw new InvalidOperationException("برای جنسیت با شناسه ۱، وضعیت نظام‌وظیفه الزامی است.");

                var exempt = employee.MilitaryStatusId == 1;
                if (exempt && (employee.ExemptionTypeId == null || employee.ExemptionReasonId == null))
                    throw new InvalidOperationException("برای وضعیت نظام‌وظیفه ۱، نوع و علت معافیت الزامی است.");
                if (!exempt && (employee.ExemptionTypeId != null || employee.ExemptionReasonId != null))
                    throw new InvalidOperationException("نوع و علت معافیت فقط وقتی مجاز است که وضعیت نظام‌وظیفه ۱ باشد.");
            }

            if (employee.Supplement != null)
            {
                if (employee.Supplement.DepartmentId is short departmentId && departmentId > 0)
                {
                    var exists = await Db.Departments.AsNoTracking()
                        .AnyAsync(d => d.DepartmentId == departmentId);
                    if (!exists)
                        throw new InvalidOperationException("دپارتمان انتخاب‌شده در پایگاه داده وجود ندارد.");
                }
                else
                {
                    employee.Supplement.DepartmentId = null;
                    employee.Supplement.DirectManagerEmployeeId = null;
                }

                if (employee.Supplement.DirectManagerEmployeeId is Guid managerId)
                {
                    if (managerId == employee.EmployeeId)
                        throw new InvalidOperationException("کارمند نمی‌تواند مدیر مستقیم خودش باشد.");
                    if (employee.Supplement.DepartmentId is not short selectedDepartment)
                        throw new InvalidOperationException("برای انتخاب مدیر مستقیم، دپارتمان را هم انتخاب کنید.");

                    var sameDepartment = await Db.EmployeeSupplements.AsNoTracking()
                        .AnyAsync(item => item.EmployeeId == managerId
                            && item.DepartmentId == selectedDepartment
                            && !item.Employee.IsDeleted);
                    if (!sameDepartment)
                        throw new InvalidOperationException("مدیر مستقیم باید از کارکنان فعال همان دپارتمان باشد.");
                }

                if (employee.Supplement.MatrixManagerEmployeeId is Guid matrixManagerId)
                {
                    if (matrixManagerId == Guid.Empty)
                    {
                        employee.Supplement.MatrixManagerEmployeeId = null;
                    }
                    else
                    {
                        if (matrixManagerId == employee.EmployeeId)
                            throw new InvalidOperationException("کارمند نمی‌تواند مدیر ماتریسی خودش باشد.");

                        var liveMatrixManager = await Db.Employees.AsNoTracking()
                            .AnyAsync(item => item.EmployeeId == matrixManagerId && !item.IsDeleted);
                        if (!liveMatrixManager)
                            throw new InvalidOperationException("مدیر ماتریسی باید از کارکنان فعال باشد.");
                    }
                }

                if (string.IsNullOrWhiteSpace(employee.Supplement.PersonnelCode))
                    throw new InvalidOperationException("کد پرسنلی الزامی است.");

                var personnelCode = employee.Supplement.PersonnelCode;
                var duplicatePersonnelCode = await Db.EmployeeSupplements.AsNoTracking()
                    .AnyAsync(s => s.PersonnelCode == personnelCode && s.EmployeeId != employee.EmployeeId);
                if (duplicatePersonnelCode)
                    throw new InvalidOperationException("این کد پرسنلی قبلاً برای کارمند دیگری (فعال یا حذف‌شده) ثبت شده است.");
            }

            foreach (var bank in employee.BankAccounts)
            {
                if (bank.BankId <= 0)
                    throw new InvalidOperationException("برای حساب بانکی، بانک معتبر انتخاب نشده است (جدول Bank را بررسی کنید).");
            }

            foreach (var lang in employee.Languages)
            {
                if (lang.LanguageId <= 0)
                    throw new InvalidOperationException("برای زبان، عنوان معتبر انتخاب نشده است (جدول Language را بررسی کنید).");
            }
        }

        /// <summary>
        /// Rechecks unique national-code and personnel-code indexes inside the
        /// write transaction. Soft-deleted employees still occupy NationalCode.
        /// The unique indexes remain the fail-closed backstop for races.
        /// </summary>
        private async Task EnsureUniqueCodesAsync(Employee employee)
        {
            var nationalCode = employee.NationalCode;
            var employeeId = employee.EmployeeId;
            var sameNationalCode = await Db.Employees.AsNoTracking()
                .Where(e => e.NationalCode == nationalCode && e.EmployeeId != employeeId)
                .Select(e => (bool?)e.IsDeleted)
                .FirstOrDefaultAsync();
            if (sameNationalCode.HasValue)
            {
                throw new InvalidOperationException(sameNationalCode.Value
                    ? "این کد ملی برای یک کارمند حذف‌شده ثبت است. او را از فهرست «حذف‌شده» بازگردانید."
                    : "این کد ملی قبلاً ثبت شده است.");
            }

            if (employee.Supplement == null || string.IsNullOrWhiteSpace(employee.Supplement.PersonnelCode))
                return;

            var personnelCode = employee.Supplement.PersonnelCode;
            var duplicatePersonnelCode = await Db.EmployeeSupplements.AsNoTracking()
                .AnyAsync(s => s.PersonnelCode == personnelCode && s.EmployeeId != employeeId);
            if (duplicatePersonnelCode)
                throw new InvalidOperationException("این کد پرسنلی قبلاً برای کارمند دیگری (فعال یا حذف‌شده) ثبت شده است.");
        }

        private static SelfAssessmentScores ToScores(EmployeeSelfAssessment source) => new()
        {
            Discipline = source.Discipline,
            Speed = source.Speed,
            Effort = source.Effort,
            Negotiation = source.Negotiation,
            Patience = source.Patience,
            Creativity = source.Creativity,
            Punctuality = source.Punctuality,
            Teamwork = source.Teamwork,
            Accuracy = source.Accuracy,
            Planning = source.Planning
        };

        private static string FormatDbError(DbUpdateException ex)
        {
            var root = ex.GetBaseException()?.Message ?? ex.Message;

            if (root.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) ||
                root.Contains("duplicate", StringComparison.OrdinalIgnoreCase) ||
                root.Contains("Cannot insert duplicate", StringComparison.OrdinalIgnoreCase))
            {
                return "مقدار تکراری است (کد ملی، کد پرسنلی، شبا یا کارت بانکی). جزئیات: " + root;
            }

            if (root.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase) ||
                root.Contains("REFERENCE", StringComparison.OrdinalIgnoreCase))
            {
                return "یکی از مقادیر Lookup یا دپارتمان نامعتبر است. جداول پایه را پر کنید. جزئیات: " + root;
            }

            return "خطا در ذخیره در پایگاه داده: " + root;
        }

        /// <summary>Optional click id. A new key is generated when this is empty. The feature flag is never turned on here.</summary>
        internal string? JournalIdempotencyKey { get; set; }

        private string ResolveIdempotencyKey()
        {
            var key = string.IsNullOrWhiteSpace(JournalIdempotencyKey)
                ? Guid.NewGuid().ToString("N")
                : JournalIdempotencyKey.Trim();
            JournalIdempotencyKey = null;
            return key;
        }

        /// <summary>Test seam. Production leaves this unset and uses <see cref="W30Publisher"/>.</summary>
        internal Func<IW30Publisher>? JournalPublisherFactory { get; set; }

        private DocumentJournalProcessor NewJournalProcessor(FileStorageService storage)
            => new(new EfDocumentJournalStore(Db), JournalPublisherFactory?.Invoke() ?? new W30Publisher(), storage);

        private async Task DrainOpenGroupAsync(Guid? groupId)
        {
            if (groupId is not Guid id)
                return;
            var storage = FileStorageService.Load();
            await NewJournalProcessor(storage).PassAsync(id);
        }

        private async Task<bool> ReplayIdempotentGroupAsync(Employee employee)
        {
            if (string.IsNullOrWhiteSpace(JournalIdempotencyKey))
                return false;

            var key = JournalIdempotencyKey.Trim();
            var groupId = await Db.DocumentOperationGroups.AsNoTracking()
                .Where(group => group.IdempotencyKey == key)
                .Select(group => (Guid?)group.GroupId)
                .FirstOrDefaultAsync();
            if (groupId is not Guid id)
                return false;

            JournalIdempotencyKey = null;
            var storage = FileStorageService.Load();
            var pass = await NewJournalProcessor(storage).PassAsync(id);
            var requiresFile = await Db.DocumentOperationItems.AsNoTracking()
                .AnyAsync(item => item.GroupId == id && item.Kind == DocumentOperationKind.Promote);
            EmployeeJournalSave.ThrowIfIncomplete(pass, requiresFile);
            return true;
        }

        private void ApplyJournalPersonFiles(ICollection<PersonFile> existing, EmployeeJournalPlan plan, Guid employeeId)
        {
            foreach (var personFileId in plan.RemovePersonFileIds)
            {
                var file = existing.FirstOrDefault(item => item.PersonFileId == personFileId);
                if (file == null)
                    continue;
                Db.Remove(file);
                existing.Remove(file);
            }

            foreach (var file in plan.InsertPersonFiles)
            {
                JournalPaths.RejectStagedAddress(file.FileAddress);
                file.EmployeeId = employeeId;
                existing.Add(file);
                Db.Entry(file).State = EntityState.Added;
            }
        }

        private static string FormatJournalDbError(DbUpdateException ex)
        {
            var root = ex.GetBaseException()?.Message ?? ex.Message;
            if (root.Contains("UX_DocumentOperationGroup_Owner_Open", StringComparison.OrdinalIgnoreCase)
                || root.Contains("OwnerKind", StringComparison.OrdinalIgnoreCase) && root.Contains("duplicate", StringComparison.OrdinalIgnoreCase))
            {
                return EmployeeJournalGate.OpenGroupMessage;
            }

            return FormatDbError(ex);
        }

        public void Dispose()
        {
            if (_ownsContext) Db.Dispose();
        }

        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }

        private sealed class OperationScope : IAsyncDisposable
        {
            private readonly EmployeeService? _owner;
            private readonly PersonnelDbContext? _db;

            private OperationScope()
            {
            }

            public OperationScope(EmployeeService owner, PersonnelDbContext db)
            {
                _owner = owner;
                _db = db;
            }

            public static OperationScope None { get; } = new();

            public async ValueTask DisposeAsync()
            {
                if (_owner == null || _db == null)
                    return;

                _owner._operation.Value = null;
                await _db.DisposeAsync();
            }
        }
    }
}
