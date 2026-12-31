using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using HR.Services.Logging;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// WP-M01: matrix manager supplement persistence, manager eligibility, and project-scoped peers.
/// SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class MatrixManagerAndProjectPeerTests : IAsyncLifetime
{
    private SqlitePersonnelStore _store = null!;
    private AssessmentExecutionService _execution = null!;
    private ProjectService _projects = null!;
    private string _storage = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        EncryptedAudit.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        await _store.SeedEmployeeAndManagerEvalAsync();
        _execution = new AssessmentExecutionService(_store.Factory());
        _projects = new ProjectService(_store.Factory());
        _storage = Path.Combine(Path.GetTempPath(), "hr-m01-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_storage);
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, _storage);
        SignIn(AppRoles.Hr);
    }

    public async Task DisposeAsync()
    {
        EncryptedAudit.ResetForTests();
        AuthSession.ResetForTests();
        Environment.SetEnvironmentVariable(FileStorageService.EnvironmentVariable, null);
        if (Directory.Exists(_storage))
            Directory.Delete(_storage, recursive: true);
        await _store.DisposeAsync();
    }

    [Fact]
    public void SupplementaryForm_HasMatrixManagerSelectorBesideDirectManager()
    {
        var root = FindRepoRoot();
        var xaml = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "Supplementary.xaml"));
        var code = File.ReadAllText(Path.Combine(root, "HR", "Controls", "AddEmployees", "Supplementary.xaml.cs"));
        Assert.Contains("x:Name=\"DirectManagerCombo\"", xaml);
        Assert.Contains("x:Name=\"MatrixManagerCombo\"", xaml);
        Assert.Contains("مدیر ماتریسی", xaml);
        Assert.Contains("MatrixManagerEmployeeId", code);
        Assert.Contains("ListMatrixManagerOptionsAsync", code);
        Assert.Equal(
            "ارزیاب ارزیابی مدیر باید مدیر مستقیم یا مدیر ماتریسی کارمند باشد.",
            AssessmentAssessorRules.ManagerAssessorInvalidMessage);
    }

    [Fact]
    public async Task Supplement_SavesUpdatesAndClearsLiveMatrixManager()
    {
        var employeeId = await CreateEmployeeAsync("کارمند");
        var firstMatrix = await CreateEmployeeAsync("ماتریس‌یک");
        var secondMatrix = await CreateEmployeeAsync("ماتریس‌دو");

        await SetMatrixManagerAsync(employeeId, firstMatrix);
        Assert.Equal(firstMatrix, await ReadMatrixManagerAsync(employeeId));

        await SetMatrixManagerAsync(employeeId, secondMatrix);
        Assert.Equal(secondMatrix, await ReadMatrixManagerAsync(employeeId));

        await SetMatrixManagerAsync(employeeId, null);
        Assert.Null(await ReadMatrixManagerAsync(employeeId));
    }

    [Fact]
    public async Task Supplement_RejectsSelfMissingAndDeletedMatrixManager()
    {
        var employeeId = await CreateEmployeeAsync("کارمند");
        var liveId = await CreateEmployeeAsync("زنده");
        var deletedId = await CreateEmployeeAsync("حذف");
        await SoftDeleteAsync(deletedId);

        var self = await Assert.ThrowsAsync<InvalidOperationException>(() => SetMatrixManagerAsync(employeeId, employeeId));
        Assert.Equal("کارمند نمی‌تواند مدیر ماتریسی خودش باشد.", self.Message);

        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => SetMatrixManagerAsync(employeeId, Guid.NewGuid()));
        Assert.Equal("مدیر ماتریسی باید از کارکنان فعال باشد.", missing.Message);

        var deleted = await Assert.ThrowsAsync<InvalidOperationException>(() => SetMatrixManagerAsync(employeeId, deletedId));
        Assert.Equal("مدیر ماتریسی باید از کارکنان فعال باشد.", deleted.Message);

        await SetMatrixManagerAsync(employeeId, liveId);
        Assert.Equal(liveId, await ReadMatrixManagerAsync(employeeId));
    }

    [Fact]
    public async Task ManagerEvaluation_AcceptsDirectAndMatrix_RejectsUnrelatedAndFormerMatrix()
    {
        var employeeId = await SeedEmployeeAsync();
        var directId = await SeedEmployeeAsync();
        var matrixId = await SeedEmployeeAsync();
        var strangerId = await SeedEmployeeAsync();
        await SeedScaleAssessmentAsync("m01-mgr");
        await SetDirectManagerAsync(employeeId, directId);
        await SetMatrixManagerDirectAsync(employeeId, matrixId);
        SignIn(AppRoles.Hr);

        var audit = new CapturingAuditLogger();
        EncryptedAudit.Current = audit;

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var directSave = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "m01-mgr", 6, EvaluationTypes.Manager, directId));
        Assert.Equal(directId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == directSave)).EvaluatorEmployeeId);

        var matrixSave = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "m01-mgr", 7, EvaluationTypes.Manager, matrixId));
        Assert.Equal(matrixId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == matrixSave)).EvaluatorEmployeeId);

        var unrelated = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-mgr", 5, EvaluationTypes.Manager, strangerId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, unrelated.Message);
        Assert.Contains(audit.Entries, item => item.Operation == "SaveAttempt" && item.Outcome == "failure");

        await SetMatrixManagerDirectAsync(employeeId, null);
        var cleared = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-mgr", 5, EvaluationTypes.Manager, matrixId)));
        Assert.Equal(AssessmentAssessorRules.ManagerAssessorInvalidMessage, cleared.Message);

        await SetMatrixManagerDirectAsync(employeeId, matrixId);
        await MarkDeletedAsync(matrixId);
        var deleted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-mgr", 5, EvaluationTypes.Manager, matrixId)));
        Assert.Equal(AssessmentAttemptPersistence.MissingEvaluatorMessage, deleted.Message);
    }

    [Fact]
    public async Task UnscopedPeer_AcceptsDepartmentAndSharedActiveProject_RejectsInactiveAndStrangers()
    {
        var employeeId = await SeedEmployeeAsync();
        var deptPeerId = await SeedEmployeeAsync();
        var projectPeerId = await SeedEmployeeAsync();
        var strangerId = await SeedEmployeeAsync();
        var inactiveMemberPeerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, deptPeerId);
        await SeedScaleAssessmentAsync("m01-peer");
        SignIn(AppRoles.Hr);

        var active = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(active.Id, employeeId, "عضو", 40);
        await _projects.AssignMemberAsync(active.Id, projectPeerId, "عضو", 40);
        var inactiveMembership = await _projects.AssignMemberAsync(active.Id, inactiveMemberPeerId, "عضو", 20);
        await _projects.RemoveMemberAsync(inactiveMembership.Id);

        var planned = await _projects.CreateProjectAsync(new Project
        {
            Code = "INA-" + (++_seq),
            Title = "غیرفعال",
            Status = ProjectStatuses.Planned
        });
        var plannedPeerId = await SeedEmployeeAsync();
        await using (var seed = _store.Open())
        {
            seed.ProjectMembers.Add(Member(planned.Id, employeeId));
            seed.ProjectMembers.Add(Member(planned.Id, plannedPeerId));
            await seed.SaveChangesAsync();
        }

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var deptSave = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "m01-peer", 6, EvaluationTypes.Peer, deptPeerId));
        Assert.Equal(deptPeerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == deptSave)).EvaluatorEmployeeId);

        var projectSave = await service.SaveAttemptAsync(ScaleAttempt(
            employeeId, "m01-peer", 6, EvaluationTypes.Peer, projectPeerId));
        Assert.Equal(projectPeerId, (await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == projectSave)).EvaluatorEmployeeId);

        var inactiveMember = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-peer", 5, EvaluationTypes.Peer, inactiveMemberPeerId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, inactiveMember.Message);

        var inactiveProject = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-peer", 5, EvaluationTypes.Peer, plannedPeerId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, inactiveProject.Message);

        var stranger = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SaveAttemptAsync(ScaleAttempt(employeeId, "m01-peer", 5, EvaluationTypes.Peer, strangerId)));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, stranger.Message);
    }

    [Fact]
    public async Task ProjectScopedPeer_RequiresActiveMembershipOfThatProject()
    {
        var employeeId = await SeedEmployeeAsync();
        var sameProjectPeerId = await SeedEmployeeAsync();
        var otherProjectPeerId = await SeedEmployeeAsync();
        var deptPeerId = await SeedEmployeeAsync();
        await PlaceInSameDepartmentAsync(employeeId, deptPeerId);
        await SeedScaleAssessmentAsync("m01-scope");
        SignIn(AppRoles.Hr);

        var project = await CreateActiveProjectAsync();
        var otherProject = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 40);
        await _projects.AssignMemberAsync(project.Id, sameProjectPeerId, "عضو", 40);
        await _projects.AssignMemberAsync(otherProject.Id, employeeId, "عضو", 30);
        await _projects.AssignMemberAsync(otherProject.Id, otherProjectPeerId, "عضو", 30);

        var accepted = await _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
        {
            ProjectId = project.Id,
            EvaluationType = EvaluationTypes.Peer,
            EvaluatorEmployeeId = sameProjectPeerId,
            Attempt = ScaleAttempt(employeeId, "m01-scope", 6, EvaluationTypes.Peer, sameProjectPeerId)
        });
        await using (var db = _store.Open())
        {
            var stored = await db.AssessmentAttempts.SingleAsync(item => item.AttemptId == accepted);
            Assert.Equal(sameProjectPeerId, stored.EvaluatorEmployeeId);
            Assert.Equal(project.Id, stored.ProjectId);
        }

        var otherProjectPeer = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                ProjectId = project.Id,
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = otherProjectPeerId,
                Attempt = ScaleAttempt(employeeId, "m01-scope", 5, EvaluationTypes.Peer, otherProjectPeerId)
            }));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, otherProjectPeer.Message);

        var deptOnly = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                ProjectId = project.Id,
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = deptPeerId,
                Attempt = ScaleAttempt(employeeId, "m01-scope", 5, EvaluationTypes.Peer, deptPeerId)
            }));
        Assert.Equal(AssessmentAssessorRules.PeerAssessorInvalidMessage, deptOnly.Message);

        var planned = await _projects.CreateProjectAsync(new Project
        {
            Code = "PLN-" + (++_seq),
            Title = "برنامه",
            Status = ProjectStatuses.Planned
        });
        await using (var seed = _store.Open())
        {
            seed.ProjectMembers.Add(Member(planned.Id, employeeId));
            seed.ProjectMembers.Add(Member(planned.Id, sameProjectPeerId));
            await seed.SaveChangesAsync();
        }

        var inactiveProject = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _execution.SubmitAttemptWithContextAsync(new ContextualAttemptSave
            {
                ProjectId = planned.Id,
                EvaluationType = EvaluationTypes.Peer,
                EvaluatorEmployeeId = sameProjectPeerId,
                Attempt = ScaleAttempt(employeeId, "m01-scope", 5, EvaluationTypes.Peer, sameProjectPeerId)
            }));
        Assert.Equal(AssessmentAttemptPersistence.InactiveProjectMessage, inactiveProject.Message);
    }

    [Fact]
    public async Task EligibleAssessorPicker_IncludesDirectAndMatrixManagers_AndProjectScopedPeers()
    {
        var employeeId = await SeedEmployeeAsync();
        var directId = await SeedEmployeeAsync();
        var matrixId = await SeedEmployeeAsync();
        var samePersonId = await SeedEmployeeAsync();
        var deptPeerId = await SeedEmployeeAsync();
        var projectPeerId = await SeedEmployeeAsync();
        var otherProjectPeerId = await SeedEmployeeAsync();
        await SetDirectManagerAsync(employeeId, directId);
        await SetMatrixManagerDirectAsync(employeeId, matrixId);
        await PlaceInSameDepartmentAsync(employeeId, deptPeerId);
        SignIn(AppRoles.Hr);

        var project = await CreateActiveProjectAsync();
        var otherProject = await CreateActiveProjectAsync();
        await _projects.AssignMemberAsync(project.Id, employeeId, "عضو", 40);
        await _projects.AssignMemberAsync(project.Id, projectPeerId, "عضو", 40);
        await _projects.AssignMemberAsync(otherProject.Id, employeeId, "عضو", 20);
        await _projects.AssignMemberAsync(otherProject.Id, otherProjectPeerId, "عضو", 20);

        await using var db = _store.Open();
        var service = new AssessmentService(db);

        var managers = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Manager);
        Assert.Contains(managers, item => item.EmployeeId == directId);
        Assert.Contains(managers, item => item.EmployeeId == matrixId);
        Assert.Equal(1, managers.Count(item => item.EmployeeId == directId));
        Assert.DoesNotContain(managers, item => item.EmployeeId == employeeId);
        Assert.DoesNotContain(managers, item => item.EmployeeId == deptPeerId);

        await SetDirectManagerAsync(employeeId, samePersonId);
        await SetMatrixManagerDirectAsync(employeeId, samePersonId);
        var deduped = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Manager);
        Assert.Equal(1, deduped.Count(item => item.EmployeeId == samePersonId));
        Assert.DoesNotContain(deduped, item => item.EmployeeId == directId);
        Assert.DoesNotContain(deduped, item => item.EmployeeId == matrixId);

        var unscopedPeers = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer);
        Assert.Contains(unscopedPeers, item => item.EmployeeId == deptPeerId);
        Assert.Contains(unscopedPeers, item => item.EmployeeId == projectPeerId);
        Assert.Contains(unscopedPeers, item => item.EmployeeId == otherProjectPeerId);

        var scopedPeers = await service.ListRecordingAssessorOptionsAsync(employeeId, EvaluationTypes.Peer, project.Id);
        Assert.Contains(scopedPeers, item => item.EmployeeId == projectPeerId);
        Assert.DoesNotContain(scopedPeers, item => item.EmployeeId == otherProjectPeerId);
        Assert.DoesNotContain(scopedPeers, item => item.EmployeeId == deptPeerId);
        Assert.DoesNotContain(scopedPeers, item => item.EmployeeId == employeeId);
    }

    private async Task<Guid> CreateEmployeeAsync(string firstName)
    {
        await EnsureLookupsAsync();
        var id = Guid.NewGuid();
        var n = ++_seq;
        await using var db = _store.Open();
        await new EmployeeService(db).CreateAsync(new Employee
        {
            EmployeeId = id,
            FirstName = firstName,
            LastName = "آزمون",
            FatherName = "رضا",
            NationalCode = DiLifetimeSupport.NextNationalCode(),
            BirthCertificateNumber = "10",
            BirthDate = new DateTime(1992, 2, 2),
            IssueDate = new DateTime(1992, 2, 3),
            Email = "m01-" + n + "@example.com",
            InsuranceNumber = "1234567890",
            GenderId = 2,
            MaritalStatusId = 1,
            Supplement = new EmployeeSupplement
            {
                PositionTitle = "کارشناس",
                PersonnelCode = "M01-" + n.ToString("D4"),
                InsuranceTypeId = 1,
                CooperationTypeId = 1,
                StartDate = DateTime.Today.AddDays(-10),
                Salary = 0
            }
        });
        return id;
    }

    private async Task SetMatrixManagerAsync(Guid employeeId, Guid? matrixManagerId)
    {
        await using var db = _store.Open();
        var loaded = await new EmployeeService(db).GetByIdAsync(employeeId, includeDetails: true);
        Assert.NotNull(loaded);
        loaded!.Supplement!.MatrixManagerEmployeeId = matrixManagerId;
        await using var update = _store.Open();
        await new EmployeeService(update).UpdateAsync(loaded);
    }

    private async Task<Guid?> ReadMatrixManagerAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        return await db.EmployeeSupplements
            .Where(item => item.EmployeeId == employeeId)
            .Select(item => item.MatrixManagerEmployeeId)
            .SingleAsync();
    }

    private async Task SoftDeleteAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        Assert.True(await new EmployeeService(db).SoftDeleteAsync(employeeId));
    }

    private async Task<Guid> SeedEmployeeAsync()
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var n = ++_seq;
        var employee = SqlitePersonnelStore.NewEmployee(
            (5200000000 + n).ToString("0000000000"),
            "m01-seed-" + n + "@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private async Task SetDirectManagerAsync(Guid employeeId, Guid managerId)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing != null)
            existing.DirectManagerEmployeeId = managerId;
        else
            db.EmployeeSupplements.Add(NewSupplement(employeeId, managerId, null));
        await db.SaveChangesAsync();
    }

    private async Task SetMatrixManagerDirectAsync(Guid employeeId, Guid? matrixManagerId)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing != null)
            existing.MatrixManagerEmployeeId = matrixManagerId;
        else
            db.EmployeeSupplements.Add(NewSupplement(employeeId, null, matrixManagerId));
        await db.SaveChangesAsync();
    }

    private async Task PlaceInSameDepartmentAsync(Guid first, Guid second)
    {
        await using var db = _store.Open();
        var department = new Department { Title = "مشترک-" + (++_seq), IsActive = true };
        db.Departments.Add(department);
        await db.SaveChangesAsync();
        await PlaceInDepartmentAsync(first, department.DepartmentId);
        await PlaceInDepartmentAsync(second, department.DepartmentId);
    }

    private async Task PlaceInDepartmentAsync(Guid employeeId, short departmentId)
    {
        await EnsureLookupsAsync();
        await using var db = _store.Open();
        var existing = await db.EmployeeSupplements.FirstOrDefaultAsync(item => item.EmployeeId == employeeId);
        if (existing != null)
            existing.DepartmentId = departmentId;
        else
            db.EmployeeSupplements.Add(NewSupplement(employeeId, null, null, departmentId));
        await db.SaveChangesAsync();
    }

    private EmployeeSupplement NewSupplement(
        Guid employeeId,
        Guid? managerId,
        Guid? matrixManagerId,
        short? departmentId = null)
        => new()
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = employeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 1,
            PersonnelCode = "A-" + (++_seq).ToString("D5"),
            DepartmentId = departmentId,
            DirectManagerEmployeeId = managerId,
            MatrixManagerEmployeeId = matrixManagerId
        };

    private async Task MarkDeletedAsync(Guid employeeId)
    {
        await using var db = _store.Open();
        var employee = await db.Employees.SingleAsync(item => item.EmployeeId == employeeId);
        employee.IsDeleted = true;
        await db.SaveChangesAsync();
    }

    private async Task SeedScaleAssessmentAsync(string code)
    {
        await using var db = _store.Open();
        db.Assessments.Add(AssessmentService.ToEntity(new AssessmentRecord
        {
            Code = code,
            Title = "مقیاس ماتریسی",
            Category = "مهارتی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "ثبت" } },
            Questions =
            {
                new QuestionRecord
                {
                    Code = "q1",
                    SortOrder = 1,
                    QuestionType = "Scale",
                    Text = "نمره",
                    IsRequired = true,
                    CountsTowardTotal = true,
                    Weight = 1,
                    MinValue = 0,
                    MaxValue = 10
                }
            }
        }, "seed"));
        await db.SaveChangesAsync();
    }

    private async Task EnsureLookupsAsync()
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
        }

        if (!await db.InsuranceTypes.AnyAsync())
        {
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
        }

        await db.SaveChangesAsync();
    }

    private Task<Project> CreateActiveProjectAsync()
        => _projects.CreateProjectAsync(new Project
        {
            Code = "ACT-" + (++_seq),
            Title = "پروژه فعال",
            Status = ProjectStatuses.Active
        });

    private static ProjectMember Member(int projectId, Guid employeeId) => new()
    {
        ProjectId = projectId,
        EmployeeId = employeeId,
        RoleTitle = "عضو",
        AllocationPercent = 10,
        JoinedAt = DateTime.UtcNow,
        IsActive = true
    };

    private static AttemptSave ScaleAttempt(
        Guid employeeId,
        string code,
        double value,
        string evaluationType,
        Guid? evaluatorId) => new()
    {
        EmployeeId = employeeId,
        AssessmentCode = code,
        SubmittedAt = DateTime.UtcNow,
        EvaluationType = evaluationType,
        EvaluatorEmployeeId = evaluatorId,
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = value } }
    };

    private static void SignIn(string role, Guid? employeeId = null)
    {
        PermissionRuntime.Clear();
        AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant() + "-m01",
            DisplayName = role,
            EmployeeId = employeeId,
            Roles = new[] { role }
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException("ریشه مخزن پیدا نشد.");
    }

    private sealed class CapturingAuditLogger : IEncryptedAuditLogger
    {
        public List<EncryptedAuditWrite> Entries { get; } = new();
        public EncryptedLoggingStatus GetStatus() => new();
        public void Write(EncryptedAuditWrite entry) => Entries.Add(entry);
        public Task FlushAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void ReloadSettings() { }
        public void Dispose() { }
    }
}
