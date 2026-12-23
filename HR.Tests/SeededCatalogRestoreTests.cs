using HR.Data;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class SeededCatalogRestoreTests
{
    [Fact]
    public Task MissingCompetency_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var row = await db.Competencies.FirstAsync(item => item.Code == "leadership");
            db.Competencies.Remove(row);
        }, async db => Assert.True(await db.Competencies.AnyAsync(item => item.Code == "leadership")));

    [Fact]
    public Task MissingQuestion_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1");
            db.AssessmentQuestions.Remove(question);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.True(await db.AssessmentQuestions.AnyAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1"));
        });

    [Fact]
    public Task MissingOption_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q2");
            var option = await db.AssessmentOptions.FirstAsync(item => item.QuestionId == question.QuestionId && item.Code == "a");
            db.AssessmentOptions.Remove(option);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q2");
            Assert.True(await db.AssessmentOptions.AnyAsync(item => item.QuestionId == question.QuestionId && item.Code == "a"));
        });

    [Fact]
    public Task MissingScaleValue_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
            var question = await db.AssessmentQuestions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId);
            question.MinValue = null;
            question.MaxValue = null;
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
            var question = await db.AssessmentQuestions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId);
            Assert.Equal(0, question.MinValue);
            Assert.Equal(100, question.MaxValue);
        });

    [Fact]
    public Task MissingLevelBand_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var level = await db.AssessmentLevels.FirstAsync(item => item.AssessmentId == assessment.AssessmentId);
            db.AssessmentLevels.Remove(level);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.Equal(3, await db.AssessmentLevels.CountAsync(item => item.AssessmentId == assessment.AssessmentId));
        });

    [Fact]
    public Task MissingDimension_IsRestoredOnTheNextLogin()
        => AssertRestoredAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var dimension = await db.AssessmentDimensions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId);
            db.AssessmentDimensions.Remove(dimension);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.Equal(2, await db.AssessmentDimensions.CountAsync(item => item.AssessmentId == assessment.AssessmentId));
        });

    private static async Task AssertRestoredAsync(
        Func<PersonnelDbContext, Task> damage,
        Func<PersonnelDbContext, Task> assertRestored)
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "admin",
            DisplayName = "مدیر آزمون",
            Roles = [AppRoles.Admin]
        });
        try
        {
            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                await damage(db);
                await db.SaveChangesAsync();
                Assert.False(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
                await assertRestored(db);
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }
}
