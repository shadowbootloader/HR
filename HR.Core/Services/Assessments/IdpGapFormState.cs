using HR.Data.Entities;

namespace HR.Services.Assessments
{
    /// <summary>
    /// وضعیت فرم اقدام از شکاف، بدون وابستگی به WPF.
    /// </summary>
    public sealed class IdpGapFormState
    {
        public const string DefaultCurrentLevel = "2";
        public const string DefaultTargetLevel = "4";
        public const string EmployeeMismatchMessage = "شکاف بارگذاری‌شده متعلق به کارمند انتخاب‌شده نیست.";
        public const string PlanSavedActionNotSavedMessage = "برنامه ذخیره شد و اقدام ذخیره نشد.";

        public Guid FormEmployeeId { get; private set; }
        public Guid? GapsEmployeeId { get; private set; }
        public Guid? SelectedCompetencyId { get; private set; }
        public string? PrefillDescription { get; private set; }
        public string ActionText { get; set; } = string.Empty;
        public string CurrentLevelText { get; set; } = DefaultCurrentLevel;
        public string TargetLevelText { get; set; } = DefaultTargetLevel;
        public int? EditingPlanId { get; private set; }
        public int LoadGeneration { get; private set; }
        public int FormSession { get; private set; }
        public int AccessEpoch { get; private set; }
        public bool PendingDuplicateConfirmation { get; private set; }
        public IReadOnlyList<EmployeeCompetencyGapRow> Gaps { get; private set; } = Array.Empty<EmployeeCompetencyGapRow>();
        public bool EmployeeLocked { get; private set; }
        public string FormTitle { get; private set; } = "برنامه توسعه فردی جدید";
        public string SaveButtonText { get; private set; } = "ثبت برنامه";

        public bool HasGapPick => SelectedCompetencyId.HasValue;

        public void Reset()
        {
            FormEmployeeId = Guid.Empty;
            EditingPlanId = null;
            EmployeeLocked = false;
            FormTitle = "برنامه توسعه فردی جدید";
            SaveButtonText = "ثبت برنامه";
            ActionText = string.Empty;
            RestoreDefaultLevels();
            ClearGapSession(clearPrefillText: true);
            LoadGeneration++;
            FormSession++;
            PendingDuplicateConfirmation = false;
        }

        public int CaptureSession() => FormSession;

        public bool IsCurrentSession(int session) => session == FormSession;

        public void BeginDuplicateConfirmation() => PendingDuplicateConfirmation = true;

        public void EndDuplicateConfirmation() => PendingDuplicateConfirmation = false;

        public void NoteAccessLost()
        {
            AccessEpoch++;
            Reset();
        }

        public IdpSaveContinuation ClassifyContinuation(int formSession, int accessEpoch)
        {
            if (accessEpoch != AccessEpoch)
                return IdpSaveContinuation.AccessLost;
            if (formSession != FormSession)
                return IdpSaveContinuation.UserMovedOn;
            return IdpSaveContinuation.Current;
        }

        public static IdpMovedOnNotice MovedOnSaveNotice(
            bool created,
            bool planSaved,
            bool actionTyped,
            bool actionSaved,
            string targetRole,
            string? error)
        {
            if (!planSaved)
                return new IdpMovedOnNotice(false, "ذخیره برنامه", error ?? string.Empty);

            if (actionTyped && !actionSaved)
            {
                var detail = string.IsNullOrWhiteSpace(error)
                    ? PlanSavedActionNotSavedMessage + " " + targetRole
                    : PlanSavedActionNotSavedMessage + " " + targetRole + " " + error;
                return new IdpMovedOnNotice(false, "اقدام ذخیره نشد", detail);
            }

            return new IdpMovedOnNotice(
                true,
                created ? "برنامه ثبت شد" : "برنامه به‌روز شد",
                targetRole);
        }

        public static IdpMovedOnNotice MovedOnActivateNotice(bool succeeded, string? error)
            => succeeded
                ? new IdpMovedOnNotice(true, "فعال شد", "برنامه توسعه فردی فعال شد.")
                : new IdpMovedOnNotice(false, "فعال‌سازی برنامه", error ?? string.Empty);

        public static bool ShouldClearFormOnReloadError(bool unauthorizedAccess)
            => unauthorizedAccess;

        public bool ShouldApplyGapLoadError(int generation)
            => generation == LoadGeneration;

        public void SetFormEmployee(Guid employeeId)
        {
            FormEmployeeId = employeeId;
        }

        public void EmployeeChanged(Guid employeeId)
        {
            if (EmployeeLocked)
                return;
            if (FormEmployeeId == employeeId)
                return;

            FormEmployeeId = employeeId;
            ClearGapSession(clearPrefillText: true);
            LoadGeneration++;
        }

        public int BeginGapLoad(Guid employeeId, int? planId)
        {
            FormEmployeeId = employeeId;
            EditingPlanId = planId;
            return ++LoadGeneration;
        }

