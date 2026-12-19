using HR.Data;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;

namespace HR.Tests;

[Collection("AuthSession")]
public class DiLifetimeCrossServiceTests
{
    [Fact]
    public async Task HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory();
            var service = new EmployeeService(factory);

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.HardDeleteAsync(Guid.NewGuid()));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);
            Assert.True(factory.Created[0].IsDisposed);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory();
            var service = new EmployeeService(factory);
            var employee = DiLifetimeSupport.ValidEmployee("1234567891", "XS-1", "cross-create");
            employee.SelfAssessment = new HR.Data.Entities.EmployeeSelfAssessment
            {
                Discipline = 10, Speed = 10, Effort = 10, Negotiation = 10, Patience = 10,
                Creativity = 10, Punctuality = 10, Teamwork = 10, Accuracy = 10, Planning = 10
            };

            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(employee));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(1, factory.CreateCalls);
            Assert.Equal(1, factory.Created[0].DisposeCalls);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task DocumentLinkService_UsesTheCallerContext_AndDoesNotOpenItsOwn()
    {
        var storage = Path.Combine(Path.GetTempPath(), "hr-di-docs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(storage);
        var db = new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false);
        try
        {
            var documents = new DocumentLinkService(new FileStorageService(storage));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                documents.RemoveEmployeeAsync(db, Guid.NewGuid()));

            Assert.Contains("HierarchyId", error.Message);
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
            if (Directory.Exists(storage))
                Directory.Delete(storage, recursive: true);
        }
    }

    [Fact]
    public async Task AssessmentService_UsesTheCallerContext_AndDoesNotOpenItsOwn()
    {
        var db = new TrackingContext(DiLifetimeSupport.DummySql, useHierarchyId: false);
        try
        {
            var assessments = new AssessmentService(db);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                assessments.HistoryAsync(Guid.NewGuid()));

            Assert.Contains("HierarchyId", error.Message);
            assessments.Dispose();
            Assert.Equal(0, db.DisposeCalls);
        }
        finally
        {
            db.Dispose();
        }
    }

    [Fact]
    public async Task IndependentCreateAttempts_RemainIsolated_WhenValidationFailsOnSeparateContexts()
    {
        DiLifetimeSupport.SignInHr();
        try
        {
            var factory = new TrackingFactory();
            var service = new EmployeeService(factory);
            var first = DiLifetimeSupport.ValidEmployee("1234567891", "XS-A", "cross-a");
            first.Email = "bad";
            var second = DiLifetimeSupport.ValidEmployee("1234567891", "XS-B", "cross-b");
            second.LastName = "";

            var firstError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(first));
            var secondError = await Assert.ThrowsAsync<InvalidOperationException>(() => service.CreateAsync(second));

            Assert.Equal("قالب ایمیل نامعتبر است.", firstError.Message);
            Assert.Equal("نام خانوادگی الزامی است.", secondError.Message);
            Assert.Equal(2, factory.CreateCalls);
            Assert.False(ReferenceEquals(factory.Created[0], factory.Created[1]));
            Assert.All(factory.Created, context => Assert.Equal(1, context.DisposeCalls));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }
}
