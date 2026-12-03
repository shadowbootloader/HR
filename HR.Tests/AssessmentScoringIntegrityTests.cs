using HR.Data.Entities;
using HR.Services.Assessments;

namespace HR.Tests;

public class AssessmentScoringIntegrityTests
{
    [Fact]
    public void ValidScale_IgnoresClientTotal_AndUsesDefinition()
    {
        var assessment = ScaleAssessment();
        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 10, Score = 1 }
        });

        Assert.Equal(100, scored.TotalScore);
        Assert.Equal("قوی", scored.LevelLabel);
        Assert.Equal(100, scored.Answers.Single().Score);
        Assert.Contains("100", scored.Summary);
    }

    [Fact]
    public void TamperedTotal_IsNotAnInput()
    {
        var assessment = ScaleAssessment();
        var honest = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "s", NumericValue = 0, Score = 100 }
        });

        Assert.Equal(0, honest.TotalScore);
        Assert.Equal("نیاز به توسعه", honest.LevelLabel);
        Assert.Equal(0, honest.Answers.Single().Score);
    }

    [Fact]
    public void UnknownQuestion_IsRejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            AssessmentAttemptScorer.Score(ScaleAssessment(), new[]
            {
                new AnswerSave { QuestionCode = "other", NumericValue = 10 }
            }));
        Assert.Contains("جزو این آزمون نیست", error.Message);
    }

    [Fact]
    public void OptionFromAnotherQuestion_IsRejected()
    {
        var assessment = ChoiceAssessment();
        var error = Assert.Throws<InvalidOperationException>(() =>
            AssessmentAttemptScorer.Score(assessment, new[]
            {
                new AnswerSave { QuestionCode = "one", OptionCode = "foreign" }
            }));
        Assert.Contains("متعلق به سؤال", error.Message);
    }

    [Fact]
    public void DuplicateAnswer_IsRejected()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            AssessmentAttemptScorer.Score(ScaleAssessment(), new[]
            {
                new AnswerSave { QuestionCode = "s", NumericValue = 1 },
                new AnswerSave { QuestionCode = "S", NumericValue = 10 }
            }));
        Assert.Contains("تکراری", error.Message);
    }

    [Fact]
    public void MissingRequiredAnswer_IsRejected_AndDoesNotScoreTheRest()
    {
        var assessment = ScaleAssessment();
        assessment.Questions.Add(new AssessmentQuestion
        {
            Code = "other",
            QuestionType = "Scale",
            IsRequired = true,
            CountsTowardTotal = true,
            Weight = 1,
            MinValue = 0,
            MaxValue = 10
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            AssessmentAttemptScorer.Score(assessment, new[]
            {
                new AnswerSave { QuestionCode = "s", NumericValue = 10 }
            }));
        Assert.Contains("الزامی", error.Message);
    }

    [Fact]
    public void InvalidRequest_DoesNotProduceAStorableAttempt()
    {
        Assert.Throws<InvalidOperationException>(() =>
            AssessmentAttemptScorer.Score(ScaleAssessment(), null));
    }

    [Fact]
    public void DimensionWeighted_UsesStoredDimensionWeights()
    {
        var assessment = new Assessment
        {
            Title = "ترکیبی",
            ScoringMode = "dimensionWeighted",
            NormalizeTo100 = true,
            Dimensions =
            {
                new AssessmentDimension { Key = "a", Title = "الف", Weight = 1 },
                new AssessmentDimension { Key = "b", Title = "ب", Weight = 1 }
            },
            Levels =
            {
                new AssessmentLevel { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
                new AssessmentLevel { MinScore = 50, MaxScore = 100, Label = "قوی" }
            },
            Questions =
            {
                Scale("a1", "a", 0, 10),
                Scale("b1", "b", 0, 10)
            }
        };

        var scored = AssessmentAttemptScorer.Score(assessment, new[]
        {
            new AnswerSave { QuestionCode = "a1", NumericValue = 10, Score = 0 },
            new AnswerSave { QuestionCode = "b1", NumericValue = 0, Score = 100 }
        });

        Assert.Equal(50, scored.TotalScore);
        Assert.Contains("الف 100", scored.Summary);
        Assert.Contains("ب 0", scored.Summary);
    }

    private static Assessment ScaleAssessment() => new()
    {
        Title = "مقیاس",
        ScoringMode = "weightedSum",
        NormalizeTo100 = true,
        Levels =
        {
            new AssessmentLevel { MinScore = 0, MaxScore = 49.99, Label = "نیاز به توسعه" },
            new AssessmentLevel { MinScore = 50, MaxScore = 74.99, Label = "قابل قبول" },
            new AssessmentLevel { MinScore = 75, MaxScore = 100, Label = "قوی" }
        },
        Questions = { Scale("s", null, 0, 10) }
    };

    private static Assessment ChoiceAssessment()
    {
        var one = new AssessmentQuestion
        {
            Code = "one",
            QuestionType = "SingleChoice",
            IsRequired = true,
            CountsTowardTotal = true,
            Weight = 1,
            Options =
            {
                new AssessmentOption { Code = "local", Score = 1, SortOrder = 1 }
            }
        };
        var other = new AssessmentQuestion
        {
            Code = "two",
            QuestionType = "SingleChoice",
            IsRequired = false,
            CountsTowardTotal = false,
            Weight = 1,
            Options =
            {
                new AssessmentOption { Code = "foreign", Score = 9, SortOrder = 1 }
            }
        };
        return new Assessment
        {
            Title = "گزینه",
            ScoringMode = "weightedSum",
            NormalizeTo100 = true,
            Questions = { one, other }
        };
    }

    private static AssessmentQuestion Scale(string code, string? dimension, int min, int max) => new()
    {
        Code = code,
        QuestionType = "Scale",
        IsRequired = true,
        CountsTowardTotal = true,
        Weight = 1,
        DimensionKey = dimension,
        MinValue = min,
        MaxValue = max
    };
}
