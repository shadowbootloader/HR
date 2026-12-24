using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

[Collection("AuthSession")]
public class SeededCatalogRestoreTests
{
    [Fact]
    public async Task DeletedQuestion_StaysDeleted_AndDoesNotForceTheSeed()
        => await AssertLeftAloneAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1");
            db.AssessmentQuestions.Remove(question);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.False(await db.AssessmentQuestions.AnyAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1"));
        });

    [Fact]
    public async Task DeletedOption_StaysDeleted_AndDoesNotForceTheSeed()
        => await AssertLeftAloneAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q2");
            var option = await db.AssessmentOptions.FirstAsync(item => item.QuestionId == question.QuestionId && item.Code == "a");
            db.AssessmentOptions.Remove(option);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q2");
            Assert.False(await db.AssessmentOptions.AnyAsync(item => item.QuestionId == question.QuestionId && item.Code == "a"));
        });

    [Fact]
    public async Task DeletedDimension_StaysDeleted_AndDoesNotForceTheSeed()
        => await AssertLeftAloneAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var dimension = await db.AssessmentDimensions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId);
            db.AssessmentDimensions.Remove(dimension);
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.Equal(1, await db.AssessmentDimensions.CountAsync(item => item.AssessmentId == assessment.AssessmentId));
        });

    [Fact]
    public async Task EditedSelfAssessmentBand_IsResetOnTheNextLogin()
    {
        await using var store = await SeededStoreAsync();
        try
        {
            var band = SelfAssessmentCatalog.LevelBands().First();
            await using (var db = store.Open())
            {
                var assessment = await db.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
                var level = await db.AssessmentLevels.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Label == band.Label);
                level.MinScore = 3;
                level.MaxScore = 9;
                level.ColorHex = "#000000";
                await db.SaveChangesAsync();
                Assert.False(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                var assessment = await db.Assessments.SingleAsync(item => item.Code == SelfAssessmentCatalog.Code);
                var level = await db.AssessmentLevels.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Label == band.Label);
                Assert.Equal(band.MinScore, level.MinScore);
                Assert.Equal(band.MaxScore, level.MaxScore);
                Assert.Equal(band.MinInclusive, level.MinInclusive);
                Assert.Equal(band.MaxInclusive, level.MaxInclusive);
                Assert.Equal(band.ColorHex, level.ColorHex);
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task EditedQuestionText_StaysAsEdited()
        => await AssertLeftAloneAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.FirstAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1");
            question.Text = "متن ویرایش‌شده";
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            var question = await db.AssessmentQuestions.SingleAsync(item => item.AssessmentId == assessment.AssessmentId && item.Code == "q1");
            Assert.Equal("متن ویرایش‌شده", question.Text);
        });

    [Fact]
    public async Task DeactivatedAssessment_StaysInactive()
        => await AssertLeftAloneAsync(async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            assessment.IsActive = false;
        }, async db =>
        {
            var assessment = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
            Assert.False(assessment.IsActive);
        });

    [Fact]
    public async Task MissingAssessment_IsAddedOnTheNextLogin()
    {
        await using var store = await SeededStoreAsync();
        try
        {
            await using (var db = store.Open())
            {
                var victim = await db.Assessments.SingleAsync(item => item.Code == "manager-eval");
                db.Assessments.Remove(victim);
                await db.SaveChangesAsync();
                Assert.False(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                Assert.True(await db.Assessments.AnyAsync(item => item.Code == "manager-eval"));
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task MissingCompetency_IsAddedOnTheNextLogin()
    {
        await using var store = await SeededStoreAsync();
        try
        {
            await using (var db = store.Open())
            {
                var row = await db.Competencies.FirstAsync(item => item.Code == "leadership");
                db.Competencies.Remove(row);
                await db.SaveChangesAsync();
                Assert.False(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
            {
                Assert.True(await db.Competencies.AnyAsync(item => item.Code == "leadership"));
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    [Fact]
    public async Task NormalDatabase_SkipsTheSeed()
    {
        await using var store = await SeededStoreAsync();
        try
        {
            await using (var db = store.Open())
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));

            var recorder = new RecordingInterceptor();
            await AssessmentCatalogBootstrap.RunAsync(store.Factory(recorder));
            Assert.DoesNotContain(recorder.CommandTexts, sql => sql.Contains("INSERT", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(recorder.CommandTexts, sql => sql.Contains("UPDATE", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static async Task AssertLeftAloneAsync(
        Func<PersonnelDbContext, Task> change,
        Func<PersonnelDbContext, Task> assertUnchanged)
    {
        await using var store = await SeededStoreAsync();
        try
        {
            await using (var db = store.Open())
            {
                await change(db);
                await db.SaveChangesAsync();
                Assert.True(await AssessmentService.IsSeededCatalogCompleteAsync(db));
            }

            await AssessmentCatalogBootstrap.RunAsync(store.Factory());
            await using (var db = store.Open())
                await assertUnchanged(db);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static async Task<SqlitePersonnelStore> SeededStoreAsync()
    {
        var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignIn(new CurrentUser
        {
            Username = "admin",
            DisplayName = "مدیر آزمون",
            Roles = [AppRoles.Admin]
        });
        await AssessmentCatalogBootstrap.RunAsync(store.Factory());
        return store;
    }
}
