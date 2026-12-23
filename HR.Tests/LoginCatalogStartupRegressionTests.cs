using System.Data.Common;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace HR.Tests;

/// <summary>
/// Login freeze and catalog seed regressions. SQLite stands in for SQL Server;
/// the deadlock case forces asynchronous command completion the way a real server does.
/// </summary>
[Collection("AuthSession")]
public class LoginCatalogStartupRegressionTests
{
    [Fact]
    public async Task StartupCatalogBootstrap_CompletesUnderSingleThreadedSynchronizationContext()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "admin",
            DisplayName = "مدیر آزمون",
            Roles = new[] { AppRoles.Admin }
        });

        try
        {
            Exception? error = null;
            var completed = false;
            var actorDuringSeed = (string?)null;
            var depthDuringSeed = false;
            var thread = new Thread(() =>
            {
                var context = new SingleThreadSynchronizationContext();
                SynchronizationContext.SetSynchronizationContext(context);
                try
                {
                    var factory = store.Factory(new ForceAsyncCommandInterceptor(() =>
                    {
                        actorDuringSeed ??= AuthSession.ActorName;
                        depthDuringSeed |= AssessmentCatalogBootstrap.IsActive;
                    }));

                    // Same blocking shape as the frozen post-login path: the context
                    // thread waits and does not pump continuations.
                    var first = AssessmentCatalogBootstrap.RunAsync(factory);
                    completed = first.Wait(TimeSpan.FromSeconds(20));
                    if (!completed)
                        return;
                    first.GetAwaiter().GetResult();

                    var second = AssessmentCatalogBootstrap.RunAsync(factory);
                    if (!second.Wait(TimeSpan.FromSeconds(20)))
                    {
                        completed = false;
                        return;
                    }

                    second.GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            thread.IsBackground = true;
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "راه‌اندازی کاتالوگ روی زمینه تک‌نخی تمام نشد.");
            Assert.Null(error);
            Assert.True(completed, "بذر کاتالوگ در مهلت مقرر تمام نشد.");
            Assert.Equal("مدیر آزمون", actorDuringSeed);
            Assert.True(depthDuringSeed, "AssessmentCatalogBootstrap.Depth در طول بذر فعال نبود.");
            Assert.False(AssessmentCatalogBootstrap.IsActive);

            await using var db = store.Open();
            Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await db.Assessments.CountAsync());
            Assert.Equal(4, await db.AssessmentLevels.CountAsync(level => level.Assessment.Code == SelfAssessmentCatalog.Code));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void AppShowLogin_AwaitsCatalogBootstrap_AndDoesNotBlockTheDispatcher()
    {
        var app = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR", "App.xaml.cs"));
        Assert.Contains("await AssessmentCatalogBootstrap.RunAsync(factory);", app, StringComparison.Ordinal);
        Assert.DoesNotContain("AssessmentCatalogBootstrap.RunAsync(factory).GetAwaiter().GetResult()", app, StringComparison.Ordinal);
        Assert.Contains("ShutdownMode = ShutdownMode.OnExplicitShutdown;", app, StringComparison.Ordinal);
        Assert.Contains("if (main.LogoutRequested)", app, StringComparison.Ordinal);
        Assert.Contains("ShowLogin();", app, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seed_WithDbScriptSelfSlidersRow_SavesCatalogOnce_AndSecondRunChangesNothing()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignOut();

        var assessmentId = Guid.Parse("f414b211-487d-4ee4-a9b1-dc5110f12aae");
        var questionId = Guid.Parse("cefb70c1-7bef-4330-9f08-912bf1a55e80");
        await using (var db = store.Open())
        {
            db.Assessments.Add(new Assessment
            {
                AssessmentId = assessmentId,
                Code = SelfAssessmentCatalog.Code,
                Title = "خودارزیابی",
                Description = "امتیاز هر مورد از ۰ تا ۱۰۰",
                Category = "خودارزیابی",
                ScoringMode = "weightedSum",
                NormalizeTo100 = true,
                EstimatedMinutes = 5,
                QuestionsPerPage = 2,
                IsActive = true,
                CreatedAt = new DateTime(2026, 11, 18, 7, 58, 43, DateTimeKind.Utc),
                CreatedBy = "admin",
                Questions =
                {
                    new AssessmentQuestion
                    {
                        QuestionId = questionId,
                        Code = "s1",
                        SortOrder = 1,
                        QuestionType = "Scale",
                        Text = "نظم",
                        IsRequired = true,
                        CountsTowardTotal = true,
                        Weight = 1,
                        MinValue = 0,
                        MaxValue = 100,
                        MinLabel = "۰",
                        MaxLabel = "۱۰۰"
                    }
                }
            });
            await db.SaveChangesAsync();
            Assert.Equal(0, await db.AssessmentLevels.CountAsync(level => level.AssessmentId == assessmentId));
        }

        await store.BootstrapCatalogAsync();

        Guid[] questionIds;
        Guid[] levelIds;
        int assessmentCount;
        int competencyCount;
        await using (var db = store.Open())
        {
            assessmentCount = await db.Assessments.CountAsync();
            competencyCount = await db.Competencies.CountAsync();
            Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, assessmentCount);
            Assert.Equal(CompetencyService.DefaultCatalog.Count, competencyCount);

            var self = await db.Assessments
                .Include(item => item.Questions)
                .Include(item => item.Levels)
                .SingleAsync(item => item.AssessmentId == assessmentId);
            Assert.Equal(SelfAssessmentCatalog.Code, self.Code);
            Assert.Equal(questionId, Assert.Single(self.Questions).QuestionId);
            Assert.Equal("نظم", self.Questions.Single().Text);
            Assert.Equal(4, self.Levels.Count);
            Assert.Equal(
                SelfAssessmentCatalog.LevelBands().Select(item => item.Label).OrderBy(item => item),
                self.Levels.Select(item => item.Label).OrderBy(item => item));

            questionIds = await db.AssessmentQuestions.OrderBy(item => item.QuestionId).Select(item => item.QuestionId).ToArrayAsync();
            levelIds = await db.AssessmentLevels.OrderBy(item => item.LevelId).Select(item => item.LevelId).ToArrayAsync();
        }

        await store.BootstrapCatalogAsync();

        await using (var db = store.Open())
        {
            Assert.Equal(assessmentCount, await db.Assessments.CountAsync());
            Assert.Equal(competencyCount, await db.Competencies.CountAsync());
            Assert.Equal(questionIds, await db.AssessmentQuestions.OrderBy(item => item.QuestionId).Select(item => item.QuestionId).ToArrayAsync());
            Assert.Equal(levelIds, await db.AssessmentLevels.OrderBy(item => item.LevelId).Select(item => item.LevelId).ToArrayAsync());
            Assert.Equal(questionId, await db.AssessmentQuestions.Where(item => item.AssessmentId == assessmentId).Select(item => item.QuestionId).SingleAsync());
        }
    }

    [Fact]
    public async Task DepartmentUpdate_InsertsOfficeAddedToTrackedParent()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        var storage = Path.Combine(Path.GetTempPath(), "hr-office-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        var previousStorage = Environment.GetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable);
        Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, storage);
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            short departmentId;
            await using (var db = store.Open())
            {
                var created = await new DepartmentService(db).CreateAsync(new Department
                {
                    Title = "دفتر مرکزی آزمون",
                    IsActive = true
                });
                departmentId = created.DepartmentId;
            }

            await using (var db = store.Open())
            {
                await new DepartmentService(db).UpdateAsync(new Department
                {
                    DepartmentId = departmentId,
                    Title = "دفتر مرکزی آزمون",
                    IsActive = true,
                    Offices =
                    {
                        new DepartmentOffice { Name = "پذیرش", City = "تهران" }
                    }
                });
            }

            await using (var db = store.Open())
            {
                var office = Assert.Single(await db.DepartmentOffices.Where(item => item.DepartmentId == departmentId).ToListAsync());
                Assert.Equal("پذیرش", office.Name);
                Assert.NotEqual(Guid.Empty, office.OfficeId);
            }
        }
        finally
        {
            AuthSession.SignOut();
            Environment.SetEnvironmentVariable(HR.Services.Files.FileStorageService.EnvironmentVariable, previousStorage);
            if (Directory.Exists(storage))
                Directory.Delete(storage, recursive: true);
        }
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

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }

    private sealed class ForceAsyncCommandInterceptor : DbCommandInterceptor
    {
        private readonly Action _onCommand;

        public ForceAsyncCommandInterceptor(Action onCommand) => _onCommand = onCommand;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            _onCommand();
            await Task.Yield();
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            _onCommand();
            await Task.Yield();
            return result;
        }

        public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            _onCommand();
            await Task.Yield();
            return result;
        }
    }

    /// <summary>
    /// Posts continuations to a queue that is never pumped, matching a dispatcher
    /// thread blocked in GetResult/Wait.
    /// </summary>
    private sealed class SingleThreadSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            // Intentionally not queued onto this thread: a blocked Wait cannot run it.
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);
    }
}
