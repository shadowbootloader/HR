using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;

namespace HR.Tests;

/// <summary>
/// Helper / dummy-connection P0-3 checks. These tests call authorization seams
/// and service guards, then stop at a tracking factory or a dummy SQL Server
/// connection that fails on HierarchyId. They are not relational persistence proofs.
/// Behavioral SQLite coverage lives in <see cref="AssessmentAuthorizationBehavioralTests"/>.
/// </summary>
[Collection("AuthSession")]
public class AssessmentAuthorizationTests
{
    private const string AccessDenied = "برای ایجاد، ویرایش یا حذف، نقش منابع انسانی یا مدیر لازم است.";
    private const string EmployeeReadAccessMessage = "برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.";

    [Theory]
    [InlineData(AppRoles.Viewer, false)]
    [InlineData(AppRoles.Hr, true)]
    [InlineData(AppRoles.Admin, true)]
    public void AssessmentAccess_FollowsTheSignedInRole(string role, bool allowed)
    {
        SignIn(role);
        try
        {
            Assert.Equal(allowed, AssessmentAccess.CanManageAssessments);
            Assert.Equal(allowed, AssessmentAccess.CanStartAttempt);
            Assert.Equal(allowed, AssessmentAccess.CanOpenEditor);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void AssessmentAccess_DeniesASignedOutSession()
    {
        AuthSession.SignOut();
        Assert.False(AssessmentAccess.CanManageAssessments);
        Assert.False(AssessmentAccess.CanStartAttempt);
        Assert.False(AssessmentAccess.CanOpenEditor);
    }

    [Fact]
    public async Task Viewer_SaveAttemptAsync_ThrowsUnauthorized_BeforeAContextIsCreated()
    {
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.SaveAttemptAsync(SampleAttempt()));

            Assert.Equal(AccessDenied, error.Message);
            Assert.Equal(0, factory.CreateCalls);
            Assert.Empty(factory.Created);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SignedOut_SaveAttemptAsync_ThrowsUnauthorized_BeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new AssessmentService(factory);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.SaveAttemptAsync(SampleAttempt()));

        Assert.Equal(EmployeeReadAccess.SignInRequiredMessage, error.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_SaveAttemptAsync_PassTheGuard_ThenReachValidation(string role)
    {
        SignIn(role);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.SaveAttemptAsync(new AttemptSave { EmployeeId = Guid.Empty }));

            Assert.Equal("کارمند آزمون مشخص نیست.", error.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_SaveAttemptAsync_PassTheGuard_ThenOpenAContext(string role)
    {
        SignIn(role);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.SaveAttemptAsync(SampleAttempt()));

            Assert.DoesNotContain("نقش منابع انسانی", error.Message);
            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_RecordSelfAssessmentAsync_ThrowsUnauthorized_BeforeAContextIsCreated()
    {
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.RecordSelfAssessmentAsync(Guid.NewGuid(), new SelfAssessmentScores()));

            Assert.Equal(AccessDenied, error.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_RecordSelfAssessmentAsync_PassTheGuard_ThenOpenAContext(string role)
    {
        SignIn(role);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.RecordSelfAssessmentAsync(Guid.NewGuid(), new SelfAssessmentScores()));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_CreateAndAssign_RemainUnauthorized()
    {
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var create = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.CreateAsync(new AssessmentRecord
                {
                    Title = "آزمون ممنوع",
                    Questions = { new QuestionRecord { Code = "q1", Text = "سؤال", SortOrder = 1 } }
                }));
            var assign = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.AssignAsync(Guid.NewGuid(), "manager-eval", DateTime.Today.AddDays(7)));

            Assert.Equal(AccessDenied, create.Message);
            Assert.Equal(AccessDenied, assign.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Theory]
    [InlineData(AppRoles.Hr)]
    [InlineData(AppRoles.Admin)]
    public async Task HrAndAdmin_CreateAsync_PassTheGuard_ThenOpenAContext(string role)
    {
        SignIn(role);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreateAsync(new AssessmentRecord
                {
                    Title = "آزمون مجاز",
                    Questions = { new QuestionRecord { Code = "q1", Text = "سؤال", SortOrder = 1 } }
                }));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Viewer_CanStillReadAssessmentHistory_WithoutAPeopleManagementRole()
    {
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.HistoryAsync(Guid.NewGuid()));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task SignedOut_HistoryAsync_ThrowsUnauthorized_BeforeAContextIsCreated()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new AssessmentService(factory);

        var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.HistoryAsync(Guid.NewGuid()));

        Assert.Equal(EmployeeReadAccessMessage, error.Message);
        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task Viewer_SeedCatalogAsync_ThrowsUnauthorized_BeforeAContextIsCreated()
    {
        SignIn(AppRoles.Viewer);
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                service.SeedCatalogAsync());

            Assert.Equal("فقط مدیر سامانه به این بخش دسترسی دارد.", error.Message);
            Assert.Equal(0, factory.CreateCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void AssessmentUiPages_CallTheSharedAccessSeam()
    {
        var root = FindRepoRoot();
        var center = File.ReadAllText(Path.Combine(root, "HR", "Pages", "EmployeeAssessmentCenterPage.xaml.cs"));
        var editor = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentEditorPage.xaml.cs"));
        var shell = File.ReadAllText(Path.Combine(root, "HR", "Pages", "AssessmentTestShellPage.xaml.cs"));

        Assert.Contains("AssessmentAccess.CanManageAssessments", center);
        Assert.Contains("AssessmentAccess.CanStartAttempt", center);
        Assert.Contains("AssessmentAccess.CanOpenEditor", center);
        Assert.Contains("AssessmentAccess.CanOpenEditor", editor);
        Assert.Contains("ApplyEditorGate()", editor);
        Assert.Contains("EnsureEditorAccess()", editor);
        Assert.Contains("AssessmentAccess.CanStartAttempt", shell);
        Assert.Contains("ApplyUnauthorizedGate()", shell);
    }

    private static AttemptSave SampleAttempt() => new()
    {
        EmployeeId = Guid.NewGuid(),
        AssessmentCode = "manager-eval",
        Answers = { new AnswerSave { QuestionCode = "q1", NumericValue = 4 } }
    };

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
}
