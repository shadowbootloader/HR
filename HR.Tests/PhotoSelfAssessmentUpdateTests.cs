using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class PhotoSelfAssessmentUpdateTests
{
    private readonly SqlServerFixture _sql;

    public PhotoSelfAssessmentUpdateTests(SqlServerFixture sql) => _sql = sql;

    [SkippableFact]
    public async Task Update_WithExistingSelfAssessment_AndANewPhoto_Saves()
    {
        Skip.IfNot(_sql.IsAvailable, _sql.SkipReason ?? "SQL Server آماده نیست.");
        var storage = Path.Combine(Path.GetTempPath(), "hr-photo-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, storage);

        Guid? recorder = Guid.NewGuid();
        Guid? employeeId = Guid.NewGuid();
        short? departmentId = null;
        var stagedFolders = new List<string>();

        try
        {
            await SeedHrAccountAsync(recorder.Value);
            AuthSession.SignIn(new CurrentUser
            {
                UserId = recorder.Value,
                Username = "photo-" + recorder.Value.ToString("N")[..8],
                DisplayName = "عکس",
                Roles = new[] { AppRoles.Hr }
            });

            await using var db = new PersonnelDbContext(
                new DbContextOptionsBuilder<PersonnelDbContext>()
                    .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                    .Options);
            var insurance = await db.InsuranceTypes.Where(item => item.Title == "تامین اجتماعی").Select(item => item.InsuranceTypeId).SingleAsync();
            var cooperation = await db.CooperationTypes.Where(item => item.Title == "تمام‌وقت").Select(item => item.CooperationTypeId).SingleAsync();
            var photoType = await db.FileTypes.Where(item => item.Title == "عکس پرسنلی").Select(item => item.FileTypeId).SingleAsync();
            var department = await new DepartmentService(db).CreateAsync(new Department
            {
                Title = "عکس " + Guid.NewGuid().ToString("N")[..6],
                IsActive = true
            });
            departmentId = department.DepartmentId;
            var id = employeeId.Value;
            await new EmployeeService(db).CreateAsync(new Employee
            {
                EmployeeId = id,
                FirstName = "نرگس",
                LastName = "عکس",
                FatherName = "رضا",
                NationalCode = "9988776659",
                BirthCertificateNumber = "44",
                BirthDate = new DateTime(1993, 4, 4),
                IssueDate = new DateTime(1993, 4, 5),
                Email = "photo-" + id.ToString("N")[..6] + "@example.com",
                InsuranceNumber = "1234567890",
                GenderId = 2,
                MaritalStatusId = 1,
                Supplement = new EmployeeSupplement
                {
                    PositionTitle = "کارشناس",
                    PersonnelCode = "PH-" + id.ToString("N")[..6],
                    InsuranceTypeId = insurance,
                    CooperationTypeId = cooperation,
                    DepartmentId = department.DepartmentId,
                    StartDate = new DateTime(2020, 4, 4),
                    Salary = 0
                },
                SelfAssessment = new EmployeeSelfAssessment
                {
                    Discipline = 40,
                    Speed = 40,
                    Effort = 40,
                    Negotiation = 40,
                    Patience = 40,
                    Creativity = 40,
                    Punctuality = 40,
                    Teamwork = 40,
                    Accuracy = 40,
                    Planning = 40
                }
            });

            var loaded = await new EmployeeService(db).GetByIdAsync(id);
            Assert.NotNull(loaded?.SelfAssessment);
            var incoming = new Employee
            {
                EmployeeId = id,
                FirstName = loaded!.FirstName,
                LastName = loaded.LastName,
                FatherName = loaded.FatherName,
                NationalCode = loaded.NationalCode,
                BirthCertificateNumber = loaded.BirthCertificateNumber,
                BirthDate = loaded.BirthDate,
                IssueDate = loaded.IssueDate,
                Email = loaded.Email,
                InsuranceNumber = loaded.InsuranceNumber,
                GenderId = loaded.GenderId,
                MaritalStatusId = loaded.MaritalStatusId,
                Supplement = new EmployeeSupplement
                {
                    PositionTitle = loaded.Supplement!.PositionTitle,
                    PersonnelCode = loaded.Supplement.PersonnelCode,
                    InsuranceTypeId = loaded.Supplement.InsuranceTypeId,
                    CooperationTypeId = loaded.Supplement.CooperationTypeId,
                    DepartmentId = loaded.Supplement.DepartmentId,
                    StartDate = loaded.Supplement.StartDate,
                    Salary = loaded.Supplement.Salary
                },
                SelfAssessment = new EmployeeSelfAssessment
                {
                    EmployeeSelfAssessmentId = Guid.NewGuid(),
                    EmployeeId = id,
                    Discipline = 80,
                    Speed = 40,
                    Effort = 40,
                    Negotiation = 40,
                    Patience = 40,
                    Creativity = 40,
                    Punctuality = 40,
                    Teamwork = 40,
                    Accuracy = 40,
                    Planning = 40
                }
            };
            incoming.PersonFiles.Add(new PersonFile
            {
                FileTypeId = photoType,
                FileAddress = Stage("photo.png", stagedFolders)
            });

            await using var updateDb = new PersonnelDbContext(
                new DbContextOptionsBuilder<PersonnelDbContext>()
                    .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                    .Options);
            var updated = await new EmployeeService(updateDb).UpdateAsync(incoming);
            Assert.Equal(80, updated.SelfAssessment!.Discipline);
            Assert.Single(updated.PersonFiles);

            await using var readBack = new PersonnelDbContext(
                new DbContextOptionsBuilder<PersonnelDbContext>()
                    .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                    .Options);
            var reread = await new EmployeeService(readBack).GetByIdAsync(id);
            var portrait = EmployeePhotos.PortraitPath(reread?.PersonFiles);
            Assert.False(string.IsNullOrWhiteSpace(portrait));
            Assert.True(File.Exists(new FileStorageService(storage).FullPath(portrait)));

            var listed = await new EmployeeService(readBack).GetAllAsync();
            Assert.Equal(portrait, EmployeePhotos.PortraitPath(listed.Single(item => item.EmployeeId == id).PersonFiles));

            var attempts = await readBack.AssessmentAttempts
                .Where(item => item.EmployeeId == id && item.Assessment.Code == HR.Services.Assessments.SelfAssessmentCatalog.Code)
                .ToListAsync();
            Assert.NotEmpty(attempts);
            Assert.All(attempts, item => Assert.Equal(recorder, item.RecordedByUserId));
        }
        finally
        {
            try
            {
                await CleanupSeededRowsAsync(recorder, employeeId, departmentId);
            }
            finally
            {
                AuthSession.SignOut();
                Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
                DeleteDirectory(storage);
                foreach (var folder in stagedFolders)
                    DeleteDirectory(folder);
            }
        }
    }

    private async Task SeedHrAccountAsync(Guid userId)
    {
        await using var db = new PersonnelDbContext(
            new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                .Options);
        var hrRole = await db.Roles.FirstOrDefaultAsync(item => item.Name.ToLower() == AppRoles.Hr.ToLower());
        if (hrRole == null)
        {
            var nextId = (byte)((await db.Roles.Select(item => (int?)item.RoleId).MaxAsync() ?? 0) + 1);
            hrRole = new Role { RoleId = nextId, Name = AppRoles.Hr };
            db.Roles.Add(hrRole);
            await db.SaveChangesAsync();
        }

        var username = "photo-" + userId.ToString("N")[..8];
        db.AppUsers.Add(new AppUser
        {
            AppUserId = userId,
            Username = username,
            DisplayName = "عکس",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.UserRoles.Add(new UserRole { AppUserId = userId, RoleId = hrRole.RoleId });
        await db.SaveChangesAsync();
    }

    private async Task CleanupSeededRowsAsync(Guid? recorder, Guid? employeeId, short? departmentId)
    {
        await using var db = new PersonnelDbContext(
            new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer(_sql.PersonnelConnection, sql => sql.UseHierarchyId())
                .Options);

        try
        {
            var attemptIds = await db.AssessmentAttempts
                .Where(item =>
                    (employeeId != null && item.EmployeeId == employeeId)
                    || (recorder != null && item.RecordedByUserId == recorder))
                .Select(item => item.AttemptId)
                .ToListAsync();

            if (attemptIds.Count > 0)
                await DeleteAttemptDependentsAsync(db, attemptIds);

            if (employeeId != null)
                await DeleteEmployeeDependentsAsync(db, employeeId.Value);

            if (attemptIds.Count > 0)
                await db.AssessmentAttempts.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();

            if (employeeId != null)
                await db.Employees.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();

            if (departmentId != null)
            {
                await db.Documents.Where(item => item.DepartmentId == departmentId).ExecuteDeleteAsync();
                await db.Departments.Where(item => item.DepartmentId == departmentId).ExecuteDeleteAsync();
            }
        }
        finally
        {
            if (recorder != null)
                await DeleteRecorderAsync(db, recorder.Value);
        }
    }

    private static async Task DeleteAttemptDependentsAsync(PersonnelDbContext db, List<Guid> attemptIds)
    {
        await db.ScoreAdjustmentAudits.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        await db.AssessmentAppeals.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        await db.AssessmentEvidences.Where(item => item.AttemptId != null && attemptIds.Contains(item.AttemptId.Value)).ExecuteDeleteAsync();
        await db.PerformanceBarrierFactors.Where(item => item.AttemptId != null && attemptIds.Contains(item.AttemptId.Value)).ExecuteDeleteAsync();
        await db.EvaluationAggregateComponents.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        await db.AssessmentQualityFlags.Where(item => item.AttemptId != null && attemptIds.Contains(item.AttemptId.Value)).ExecuteDeleteAsync();
        await db.AttemptDimensionScores.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        await db.AssessmentAnswers.Where(item => attemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        await db.AssessmentAssignments
            .Where(item => item.CompletedAttemptId != null && attemptIds.Contains(item.CompletedAttemptId.Value))
            .ExecuteDeleteAsync();
    }

    private static async Task DeleteEmployeeDependentsAsync(PersonnelDbContext db, Guid employeeId)
    {
        var evidenceIds = await db.AssessmentEvidences
            .Where(item => item.EmployeeId == employeeId)
            .Select(item => item.Id)
            .ToListAsync();
        if (evidenceIds.Count > 0)
        {
            await db.AssessmentEvidenceVerificationEvents.Where(item => evidenceIds.Contains(item.EvidenceId)).ExecuteDeleteAsync();
            await db.AssessmentEvidenceCriterionLinks.Where(item => evidenceIds.Contains(item.EvidenceId)).ExecuteDeleteAsync();
        }

        await db.AssessmentEvidenceCriterionLinks.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AssessmentEvidences.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.PerformanceBarrierFactors.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AssessmentAppeals.Where(item => item.EmployeeId == employeeId || item.ReviewerEmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AssessmentQualityFlags.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AssessmentAssignments
            .Where(item => item.EmployeeId == employeeId || item.EvaluatorEmployeeId == employeeId)
            .ExecuteDeleteAsync();
        await db.AssessmentAttempts
            .Where(item => item.EvaluatorEmployeeId == employeeId && item.EmployeeId != employeeId)
            .ExecuteDeleteAsync();

        var ownerIds = new[] { employeeId.ToString("N"), employeeId.ToString() };
        var groupIds = await db.DocumentOperationGroups
            .Where(item => item.OwnerKind == "Employee" && ownerIds.Contains(item.OwnerId))
            .Select(item => item.GroupId)
            .ToListAsync();
        if (groupIds.Count > 0)
        {
            await db.DocumentOperationAudits.Where(item => groupIds.Contains(item.GroupId)).ExecuteDeleteAsync();
            await db.DocumentOperationAlerts.Where(item => groupIds.Contains(item.GroupId)).ExecuteDeleteAsync();
            await db.DocumentOperationItems.Where(item => groupIds.Contains(item.GroupId)).ExecuteDeleteAsync();
            await db.DocumentOperationGroups.Where(item => groupIds.Contains(item.GroupId)).ExecuteDeleteAsync();
        }

        await db.Documents.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.InterviewRecords.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.LeaveRecords.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.PersonFiles.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.EmployeeSelfAssessments.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.EmployeeSupplements.Where(item => item.EmployeeId == employeeId).ExecuteDeleteAsync();
        await db.AppUsers.Where(item => item.EmployeeId == employeeId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.EmployeeId, (Guid?)null));
    }

    private static async Task DeleteRecorderAsync(PersonnelDbContext db, Guid recorder)
    {
        var leftoverAttemptIds = await db.AssessmentAttempts
            .Where(item => item.RecordedByUserId == recorder)
            .Select(item => item.AttemptId)
            .ToListAsync();
        if (leftoverAttemptIds.Count > 0)
        {
            await DeleteAttemptDependentsAsync(db, leftoverAttemptIds);
            await db.AssessmentAttempts.Where(item => leftoverAttemptIds.Contains(item.AttemptId)).ExecuteDeleteAsync();
        }

        await db.UserPermissionOverrides.Where(item => item.AppUserId == recorder).ExecuteDeleteAsync();
        await db.UserRoles.Where(item => item.AppUserId == recorder).ExecuteDeleteAsync();
        await db.AppUsers.Where(item => item.AppUserId == recorder).ExecuteDeleteAsync();
    }

    private static string Stage(string name, List<string> stagedFolders)
    {
        var folder = Path.Combine(Path.GetTempPath(), "hr-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        stagedFolders.Add(folder);
        var source = Path.Combine(folder, name);
        File.WriteAllBytes(source, new byte[] { 1, 2, 3, 4 });
        return new FileStorageService(Environment.GetEnvironmentVariable(FileStorageService.EnvironmentVariable)!).Stage(source, FileKind.Image).RelativePath;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}
