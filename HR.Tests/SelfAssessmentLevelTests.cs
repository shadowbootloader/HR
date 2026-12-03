using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Data;

namespace HR.Tests;

public class SelfAssessmentLevelTests
{
    [Fact]
    public void InMemoryDefaults_AreClosed_AndRounded()
    {
        var assessment = new Assessment();
        var level = new AssessmentLevel();
        var record = new LevelRecord();

        Assert.Equal(LevelComparisonBasis.RoundedScore, assessment.LevelComparisonBasis);
        Assert.True(level.MinInclusive);
        Assert.True(level.MaxInclusive);
        Assert.True(record.MinInclusive);
        Assert.True(record.MaxInclusive);
        Assert.Equal(LevelComparisonBasis.RoundedScore, new AssessmentRecord().LevelComparisonBasis);
    }

    [Theory]
    [InlineData(0, "نیازمند بهبود فوری")]
    [InlineData(24.999, "نیازمند بهبود فوری")]
    [InlineData(25, "نیاز به توسعه")]
    [InlineData(49.999, "نیاز به توسعه")]
    [InlineData(50, "قابل قبول")]
    [InlineData(74.999, "قابل قبول")]
    [InlineData(75, "قوی")]
    [InlineData(100, "قوی")]
    public void SelfAssessment_UsesFourUnroundedBands(double value, string label)
    {
        var scored = AssessmentAttemptScorer.Score(SelfDefinition(), Flat(value));

        Assert.Equal(label, scored.LevelLabel);
        Assert.Equal(Math.Round(value, 1), scored.TotalScore);
    }

    [Fact]
    public void EveryPointInClosedUnitInterval_MatchesExactlyOneBand()
    {
        var definition = SelfDefinition();
        var labels = SelfAssessmentCatalog.LevelBands().Select(item => item.Label).ToHashSet();
        for (var step = 0; step <= 10000; step++)
        {
            var value = step / 100d;
            var scored = AssessmentAttemptScorer.Score(definition, Flat(value));
            Assert.Contains(scored.LevelLabel, labels);
            Assert.Equal(ExpectedBand(value), scored.LevelLabel);
        }
    }

    [Fact]
    public void OutOfRange_IsClamped_ThenClassified()
    {
        var low = AssessmentAttemptScorer.Score(SelfDefinition(), Flat(-5));
        var high = AssessmentAttemptScorer.Score(SelfDefinition(), Flat(140));

        Assert.Equal(0, low.TotalScore);
        Assert.Equal("نیازمند بهبود فوری", low.LevelLabel);
        Assert.Equal(100, high.TotalScore);
        Assert.Equal("قوی", high.LevelLabel);
    }

    [Theory]
    [InlineData(0, "نیازمند بهبود فوری")]
    [InlineData(24.999, "نیازمند بهبود فوری")]
    [InlineData(25, "نیاز به توسعه")]
    [InlineData(49.999, "نیاز به توسعه")]
    [InlineData(50, "قابل قبول")]
    [InlineData(74.999, "قابل قبول")]
    [InlineData(75, "قوی")]
    [InlineData(100, "قوی")]
    public void ToAttemptLabel_UsesTheUnroundedFourBands(double average, string label)
    {
        Assert.Equal(label, SelfAssessmentCatalog.LabelFor(average));
    }

