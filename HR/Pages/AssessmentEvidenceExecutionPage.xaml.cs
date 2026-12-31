using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class AssessmentEvidenceExecutionPage : Page
    {
        private static readonly CycleLookupOption AllCyclesOption = new()
        {
            Id = Guid.Empty,
            Code = "ALL",
            Title = "همه چرخه‌ها",
            Status = EvaluationCycleStatuses.Active
        };

        private static readonly EmployeeLookupOption AllEmployeesOption = new()
        {
            Id = Guid.Empty,
            FullName = "همه کارکنان"
        };

        private static readonly ProjectLookupOption NoProjectOption = new()
        {
            Id = 0,
            Code = "-",
            Title = "بدون پروژه"
        };

        private static readonly CompetencyLookupOption NoCompetencyOption = new()
        {
            Id = Guid.Empty,
            Code = "-",
            Title = "بدون شایستگی"
        };

        private readonly AssessmentEvidenceExecutionWorkspaceService _workspace;
        private AssessmentEvidenceExecutionSnapshot? _snapshot;
        private List<ExecutionAssignmentRow> _assignmentRows = new();
        private List<EvidenceRowItem> _evidenceRows = new();
        private List<BarrierFactorRowItem> _barrierRows = new();
        private List<DocumentLinkRowItem> _documentLinkRows = new();
        private string _selectedExecStatus = EvidenceExecutionUiLabels.AllFilter;
        private bool _suppressFilters;
        private readonly SearchDebounce _searchDebounce = new();
        private int _reloadVersion;
        private readonly EvidenceReviewClickGuard _reviewGuard = new();

        public AssessmentEvidenceExecutionPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            InitializeComponent();
            _workspace = new AssessmentEvidenceExecutionWorkspaceService(dbContextFactory);
            AssignDueDatePicker.SelectedDate = DateTime.Today.AddDays(14);
            Loaded += async (_, _) =>
            {
                BackButton.Visibility = NavigationService?.CanGoBack == true
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                await ReloadAsync();
            };
        }

        private Task ReloadAsync()
            => ReloadAsync(successMessage: null);

        private async Task ReloadAsync(string? successMessage)
        {
            var version = ++_reloadVersion;
            try
            {
                StatusText.Text = AssessmentEvidenceReloadStatus.AtStart(successMessage);
                var execFilter = BuildExecutionFilter();
                var evFilter = BuildEvidenceFilter();
                var snapshot = await _workspace.LoadSnapshotAsync(execFilter, evFilter);
                if (version != _reloadVersion)
                    return;
                var status = AssessmentEvidenceReloadStatus.AfterLoad(
                    version, _reloadVersion, successMessage, loadError: null);
                if (status is null)
                    return;
                _snapshot = snapshot;
                ApplySnapshot(_snapshot);
                StatusText.Text = status;
            }
            catch (Exception ex)
            {
                if (version != _reloadVersion)
                    return;
                var status = AssessmentEvidenceReloadStatus.AfterLoad(
                    version, _reloadVersion, successMessage, ex.Message);
                if (status is null)
                    return;
                StatusText.Text = status;
            }
        }

        private ExecutionListFilter BuildExecutionFilter()
        {
            var cycle = ExecCycleFilterBox.SelectedItem as CycleLookupOption;
            var allCycles = cycle != null && cycle.Id == Guid.Empty;
            var emp = ExecEmployeeFilterBox.SelectedItem as EmployeeLookupOption;

            return new ExecutionListFilter
            {
                AllCycles = allCycles,
                EvaluationCycleId = cycle != null && cycle.Id != Guid.Empty ? cycle.Id : null,
                EmployeeId = emp != null && emp.Id != Guid.Empty ? emp.Id : null,
                Status = _selectedExecStatus,
                SearchText = ExecSearchBox.Text
            };
        }

        private EvidenceBarrierFilter BuildEvidenceFilter()
        {
            var emp = EvEmployeeFilterBox.SelectedItem as EmployeeLookupOption;
            var statusTag = (EvStatusFilterBox.SelectedItem as ComboBoxItem)?.Tag as string;

            return new EvidenceBarrierFilter
            {
                EmployeeId = emp != null && emp.Id != Guid.Empty ? emp.Id : null,
                EvaluationCycleId = _snapshot?.SelectedCycleId,
                VerificationStatus = statusTag,
                IncludeResolvedBarriers = IncludeResolvedBarriersCheck.IsChecked == true,
                SearchText = EvSearchBox.Text
            };
        }

        private void ApplySnapshot(AssessmentEvidenceExecutionSnapshot snapshot)
        {
            _suppressFilters = true;
            try
            {
                // KPI Cards
                ExecutionTotalText.Text = snapshot.ExecutionMetrics.TotalText;
                ExecutionOpenSubText.Text = $"باز: {snapshot.ExecutionMetrics.OpenText}";
                ExecutionSubmittedText.Text = snapshot.ExecutionMetrics.SubmittedText;
                ExecutionOverdueSubText.Text = $"معوق: {snapshot.ExecutionMetrics.OverdueText}";
                EvidenceTotalText.Text = snapshot.EvidenceMetrics.TotalEvidenceText;
                EvidenceVerifiedSubText.Text = $"تأییدشده: {snapshot.EvidenceMetrics.VerifiedEvidenceText}";
                ExternalBarriersText.Text = snapshot.EvidenceMetrics.ActiveExternalBarriersText;
                DocumentLinksSubText.Text = $"پیوند مستندات: {snapshot.EvidenceMetrics.TotalDocumentLinksText}";

                // Filter dropdowns (preserve selections)
                var cycleFilterItems = new List<CycleLookupOption> { AllCyclesOption };
                cycleFilterItems.AddRange(snapshot.Cycles);
                ExecCycleFilterBox.ItemsSource = cycleFilterItems;
                if (snapshot.SelectedCycleId.HasValue)
                    ExecCycleFilterBox.SelectedItem = cycleFilterItems.FirstOrDefault(c => c.Id == snapshot.SelectedCycleId.Value) ?? AllCyclesOption;
                else
                    ExecCycleFilterBox.SelectedItem = AllCyclesOption;

                var empFilterItems = new List<EmployeeLookupOption> { AllEmployeesOption };
                empFilterItems.AddRange(snapshot.Employees);
                var prevExecEmp = (ExecEmployeeFilterBox.SelectedItem as EmployeeLookupOption)?.Id ?? Guid.Empty;
                var prevEvEmp = (EvEmployeeFilterBox.SelectedItem as EmployeeLookupOption)?.Id ?? Guid.Empty;

                ExecEmployeeFilterBox.ItemsSource = empFilterItems;
                ExecEmployeeFilterBox.SelectedItem = empFilterItems.FirstOrDefault(e => e.Id == prevExecEmp) ?? AllEmployeesOption;

                EvEmployeeFilterBox.ItemsSource = empFilterItems;
                EvEmployeeFilterBox.SelectedItem = empFilterItems.FirstOrDefault(e => e.Id == prevEvEmp) ?? AllEmployeesOption;

                // Form dropdowns
                BindComboPreservingGuid(AssignEmployeeBox, snapshot.Employees, e => e.Id);
                var evidenceEmployees = snapshot.Employees;
                if (!snapshot.CanManage && snapshot.CanAttachOwnEvidence)
                {
                    var ownEmployeeId = HR.Services.Auth.AuthSession.Current?.EmployeeId;
                    evidenceEmployees = ownEmployeeId is Guid ownId
                        ? snapshot.Employees.Where(e => e.Id == ownId).ToList()
                        : Array.Empty<EmployeeLookupOption>();
                }
                BindComboPreservingGuid(EvidenceEmployeeBox, evidenceEmployees, e => e.Id);
                EvidenceEmployeeBox.IsEnabled = snapshot.CanManage
                    || !snapshot.CanAttachOwnEvidence
                    || evidenceEmployees.Count > 0;
                BindComboPreservingGuid(BarrierEmployeeBox, snapshot.Employees, e => e.Id);
                BindComboPreservingGuid(DocEmployeeBox, snapshot.Employees, e => e.Id);
                BindComboPreservingGuid(AssignAssessmentBox, snapshot.Assessments, a => a.Id);

                var assignCycles = new List<CycleLookupOption> { AllCyclesOption };
                assignCycles.AddRange(snapshot.Cycles);
                var prevAssignCycle = (AssignCycleBox.SelectedItem as CycleLookupOption)?.Id ?? snapshot.ActiveCycleId ?? Guid.Empty;
                AssignCycleBox.ItemsSource = assignCycles;
                AssignCycleBox.SelectedItem = assignCycles.FirstOrDefault(c => c.Id == prevAssignCycle) ?? AllCyclesOption;

                var projectItems = new List<ProjectLookupOption> { NoProjectOption };
                projectItems.AddRange(snapshot.Projects);
                var prevProj = (AssignProjectBox.SelectedItem as ProjectLookupOption)?.Id ?? 0;
                AssignProjectBox.ItemsSource = projectItems;
                AssignProjectBox.SelectedItem = projectItems.FirstOrDefault(p => p.Id == prevProj) ?? NoProjectOption;

                var compItems = new List<CompetencyLookupOption> { NoCompetencyOption };
                compItems.AddRange(snapshot.Competencies);
                var prevComp = (EvidenceCompetencyBox.SelectedItem as CompetencyLookupOption)?.Id ?? Guid.Empty;
                EvidenceCompetencyBox.ItemsSource = compItems;
                EvidenceCompetencyBox.SelectedItem = compItems.FirstOrDefault(c => c.Id == prevComp) ?? NoCompetencyOption;

                var evidenceCycles = new List<CycleLookupOption> { AllCyclesOption };
                evidenceCycles.AddRange(snapshot.Cycles);
                var prevEvidenceCycle = (EvidenceCycleBox.SelectedItem as CycleLookupOption)?.Id
                    ?? snapshot.SelectedCycleId
                    ?? snapshot.ActiveCycleId
                    ?? Guid.Empty;
                EvidenceCycleBox.ItemsSource = evidenceCycles;
                EvidenceCycleBox.SelectedItem = evidenceCycles.FirstOrDefault(c => c.Id == prevEvidenceCycle) ?? AllCyclesOption;

                // Lists
                _assignmentRows = snapshot.Assignments.ToList();
                ExecEmptyText.Visibility = _assignmentRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                _evidenceRows = snapshot.EvidenceItems.ToList();
                EvidenceEmptyText.Visibility = _evidenceRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                CriterionEvidenceList.ItemsSource = snapshot.CriterionEvidenceGroups;

                _barrierRows = snapshot.BarrierFactors.ToList();
                BarriersEmptyText.Visibility = _barrierRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                _documentLinkRows = snapshot.DocumentLinks.ToList();
                DocLinksEmptyText.Visibility = _documentLinkRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

                if (snapshot.BarrierSummary != null)
                {
                    var s = snapshot.BarrierSummary;
                    BarrierSummaryBanner.Text = s.HasActiveExternalBarriers
                        ? $"هشدار انصاف ارزیابی: {EvidenceExecutionUiLabels.ToPersianDigits(s.ExternalSystemic.ActiveCount)} مانع بیرونی/سیستمی فعال (حداکثر شدت {EvidenceExecutionUiLabels.ToPersianDigits(s.ExternalSystemic.MaxSeverity)} از ۵)"
                        : "هیچ مانع بیرونی فعالی برای کارمند انتخابی ثبت نشده است.";
                }
                else
                {
                    BarrierSummaryBanner.Text = "برای مشاهده خلاصه اثر موانع بیرونی، یک کارمند انتخاب کنید.";
                }

                // Role-aware form controls
                var canManage = snapshot.CanManage;
                ExpireOverdueButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
                AssignSubmitButton.IsEnabled = canManage;
                SaveEvidenceButton.IsEnabled = canManage || snapshot.CanAttachOwnEvidence;
                SaveBarrierButton.IsEnabled = canManage;
                AddDocLinkButton.IsEnabled = canManage;
                SyncEmployeeDocsButton.IsEnabled = canManage;
                if (!canManage && snapshot.CanAttachOwnEvidence)
                    ExecFormHint.Text = "می‌توانید شاهد پرونده خود را ثبت کنید. تأیید یا رد شواهد، ثبت مانع و سایر تغییرات نیازمند نقش مدیر یا منابع انسانی است.";
                else if (!canManage)
                    ExecFormHint.Text = "حساب شما فقط مجوز مشاهده دارد؛ ثبت یا تغییر وضعیت نیازمند نقش مدیر یا منابع انسانی است.";

                ApplyWriteGuard();
            }
            finally
            {
                _suppressFilters = false;
            }
        }

        private static void BindComboPreservingGuid<T>(ComboBox box, IReadOnlyList<T> items, Func<T, Guid> idSelector)
            where T : class
        {
            var prev = box.SelectedItem is T current ? idSelector(current) : Guid.Empty;
            box.ItemsSource = items;
            if (prev != Guid.Empty)
            {
                var match = items.FirstOrDefault(item => idSelector(item) == prev);
                if (match != null)
                {
                    box.SelectedItem = match;
                    return;
                }
            }

            if (items.Count > 0)
                box.SelectedIndex = 0;
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (NavigationService?.CanGoBack == true)
                NavigationService.GoBack();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (_reviewGuard.IsBusy) return;
            await ReloadAsync();
        }

        private async void ExpireOverdue_Click(object sender, RoutedEventArgs e)
        {
            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                var expired = await _workspace.ExpireOverdueAssignmentsAsync();
                var successMessage = expired > 0
                    ? $"{EvidenceExecutionUiLabels.ToPersianDigits(expired)} اختصاص معوق به وضعیت منقضی منتقل شد."
                    : "هیچ اختصاص منقضی‌شده جدیدی یافت نشد.";
                await ReloadAsync(successMessage);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void ExecFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_suppressFilters)
                await ReloadAsync();
        }

        private void ExecSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_suppressFilters)
                _searchDebounce.Schedule(ReloadAsync);
        }

        private async void ExecStatusPill_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string status)
                return;

            _selectedExecStatus = status;
            var pillStyle = (Style)FindResource("FilterPill");
            var activeStyle = (Style)FindResource("FilterPillActive");
            foreach (var b in new[]
            {
                ExecStatusAllBtn, ExecStatusAssignedBtn, ExecStatusInProgressBtn,
                ExecStatusSubmittedBtn, ExecStatusExpiredBtn, ExecStatusCancelledBtn
            })
            {
                b.Style = ReferenceEquals(b, btn) ? activeStyle : pillStyle;
            }

            await ReloadAsync();
        }

        private async void AssignSubmit_Click(object sender, RoutedEventArgs e)
        {
            ExecFormErrorText.Text = string.Empty;
            var emp = AssignEmployeeBox.SelectedItem as EmployeeLookupOption;
            var assess = AssignAssessmentBox.SelectedItem as AssessmentLookupOption;
            var cycle = AssignCycleBox.SelectedItem as CycleLookupOption;
            var project = AssignProjectBox.SelectedItem as ProjectLookupOption;
            var evalType = (AssignEvalTypeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? EvaluationTypes.Self;

            var draft = new ExecutionAssignmentDraft
            {
                EmployeeId = emp?.Id ?? Guid.Empty,
                AssessmentCode = assess?.Code ?? string.Empty,
                DueDate = AssignDueDatePicker.SelectedDate,
                EvaluationCycleId = cycle != null && cycle.Id != Guid.Empty ? cycle.Id : null,
                ProjectId = project != null && project.Id > 0 ? project.Id : null,
                EvaluationType = evalType,
                ExpiresAt = AssignExpiresAtPicker.SelectedDate
            };

            var validation = AssessmentEvidenceExecutionWorkspaceService.ValidateAssignmentDraft(draft);
            if (validation != null)
            {
                ExecFormErrorText.Text = validation;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.AssignEvaluationAsync(draft);
                await ReloadAsync("اختصاص ارزیابی با موفقیت ثبت شد.");
            }
            catch (Exception ex)
            {
                ExecFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void MarkAssignmentInProgress_Click(object sender, RoutedEventArgs e)
            => await UpdateAssignmentStatusFromTagAsync(sender, AssignmentStatuses.InProgress);

        private async void MarkAssignmentAssigned_Click(object sender, RoutedEventArgs e)
            => await UpdateAssignmentStatusFromTagAsync(sender, AssignmentStatuses.Assigned);

        private async void CancelAssignment_Click(object sender, RoutedEventArgs e)
            => await UpdateAssignmentStatusFromTagAsync(sender, AssignmentStatuses.Cancelled);

        private async Task UpdateAssignmentStatusFromTagAsync(object sender, string newStatus)
        {
            if (sender is not Button btn || btn.Tag is not Guid assignmentId)
                return;
            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.UpdateAssignmentStatusAsync(assignmentId, newStatus);
                await ReloadAsync($"وضعیت اختصاص به «{EvidenceExecutionUiLabels.AssignmentStatus(newStatus)}» به‌روزرسانی شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void EvFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_suppressFilters)
                await ReloadAsync();
        }

        private async void EvFilter_Changed(object sender, RoutedEventArgs e)
        {
            if (!_suppressFilters)
                await ReloadAsync();
        }

        private void EvSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_suppressFilters)
                _searchDebounce.Schedule(ReloadAsync);
        }

        private async void SaveEvidence_Click(object sender, RoutedEventArgs e)
        {
            EvidenceFormErrorText.Text = string.Empty;
            var emp = EvidenceEmployeeBox.SelectedItem as EmployeeLookupOption;
            var comp = EvidenceCompetencyBox.SelectedItem as CompetencyLookupOption;
            var evType = (EvidenceTypeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? EvidenceTypes.BehavioralExample;

            var employeeId = emp?.Id ?? Guid.Empty;
            if (_snapshot != null && !_snapshot.CanManage && _snapshot.CanAttachOwnEvidence)
                employeeId = HR.Services.Auth.AuthSession.Current?.EmployeeId ?? Guid.Empty;

            var cycle = EvidenceCycleBox.SelectedItem as CycleLookupOption;
            var draft = new EvidenceFormDraft
            {
                EmployeeId = employeeId,
                EvidenceType = evType,
                Title = EvidenceTitleBox.Text,
                CompetencyId = comp != null && comp.Id != Guid.Empty ? comp.Id : null,
                Description = EvidenceDescBox.Text,
                ReferencePathOrUrl = EvidenceRefBox.Text,
                EvaluationCycleId = cycle != null && cycle.Id != Guid.Empty ? cycle.Id : null,
                CriterionCode = EvidenceCriterionCodeBox.Text
            };

            var validation = AssessmentEvidenceExecutionWorkspaceService.ValidateEvidenceDraft(draft);
            if (validation != null)
            {
                EvidenceFormErrorText.Text = validation;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.RecordEvidenceAsync(draft);
                EvidenceTitleBox.Text = string.Empty;
                EvidenceDescBox.Text = string.Empty;
                EvidenceRefBox.Text = string.Empty;
                EvidenceCriterionCodeBox.Text = string.Empty;
                await ReloadAsync("شاهد ارزیابی با موفقیت ثبت شد.");
            }
            catch (Exception ex)
            {
                EvidenceFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void ToggleEvidenceHistory_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not int evidenceId)
                return;

            var row = _evidenceRows.FirstOrDefault(item => item.Id == evidenceId);
            if (row == null)
                return;

            if (row.HistoryOpen)
            {
                row.HistoryOpen = false;
                row.HistoryLoadVersion++;
                row.HistoryMessage = string.Empty;
                row.HistoryEvents = Array.Empty<AssessmentEvidenceHistoryEvent>();
                RefreshEvidenceList();
                return;
            }

            row.HistoryOpen = true;
            var loadVersion = ++row.HistoryLoadVersion;
            var pageVersion = _reloadVersion;
            RefreshEvidenceList();

            try
            {
                var history = await _workspace.GetEvidenceHistoryAsync(evidenceId);
                var current = _evidenceRows.FirstOrDefault(item => item.Id == evidenceId);
                if (current == null
                    || !AssessmentEvidenceHistoryLoad.ShouldApply(
                        evidenceId,
                        current.Id,
                        loadVersion,
                        current.HistoryLoadVersion,
                        pageVersion,
                        _reloadVersion,
                        current.HistoryOpen))
                {
                    return;
                }

                current.HistoryEvents = history.Events;
                current.HistoryMessage = CombineHistoryMessages(history);
                RefreshEvidenceList();
            }
            catch (Exception ex)
            {
                var current = _evidenceRows.FirstOrDefault(item => item.Id == evidenceId);
                if (current == null
                    || !AssessmentEvidenceHistoryLoad.ShouldApply(
                        evidenceId,
                        current.Id,
                        loadVersion,
                        current.HistoryLoadVersion,
                        pageVersion,
                        _reloadVersion,
                        current.HistoryOpen))
                {
                    return;
                }

                StatusText.Text = ex.Message;
                current.HistoryOpen = false;
                current.HistoryMessage = string.Empty;
                current.HistoryEvents = Array.Empty<AssessmentEvidenceHistoryEvent>();
                RefreshEvidenceList();
            }
        }

        private static string CombineHistoryMessages(AssessmentEvidenceHistory history)
        {
            if (!string.IsNullOrWhiteSpace(history.EmptyMessage)
                && !string.IsNullOrWhiteSpace(history.IncompleteHistoryMessage))
            {
                return history.EmptyMessage + " " + history.IncompleteHistoryMessage;
            }

            return history.EmptyMessage ?? history.IncompleteHistoryMessage ?? string.Empty;
        }

        private void RefreshEvidenceList()
            => ApplyWriteGuard();

        private void ApplyWriteGuard()
        {
            var writesEnabled = _reviewGuard.ReviewButtonsEnabled;
            ExpireOverdueButton.IsEnabled = writesEnabled;
            if (_snapshot != null)
            {
                var canManage = _snapshot.CanManage;
                AssignSubmitButton.IsEnabled = canManage && writesEnabled;
                SaveEvidenceButton.IsEnabled = (canManage || _snapshot.CanAttachOwnEvidence) && writesEnabled;
                SaveBarrierButton.IsEnabled = canManage && writesEnabled;
                AddDocLinkButton.IsEnabled = canManage && writesEnabled;
                SyncEmployeeDocsButton.IsEnabled = canManage && writesEnabled;
                LinkCriterionButton.IsEnabled = canManage && writesEnabled;
                SaveRequirementButton.IsEnabled = AssessmentEvidenceExecutionWorkspaceService.CanDefineRequirements && writesEnabled;
            }
            else if (!writesEnabled)
            {
                AssignSubmitButton.IsEnabled = false;
                SaveEvidenceButton.IsEnabled = false;
                SaveBarrierButton.IsEnabled = false;
                AddDocLinkButton.IsEnabled = false;
                SyncEmployeeDocsButton.IsEnabled = false;
                LinkCriterionButton.IsEnabled = false;
                SaveRequirementButton.IsEnabled = false;
            }

            foreach (var row in _assignmentRows)
                row.WriteActionsEnabled = writesEnabled;
            foreach (var row in _evidenceRows)
                row.ReviewActionsEnabled = writesEnabled;
            foreach (var row in _barrierRows)
                row.WriteActionsEnabled = writesEnabled;
            foreach (var row in _documentLinkRows)
                row.WriteActionsEnabled = writesEnabled;

            RebindList(AssignmentsList, _assignmentRows);
            RebindList(EvidenceList, _evidenceRows);
            RebindList(BarriersList, _barrierRows);
            RebindList(DocumentLinksList, _documentLinkRows);
        }

        private static void RebindList(ItemsControl list, System.Collections.IEnumerable source)
        {
            list.ItemsSource = null;
            list.ItemsSource = source;
        }

        private async void LinkCriterion_Click(object sender, RoutedEventArgs e)
        {
            LinkCriterionErrorText.Text = string.Empty;
            if (!int.TryParse(LinkEvidenceIdBox.Text?.Trim(), out var evidenceId) || evidenceId <= 0)
            {
                LinkCriterionErrorText.Text = "شناسه شاهد معتبر نیست.";
                return;
            }

            var cycle = EvidenceCycleBox.SelectedItem as CycleLookupOption;
            if (cycle == null || cycle.Id == Guid.Empty)
            {
                LinkCriterionErrorText.Text = AssessmentEvidenceService.CriterionRequiresCycleMessage;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.LinkEvidenceToCriterionAsync(evidenceId, LinkCriterionCodeBox.Text, cycle.Id);
                LinkEvidenceIdBox.Text = string.Empty;
                LinkCriterionCodeBox.Text = string.Empty;
                await ReloadAsync("پیوند معیار با موفقیت ثبت شد.");
            }
            catch (Exception ex)
            {
                LinkCriterionErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void SaveRequirement_Click(object sender, RoutedEventArgs e)
        {
            RequirementFormErrorText.Text = string.Empty;
            var cycle = EvidenceCycleBox.SelectedItem as CycleLookupOption;
            var employee = EvidenceEmployeeBox.SelectedItem as EmployeeLookupOption;
            if (cycle == null || cycle.Id == Guid.Empty)
            {
                RequirementFormErrorText.Text = AssessmentEvidenceService.MissingCycleMessage;
                return;
            }

            if (employee == null || employee.Id == Guid.Empty)
            {
                RequirementFormErrorText.Text = AssessmentEvidenceExecutionWorkspaceService.MissingEmployeeMessage;
                return;
            }

            if (!int.TryParse(RequirementMinimumCountBox.Text?.Trim(), out var minimum) || minimum < 0)
            {
                RequirementFormErrorText.Text = EvidenceRequirementService.InvalidMinimumCountMessage;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                var versionId = await _workspace.GetSnapshotJobProfileVersionIdAsync(cycle.Id, employee.Id);
                if (versionId == null)
                {
                    RequirementFormErrorText.Text = EvidenceRequirementService.MissingVersionMessage;
                    return;
                }

                await _workspace.ReplaceEvidenceRequirementsAsync(versionId.Value, new[]
                {
                    new EvidenceRequirementDraft
                    {
                        CriterionCode = RequirementCriterionCodeBox.Text,
                        MinimumCount = minimum,
                        RequiresVerification = true
                    }
                });
                await ReloadAsync("الزام مدرک ذخیره شد.");
            }
            catch (Exception ex)
            {
                RequirementFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void VerifyEvidence_Click(object sender, RoutedEventArgs e)
            => await ReviewEvidenceFromTagAsync(sender, EvidenceVerificationStatuses.Verified);

        private async void RejectEvidence_Click(object sender, RoutedEventArgs e)
            => await ReviewEvidenceFromTagAsync(sender, EvidenceVerificationStatuses.Rejected);

        private async Task ReviewEvidenceFromTagAsync(object sender, string status)
        {
            if (sender is not Button btn || btn.Tag is not int evidenceId)
                return;
            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                var note = EvidenceRejectReasonBox.Text;
                await _workspace.ReviewEvidenceAsync(evidenceId, status, note);
                var statusChanged = $"وضعیت شاهد به «{EvidenceExecutionUiLabels.VerificationStatus(status)}» تغییر یافت.";
                string statusMessage;
                if (_workspace.NoteWasUsed || string.IsNullOrWhiteSpace(note))
                {
                    EvidenceRejectReasonBox.Text = string.Empty;
                    statusMessage = statusChanged;
                }
                else
                {
                    statusMessage = statusChanged + " " + AssessmentEvidenceService.UnusedNoteMessage;
                }
                await ReloadAsync(statusMessage);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void SaveBarrier_Click(object sender, RoutedEventArgs e)
        {
            BarrierFormErrorText.Text = string.Empty;
            var emp = BarrierEmployeeBox.SelectedItem as EmployeeLookupOption;
            var cat = (BarrierCategoryBox.SelectedItem as ComboBoxItem)?.Tag as string ?? BarrierFactorCategories.External;
            var sevText = (BarrierSeverityBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "3";
            _ = int.TryParse(sevText, out var severity);

            var draft = new BarrierFactorFormDraft
            {
                EmployeeId = emp?.Id ?? Guid.Empty,
                Category = cat,
                Severity = severity,
                Description = BarrierDescBox.Text,
                EvaluationCycleId = _snapshot?.SelectedCycleId,
                ImpactNote = BarrierImpactBox.Text
            };

            var validation = AssessmentEvidenceExecutionWorkspaceService.ValidateBarrierDraft(draft);
            if (validation != null)
            {
                BarrierFormErrorText.Text = validation;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.RecordBarrierFactorAsync(draft);
                BarrierDescBox.Text = string.Empty;
                BarrierImpactBox.Text = string.Empty;
                await ReloadAsync("مانع / عامل بیرونی عملکرد با موفقیت ثبت شد.");
            }
            catch (Exception ex)
            {
                BarrierFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void ResolveBarrier_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not int factorId)
                return;
            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.ResolveBarrierFactorAsync(factorId);
                await ReloadAsync("رفع مانع عملکردی ثبت شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void AddDocLink_Click(object sender, RoutedEventArgs e)
        {
            DocLinkFormErrorText.Text = string.Empty;
            var emp = DocEmployeeBox.SelectedItem as EmployeeLookupOption;
            var draft = new DocumentLinkFormDraft
            {
                EmployeeId = emp?.Id ?? Guid.Empty,
                Title = DocTitleBox.Text,
                ReferencePathOrUrl = DocRefBox.Text,
                Description = DocDescBox.Text,
                SyncEmployeeFile = DocSyncFileCheck.IsChecked == true
            };

            var validation = AssessmentEvidenceExecutionWorkspaceService.ValidateDocumentLinkDraft(draft);
            if (validation != null)
            {
                DocLinkFormErrorText.Text = validation;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.AddDocumentLinkAsync(draft);
                DocTitleBox.Text = string.Empty;
                DocRefBox.Text = string.Empty;
                DocDescBox.Text = string.Empty;
                DocSyncFileCheck.IsChecked = false;
                await ReloadAsync("پیوند مستند با موفقیت ثبت شد.");
            }
            catch (Exception ex)
            {
                DocLinkFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void SyncEmployeeDocs_Click(object sender, RoutedEventArgs e)
        {
            DocLinkFormErrorText.Text = string.Empty;
            var emp = DocEmployeeBox.SelectedItem as EmployeeLookupOption;
            if (emp == null || emp.Id == Guid.Empty)
            {
                DocLinkFormErrorText.Text = AssessmentEvidenceExecutionWorkspaceService.MissingEmployeeMessage;
                return;
            }

            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                var count = await _workspace.SyncEmployeeDocumentsAsync(emp.Id);
                await ReloadAsync($"همگام‌سازی مستندات انجام شد ({EvidenceExecutionUiLabels.ToPersianDigits(count)} سند فعال).");
            }
            catch (Exception ex)
            {
                DocLinkFormErrorText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }

        private async void RemoveDocumentLink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not DocumentLinkRowItem row)
                return;
            if (!_reviewGuard.TryBegin())
                return;

            ApplyWriteGuard();
            try
            {
                await _workspace.RemoveDocumentLinkAsync(row.DocumentId, row.EvidenceId);
                await ReloadAsync("پیوند مستند حذف شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _reviewGuard.End();
                ApplyWriteGuard();
            }
        }
    }
}
