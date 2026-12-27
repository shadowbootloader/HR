using System.Text.Json;
using System.Text.Json.Serialization;
using HR.Data.Entities;

namespace HR.Services.Assessments
{
    internal static class EvaluationAggregationBreakdown
    {
        public const int CurrentVersion = 1;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false
        };

        public static string Write(EvaluationAggregationBreakdownDocument document)
            => JsonSerializer.Serialize(document, JsonOptions);

        public static EvaluationAggregationBreakdownDocument? Read(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return null;
            try
            {
                var document = JsonSerializer.Deserialize<EvaluationAggregationBreakdownDocument>(json, JsonOptions);
                if (document == null)
                    return null;
                document.Sources ??= new List<EvaluationAggregationBreakdownSource>();
                document.Components ??= new List<EvaluationAggregationBreakdownComponent>();
                document.WarningCodes ??= new List<string>();
                document.OpenAppealAttemptIds ??= new List<Guid>();
                document.EffectiveWeights ??= new Dictionary<string, decimal>(StringComparer.Ordinal);
                return document;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        public static bool HasPublishTime(string? json)
        {
            var document = Read(json);
            return document?.PublishedAt != null;
        }

        public static EvaluationAggregationBreakdownDocument FromCalculation(
            AggregationPolicyVersionRecord policy,
            EvaluationAggregationResult result,
            IReadOnlyList<Guid> openAppealAttemptIds)
        {
            return new EvaluationAggregationBreakdownDocument
            {
                Version = CurrentVersion,
                PolicyVersionId = policy.VersionId,
                Policy = new EvaluationAggregationBreakdownPolicy
                {
                    Code = policy.Code,
                    VersionNumber = policy.VersionNumber,
                    MinPeerCount = policy.MinPeerCount,
                    MinCoveragePercent = policy.MinCoveragePercent,
                    MissingSourcePolicy = policy.MissingSourcePolicy,
                    LateResponsePolicy = policy.LateResponsePolicy,
                    DisagreementThreshold = policy.DisagreementThreshold,
                    Sources = policy.Sources
                        .OrderBy(item => SourceOrder(item.EvaluationType))
                        .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                        .Select(item => new EvaluationAggregationBreakdownWeight
                        {
                            EvaluationType = item.EvaluationType,
                            WeightPercent = item.WeightPercent
                        })
                        .ToList()
                },
                EffectiveWeights = result.EffectiveWeights
                    .OrderBy(item => SourceOrder(item.Key))
                    .ThenBy(item => item.Key, StringComparer.Ordinal)
                    .ToDictionary(item => item.Key, item => item.Value, StringComparer.Ordinal),
                Sources = result.Sources
                    .OrderBy(item => SourceOrder(item.EvaluationType))
                    .ThenBy(item => item.EvaluationType, StringComparer.Ordinal)
                    .Select(item => new EvaluationAggregationBreakdownSource
                    {
                        EvaluationType = item.EvaluationType,
                        Score = item.Score,
                        ValidResponseCount = item.ValidResponseCount,
                        ExpectedResponseCount = item.ExpectedResponseCount,
                        CoveragePercent = item.CoveragePercent,
                        Missing = item.Missing,
                        MissingReasonCodes = item.MissingReasonCodes.ToList()
                    })
                    .ToList(),
                Components = result.Components
                    .OrderBy(item => SourceOrder(item.EvaluationType))
                    .ThenBy(item => item.AttemptId)
                    .Select(item => new EvaluationAggregationBreakdownComponent
                    {
                        AttemptId = item.AttemptId,
                        EvaluationType = item.EvaluationType,
                        Score = item.RawScore,
                        Weight = item.WeightApplied,
                        Included = item.Included,
                        ReasonCode = item.ExcludeReasonCode
                    })
                    .ToList(),
                HasDisagreement = result.HasDisagreement,
                DistinctValidPeerAssessorCount = result.DistinctValidPeerAssessorCount,
                OpenAppealAttemptIds = openAppealAttemptIds.OrderBy(item => item).ToList(),
                WarningCodes = result.WarningCodes.ToList(),
                TotalScore = result.TotalScore
            };
        }

        public static bool SameResult(
            EvaluationAggregationBreakdownDocument stored,
            EvaluationAggregationResult fresh)
        {
            if (stored.TotalScore != fresh.TotalScore)
                return false;
            if (stored.HasDisagreement != fresh.HasDisagreement)
                return false;
            if (stored.DistinctValidPeerAssessorCount != fresh.DistinctValidPeerAssessorCount)
                return false;

            var storedSources = stored.Sources ?? new List<EvaluationAggregationBreakdownSource>();
            if (storedSources.Count != fresh.Sources.Count)
                return false;
            foreach (var source in fresh.Sources)
            {
                var match = storedSources.FirstOrDefault(item => item.EvaluationType == source.EvaluationType);
                if (match == null
                    || match.Score != source.Score
                    || match.ValidResponseCount != source.ValidResponseCount
                    || match.ExpectedResponseCount != source.ExpectedResponseCount
                    || match.CoveragePercent != source.CoveragePercent
                    || match.Missing != source.Missing)
                {
                    return false;
                }
            }

            var storedComponents = (stored.Components ?? new List<EvaluationAggregationBreakdownComponent>())
                .OrderBy(item => item.AttemptId)
                .ToList();
            var freshComponents = fresh.Components.OrderBy(item => item.AttemptId).ToList();
            if (storedComponents.Count != freshComponents.Count)
                return false;
            for (var i = 0; i < storedComponents.Count; i++)
            {
                var left = storedComponents[i];
                var right = freshComponents[i];
                if (left.AttemptId != right.AttemptId
                    || left.EvaluationType != right.EvaluationType
                    || left.Score != right.RawScore
                    || left.Weight != right.WeightApplied
                    || left.Included != right.Included
                    || left.ReasonCode != right.ExcludeReasonCode)
                {
                    return false;
                }
            }

            return true;
        }

        public static bool SameAppeals(
            EvaluationAggregationBreakdownDocument stored,
            IReadOnlyList<Guid> openAppealAttemptIds)
        {
            var storedAppeals = (stored.OpenAppealAttemptIds ?? new List<Guid>()).OrderBy(item => item).ToList();
            var freshAppeals = openAppealAttemptIds.OrderBy(item => item).ToList();
            return storedAppeals.SequenceEqual(freshAppeals);
        }

        private static int SourceOrder(string? evaluationType)
        {
            if (string.IsNullOrEmpty(evaluationType))
                return EvaluationTypes.All.Length + 1;
            for (var i = 0; i < EvaluationTypes.All.Length; i++)
            {
                if (string.Equals(EvaluationTypes.All[i], evaluationType, StringComparison.OrdinalIgnoreCase))
                    return i;
            }

            return EvaluationTypes.All.Length;
        }
    }

    internal sealed class EvaluationAggregationBreakdownDocument
    {
        public int Version { get; set; }
        public Guid PolicyVersionId { get; set; }
        public EvaluationAggregationBreakdownPolicy? Policy { get; set; }
        public Dictionary<string, decimal> EffectiveWeights { get; set; } = new(StringComparer.Ordinal);
        public List<EvaluationAggregationBreakdownSource> Sources { get; set; } = new();
        public List<EvaluationAggregationBreakdownComponent> Components { get; set; } = new();
        public bool HasDisagreement { get; set; }
        public int DistinctValidPeerAssessorCount { get; set; }
        public List<Guid> OpenAppealAttemptIds { get; set; } = new();
        public List<string> WarningCodes { get; set; } = new();
        public decimal? TotalScore { get; set; }
        public string? PublishedBy { get; set; }
        public DateTime? PublishedAt { get; set; }
        public string? ExcludedReason { get; set; }
        public string? CorrectionKind { get; set; }
        public int? CorrectionAppealId { get; set; }
        public Guid? PreviousAggregateId { get; set; }
        public decimal? PreviousScore { get; set; }
        public decimal? AdjustedScore { get; set; }
        public string? CorrectionReason { get; set; }
        public string? CorrectionApprovedBy { get; set; }
        public string? CorrectionBy { get; set; }
        public DateTime? CorrectionAtUtc { get; set; }
    }

    internal sealed class EvaluationAggregationBreakdownPolicy
    {
        public string Code { get; set; } = string.Empty;
        public int VersionNumber { get; set; }
        public int MinPeerCount { get; set; }
        public decimal MinCoveragePercent { get; set; }
        public string MissingSourcePolicy { get; set; } = string.Empty;
        public string LateResponsePolicy { get; set; } = string.Empty;
        public decimal? DisagreementThreshold { get; set; }
        public List<EvaluationAggregationBreakdownWeight> Sources { get; set; } = new();
    }

    internal sealed class EvaluationAggregationBreakdownWeight
    {
        public string EvaluationType { get; set; } = string.Empty;
        public decimal WeightPercent { get; set; }
    }

    internal sealed class EvaluationAggregationBreakdownSource
    {
        public string EvaluationType { get; set; } = string.Empty;
        public decimal? Score { get; set; }
        public int ValidResponseCount { get; set; }
        public int ExpectedResponseCount { get; set; }
        public decimal CoveragePercent { get; set; }
        public bool Missing { get; set; }
        public List<string> MissingReasonCodes { get; set; } = new();
    }

    internal sealed class EvaluationAggregationBreakdownComponent
    {
        public Guid AttemptId { get; set; }
        public string EvaluationType { get; set; } = string.Empty;
        public decimal? Score { get; set; }
        public decimal? Weight { get; set; }
        public bool Included { get; set; }
        public string? ReasonCode { get; set; }
    }
}
