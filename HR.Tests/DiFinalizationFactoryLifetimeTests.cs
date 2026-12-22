using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiFinalizationFactoryLifetimeTests
{
    [Fact]
    public void AssessmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new TrackingFactory();
        var service = new AssessmentService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new AssessmentService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task AssessmentCreate_CreatesOneContext_AndDisposesItWhenTheQueryThrows()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(new AssessmentRecord
            {
                Title = "آزمون عمر زمینه",
                Questions = { new QuestionRecord { Code = "q1", Text = "سؤال", SortOrder = 1 } }
            }));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task AssessmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            await AssertOneUseAsync(factory, () => service.HistoryAsync(Guid.NewGuid()));
            await AssertOneUseAsync(factory, () => service.PendingAsync(Guid.NewGuid()));
            await AssertOneUseAsync(factory, () => service.ScoreAveragesAsync());
            await AssertOneUseAsync(factory, () => service.RecentAsync(3));
            await AssertOneUseAsync(factory, () => service.ListAsync());

            Assert.Equal(5, factory.CreateCalls);
            Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeAsyncCalls));
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task AssessmentList_ReusesTheOperationContext_WhenItSeedsThenQueries()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ListAsync());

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
    public async Task AssessmentSaveAttempt_DisposesTheContext_WhenTheEmployeeCheckThrows()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var factory = new TrackingFactory();
            var service = new AssessmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SaveAttemptAsync(new AttemptSave
            {
                EmployeeId = Guid.NewGuid(),
                AssessmentCode = "missing"
            }));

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
    public async Task AssessmentEmptyEmployee_DoesNotCreateAContext()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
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

    [Fact]
    public async Task AssessmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var service = new AssessmentService();
            service.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.HistoryAsync(Guid.NewGuid()));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void AssessmentBorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new AssessmentService(db);
            service.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }
    }

    [Fact]
    public void DepartmentFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new TrackingFactory();
        var service = new DepartmentService(factory);

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() => new DepartmentService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task DepartmentReads_CreateOneContext_AndDisposeItWhenTheQueryThrows()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
        var factory = new TrackingFactory();
        var service = new DepartmentService(factory);

        await AssertOneUseAsync(factory, () => service.GetAllAsync());
        await AssertOneUseAsync(factory, () => service.GetByIdAsync(1));
        await AssertOneUseAsync(factory, () => service.GetTreeAsync());
        await AssertOneUseAsync(factory, () => service.ExistsTitleAsync("ستاد"));
        await AssertOneUseAsync(factory, () => service.ListMembersAsync(1));
        await AssertOneUseAsync(factory, () => service.CountMembersAsync());

        Assert.Equal(6, factory.CreateCalls);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeAsyncCalls));
        Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task DepartmentSequentialReads_DoNotShareAContextAcrossIndependentOperations()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
        var factory = new TrackingFactory();
        var service = new DepartmentService(factory);

        await AssertOneUseAsync(factory, () => service.GetAllAsync());
        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);

        await AssertOneUseAsync(factory, () => service.CountMembersAsync());

        Assert.Equal(2, factory.CreateCalls);
        Assert.NotSame(factory.Created[0], factory.Created[1]);
        Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeAsyncCalls));
        Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task DepartmentCreate_ReusesTheOperationContext_WhenTitleCheckRunsInsideTheSameOperation()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var factory = new TrackingFactory();
            var service = new DepartmentService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.CreateAsync(new Department { Title = "آزمون عمر زمینه", IsActive = true }));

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
    public async Task DepartmentUnauthorizedCreate_DoesNotCreateAContext()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new DepartmentService(factory);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.CreateAsync(new Department { Title = "ممنوع" }));

        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task DepartmentParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows()
    {
        var service = new DepartmentService();
        service.Dispose();
        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.GetAllAsync());
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void DepartmentBorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new DepartmentService(db);
            service.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }
    }

    [Fact]
    public void InterviewFactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory()
    {
        var factory = new TrackingFactory();
        var service = new InterviewService(factory, new FileStorageService(Path.GetTempPath()));

        Assert.Equal(0, factory.CreateCalls);
        service.Dispose();

        Assert.Equal(0, factory.CreateCalls);
        Assert.False(factory.Disposed);
        Assert.Throws<ArgumentNullException>(() =>
            new InterviewService((IDbContextFactory<PersonnelDbContext>)null!));
    }

    [Fact]
    public async Task InterviewList_CreatesOneContext_AndDisposesItWhenTheQueryThrows()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
        var factory = new TrackingFactory();
        var service = new InterviewService(factory, new FileStorageService(Path.GetTempPath()));

        await AssertOneUseAsync(factory, () => service.ListAsync(Guid.NewGuid()));

        Assert.Equal(1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);
        Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task InterviewListThenReplace_UseIndependentContexts()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var factory = new TrackingFactory();
            var service = new InterviewService(factory, new FileStorageService(Path.GetTempPath()));

            await AssertOneUseAsync(factory, () => service.ListAsync(Guid.NewGuid()));
            Assert.Equal(1, factory.Created[0].DisposeAsyncCalls);

            await AssertOneUseAsync(factory, () =>
                service.ReplaceAsync(Guid.NewGuid(), Array.Empty<InterviewDraft>()));

            Assert.Equal(2, factory.CreateCalls);
            Assert.NotSame(factory.Created[0], factory.Created[1]);
            Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeAsyncCalls));
            Assert.False(factory.Disposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task InterviewReplace_DisposesTheContext_WhenTheQueryThrows()
    {
        AuthSession.SignIn(new CurrentUser
        {
            Username = "hr",
            DisplayName = "منابع انسانی",
            Roles = new[] { AppRoles.Hr }
        });
        try
        {
            var factory = new TrackingFactory();
            var service = new InterviewService(factory, new FileStorageService(Path.GetTempPath()));

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.ReplaceAsync(Guid.NewGuid(), Array.Empty<InterviewDraft>()));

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
    public async Task InterviewUnauthorizedReplace_DoesNotCreateAContext()
    {
        AuthSession.SignOut();
        var factory = new TrackingFactory();
        var service = new InterviewService(factory, new FileStorageService(Path.GetTempPath()));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            service.ReplaceAsync(Guid.NewGuid(), Array.Empty<InterviewDraft>()));

        Assert.Equal(0, factory.CreateCalls);
    }

    [Fact]
    public async Task InterviewParameterlessConstructor_OwnsItsContext_AndUseAfterDisposeThrows()
    {
        var service = new InterviewService(storage: new FileStorageService(Path.GetTempPath()));
        service.Dispose();
        DiLifetimeSupport.SignInHr();
        try
        {
            await Assert.ThrowsAsync<ObjectDisposedException>(() => service.ListAsync(Guid.NewGuid()));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public void InterviewBorrowedContext_StaysAlive_AfterServiceDispose()
    {
        var db = new TrackingContext();
        try
        {
            var service = new InterviewService(db, new FileStorageService(Path.GetTempPath()));
            service.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }
    }

    private static async Task AssertOneUseAsync(TrackingFactory factory, Func<Task> call)
    {
        var before = factory.CreateCalls;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(call);
        Assert.Contains("HierarchyId", error.Message);
        Assert.Equal(before + 1, factory.CreateCalls);
        Assert.Equal(1, factory.Created[^1].DisposeAsyncCalls);
    }

    private class TrackingFactory : IDbContextFactory<PersonnelDbContext>, IDisposable
    {
        public int CreateCalls { get; private set; }
        public bool Disposed { get; private set; }
        public List<TrackingContext> Created { get; } = new();

        public virtual PersonnelDbContext CreateDbContext()
        {
            CreateCalls++;
            var context = new TrackingContext();
            Created.Add(context);
            return context;
        }

        public void Dispose() => Disposed = true;
    }

    private sealed class TrackingContext : PersonnelDbContext
    {
        public int DisposeCalls { get; private set; }
        public int DisposeAsyncCalls { get; private set; }

        public TrackingContext()
            : base(new DbContextOptionsBuilder<PersonnelDbContext>()
                .UseSqlServer("Server=127.0.0.1,1;Database=unused;Connect Timeout=1;Pooling=false;TrustServerCertificate=True")
                .Options)
        {
        }

        public override void Dispose()
        {
            DisposeCalls++;
            base.Dispose();
        }

        public override ValueTask DisposeAsync()
        {
            DisposeAsyncCalls++;
            DisposeCalls++;
            return base.DisposeAsync();
        }
    }
}
