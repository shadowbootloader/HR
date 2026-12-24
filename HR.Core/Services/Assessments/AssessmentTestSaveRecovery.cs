using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// وضعیت ذخیره صفحه آزمون: پاسخ‌ها و زمینه ثبت می‌مانند، و پس از رد ارزیاب انتخاب تازه لازم است.
    /// </summary>
    public sealed class AssessmentTestSaveRecovery
    {
        public const string RetryOptionsLoadLabel = "بارگذاری دوباره فهرست";
        public const string StoredResultLabel = "نتیجه ثبت‌شده";

        private List<RecordingAssessorOption> _options = new();

        private AssessmentTestSaveRecovery(
            Guid attemptId,
            Guid employeeId,
            Guid? signedInEmployeeId,
            IReadOnlyList<string> roles,
            string evaluationType,
            Guid? evaluationCycleId,
            Guid? originalEvaluatorEmployeeId)
        {
            AttemptId = attemptId;
            EmployeeId = employeeId;
            SignedInEmployeeId = signedInEmployeeId;
            EvaluationType = EvaluationTypes.Normalize(evaluationType);
            EvaluationCycleId = evaluationCycleId;
            OriginalEvaluatorEmployeeId = originalEvaluatorEmployeeId;
            PickerApplies = AssessmentAssessorPicker.ShouldShow(
                roles, employeeId, signedInEmployeeId, EvaluationType);
        }

        public Guid AttemptId { get; }
        public Guid EmployeeId { get; }
        public Guid? SignedInEmployeeId { get; }
        public string EvaluationType { get; }
        public Guid? EvaluationCycleId { get; }
        public Guid? OriginalEvaluatorEmployeeId { get; }
        public DateTime StartedAt { get; private set; }
        public bool PickerApplies { get; }
        public bool PickerVisible { get; private set; }
        public bool ChoiceMade { get; private set; }
        public bool ChoseNoAssessor { get; private set; }
        public Guid? ChosenAssessorId { get; private set; }
        public bool Saving { get; private set; }
        public bool OptionsLoading { get; private set; }
        public bool Saved { get; private set; }
        public StoredAttemptResult? StoredResult { get; private set; }
        public int OptionsLoadGeneration { get; private set; }
        public string? OptionsLoadError { get; private set; }
        public string SearchTerm { get; private set; } = string.Empty;
        public IReadOnlyList<RecordingAssessorOption> Options => _options;

        public bool CanSave => !Saving && !OptionsLoading && !Saved;
        public bool CanLeavePage => !Saving;
        public bool CanRetryOptionsLoad => PickerVisible && !OptionsLoading && !Saved;

        public IReadOnlyList<RecordingAssessorOption> VisibleOptions
            => AssessmentAssessorPicker.FilterVisibleOptions(
                _options, SearchTerm, ChoiceMade, ChoseNoAssessor, ChosenAssessorId);

        public RecordingAssessorOption? CurrentChoice
            => AssessmentAssessorPicker.CurrentChoice(
                VisibleOptions, ChoiceMade, ChoseNoAssessor, ChosenAssessorId);

        public static AssessmentTestSaveRecovery Start(
            Guid employeeId,
            Guid? signedInEmployeeId,
            IEnumerable<string>? roles,
            string? evaluationType,
            Guid? evaluationCycleId,
            Guid? originalEvaluatorEmployeeId,
            DateTime startedAt,
            Guid? attemptId = null)
        {
            var recovery = new AssessmentTestSaveRecovery(
                AssessmentAttemptPersistence.NormalizeAttemptId(attemptId) ?? Guid.NewGuid(),
                employeeId,
                signedInEmployeeId,
                (roles ?? Array.Empty<string>()).ToList(),
                evaluationType ?? EvaluationTypes.Self,
                evaluationCycleId,
                originalEvaluatorEmployeeId);
            recovery.CaptureStartedAt(startedAt);
            return recovery;
        }

        public void CaptureStartedAt(DateTime startedAt)
        {
            if (StartedAt != default)
                return;
            StartedAt = startedAt == default ? DateTime.Now : startedAt;
        }

        public Guid? EvaluatorForSave()
        {
            if (!PickerVisible)
                return OriginalEvaluatorEmployeeId;
            if (!ChoiceMade)
                return null;
            return ChoseNoAssessor ? null : ChosenAssessorId;
        }

        public string? ChoiceRefusal()
            => AssessmentAssessorPicker.StartRefusal(PickerVisible, ChoiceMade);

        public string? NoticeBeforeSave()
            => AssessmentAssessorPicker.NoticeForChoice(PickerVisible, ChoseNoAssessor, null);

        public bool TryBeginSave()
        {
            if (!CanSave)
                return false;
            Saving = true;
            return true;
        }

        public void MarkSaved()
        {
            Saved = true;
            Saving = true;
            OptionsLoading = false;
            PickerVisible = false;
        }

        public void RememberStoredResult(StoredAttemptResult? stored)
            => StoredResult = stored;

        public void MarkAlreadySaved(AttemptAlreadySavedException exception)
        {
            ArgumentNullException.ThrowIfNull(exception);
            StoredResult = exception.ToStoredResult();
            MarkSaved();
        }

        public string FormatStoredResultDialog(string message)
        {
            var stored = StoredResult;
            var score = stored?.TotalScore is double value ? value.ToString("0.#") : "—";
            var submitted = stored?.SubmittedAt is DateTime when ? when.ToString("yyyy/MM/dd HH:mm") : "—";
            return message
                + Environment.NewLine + Environment.NewLine
                + StoredResultLabel
                + Environment.NewLine
                + (stored?.Summary ?? string.Empty)
                + Environment.NewLine + Environment.NewLine
                + "امتیاز کل: " + score
                + Environment.NewLine
                + "سطح: " + (stored?.LevelLabel ?? "—")
                + Environment.NewLine
                + "تاریخ ثبت: " + submitted;
        }

        public void EndSaveFailed()
        {
            if (Saved)
                return;
            Saving = false;
        }

        public bool OpenPickerAfterRefusal(string? serviceMessage)
        {
            if (Saved || !PickerApplies)
                return false;
            if (!AssessmentAssessorPicker.IsChosenAssessorRefusal(serviceMessage))
                return false;

            PickerVisible = true;
            ClearChoice();
            return true;
        }

        public string DisplayMessageForRefusal(string serviceMessage)
            => AssessmentAssessorPicker.MessageForChosenAssessorRefusal(PickerApplies, serviceMessage);

        public int BeginOptionsLoad()
        {
            OptionsLoading = true;
            OptionsLoadError = null;
            return ++OptionsLoadGeneration;
        }

        public bool ShouldApplyOptionsLoad(int loadGeneration)
            => AssessmentAssessorPicker.ShouldApplyOptionsLoad(
                loadGeneration,
                OptionsLoadGeneration,
                EmployeeId,
                EmployeeId,
                EvaluationType,
                EvaluationType);

        public void ApplyOptions(int loadGeneration, IReadOnlyList<RecordingAssessorOption> options)
        {
            ArgumentNullException.ThrowIfNull(options);
            if (!ShouldApplyOptionsLoad(loadGeneration))
                return;

            OptionsLoading = false;
            OptionsLoadError = null;
            _options = options.ToList();
            if (ChoiceMade
                && !AssessmentAssessorPicker.ChoiceStillValid(ChosenAssessorId, ChoseNoAssessor, _options))
            {
                ClearChoice();
            }
        }

        public void FailOptionsLoad(int loadGeneration, string error)
        {
            if (!ShouldApplyOptionsLoad(loadGeneration))
                return;

            OptionsLoading = false;
            OptionsLoadError = error;
            _options = new();
            ClearChoice();
        }

        public void SetSearchTerm(string? term)
            => SearchTerm = term?.Trim() ?? string.Empty;

        public void Choose(RecordingAssessorOption option)
        {
            ArgumentNullException.ThrowIfNull(option);
            if (!PickerVisible || Saved)
                return;

            ChoiceMade = true;
            ChoseNoAssessor = option.IsNoAssessor;
            ChosenAssessorId = option.IsNoAssessor ? null : option.EmployeeId;
        }

        public void ClearChoice()
        {
            ChoiceMade = false;
            ChoseNoAssessor = false;
            ChosenAssessorId = null;
        }
    }
}
