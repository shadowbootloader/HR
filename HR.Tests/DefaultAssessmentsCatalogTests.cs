using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Tests;

/// <summary>
/// Default assessments catalog: completeness, Persian content, axes, competency links,
/// idempotent seed, and compatibility with 9-box / lifecycle. SQLite is not SQL Server.
/// </summary>
[Collection("AuthSession")]
[Trait("Category", "BehavioralSqlite")]
public class DefaultAssessmentsCatalogTests
{
    private static readonly string[] RequiredCodes =
    [
        "technical-work-sample",
        "sjt-workplace",
        "problem-solving-rca",
        "ocean-workstyle",
        "eq-role",
        "attention-accuracy",
        "communication-roleplay",
        "manager-assessment-center",
        "star-interview",
        "competency-rubric-5",
        "performance-4d",
        "potential-growth",
        "manager-360-justice",
        "promotion-succession",
        "role-criticality-risk",
        "probation-onboarding",
        "employee-360",
        "training-idp-kirkpatrick",
        "commitment-stewardship",
        "meyer-allen-retention"
    ];

    [Fact]
    public void CatalogDefinitions_CoverEveryRequiredAssessment_WithPersianContentAndAxes()
    {
        var all = DefaultAssessmentsCatalog.All();
        Assert.Equal(RequiredCodes, all.Select(item => item.Code).ToArray());
        Assert.Equal(RequiredCodes.Length, all.Select(item => item.Code).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        foreach (var definition in all)
        {
            Assert.False(string.IsNullOrWhiteSpace(definition.Title));
            Assert.False(string.IsNullOrWhiteSpace(definition.Description));
            Assert.True(ContainsPersian(definition.Title), definition.Code);
            Assert.True(ContainsPersian(definition.Description), definition.Code);
            Assert.True(EvaluationAxes.IsDefined(definition.EvaluationAxis), definition.Code);
            Assert.NotEmpty(definition.Dimensions);
            Assert.NotEmpty(definition.Questions);
            Assert.NotEmpty(definition.Levels);
            Assert.All(definition.Dimensions, dimension =>
            {
                Assert.False(string.IsNullOrWhiteSpace(dimension.Key));
                Assert.True(ContainsPersian(dimension.Title), dimension.Key);
            });
            Assert.All(definition.Questions, question =>
            {
                Assert.True(ContainsPersian(question.Text), question.Code);
                Assert.False(string.IsNullOrWhiteSpace(question.DimensionKey));
                if (question.QuestionType is "SingleChoice" or "MultiChoice")
                {
                    Assert.NotEmpty(question.Options);
                    Assert.All(question.Options, option => Assert.True(ContainsPersian(option.Text), option.Code));
                }
            });
        }

        Assert.All(EvaluationAxes.All, axis =>
            Assert.Contains(all, item => item.EvaluationAxis == axis));
    }

    [Fact]
    public void CatalogDefinitions_MapDocumentSectionsAndRequiredStructures()
    {
        var all = DefaultAssessmentsCatalog.All().ToDictionary(item => item.Code);

        Assert.Equal(EvaluationAxes.Performance, all["technical-work-sample"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.Potential, all["sjt-workplace"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.Potential, all["problem-solving-rca"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.General, all["ocean-workstyle"].EvaluationAxis);
        Assert.Contains(DefaultAssessmentsCatalog.OceanGovernanceNotice, all["ocean-workstyle"].Description);
        Assert.Equal(new[] { "گشودگی به تجربه", "وظیفه‌شناسی", "برون‌گرایی", "توافق‌پذیری", "ثبات هیجانی" },
            all["ocean-workstyle"].Dimensions.Select(item => item.Title).ToArray());

        Assert.Equal(EvaluationAxes.General, all["eq-role"].EvaluationAxis);
        Assert.Contains(DefaultAssessmentsCatalog.EqGovernanceNotice, all["eq-role"].Description);
        Assert.Equal(EvaluationAxes.Performance, all["attention-accuracy"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.General, all["communication-roleplay"].EvaluationAxis);

        var center = all["manager-assessment-center"];
        Assert.Equal(EvaluationAxes.Potential, center.EvaluationAxis);
        Assert.Equal(5, center.Dimensions.Count);
        Assert.Equal(
            new[]
            {
                "شبیه‌سازی جلسه تیمی",
                "سبد کار مدیریتی",
                "ارائه مدیریتی",
                "مدیریت تعارض",
                "جلسه توسعه کارمند"
            },
            center.Dimensions.Select(item => item.Title).ToArray());

        Assert.Equal(EvaluationAxes.General, all["star-interview"].EvaluationAxis);
        Assert.Contains(all["star-interview"].Dimensions, item => item.Title == "موقعیت");
        Assert.Contains(all["star-interview"].Dimensions, item => item.Title == "وظیفه");
        Assert.Contains(all["star-interview"].Dimensions, item => item.Key == "action-role");
        Assert.Contains(all["star-interview"].Dimensions, item => item.Key == "result-evidence");

        var rubric = all["competency-rubric-5"];
        Assert.Equal(EvaluationAxes.General, rubric.EvaluationAxis);
        Assert.Equal(4, rubric.Dimensions.Count);
        var rubricOptions = rubric.Questions.First(item => item.QuestionType == "SingleChoice").Options.Select(item => item.Text).ToArray();
        Assert.Contains(rubricOptions, item => item.Contains("پایین‌تر از انتظار", StringComparison.Ordinal));
        Assert.Contains(rubricOptions, item => item.Contains("در حال شکل‌گیری", StringComparison.Ordinal));
        Assert.Contains(rubricOptions, item => item.Contains("مطابق انتظار", StringComparison.Ordinal));
        Assert.Contains(rubricOptions, item => item.Contains("بالاتر از انتظار", StringComparison.Ordinal));
        Assert.Contains(rubricOptions, item => item.Contains("الگوی حرفه‌ای", StringComparison.Ordinal));

        var performance = all["performance-4d"];
        Assert.Equal(EvaluationAxes.Performance, performance.EvaluationAxis);
        Assert.Contains(performance.Dimensions, item => item.Key == "quantitative");
        Assert.Contains(performance.Dimensions, item => item.Key == "qualitative");
        Assert.Contains(performance.Dimensions, item => item.Key == "timeliness");
        Assert.Contains(performance.Dimensions, item => item.Key == "org-impact");
        Assert.Contains(performance.Dimensions, item => item.Key == "barrier-individual");
        Assert.Contains(performance.Dimensions, item => item.Key == "barrier-managerial");
        Assert.Contains(performance.Dimensions, item => item.Key == "barrier-process");
        Assert.Contains(performance.Dimensions, item => item.Key == "barrier-resource");
        Assert.Contains(performance.Dimensions, item => item.Key == "barrier-external");
        Assert.All(
            performance.Questions.Where(item => item.DimensionKey != null && item.DimensionKey.StartsWith("barrier-", StringComparison.Ordinal)),
            item => Assert.False(item.CountsTowardTotal));

        var potential = all["potential-growth"];
        Assert.Equal(EvaluationAxes.Potential, potential.EvaluationAxis);
        Assert.Equal(7, potential.Dimensions.Count);
        Assert.Equal(
            new[]
            {
                "سرعت و عمق یادگیری",
                "تحلیل مسائل جدید و پیچیده",
                "انتقال یادگیری به موقعیت تازه",
                "پذیرش مسئولیت و استقلال متناسب",
                "تصمیم‌گیری و دید سیستمی",
                "انتقال دانش و اثرگذاری مثبت",
                "تمایل به مسیر شغلی موردنظر"
            },
            potential.Dimensions.Select(item => item.Title).ToArray());

        var manager = all["manager-360-justice"];
        Assert.Equal(EvaluationAxes.Performance, manager.EvaluationAxis);
        Assert.Equal(8, manager.Dimensions.Count);
        Assert.Contains("۳۰٪", manager.Description);
        Assert.Contains("عدالت", manager.Description);

        var promotion = all["promotion-succession"];
        Assert.Equal(EvaluationAxes.Potential, promotion.EvaluationAxis);
        Assert.Equal(new[] { "هنوز ارزیابی نشده", "در حال توسعه", "آماده به‌زودی", "آماده اکنون" },
            promotion.Levels.Select(item => item.Label).ToArray());
        Assert.Contains("۳۰٪", promotion.Description);

        Assert.Equal(EvaluationAxes.Criticality, all["role-criticality-risk"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.Performance, all["probation-onboarding"].EvaluationAxis);
        Assert.Equal(EvaluationAxes.General, all["employee-360"].EvaluationAxis);
        Assert.Contains("محبوبیت‌سنجی نیست", all["employee-360"].Description);
        AssertEmployeeThreeSixtyDefinition(all["employee-360"]);

        var kirkpatrick = all["training-idp-kirkpatrick"];
        Assert.Equal(EvaluationAxes.General, kirkpatrick.EvaluationAxis);
        Assert.Equal(new[] { "یادگیری", "انتقال به محیط کار", "نتیجه و بهبود خروجی", "اثر پایدار و قابل انتساب" },
            kirkpatrick.Dimensions.Select(item => item.Title).ToArray());
    }

    [Fact]
    public void EmployeeThreeSixty_PinsDimensionWeightsAndDimensionWeightedMode()
    {
        // WP-L01 is expected to rewrite these tests deliberately.
        var definition = DefaultAssessmentsCatalog.All().Single(item => item.Code == "employee-360");
        AssertEmployeeThreeSixtyDefinition(definition);
    }

    [Fact]
    public void EmployeeThreeSixty_RealScorer_UsesUnequalDimensionWeights()
    {
        // WP-L01 is expected to rewrite these tests deliberately.
        var definition = DefaultAssessmentsCatalog.All().Single(item => item.Code == "employee-360");
        AssertEmployeeThreeSixtyDefinition(definition);
        var assessment = AssessmentService.ToEntity(definition, "catalog-test");
        var answers = EmployeeThreeSixtyAnswers(assessment, self: "l5", peer: "l1", manager: "l3");

        var scored = AssessmentAttemptScorer.Score(assessment, answers);

        Assert.Equal(100, scored.Dimensions.Single(item => item.DimensionKey == "self-evidence").NormalizedScore);
        Assert.Equal(0, scored.Dimensions.Single(item => item.DimensionKey == "peer-behavior").NormalizedScore);
        Assert.Equal(50, scored.Dimensions.Single(item => item.DimensionKey == "manager-view").NormalizedScore);
        Assert.Equal(52.5, scored.TotalScore);
        Assert.NotEqual(50, scored.TotalScore);
    }

    [Fact]
    public void StewardshipAndMeyerAllen_HaveObservableDimensionsAndGovernanceNotices()
    {
        var all = DefaultAssessmentsCatalog.All().ToDictionary(item => item.Code);

        var stewardship = all["commitment-stewardship"];
        Assert.Equal("تعهد، امانت‌داری و مسئولیت‌پذیری سازمانی", stewardship.Title);
        Assert.Equal(EvaluationAxes.Performance, stewardship.EvaluationAxis);
        Assert.Contains(DefaultAssessmentsCatalog.StewardshipGovernanceNotice, stewardship.Description);
        Assert.DoesNotContain("وفاداری فرد", stewardship.Title);
        Assert.Equal(
            new[]
            {
                "پایبندی به تعهدات در شرایط فشار و بحران پروژه",
                "رعایت محرمانگی، امنیت داده و نبود تعارض منافع",
                "دلسوزی سازنده و مراقبت از منافع و منابع سازمان",
                "اعلام صادقانه ریسک‌ها و انتقال دانش به تیم"
            },
            stewardship.Dimensions.Select(item => item.Title).ToArray());
        Assert.All(stewardship.Dimensions, item => Assert.Equal("org-stewardship", item.CompetencyCode));
        Assert.Equal(4, stewardship.Questions.Count(item => item.QuestionType == "SingleChoice"));
        Assert.All(
            stewardship.Questions.Where(item => item.QuestionType == "SingleChoice"),
            question => Assert.Equal(5, question.Options.Count));
        Assert.True(stewardship.Questions.Count(item => item.QuestionType == "TextLong" && item.IsRequired) >= 4);

        var pulse = all["meyer-allen-retention"];
        Assert.Equal(EvaluationAxes.Criticality, pulse.EvaluationAxis);
        Assert.Contains(DefaultAssessmentsCatalog.MeyerAllenGovernanceNotice, pulse.Description);
        Assert.Contains("Retention", pulse.Description);
        Assert.Contains("Criticality", pulse.Description);
        Assert.Equal(
            new[] { "تعهد عاطفی", "تعهد هنجاری", "تعهد مستمر", "دلبستگی شغلی" },
            pulse.Dimensions.Select(item => item.Title).ToArray());
        Assert.All(pulse.Dimensions, item => Assert.True(string.IsNullOrWhiteSpace(item.CompetencyCode)));
        Assert.True(pulse.Questions.Count(item => item.DimensionKey == "affective") >= 3);
        Assert.True(pulse.Questions.Count(item => item.DimensionKey == "normative") >= 3);
        Assert.True(pulse.Questions.Count(item => item.DimensionKey == "continuance") >= 3);
        Assert.True(pulse.Questions.Count(item => item.DimensionKey == "engagement") >= 3);
    }

    [Fact]
    public async Task SeedCatalogAsync_PersistsEveryDefaultAssessment_AndIsIdempotent()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        AuthSession.SignOut();

        await store.BootstrapCatalogAsync();
        await store.BootstrapCatalogAsync();

        await using var db = store.Open();
        Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await db.Assessments.CountAsync());
        Assert.Equal(CompetencyService.DefaultCatalog.Count, await db.Competencies.CountAsync());
        Assert.Contains(await db.Competencies.Select(item => item.Code).ToListAsync(), code => code == "org-stewardship");

        foreach (var code in RequiredCodes)
        {
            var rows = await db.Assessments
                .Include(item => item.Dimensions)
                .Include(item => item.Questions).ThenInclude(question => question.Options)
                .Include(item => item.Levels)
                .Where(item => item.Code == code)
                .ToListAsync();
            var assessment = Assert.Single(rows);
            Assert.True(EvaluationAxes.IsDefined(assessment.EvaluationAxis), code);
            Assert.True(ContainsPersian(assessment.Title), code);
            Assert.False(string.IsNullOrWhiteSpace(assessment.Description));
            Assert.NotEmpty(assessment.Dimensions);
            Assert.NotEmpty(assessment.Questions);
            Assert.NotEmpty(assessment.Levels);
            Assert.All(assessment.Questions, question => Assert.True(ContainsPersian(question.Text), question.Code));
            Assert.Contains(assessment.Questions, question =>
                question.QuestionType is "Likert" or "Scale" or "SingleChoice");
            if (code != "meyer-allen-retention")
                Assert.Contains(assessment.Dimensions, dimension => dimension.CompetencyId != null);
        }

        var stewardship = await db.Assessments
            .Include(item => item.Dimensions)
            .SingleAsync(item => item.Code == "commitment-stewardship");
        Assert.Equal(EvaluationAxes.Performance, stewardship.EvaluationAxis);
        Assert.Equal(4, stewardship.Dimensions.Count);
        var stewardshipCompetency = await db.Competencies.SingleAsync(item => item.Code == "org-stewardship");
        Assert.All(stewardship.Dimensions, item => Assert.Equal(stewardshipCompetency.Id, item.CompetencyId));

        var pulse = await db.Assessments.SingleAsync(item => item.Code == "meyer-allen-retention");
        Assert.Equal(EvaluationAxes.Criticality, pulse.EvaluationAxis);
        Assert.Contains(DefaultAssessmentsCatalog.MeyerAllenGovernanceNotice, pulse.Description);

        var firstQuestionIds = await db.AssessmentQuestions
            .Where(item => item.Assessment.Code == "sjt-workplace")
            .OrderBy(item => item.Code)
            .Select(item => item.QuestionId)
            .ToArrayAsync();

        await store.BootstrapCatalogAsync();
        await using var again = store.Open();
        Assert.Equal(DefaultAssessmentsCatalog.ExpectedTotalSeededCount, await again.Assessments.CountAsync());
        Assert.Equal(CompetencyService.DefaultCatalog.Count, await again.Competencies.CountAsync());
        Assert.Equal(
            firstQuestionIds,
            await again.AssessmentQuestions
                .Where(item => item.Assessment.Code == "sjt-workplace")
                .OrderBy(item => item.Code)
                .Select(item => item.QuestionId)
                .ToArrayAsync());
        Assert.Equal(1, await again.Assessments.CountAsync(item => item.Code == ManagerAssessmentSeed.Code));
        Assert.Equal("ارزیابی مدیر", await again.Assessments.Where(item => item.Code == ManagerAssessmentSeed.Code).Select(item => item.Title).SingleAsync());
        Assert.Equal(1, await again.Assessments.CountAsync(item => item.Code == "big-five-short"));
        Assert.Equal(1, await again.Assessments.CountAsync(item => item.Code == SelfAssessmentCatalog.Code));
    }

    [Fact]
    public async Task SeededAxes_AreCompatibleWithNineBoxAndLifecycle()
    {
        await using var store = await SqlitePersonnelStore.CreateAsync();
        await store.BootstrapCatalogAsync();
        var employeeId = await SeedEmployeeAsync(store);

        SignIn(AppRoles.Hr);
        try
        {
            await using var db = store.Open();
            var assessments = new AssessmentService(db);
            await assessments.AssignAsync(employeeId, "commitment-stewardship", DateTime.Today.AddDays(7));
            await assessments.AssignAsync(employeeId, "meyer-allen-retention", DateTime.Today.AddDays(7));

            var performance = await db.Assessments.Include(item => item.Questions).ThenInclude(item => item.Options)
                .SingleAsync(item => item.Code == "performance-4d");
            var potential = await db.Assessments.Include(item => item.Questions).ThenInclude(item => item.Options)
                .SingleAsync(item => item.Code == "potential-growth");
            var pulse = await db.Assessments.Include(item => item.Questions).ThenInclude(item => item.Options)
                .SingleAsync(item => item.Code == "meyer-allen-retention");
            var stewardship = await db.Assessments.Include(item => item.Questions).ThenInclude(item => item.Options)
                .SingleAsync(item => item.Code == "commitment-stewardship");

            await assessments.SaveAttemptAsync(HighAttempt(employeeId, performance, DateTime.UtcNow.AddDays(-10)));
            await assessments.SaveAttemptAsync(HighAttempt(employeeId, performance, DateTime.UtcNow.AddDays(-2)));
            await assessments.SaveAttemptAsync(HighAttempt(employeeId, potential, DateTime.UtcNow.AddDays(-1)));
            await assessments.SaveAttemptAsync(HighAttempt(employeeId, pulse, DateTime.UtcNow));
            await assessments.SaveAttemptAsync(HighAttempt(employeeId, stewardship, DateTime.UtcNow));

            var published = await assessments.GetByCodeAsync("meyer-allen-retention");
            Assert.NotNull(published);
            Assert.Equal(EvaluationAxes.Criticality, published!.EvaluationAxis);

            var draft = await assessments.CreateDraftAsync(new AssessmentRecord
            {
                Code = "catalog-life",
                Title = "پیش‌نویس سازگاری چرخه",
                Category = "عمومی",
                EvaluationAxis = EvaluationAxes.Potential,
                Questions =
                {
                    new QuestionRecord
                    {
                        Code = "q1",
                        SortOrder = 1,
                        QuestionType = "Likert",
                        Text = "سؤال سازگاری چرخه عمر",
                        MinValue = 1,
                        MaxValue = 5
                    }
                },
                Levels = { new LevelRecord { MinScore = 0, MaxScore = 100, Label = "کل" } }
            });
            var live = await assessments.PublishAsync(draft.AssessmentId);
            Assert.Equal(AssessmentStatuses.Published, live.Status);
            Assert.Equal(EvaluationAxes.Potential, live.EvaluationAxis);
        }
        finally
        {
            AuthSession.SignOut();
        }

        SignIn(AppRoles.Hr);
        try
        {
            var talent = new NineBoxTalentService(store.Factory());
            var views = await talent.GetEmployeeThreeViewsAsync(employeeId);
            Assert.True(views.PerformanceView.Score >= 80);
            Assert.True(views.PerformanceView.ValidCycleCount >= 2);
            Assert.True(views.PotentialView.Score >= 70);
            Assert.True(views.PotentialView.EvidenceCount > 0);

            var placement = await talent.EvaluateNineBoxAsync(employeeId);
            Assert.Equal(PlacementStatus.Placed, placement.PlacementStatus);
            Assert.False(placement.AutomaticPromotion);
            Assert.False(placement.AutomaticTermination);

            await using var db = store.Open();
            var pulseAttempts = await db.AssessmentAttempts
                .Where(item => item.Assessment.Code == "meyer-allen-retention")
                .ToListAsync();
            Assert.Single(pulseAttempts);
            Assert.DoesNotContain(views.PerformanceView.AttemptIds, id => id == pulseAttempts[0].AttemptId);
        }
        finally
        {
            AuthSession.SignOut();
        }
    }

    private static void AssertEmployeeThreeSixtyDefinition(AssessmentRecord definition)
    {
        Assert.Equal("dimensionWeighted", definition.ScoringMode);
        Assert.Equal(3, definition.Dimensions.Count);
        Assert.Equal("self-evidence", definition.Dimensions[0].Key);
        Assert.Equal(0.4, definition.Dimensions[0].Weight);
        Assert.Equal("peer-behavior", definition.Dimensions[1].Key);
        Assert.Equal(0.35, definition.Dimensions[1].Weight);
        Assert.Equal("manager-view", definition.Dimensions[2].Key);
        Assert.Equal(0.25, definition.Dimensions[2].Weight);
    }

    private static List<AnswerSave> EmployeeThreeSixtyAnswers(
        Assessment assessment,
        string self,
        string peer,
        string manager)
    {
        var answers = new List<AnswerSave>();
        foreach (var question in assessment.Questions.OrderBy(item => item.SortOrder))
        {
            var answer = new AnswerSave { QuestionCode = question.Code };
            if (question.QuestionType == "TextLong")
            {
                answer.TextValue = "شاهد قابل راستی‌آزمایی برای آزمون ۳۶۰.";
            }
            else
            {
                answer.OptionCode = question.DimensionKey switch
                {
                    "self-evidence" => self,
                    "peer-behavior" => peer,
                    "manager-view" => manager,
                    _ => throw new InvalidOperationException(question.DimensionKey)
                };
            }

            answers.Add(answer);
        }

        return answers;
    }

    private static AttemptSave HighAttempt(Guid employeeId, Assessment assessment, DateTime submittedAt)
    {
        var save = new AttemptSave
        {
            EmployeeId = employeeId,
            AssessmentCode = assessment.Code,
            SubmittedAt = submittedAt
        };

        foreach (var question in assessment.Questions.OrderBy(item => item.SortOrder))
        {
            var answer = new AnswerSave { QuestionCode = question.Code };
            if (question.QuestionType is "SingleChoice" or "MultiChoice")
            {
                var best = question.Options.OrderByDescending(item => item.Score).ThenBy(item => item.SortOrder).First();
                answer.OptionCode = best.Code;
            }
            else if (question.QuestionType is "Likert" or "Scale")
            {
                answer.NumericValue = question.MaxValue ?? 5;
            }
            else
            {
                answer.TextValue = "شاهد قابل راستی‌آزمایی برای آزمون پیش‌فرض.";
            }

            save.Answers.Add(answer);
        }

        return save;
    }

    private static async Task<Guid> SeedEmployeeAsync(SqlitePersonnelStore store)
    {
        await using var db = store.Open();
        if (!await db.Genders.AnyAsync())
        {
            db.Genders.Add(new Gender { GenderId = 1, Title = "مرد" });
            db.Genders.Add(new Gender { GenderId = 2, Title = "زن" });
            db.MaritalStatuses.Add(new MaritalStatus { MaritalStatusId = 1, Title = "مجرد" });
            db.InsuranceTypes.Add(new InsuranceType { InsuranceTypeId = 1, Title = "تامین اجتماعی" });
            db.CooperationTypes.Add(new CooperationType { CooperationTypeId = 1, Title = "تمام‌وقت" });
            await db.SaveChangesAsync();
        }

        var employee = SqlitePersonnelStore.NewEmployee("3100009001", "catalog-assess@example.com");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.EmployeeId;
    }

    private static bool ContainsPersian(string? text)
        => !string.IsNullOrWhiteSpace(text) && text.Any(ch => ch is >= '\u0600' and <= '\u06FF');

    private static void SignIn(string role)
        => AuthSession.SignIn(new CurrentUser
        {
            Username = role.ToLowerInvariant(),
            DisplayName = role,
            Roles = new[] { role }
        });
}
