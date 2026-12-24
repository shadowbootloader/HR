using HR.Data;
using HR.Data.Entities;
using HR.Services.Auth;

namespace HR.Services.Assessments
{
    /// <summary>
    /// Appends one <see cref="EvaluationCycleEvent"/> on the caller's context.
    /// The caller saves the cycle change and the event together. Reason stays null until a later package supplies one.
    /// </summary>
    public static class EvaluationCycleEventWriter
    {
        public const int ActorMaxLength = 100;
        public const int StatusMaxLength = 20;
        public const int ReasonMaxLength = 1000;

        public static EvaluationCycleEvent Append(
            PersonnelDbContext db,
            Guid evaluationCycleId,
            string? fromStatus,
            string toStatus,
            string? reason = null)
        {
            ArgumentNullException.ThrowIfNull(db);
            if (evaluationCycleId == Guid.Empty)
                throw new ArgumentException("Evaluation cycle id is required.", nameof(evaluationCycleId));

            var entity = new EvaluationCycleEvent
            {
                Id = Guid.NewGuid(),
                EvaluationCycleId = evaluationCycleId,
                FromStatus = Cut(fromStatus, StatusMaxLength),
                ToStatus = Cut(toStatus, StatusMaxLength) ?? string.Empty,
                Reason = Cut(reason, ReasonMaxLength),
                Actor = CutActor(AuthSession.ActorName),
                OccurredAt = DateTime.UtcNow
            };
            db.EvaluationCycleEvents.Add(entity);
            return entity;
        }

        public static string? CutActor(string? actor) => Cut(actor, ActorMaxLength);

        internal static string? Cut(string? value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
                return null;

            var trimmed = value.Trim();
            if (trimmed.Length <= maxLength)
                return trimmed;

            var cut = trimmed[..maxLength];
            if (cut.Length > 0 && char.IsHighSurrogate(cut[^1]))
                cut = cut[..^1];
            return cut.Length == 0 ? null : cut;
        }
    }
}
