using System.Text;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class ReportsAnalyticsWorkspaceServiceTests : IAsyncLifetime
{
    private const string SignInRequired = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    private SqlitePersonnelStore _store = null!;
    private ReportsAnalyticsWorkspaceService _workspace = null!;
    private int _seq;

    public async Task InitializeAsync()
    {
        AuthSession.ResetForTests();
        _store = await SqlitePersonnelStore.CreateAsync();
        _workspace = new ReportsAnalyticsWorkspaceService(_store.Factory());
        SignInHr();
    }

    public async Task DisposeAsync()
    {
        AuthSession.ResetForTests();
        await _store.DisposeAsync();
    }

    [Fact]
    public async Task LoadSnapshot_BuildsKpisGapsCoverageAndDistributionFromSqliteServices()
    {
        var seeded = await SeedAnalyticsGraphAsync();

        var snapshot = await _workspace.LoadSnapshotAsync();

        Assert.True(snapshot.CanViewOrganization);
        Assert.True(snapshot.CanViewNineBox);
        Assert.Equal(ReportsAnalyticsUiLabels.ViewHumanResources, snapshot.ViewKind);
        Assert.Equal("منابع انسانی", snapshot.RoleBadge);
        Assert.Equal(3, snapshot.Headcount);
        Assert.Equal(3, snapshot.EvaluatedCount);
        Assert.Equal(100, snapshot.CompletionRate);
        Assert.NotNull(snapshot.AverageCompetencyScore);
        Assert.True(snapshot.AverageCompetencyScore.GetValueOrDefault() > 0);
        Assert.Equal(4, snapshot.Kpis.Count);
        Assert.Contains(snapshot.Kpis, item => item.Title == "کارکنان ارزیابی‌شده");
        Assert.Contains(snapshot.Kpis, item => item.Title == "میانگین نمره شایستگی");
        Assert.Contains(snapshot.Kpis, item => item.Title == "شکاف‌های بحرانی");
        Assert.NotEmpty(snapshot.Gaps);
        Assert.Contains(snapshot.Gaps, item => item.CompetencyCode == "leadership");
        Assert.Contains(snapshot.Coverage, item => item.DepartmentId == seeded.DepartmentA);
        var coverage = Assert.Single(snapshot.Coverage, item => item.DepartmentId == seeded.DepartmentA);
        Assert.Equal(2, coverage.Headcount);
        Assert.Equal(1, coverage.ActiveProjectCount);
        Assert.Equal(40, coverage.AverageProjectProgress);
        Assert.Equal(3, snapshot.Distribution.Count);
        Assert.Contains(snapshot.Distribution, item => item.Count > 0);
        Assert.Equal(9, snapshot.NineBox.Count);
        Assert.Contains(snapshot.Cycles, item => item.Id == seeded.CycleA);
        Assert.Contains(snapshot.Departments, item => item.Id == seeded.DepartmentA);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.TextSummary));
        Assert.Contains("گزارش‌ها و تحلیل‌های سرمایه انسانی", snapshot.TextSummary);
    }

    [Fact]
    public async Task LoadSnapshot_FiltersByEvaluationCycleAndDepartment()
    {
        var seeded = await SeedAnalyticsGraphAsync();

        var cycleA = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleA });
        Assert.Equal(seeded.CycleA, cycleA.SelectedCycleId);
        Assert.Equal(2, cycleA.EvaluatedCount);
        Assert.Contains(cycleA.Distribution, item => item.Band == ReportsAnalyticsUiLabels.BandHigh && item.Count == 1);
        Assert.Contains(cycleA.Distribution, item => item.Band == ReportsAnalyticsUiLabels.BandLow && item.Count == 1);

        var cycleB = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { EvaluationCycleId = seeded.CycleB });
        Assert.Equal(seeded.CycleB, cycleB.SelectedCycleId);
        Assert.Equal(1, cycleB.EvaluatedCount);
        Assert.Contains(cycleB.Distribution, item => item.Band == ReportsAnalyticsUiLabels.BandMid && item.Count == 1);
        Assert.DoesNotContain(cycleB.Distribution, item => item.Band == ReportsAnalyticsUiLabels.BandHigh && item.Count > 0);

        var deptB = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { DepartmentId = seeded.DepartmentB });
        Assert.Equal(seeded.DepartmentB, deptB.SelectedDepartmentId);
        Assert.Equal(1, deptB.Headcount);
        Assert.All(deptB.Coverage, item => Assert.Equal(seeded.DepartmentB, item.DepartmentId));
        Assert.DoesNotContain(deptB.Coverage, item => item.DepartmentId == seeded.DepartmentA);

        var combined = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter
        {
            EvaluationCycleId = seeded.CycleA,
            DepartmentId = seeded.DepartmentA
        });
        Assert.Equal(seeded.CycleA, combined.SelectedCycleId);
        Assert.Equal(seeded.DepartmentA, combined.SelectedDepartmentId);
        Assert.Equal(2, combined.Headcount);
        Assert.Equal(2, combined.EvaluatedCount);
    }

    [Fact]
    public async Task EmptyStore_ReturnsZeroResultsWithoutThrowing()
    {
        var snapshot = await _workspace.LoadSnapshotAsync();

        Assert.Equal(0, snapshot.Headcount);
        Assert.Equal(0, snapshot.EvaluatedCount);
        Assert.Equal(0, snapshot.CompletionRate);
        Assert.Null(snapshot.AverageCompetencyScore);
        Assert.Empty(snapshot.Gaps);
        Assert.Empty(snapshot.Coverage);
        Assert.Equal(3, snapshot.Distribution.Count);
        Assert.All(snapshot.Distribution, item => Assert.Equal(0, item.Count));
        Assert.True(snapshot.IsEmpty);
        Assert.Contains(snapshot.Cycles, item => item.Id == null);
        Assert.Contains(snapshot.Departments, item => item.Id == null);

        var csv = _workspace.BuildCsv(snapshot);
        Assert.StartsWith("\uFEFF", csv);
        Assert.Contains("شاخص", csv);
        var summary = _workspace.BuildTextSummary(snapshot);
        Assert.Contains(ReportsAnalyticsUiLabels.EmptyGaps, summary);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(AppRoles.Viewer)]
    [InlineData(AppRoles.Admin)]
    public async Task RoleAwareAccess_RejectsSignedOutAndShapesAuthorizedViews(string? role)
    {
        var seeded = await SeedAnalyticsGraphAsync();

        if (role == null)
        {
            AuthSession.SignOut();
            var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _workspace.LoadSnapshotAsync());
            Assert.Equal(SignInRequired, denied.Message);
            return;
        }

        SignIn(role);
        var snapshot = await _workspace.LoadSnapshotAsync();
        Assert.True(snapshot.CanExport);
        Assert.True(snapshot.CanViewOrganization);

        if (role == AppRoles.Admin)
        {
            Assert.Equal(ReportsAnalyticsUiLabels.ViewExecutive, snapshot.ViewKind);
            Assert.Equal("مدیر اجرایی", snapshot.RoleBadge);
            Assert.True(snapshot.CanViewNineBox);
            Assert.Equal(9, snapshot.NineBox.Count);
        }
        else
        {
            Assert.Equal(ReportsAnalyticsUiLabels.ViewViewer, snapshot.ViewKind);
            Assert.Equal("بیننده", snapshot.RoleBadge);
            Assert.False(snapshot.CanViewNineBox);
            Assert.Empty(snapshot.NineBox);
            Assert.Equal(ReportsAnalyticsUiLabels.NineBoxHidden, snapshot.NineBoxHint);
            Assert.Equal(seeded.DepartmentA, snapshot.Coverage.First(item => item.DepartmentId == seeded.DepartmentA).DepartmentId);
        }
    }

    [Fact]
    public async Task DepartmentManager_IsScopedToManagedDepartments()
    {
        var seeded = await SeedAnalyticsGraphAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "dept-manager",
            DisplayName = "مدیر دپارتمان",
            EmployeeId = seeded.ManagerId,
            Roles = new[] { AppRoles.Viewer }
        });

        var snapshot = await _workspace.LoadSnapshotAsync();
        Assert.Equal(ReportsAnalyticsUiLabels.ViewDepartmentManager, snapshot.ViewKind);
        Assert.Equal("مدیر دپارتمان", snapshot.RoleBadge);
        Assert.False(snapshot.CanViewOrganization);
        Assert.False(snapshot.CanViewNineBox);
        Assert.Equal(2, snapshot.Headcount);
        Assert.All(snapshot.Coverage, item => Assert.Equal(seeded.DepartmentA, item.DepartmentId));
        Assert.DoesNotContain(snapshot.Departments, item => item.Id == seeded.DepartmentB);

        var otherDept = await _workspace.LoadSnapshotAsync(new ReportsAnalyticsFilter { DepartmentId = seeded.DepartmentB });
        Assert.NotEqual(seeded.DepartmentB, otherDept.SelectedDepartmentId);
        Assert.All(otherDept.Coverage, item => Assert.Equal(seeded.DepartmentA, item.DepartmentId));
    }

    [Fact]
    public async Task Export_WithoutReportsExportPermission_IsRejectedByService()
    {
        var seeded = await SeedAnalyticsGraphAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "dept-manager",
            DisplayName = "مدیر دپارتمان",
            EmployeeId = seeded.ManagerId,
            Roles = new[] { AppRoles.DepartmentManager }
        });

        var snapshot = await _workspace.LoadSnapshotAsync();
        Assert.False(snapshot.CanExport);
        Assert.False(string.IsNullOrWhiteSpace(snapshot.TextSummary));

        var csv = Assert.Throws<UnauthorizedAccessException>(() => _workspace.BuildCsv(snapshot));
        var csvBytes = Assert.Throws<UnauthorizedAccessException>(() => _workspace.BuildCsvUtf8Bom(snapshot));
        var text = Assert.Throws<UnauthorizedAccessException>(() => _workspace.BuildTextSummary(snapshot));
        Assert.Equal(ReportsAnalyticsWorkspaceService.ExportDeniedMessage, csv.Message);
        Assert.Equal(ReportsAnalyticsWorkspaceService.ExportDeniedMessage, csvBytes.Message);
        Assert.Equal(ReportsAnalyticsWorkspaceService.ExportDeniedMessage, text.Message);
        Assert.Contains("خروجی", csv.Message);
    }

    [Fact]
    public async Task Export_WithReportsExportPermission_KeepsCsvAndTextOutput()
    {
        await SeedAnalyticsGraphAsync();
        var snapshot = await _workspace.LoadSnapshotAsync();
        Assert.True(snapshot.CanExport);

        var csv = _workspace.BuildCsv(snapshot);
        var bytes = _workspace.BuildCsvUtf8Bom(snapshot);
        var text = _workspace.BuildTextSummary(snapshot);

        Assert.StartsWith("\uFEFF", csv);
        Assert.Contains("بخش,عنوان,مقدار,توضیح", csv);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        Assert.Equal(snapshot.TextSummary, text);
        Assert.Contains("شاخص‌های اجرایی", text);
    }

    [Fact]
    public async Task CsvAndTextExport_UseUtf8BomEscapingHeadersAndPersianSummary()
    {
        await SeedAnalyticsGraphAsync();
        var snapshot = await _workspace.LoadSnapshotAsync();

        var csv = _workspace.BuildCsv(snapshot);
        Assert.StartsWith("\uFEFF", csv);
        Assert.Contains("بخش,عنوان,مقدار,توضیح", csv);
        Assert.Contains("شکاف,شایستگی,دپارتمان,میانگین,هدف,شکاف,شدت,تعداد ارزیابی‌شده,تعداد زیر هدف", csv);
        Assert.Contains("پوشش,دپارتمان,سرشمار,ارزیابی‌شده,پوشش,میانگین,پروژه فعال,پیشرفت پروژه", csv);
        Assert.Contains("توزیع,بازه,تعداد,درصد", csv);
        Assert.Contains("رهبری", csv);

        var escaped = ReportsAnalyticsWorkspaceService.EscapeCsv("مقدار, با \"نقل\"");
        Assert.Equal("\"مقدار, با \"\"نقل\"\"\"", escaped);

        var bytes = _workspace.BuildCsvUtf8Bom(snapshot);
        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        var decoded = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("کارکنان ارزیابی‌شده", decoded);

        var summary = _workspace.BuildTextSummary(snapshot);
        Assert.Contains("شاخص‌های اجرایی", summary);
        Assert.Contains("شکاف‌های شایستگی", summary);
        Assert.Contains("پوشش دپارتمان‌ها", summary);
        Assert.Contains("توزیع نتایج ارزیابی", summary);
        Assert.Contains("خلاصه شبکه نه‌خانه‌ای", summary);
        Assert.Equal(snapshot.TextSummary, summary);
    }

    [Fact]
    public void Constructor_RejectsNullFactory()
        => Assert.Throws<ArgumentNullException>(() => new ReportsAnalyticsWorkspaceService(null!));

    [Fact]
    public void MainWindowAndPage_WireReportsEntryWithoutPlaceholder()
    {
        var root = FindRepoRoot();
        var mainXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml"));
        var mainCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "MainWindow.xaml.cs"));
        var pageXaml = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ReportsAnalyticsPage.xaml"));
        var pageCode = File.ReadAllText(Path.Combine(root, "HR", "Pages", "ReportsAnalyticsPage.xaml.cs"));
        var workspace = File.ReadAllText(Path.Combine(root, "HR.Core", "Services", "Assessments", "ReportsAnalyticsWorkspaceService.cs"));

        Assert.Contains("x:Name=\"ReportsBtn\"", mainXaml);
        Assert.Contains("گزارش‌ها", mainXaml);
        Assert.Contains("new ReportsAnalyticsPage(_dbContextFactory)", mainCode);
        Assert.Contains("ReferenceEquals(target, ReportsBtn)", mainCode);
        Assert.Contains("ReportsAnalyticsPage => \"گزارش‌ها و تحلیل‌های سرمایه انسانی\"", mainCode);

        Assert.Contains("FlowDirection=\"RightToLeft\"", pageXaml);
        Assert.Contains("B Nazanin", pageXaml);
        Assert.Contains("گزارش‌ها و تحلیل‌های سرمایه انسانی", pageXaml);
        Assert.Contains("#0B1120", pageXaml);
        Assert.Contains("DarkOutlinedComboBox", pageXaml);
        Assert.Contains("NeonScrollBar", pageXaml);
        Assert.Contains("خروجی CSV", pageXaml);
        Assert.Contains("خلاصه متنی", pageXaml);

        Assert.Contains("new ReportsAnalyticsWorkspaceService(dbContextFactory)", pageCode);
        Assert.Contains("SaveFileDialog", pageCode);
        Assert.Contains("BuildCsvUtf8Bom", pageCode);
        Assert.Contains("BuildTextSummary", pageCode);
        Assert.Contains("snapshot.CanExport ? Visibility.Visible : Visibility.Collapsed", pageCode);
        Assert.Contains("ExportCsvButton.Visibility = exportVisibility", pageCode);
        Assert.Contains("ExportTextButton.Visibility = exportVisibility", pageCode);
        Assert.Contains("StatusText.Text = ex.Message", pageCode);

        Assert.Contains("AccessGuard.RequireAuthenticated()", workspace);
        Assert.Contains("PermissionKeys.ReportsExport", workspace);
        Assert.Contains("ExportDeniedMessage", workspace);
        Assert.Contains("new AssessmentAnalyticsService(_factory)", workspace);
        Assert.Contains("new NineBoxTalentService(_factory)", workspace);
        Assert.Contains("new DepartmentService(_factory)", workspace);
        Assert.Contains("new ProjectService(_factory)", workspace);
        Assert.Contains("new EvaluationCycleService(_factory)", workspace);
        Assert.DoesNotContain("new PersonnelDbContext(", workspace);
    }

    private async Task<SeededGraph> SeedAnalyticsGraphAsync()
    {
        var deptA = await SeedDepartmentAsync("فناوری");
        var deptB = await SeedDepartmentAsync("مالی");
        var managerId = await SeedEmployeeAsync("مدیر", "فناوری", deptA);
        await SetDepartmentManagerAsync(deptA, managerId);
        var empA = await SeedEmployeeAsync("علی", "رضایی", deptA);
        var empB = await SeedEmployeeAsync("سارا", "کریمی", deptB);

        var lead = await SeedCompetencyAsync("leadership", "رهبری");
        var comm = await SeedCompetencyAsync("communication", "ارتباطات");
        var (assessmentId, qLead, qComm) = await SeedAssessmentAsync(lead, comm);

        var cycles = new EvaluationCycleService(_store.Factory());
        var cycleA = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-A",
            Title = "دوره بهاره",
            StartDate = new DateTime(2026, 1, 1),
            EndDate = new DateTime(2026, 3, 31),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });
        var cycleB = await cycles.CreateCycleAsync(new EvaluationCycleRecord
        {
            Code = "CYC-B",
            Title = "دوره تابستانه",
            StartDate = new DateTime(2026, 4, 1),
            EndDate = new DateTime(2026, 6, 30),
            Status = EvaluationCycleStatuses.Planned,
            IsActive = true
        });

        await SeedAttemptAsync(assessmentId, empA, cycleA.Id, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc), 88, lead, comm, 90, 86, qLead, qComm);
        await SeedAttemptAsync(assessmentId, managerId, cycleA.Id, new DateTime(2026, 2, 2, 0, 0, 0, DateTimeKind.Utc), 52, lead, comm, 48, 55, qLead, qComm);
        await SeedAttemptAsync(assessmentId, empB, cycleB.Id, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc), 74, lead, comm, 70, 76, qLead, qComm);

        await SeedProjectAsync("PRJ-A", "پروژه فعال", deptA, ProjectStatuses.Active, 40);

        return new SeededGraph(deptA, deptB, cycleA.Id, cycleB.Id, managerId);
    }

    private async Task<short> SeedDepartmentAsync(string title)
    {
        await using var db = _store.Open();
        var dept = new Department
        {
            Title = $"{title}-{++_seq}",
            IsActive = true
        };
        db.Departments.Add(dept);
        await db.SaveChangesAsync();
        return dept.DepartmentId;
    }

    private async Task SetDepartmentManagerAsync(short departmentId, Guid managerId)
    {
        await using var db = _store.Open();
        var dept = await db.Departments.FirstAsync(item => item.DepartmentId == departmentId);
        dept.ManagerEmployeeId = managerId;
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedEmployeeAsync(string firstName, string lastName, short departmentId)
    {
        await using var db = _store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var seq = ++_seq;
        var emp = SqlitePersonnelStore.NewEmployee($"300000{seq:D4}", $"reports-{seq}@example.com");
        emp.FirstName = firstName;
        emp.LastName = lastName;
        db.Employees.Add(emp);
        db.EmployeeSupplements.Add(new EmployeeSupplement
        {
            EmployeeSupplementId = Guid.NewGuid(),
            EmployeeId = emp.EmployeeId,
            PositionTitle = "کارشناس",
            InsuranceTypeId = 1,
            CooperationTypeId = 1,
            StartDate = new DateTime(2024, 1, 1),
            Salary = 10000000m,
            PersonnelCode = $"R-{seq:D5}",
            DepartmentId = departmentId
        });
        await db.SaveChangesAsync();
        return emp.EmployeeId;
    }

    private async Task<Guid> SeedCompetencyAsync(string code, string title)
    {
        await using var db = _store.Open();
        var existing = await db.Competencies.FirstOrDefaultAsync(item => item.Code == code);
        if (existing != null)
            return existing.Id;

        var competency = new Competency
        {
            Id = Guid.NewGuid(),
            Code = code,
            Title = title,
            Category = "عمومی",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        db.Competencies.Add(competency);
        await db.SaveChangesAsync();
        return competency.Id;
    }

    private async Task<(Guid AssessmentId, Guid QLead, Guid QComm)> SeedAssessmentAsync(Guid leadId, Guid commId)
    {
        await using var db = _store.Open();
        var assessmentId = Guid.NewGuid();
        var qLead = Guid.NewGuid();
        var qComm = Guid.NewGuid();
        db.Assessments.Add(new Assessment
        {
            AssessmentId = assessmentId,
            Code = "reports-eval",
            Title = "ارزیابی گزارش",
            Category = "عمومی",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            IsActive = true,
            Status = AssessmentStatuses.Published,
            Version = 1,
            CreatedAt = DateTime.UtcNow,
            Dimensions = new List<AssessmentDimension>
            {
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = leadId, Key = "lead", Title = "رهبری", Weight = 1 },
                new() { DimensionId = Guid.NewGuid(), AssessmentId = assessmentId, CompetencyId = commId, Key = "comm", Title = "ارتباطات", Weight = 1 }
            },
            Questions = new List<AssessmentQuestion>
            {
                new() { QuestionId = qLead, AssessmentId = assessmentId, Code = "QL", SortOrder = 1, QuestionType = "slider", Text = "رهبری", CountsTowardTotal = true, Weight = 1, DimensionKey = "lead" },
                new() { QuestionId = qComm, AssessmentId = assessmentId, Code = "QC", SortOrder = 2, QuestionType = "slider", Text = "ارتباطات", CountsTowardTotal = true, Weight = 1, DimensionKey = "comm" }
            }
        });
        await db.SaveChangesAsync();
        return (assessmentId, qLead, qComm);
    }

    private async Task SeedAttemptAsync(
        Guid assessmentId,
        Guid employeeId,
        Guid cycleId,
        DateTime submittedAt,
        double totalScore,
        Guid leadId,
        Guid commId,
        double leadScore,
        double commScore,
        Guid qLead,
        Guid qComm)
    {
        await using var db = _store.Open();
        var attemptId = Guid.NewGuid();
        db.AssessmentAttempts.Add(new AssessmentAttempt
        {
            AttemptId = attemptId,
            AssessmentId = assessmentId,
            EmployeeId = employeeId,
            Status = "Completed",
            StartedAt = submittedAt.AddMinutes(-20),
            SubmittedAt = submittedAt,
            TotalScore = totalScore,
            EvaluationCycleId = cycleId,
            AttemptNumber = 1,
            Answers =
            {
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = qLead, Score = leadScore },
                new AssessmentAnswer { AnswerId = Guid.NewGuid(), AttemptId = attemptId, QuestionId = qComm, Score = commScore }
            }
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "lead",
            CompetencyId = leadId,
            RawScore = leadScore,
            MaxScore = 100,
            NormalizedScore = leadScore
        });
        db.AttemptDimensionScores.Add(new AttemptDimensionScore
        {
            Id = Guid.NewGuid(),
            AttemptId = attemptId,
            DimensionKey = "comm",
            CompetencyId = commId,
            RawScore = commScore,
            MaxScore = 100,
            NormalizedScore = commScore
        });
        await db.SaveChangesAsync();
    }

    private async Task SeedProjectAsync(string code, string title, short departmentId, string status, int progress)
    {
        await using var db = _store.Open();
        db.Projects.Add(new Project
        {
            Code = code,
            Title = title,
            DepartmentId = departmentId,
            Status = status,
            ProgressPercent = progress,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "reports-test"
        });
        await db.SaveChangesAsync();
    }

    private static void SignInHr() => SignIn(AppRoles.Hr);

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed record SeededGraph(short DepartmentA, short DepartmentB, Guid CycleA, Guid CycleB, Guid ManagerId);
}