    [Fact]
    public void ToAttempt_CopiesTheSharedLabel_AndStillRoundsTheScoreToTwoDigits()
    {
        var when = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);
        foreach (var value in new byte[] { 0, 25, 50, 75, 100 })
        {
            var attempt = SelfAssessmentCatalog.ToAttempt(Guid.NewGuid(), All(value), when);
            Assert.Equal(SelfAssessmentCatalog.LabelFor(value), attempt.LevelLabel);
            Assert.Equal(Math.Round((double)value, 2), attempt.TotalScore);
        }
    }

    [Fact]
    public void ClientLevelLabel_IsNotAnInput()
    {
        var forged = Flat(100).Select(item =>
        {
            item.Score = 0;
            return item;
        }).ToList();
        var save = new AttemptSave
        {
            AssessmentCode = SelfAssessmentCatalog.Code,
            LevelLabel = "جعلی",
            TotalScore = 1,
            Answers = forged
        };

        var scored = AssessmentAttemptScorer.Score(SelfDefinition(), save.Answers);

        Assert.Equal("قوی", scored.LevelLabel);
        Assert.Equal(100, scored.TotalScore);
        Assert.Equal("جعلی", save.LevelLabel);
    }

    [Fact]
    public void NoLevels_StaysDash()
    {
        var assessment = SelfDefinition();
        assessment.Levels.Clear();

        var scored = AssessmentAttemptScorer.Score(assessment, Flat(90));

        Assert.Equal("—", scored.LevelLabel);
        Assert.Equal(90, scored.TotalScore);
    }

    [Fact]
    public void InvalidBasis_FallsBackToRoundedScore()
    {
        Assert.Equal(LevelComparisonBasis.RoundedScore, LevelComparisonBasisRules.ForScoring((string?)null));
        Assert.Equal(LevelComparisonBasis.RoundedScore, LevelComparisonBasisRules.ForScoring("  "));
        Assert.Equal(LevelComparisonBasis.RoundedScore, LevelComparisonBasisRules.ForScoring("nope"));
        Assert.Equal(LevelComparisonBasis.RoundedScore, LevelComparisonBasisRules.ForScoring("unroundedscore"));
        Assert.Equal(LevelComparisonBasis.UnroundedScore, LevelComparisonBasisRules.ForScoring(nameof(LevelComparisonBasis.UnroundedScore)));

        var assessment = ClosedSplit();
        assessment.LevelComparisonBasis = (LevelComparisonBasis)99;
        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 49.96, Score = 0 }
        });

        Assert.Equal(50, scored.TotalScore);
        Assert.Equal("قوی", scored.LevelLabel);
    }

    [Fact]
    public void UnroundedSplit_KeepsValueBelowRoundedEdge()
    {
        var assessment = ClosedSplit();
        assessment.LevelComparisonBasis = LevelComparisonBasis.UnroundedScore;
        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 49.96, Score = 100 }
        });

        Assert.Equal(50, scored.TotalScore);
        Assert.Equal("نیاز به توسعه", scored.LevelLabel);
    }

    [Fact]
    public void NoMatch_UsesNearestClosedBand()
    {
        var assessment = new Assessment
        {
            Title = "شکاف",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Levels =
            {
                new AssessmentLevel { MinScore = 0, MaxScore = 10, Label = "پایین" },
                new AssessmentLevel { MinScore = 90, MaxScore = 100, Label = "بالا" }
            },
            Questions = { Scale("s", 0, 100) }
        };

        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 40, Score = 0 }
        });

        Assert.Equal("پایین", scored.LevelLabel);
    }

    [Fact]
    public void OpenBound_IsOutside_AndFallsBackToNearest()
    {
        var assessment = new Assessment
        {
            Title = "مرز باز",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            LevelComparisonBasis = LevelComparisonBasis.UnroundedScore,
            Levels =
            {
                new AssessmentLevel { MinScore = 0, MaxScore = 50, MinInclusive = true, MaxInclusive = false, Label = "نزدیک" },
                new AssessmentLevel { MinScore = 80, MaxScore = 100, MinInclusive = true, MaxInclusive = true, Label = "دور" }
            },
            Questions = { Scale("s", 0, 100) }
        };

        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 50, Score = 1 }
        });

        Assert.Equal("نزدیک", scored.LevelLabel);
    }

    [Fact]
    public void OpenEdge_DoesNotStealAnInclusiveNeighbor()
    {
        var assessment = new Assessment
        {
            Title = "همسایه",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            LevelComparisonBasis = LevelComparisonBasis.UnroundedScore,
            Levels =
            {
                new AssessmentLevel { MinScore = 0, MaxScore = 50, MinInclusive = true, MaxInclusive = false, Label = "پایین" },
                new AssessmentLevel { MinScore = 50, MaxScore = 100, MinInclusive = true, MaxInclusive = true, Label = "بالا" }
            },
            Questions = { Scale("s", 0, 100) }
        };

        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 50, Score = 0 }
        });

        Assert.Equal("بالا", scored.LevelLabel);
    }

    [Fact]
    public void UndefinedBasis_IsRejectedWhenCreatingADefinition()
    {
        var draft = new AssessmentRecord
        {
            Code = "custom",
            Title = "سفارشی",
            LevelComparisonBasis = (LevelComparisonBasis)7,
            Questions =
            {
                new QuestionRecord { Code = "q", QuestionType = "Scale", Text = "سؤال", MinValue = 0, MaxValue = 10 }
            }
        };

        var error = Assert.Throws<InvalidOperationException>(() => AssessmentService.ToEntity(draft, "آزمون"));
        Assert.Contains("نامعتبر", error.Message);
    }

    [Fact]
    public void RepeatedSeed_DoesNotDuplicateLevels()
    {
        var created = AssessmentService.ToEntity(SelfAssessmentCatalog.Create(), "آزمون");
        Assert.Equal(LevelComparisonBasis.UnroundedScore, created.LevelComparisonBasis);
        Assert.Equal(4, created.Levels.Count);
        AssertContract(created.Levels);
        Assert.False(SelfAssessmentCatalog.ApplyStoredLevels(created));
        Assert.Equal(4, created.Levels.Count);
    }

    [Fact]
    public void ExistingThreeLevelDefinition_BecomesExactlyFour_WithoutRewritingHistory()
    {
        var develop = new AssessmentLevel
        {
            LevelId = Guid.NewGuid(),
            Label = "نیاز به توسعه",
            MinScore = 0,
            MaxScore = 50,
            MinInclusive = true,
            MaxInclusive = false,
            ColorHex = "#FB7185"
        };
        var acceptable = new AssessmentLevel
        {
            LevelId = Guid.NewGuid(),
            Label = "قابل قبول",
            MinScore = 50,
            MaxScore = 75,
            MinInclusive = true,
            MaxInclusive = false,
            ColorHex = "#FBBF24"
        };
        var strong = new AssessmentLevel
        {
            LevelId = Guid.NewGuid(),
            Label = "قوی",
            MinScore = 75,
            MaxScore = 100,
            MinInclusive = true,
            MaxInclusive = true,
            ColorHex = "#34D399"
        };
        var attempt = new AssessmentAttempt { TotalScore = 12, LevelLabel = "نیاز به توسعه" };
        var existing = new Assessment
        {
            Code = SelfAssessmentCatalog.Code,
            Title = "خودارزیابی",
            ScoringMode = "weightedSum",
            LevelComparisonBasis = LevelComparisonBasis.RoundedScore,
            Levels = { strong, develop, acceptable },
            Attempts = { attempt }
        };

        Assert.True(SelfAssessmentCatalog.ApplyStoredLevels(existing));
        Assert.Equal(LevelComparisonBasis.UnroundedScore, existing.LevelComparisonBasis);
        Assert.Equal(4, existing.Levels.Count);
        Assert.Equal(25, develop.MinScore);
        Assert.Equal(50, develop.MaxScore);
        Assert.False(develop.MaxInclusive);
        Assert.Equal(develop.LevelId, existing.Levels.Single(item => item.Label == "نیاز به توسعه").LevelId);
        AssertContract(existing.Levels);
        Assert.Equal("نیاز به توسعه", attempt.LevelLabel);
        Assert.Equal(12, attempt.TotalScore);

        Assert.False(SelfAssessmentCatalog.ApplyStoredLevels(existing));
        Assert.Equal(4, existing.Levels.Count);

        var record = AssessmentService.ToRecord(existing);
        Assert.Equal(
            new[] { "نیازمند بهبود فوری", "نیاز به توسعه", "قابل قبول", "قوی" },
            record.Levels.Select(item => item.Label).ToArray());
    }

    [Fact]
    public void StoredLevels_LoadOnlyForSelfSliders()
    {
        Assert.True(AssessmentService.LoadsStoredLevels(SelfAssessmentCatalog.Code));
        Assert.True(AssessmentService.LoadsStoredLevels("SELF-SLIDERS"));
        Assert.False(AssessmentService.LoadsStoredLevels(ManagerAssessmentSeed.Code));
        Assert.False(AssessmentService.LoadsStoredLevels("big-five-short"));
        Assert.False(AssessmentService.LoadsStoredLevels("disc-short"));
        Assert.False(AssessmentService.LoadsStoredLevels(null));
        Assert.False(AssessmentService.LoadsStoredLevels(" "));
    }

    [Fact]
    public void OtherAssessments_KeepClosedRoundedBands()
    {
        var manager = AssessmentService.ToEntity(ManagerAssessmentSeed.Create(), "آزمون");
        Assert.Equal(LevelComparisonBasis.RoundedScore, manager.LevelComparisonBasis);
        Assert.Contains(manager.Levels, item => item.MaxScore == 49.99 && item.Label == "نیاز به توسعه");
        Assert.All(manager.Levels, item =>
        {
            Assert.True(item.MinInclusive);
            Assert.True(item.MaxInclusive);
        });

        foreach (var definition in PersonalityAssessmentCatalog.All())
        {
            var entity = AssessmentService.ToEntity(definition, "آزمون");
            Assert.Equal(LevelComparisonBasis.RoundedScore, entity.LevelComparisonBasis);
            Assert.Contains(entity.Levels, item => item.MaxScore == 39.99);
            Assert.All(entity.Levels, item =>
            {
                Assert.True(item.MinInclusive);
                Assert.True(item.MaxInclusive);
            });
        }
    }

    private static string ExpectedBand(double value)
    {
        if (value < 25) return "نیازمند بهبود فوری";
        if (value < 50) return "نیاز به توسعه";
        if (value < 75) return "قابل قبول";
        return "قوی";
    }

    private static void AssertContract(IEnumerable<AssessmentLevel> levels)
    {
        var ordered = levels.OrderBy(item => item.MinScore).ToList();
        Assert.Equal(
            new[] { "نیازمند بهبود فوری", "نیاز به توسعه", "قابل قبول", "قوی" },
            ordered.Select(item => item.Label).ToArray());
        Assert.Equal(new[] { "#EF4444", "#FB7185", "#FBBF24", "#34D399" }, ordered.Select(item => item.ColorHex).ToArray());
        Assert.Equal(new[] { 0d, 25d, 50d, 75d }, ordered.Select(item => item.MinScore).ToArray());
        Assert.Equal(new[] { 25d, 50d, 75d, 100d }, ordered.Select(item => item.MaxScore).ToArray());
        Assert.All(ordered, item => Assert.True(item.MinInclusive));
        Assert.False(ordered[0].MaxInclusive);
        Assert.False(ordered[1].MaxInclusive);
        Assert.False(ordered[2].MaxInclusive);
        Assert.True(ordered[3].MaxInclusive);
    }

    private static Assessment SelfDefinition()
        => AssessmentService.ToEntity(SelfAssessmentCatalog.Create(), "آزمون");

    private static List<AnswerSave> Flat(double value)
        => Enumerable.Range(1, 10).Select(index => new AnswerSave
        {
            QuestionCode = "s" + index,
            NumericValue = value,
            Score = 999
        }).ToList();

    private static SelfAssessmentScores All(byte value) => new()
    {
        Discipline = value,
        Speed = value,
        Effort = value,
        Negotiation = value,
        Patience = value,
        Creativity = value,
        Punctuality = value,
        Teamwork = value,
        Accuracy = value,
        Planning = value
    };

    private static Assessment ClosedSplit() => new()
    {
        Title = "مرز گرد",
        ScoringMode = "weightedSum",
        NormalizeTo100 = true,
        Levels =
        {
            new AssessmentLevel { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
            new AssessmentLevel { MinScore = 50, MaxScore = 100, Label = "قوی" }
        },
        Questions = { Scale("s", 0, 100) }
    };

    private static AssessmentQuestion Scale(string code, int min, int max) => new()
    {
        Code = code,
        QuestionType = "Scale",
        IsRequired = true,
        CountsTowardTotal = true,
        Weight = 1,
        MinValue = min,
        MaxValue = max
    };
}