        public bool TryApplyGapLoad(
            int generation,
            Guid employeeId,
            int? planId,
            IReadOnlyList<EmployeeCompetencyGapRow> gaps)
        {
            if (generation != LoadGeneration)
                return false;
            if (FormEmployeeId != employeeId)
                return false;
            if (EditingPlanId != planId)
                return false;

            Gaps = gaps ?? Array.Empty<EmployeeCompetencyGapRow>();
            GapsEmployeeId = employeeId;

            if (SelectedCompetencyId is Guid selected)
            {
                var still = Gaps.FirstOrDefault(item => item.CompetencyId == selected);
                if (still != null)
                {
                    if (string.Equals(ActionText, PrefillDescription, StringComparison.Ordinal))
                    {
                        PrefillDescription = CareerDevelopmentWorkspaceService.BuildGapActionDescription(still);
                        ActionText = PrefillDescription;
                    }

                    return true;
                }

                ClearPick();
            }

            return true;
        }

        public void Pick(EmployeeCompetencyGapRow gap)
        {
            ArgumentNullException.ThrowIfNull(gap);
            SelectedCompetencyId = gap.CompetencyId;
            PrefillDescription = CareerDevelopmentWorkspaceService.BuildGapActionDescription(gap);
            ActionText = PrefillDescription;
            CurrentLevelText = string.Empty;
            TargetLevelText = string.Empty;
        }

        public void ClearPick()
        {
            var uneditedPrefill = SelectedCompetencyId.HasValue
                && string.Equals(ActionText, PrefillDescription, StringComparison.Ordinal);
            SelectedCompetencyId = null;
            if (uneditedPrefill)
                ActionText = string.Empty;
            PrefillDescription = null;
            RestoreDefaultLevels();
        }

        public void BeginEditPlan(int planId, Guid employeeId)
        {
            var gapOriginated = SelectedCompetencyId.HasValue
                || (!string.IsNullOrEmpty(PrefillDescription)
                    && string.Equals(ActionText, PrefillDescription, StringComparison.Ordinal));
            EditingPlanId = planId;
            FormEmployeeId = employeeId;
            EmployeeLocked = true;
            FormTitle = "ویرایش برنامه توسعه فردی";
            SaveButtonText = "ذخیره تغییرات";
            ClearGapSession(clearPrefillText: gapOriginated);
            LoadGeneration++;
            FormSession++;
            PendingDuplicateConfirmation = false;
        }

        public void AfterPlanCreated(int planId, Guid employeeId)
        {
            EditingPlanId = planId;
            FormEmployeeId = employeeId;
            EmployeeLocked = true;
            FormTitle = "ویرایش برنامه توسعه فردی";
            SaveButtonText = "ذخیره تغییرات";
        }

        public string? ValidateGapSave(Guid selectedEmployeeId)
        {
            if (!SelectedCompetencyId.HasValue)
                return null;
            if (!GapsEmployeeId.HasValue || GapsEmployeeId.Value == Guid.Empty)
                return EmployeeMismatchMessage;
            if (GapsEmployeeId.Value != selectedEmployeeId || GapsEmployeeId.Value != FormEmployeeId)
                return EmployeeMismatchMessage;
            return null;
        }

        public Guid EmployeeIdForGapSave()
            => GapsEmployeeId ?? Guid.Empty;

        public bool ShouldSaveFromGap
            => SelectedCompetencyId.HasValue && !string.IsNullOrWhiteSpace(ActionText);

        public static string SaveFailureMessage(
            bool planSavedThisClick,
            bool actionSaveAttempted,
            bool actionSaved,
            string error)
        {
            if (planSavedThisClick && actionSaveAttempted && !actionSaved)
                return PlanSavedActionNotSavedMessage + " " + error;
            return error;
        }

        public bool TryFinishGapLoad(
            int generation,
            Guid employeeId,
            int? planId,
            IReadOnlyList<EmployeeCompetencyGapRow> gaps,
            string? actionText,
            string? currentLevelText,
            string? targetLevelText)
        {
            if (generation != LoadGeneration)
                return false;
            if (FormEmployeeId != employeeId)
                return false;
            if (EditingPlanId != planId)
                return false;

            ActionText = actionText ?? string.Empty;
            CurrentLevelText = currentLevelText ?? DefaultCurrentLevel;
            TargetLevelText = targetLevelText ?? DefaultTargetLevel;
            return TryApplyGapLoad(generation, employeeId, planId, gaps);
        }

        private void ClearGapSession(bool clearPrefillText)
        {
            Gaps = Array.Empty<EmployeeCompetencyGapRow>();
            GapsEmployeeId = null;
            if (clearPrefillText &&
                (SelectedCompetencyId.HasValue
                 || string.Equals(ActionText, PrefillDescription, StringComparison.Ordinal)))
            {
                ActionText = string.Empty;
                RestoreDefaultLevels();
            }
            else if (SelectedCompetencyId.HasValue)
            {
                RestoreDefaultLevels();
            }

            SelectedCompetencyId = null;
            PrefillDescription = null;
        }

        private void RestoreDefaultLevels()
        {
            CurrentLevelText = DefaultCurrentLevel;
            TargetLevelText = DefaultTargetLevel;
        }
    }

    public enum IdpSaveContinuation
    {
        Current,
        UserMovedOn,
        AccessLost
    }

    public readonly record struct IdpMovedOnNotice(bool Success, string Title, string Message);
}
