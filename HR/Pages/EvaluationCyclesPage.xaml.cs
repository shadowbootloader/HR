using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EvaluationCyclesPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly EvaluationCyclesWorkspaceService _workspace;
        private readonly EvaluationCycleEventReader _events;
        private readonly EvaluationCycleEventViewState _eventView = new();
        private EvaluationCyclesListSnapshot? _snapshot;
        private Guid? _editingId;
        private string _editingStatus = EvaluationCycleStatuses.Planned;
        private string _statusFilter = EvaluationCycleUiLabels.AllFilter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;
        private readonly SearchDebounce _searchDebounce = new();

        public event Action<Page>? NavigationRequested;

        public EvaluationCyclesPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new EvaluationCyclesWorkspaceService(dbContextFactory);
            _events = new EvaluationCycleEventReader(dbContextFactory);
            InitializeComponent();
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite));
            ApplyAggregationVisibility();
            ApplyCommitteeVisibility();
            ApplyQualityQueueVisibility();
            ApplyWaiverVisibility();
            ResetForm();
            BindEventPanels();

            Loaded += async (_, _) => await RunLoadAsync(EvaluationCyclePageLoadTrigger.PageOpen);
        }

        public Task ReloadAsync()
            => RunLoadAsync(EvaluationCyclePageLoadTrigger.FilterChange);

        private async Task RunLoadAsync(EvaluationCyclePageLoadTrigger trigger)
        {
            _eventView.Accumulate(_eventView.Plan(trigger));
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            try
            {
                do
                {
                    _reloadQueued = false;
                    if (!_eventView.ConsumePendingList())
                        continue;

                    LoadingText.Visibility = Visibility.Visible;
                    try
                    {
                        StatusText.Text = string.Empty;
                        _snapshot = await _workspace.LoadListAsync(ReadFilter());
                        ApplyManageVisibility(_snapshot.CanManage);
                        BindLookups(_snapshot);
                        BindMetrics(_snapshot.Metrics);
                        CycleItems.ItemsSource = _snapshot.Cycles;
                        CountText.Text = EvaluationCycleUiLabels.ToPersianDigits(_snapshot.Cycles.Count) + " چرخه";
                        BindEmptyState(_snapshot);
                        _eventView.NoteListLoadSucceeded();
                        SyncSelectedCycleFromList();
                        BindEventPanels();
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        _snapshot = null;
                        CycleItems.ItemsSource = null;
                        _eventView.NoteAccessLost(ex.Message);
                        StatusText.Text = ex.Message;
                        BindEventPanels();
                        return;
                    }
                    catch (Exception ex)
                    {
                        StatusText.Text = ex.Message;
                    }
                    finally
                    {
                        LoadingText.Visibility = Visibility.Collapsed;
                    }
                }
                while (_reloadQueued);

                if (_snapshot == null)
                    return;

                var followUp = _eventView.ConsumePendingFollowUp();
                if (followUp.LoadNotices)
                    await RefreshNoticesAsync();
                if (followUp.LoadHistory && _eventView.SelectedCycleId is Guid cycleId)
                    await RefreshHistoryAsync(cycleId);
            }
            finally
            {
                _busy = false;
            }

            if (_eventView.ShouldContinueAfterLoad(_reloadQueued))
                await RunLoadAsync(EvaluationCyclePageLoadTrigger.PendingWork);
        }

        private void SyncSelectedCycleFromList()
        {
            if (_eventView.SelectedCycleId is not Guid selected || _snapshot == null)
                return;

            var row = _snapshot.Cycles.FirstOrDefault(item => item.Id == selected);
            if (row == null)
            {
                _eventView.ClearSelection();
                return;
            }

            _eventView.SyncSelectedTitle(row.Title);
        }

        private void ApplyManageVisibility(bool canManage)
        {
            var visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            NewCycleButton.Visibility = visibility;
            SaveButton.Visibility = visibility;
            FormCard.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            FormColumn.Width = canManage ? new GridLength(360) : new GridLength(0);
            FormGapColumn.Width = canManage ? new GridLength(16) : new GridLength(0);
            ApplyAggregationVisibility();
            ApplyCommitteeVisibility();
            ApplyQualityQueueVisibility();
            ApplyWaiverVisibility();
        }

        private void ApplyWaiverVisibility()
        {
            WaiverButton.Visibility = EvaluationCycleLifecycleService.CanWaive
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void OpenWaiver_Click(object sender, RoutedEventArgs e)
        {
            if (_eventView.SelectedCycleId is not Guid cycleId)
            {
                StatusText.Text = "ابتدا یک چرخه را انتخاب کنید.";
                return;
            }

            var page = new EvaluationCycleWaiverPage(_dbContextFactory, cycleId, _eventView.SelectedCycleTitle ?? string.Empty);
            page.NavigationRequested += target => NavigationRequested?.Invoke(target);
            NavigationRequested?.Invoke(page);
        }

        private void ApplyAggregationVisibility()
        {
            AggregationButton.Visibility = EvaluationAggregationWorkspaceService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ApplyCommitteeVisibility()
        {
            CommitteeButton.Visibility = DecisionCommitteeService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ApplyQualityQueueVisibility()
        {
            QualityQueueButton.Visibility = AssessmentQualityQueueService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void OpenAggregation_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new EvaluationAggregationPage(_dbContextFactory));

        private void OpenCommittee_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new DecisionCommitteePage(_dbContextFactory));

        private void OpenQualityQueue_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AssessmentQualityQueuePage(_dbContextFactory));

        private void BindLookups(EvaluationCyclesListSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                var selected = StatusBox.SelectedValue as string ?? EvaluationCycleStatuses.Planned;
                StatusBox.ItemsSource = snapshot.FormStatuses;
                StatusBox.SelectedValue = snapshot.FormStatuses.Any(item => item.Value == selected)
                    ? selected
                    : EvaluationCycleStatuses.Planned;
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(EvaluationCycleListMetrics metrics)
        {
            KpiTotal.Text = metrics.TotalLabel;
            KpiActive.Text = metrics.ActiveLabel;
            KpiPlanned.Text = metrics.PlannedLabel;
            KpiClosed.Text = metrics.ClosedLabel;
        }

        private void BindEmptyState(EvaluationCyclesListSnapshot snapshot)
        {
            var empty = snapshot.Cycles.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty)
                return;

            if (snapshot.CatalogIsEmpty)
            {
                EmptyTitle.Text = "هنوز چرخه ارزیابی ثبت نشده است.";
                EmptyHint.Text = snapshot.CanManage
                    ? "با «چرخه جدید» اولین دوره ارزیابی را بسازید."
                    : "پس از ثبت چرخه توسط منابع انسانی، فهرست اینجا نمایش داده می‌شود.";
            }
            else
            {
                EmptyTitle.Text = "چرخه‌ای با این فیلتر پیدا نشد.";
                EmptyHint.Text = "عبارت جستجو یا وضعیت را تغییر دهید.";
            }
        }

        private EvaluationCycleListFilter ReadFilter()
            => new()
            {
                SearchText = SearchBox.Text,
                Status = _statusFilter
            };

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(() => RunLoadAsync(EvaluationCyclePageLoadTrigger.FilterChange));
        }

        private async void StatusFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string status)
                return;

            _statusFilter = status;
            StatusAllButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            StatusActiveButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.ActiveFilter ? "FilterPillActive" : "FilterPill");
            StatusPlannedButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.PlannedFilter ? "FilterPillActive" : "FilterPill");
            StatusClosedButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.ClosedFilter ? "FilterPillActive" : "FilterPill");
            await RunLoadAsync(EvaluationCyclePageLoadTrigger.FilterChange);
        }

        private void NewCycle_Click(object sender, RoutedEventArgs e) => ResetForm();

        private void ResetForm()
        {
            _editingId = null;
            _editingStatus = EvaluationCycleStatuses.Planned;
            FormTitle.Text = "چرخه جدید";
            FormHint.Text = "شناسه یکتا، عنوان فارسی و بازه زمانی را وارد کنید.";
            FormStatusHint.Text = "پیش‌نویس را می‌توان فعال کرد. بستن چرخه پس از تأیید، ویرایش را قفل می‌کند.";
            CodeBox.Text = string.Empty;
            TitleBox.Text = string.Empty;
            StartDatePicker.SelectedDate = DateTime.Today;
            EndDatePicker.SelectedDate = DateTime.Today.AddMonths(3);
            StatusBox.SelectedValue = EvaluationCycleStatuses.Planned;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ثبت چرخه";
            SaveButton.IsEnabled = true;
            ActivateButton.Visibility = Visibility.Collapsed;
            CloseButton.Visibility = Visibility.Collapsed;
            EvaluateGateButton.Visibility = Visibility.Collapsed;
            FinalizeButton.Visibility = Visibility.Collapsed;
            GateResultText.Text = string.Empty;
            SetFormEnabled(true);
            CodeBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadDraft();
            var validation = EvaluationCyclesWorkspaceService.ValidateDraft(draft);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                var activating = string.Equals(draft.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)
                    && (_editingId == null
                        || !string.Equals(_editingStatus, EvaluationCycleStatuses.Active, StringComparison.Ordinal));
                if (activating && !await ConfirmMissingJobProfilesAsync(_editingId ?? Guid.Empty))
                    return;

                if (_editingId == null)
                {
                    var created = await _workspace.CreateAsync(draft);
                    NotificationService.Success("چرخه ثبت شد", created.Title);
                    ShowOverlapNotice(created);
                    _eventView.SelectCycle(created.Id, created.Title);
                }
                else
                {
                    var updated = await _workspace.UpdateAsync(draft);
                    NotificationService.Success("چرخه به‌روز شد", draft.Title);
                    ShowOverlapNotice(updated);
                    _eventView.SelectCycle(_editingId.Value, draft.Title);
                }

                ResetForm();
                await RunLoadAsync(EvaluationCyclePageLoadTrigger.SavedChange);
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void ActivateForm_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;
            await ActivateAsync(_editingId.Value, TitleBox.Text);
        }

        private async void CloseForm_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;
            await CloseAsync(_editingId.Value, TitleBox.Text);
        }

        private void CycleRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Guid id)
                SelectCycle(id, beginEdit: _snapshot?.CanManage == true);
        }

        private void EditRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement element && element.Tag is Guid id)
                SelectCycle(id, beginEdit: true);
        }

        private async void ActivateRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not EvaluationCycleListRow row)
                return;
            await ActivateAsync(row.Id, row.Title);
        }

        private async void CloseRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not EvaluationCycleListRow row)
                return;
            await CloseAsync(row.Id, row.Title);
        }

        private async Task ActivateAsync(Guid id, string title)
        {
            var answer = MessageBox.Show(
                "چرخه «" + title + "» فعال شود؟ پس از فعال‌سازی می‌توان ارزیابی را در این بازه اجرا کرد.",
                "فعال‌سازی چرخه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                if (!await ConfirmMissingJobProfilesAsync(id))
                    return;
                var activated = await _workspace.ActivateAsync(id);
                NotificationService.Success("فعال شد", title);
                ShowOverlapNotice(activated);
                _eventView.SelectCycle(id, title);
                if (_editingId == id)
                    ResetForm();
                await RunLoadAsync(EvaluationCyclePageLoadTrigger.SavedChange);
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
            }
        }

        private async Task<bool> ConfirmMissingJobProfilesAsync(Guid cycleId)
        {
            var preview = await _workspace.PreviewMissingJobProfilesForActivationAsync(cycleId);
            var message = EvaluationCycleService.FormatMissingJobProfileWarning(preview);
            if (string.IsNullOrWhiteSpace(message))
                return true;

            var answer = MessageBox.Show(
                message,
                "شناسنامه شغلی ناقص",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes;
        }

        private static void ShowOverlapNotice(EvaluationCycleRecord record)
        {
            var message = EvaluationCycleService.FormatOverlapMessage(record);
            if (string.IsNullOrWhiteSpace(message))
                return;
            NotificationService.Warning("انتصاب هم‌پوشان", message, duration: 8);
        }

        private async Task CloseAsync(Guid id, string title)
        {
            var answer = MessageBox.Show(
                "چرخه «" + title + "» بسته شود؟ پس از بستن، ویرایش این دوره ممکن نیست.",
                "بستن چرخه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                var gate = await _workspace.EvaluateGateAsync(id);
                if (!gate.Passed)
                {
                    var failures = gate.FormatFailures();
                    FormErrorText.Text = failures;
                    StatusText.Text = failures;
                    GateResultText.Text = failures;
                    return;
                }

                await _workspace.CloseAsync(id);
                NotificationService.Success("بسته شد", title);
                _eventView.SelectCycle(id, title);
                if (_editingId == id)
                    ResetForm();
                await RunLoadAsync(EvaluationCyclePageLoadTrigger.SavedChange);
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
                GateResultText.Text = ex.Message;
            }
        }

        private async void EvaluateGate_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;

            try
            {
                var gate = await _workspace.EvaluateGateAsync(_editingId.Value);
                var text = gate.Passed
                    ? "دروازه نهایی‌سازی برقرار است."
                    : gate.FormatFailures();
                GateResultText.Text = text;
                FormErrorText.Text = gate.Passed ? string.Empty : text;
                StatusText.Text = text;
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
                GateResultText.Text = ex.Message;
            }
        }

        private async void FinalizeForm_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;

            var title = TitleBox.Text;
            var answer = MessageBox.Show(
                "چرخه «" + title + "» نهایی شود؟ پس از نهایی‌سازی، ثبت ارزیابی و اصلاح درجا ممکن نیست.",
                "نهایی‌سازی چرخه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                var gate = await _workspace.EvaluateGateAsync(_editingId.Value);
                if (!gate.Passed)
                {
                    var failures = gate.FormatFailures();
                    FormErrorText.Text = failures;
                    StatusText.Text = failures;
                    GateResultText.Text = failures;
                    return;
                }

                await _workspace.FinalizeAsync(_editingId.Value);
                NotificationService.Success("نهایی شد", title);
                _eventView.SelectCycle(_editingId.Value, title);
                ResetForm();
                await RunLoadAsync(EvaluationCyclePageLoadTrigger.SavedChange);
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
                GateResultText.Text = ex.Message;
            }
        }

        private void SelectCycle(Guid id, bool beginEdit)
        {
            if (id == Guid.Empty)
                return;

            var row = _snapshot?.Cycles.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;

            _eventView.SelectCycle(id, row.Title);
            BindEventPanels();
            _ = RunLoadAsync(EvaluationCyclePageLoadTrigger.Selection);
            if (beginEdit)
                BeginEdit(id);
        }

        private void BeginEdit(Guid id)
        {
            var row = _snapshot?.Cycles.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;
            if (_snapshot?.CanManage != true)
                return;

            _editingId = row.Id;
            _editingStatus = row.Status;
            var closed = EvaluationCycleStatuses.IsClosed(row.Status);
            FormTitle.Text = closed ? "چرخه بسته‌شده" : "ویرایش چرخه";
            FormHint.Text = closed
                ? EvaluationCycleService.ClosedCycleMessage
                : "شناسه پس از ثبت هم قابل اصلاح است؛ یکتایی دوباره بررسی می‌شود.";
            FormStatusHint.Text = closed
                ? "این دوره بسته شده و فقط برای مشاهده در فهرست می‌ماند."
                : "وضعیت را ذخیره کنید یا از فعال‌سازی و بستن برای گذار سریع استفاده کنید.";
            CodeBox.Text = row.Code;
            TitleBox.Text = row.Title;
            StartDatePicker.SelectedDate = row.StartDate;
            EndDatePicker.SelectedDate = row.EndDate;
            if (closed)
            {
                StatusBox.ItemsSource = new[]
                {
                    new EvaluationCycleStatusOption { Value = EvaluationCycleStatuses.Closed, Label = EvaluationCycleUiLabels.ClosedFilter }
                };
                StatusBox.SelectedValue = EvaluationCycleStatuses.Closed;
            }
            else
            {
                StatusBox.SelectedValue = row.Status;
            }

            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ذخیره تغییرات";
            SaveButton.IsEnabled = !closed;
            ActivateButton.Visibility = row.CanActivate ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Visibility = row.CanClose ? Visibility.Visible : Visibility.Collapsed;
            EvaluateGateButton.Visibility = !closed && _snapshot?.CanManage == true ? Visibility.Visible : Visibility.Collapsed;
            FinalizeButton.Visibility = !closed
                && string.Equals(row.Status, EvaluationCycleStatuses.Active, StringComparison.Ordinal)
                && EvaluationCyclesWorkspaceService.CanFinalize
                ? Visibility.Visible
                : Visibility.Collapsed;
            GateResultText.Text = string.Empty;
            FormStatusHint.Text = closed
                ? "این دوره بسته شده و فقط برای مشاهده در فهرست می‌ماند."
                : "وضعیت جزئی: " + row.LifecycleLabel + ". بستن چرخه ابتدا دروازه نهایی‌سازی را بررسی می‌کند.";
            SetFormEnabled(!closed);
            if (!closed)
                TitleBox.Focus();
        }

        private void SetFormEnabled(bool enabled)
        {
            CodeBox.IsEnabled = enabled;
            TitleBox.IsEnabled = enabled;
            StartDatePicker.IsEnabled = enabled;
            EndDatePicker.IsEnabled = enabled;
            StatusBox.IsEnabled = enabled;
        }

        private EvaluationCycleFormDraft ReadDraft()
            => new()
            {
                Id = _editingId ?? Guid.Empty,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                StartDate = StartDatePicker.SelectedDate,
                EndDate = EndDatePicker.SelectedDate,
                Status = StatusBox.SelectedValue as string ?? _editingStatus,
                IsActive = true
            };

        private async Task RefreshHistoryAsync(Guid cycleId)
        {
            var generation = _eventView.BeginHistoryLoad(cycleId);
            var epoch = _eventView.AccessEpoch;
            BindEventPanels();
            try
            {
                var snapshot = await _events.LoadHistoryAsync(cycleId);
                if (!_eventView.TryApplyHistory(generation, epoch, cycleId, snapshot))
                    return;
            }
            catch (UnauthorizedAccessException ex)
            {
                if (_eventView.ShouldIgnoreLateHistory(generation, epoch))
                    return;
                _eventView.NoteAccessLost(ex.Message);
            }
            catch (Exception ex)
            {
                if (!_eventView.TryApplyHistoryError(generation, epoch, cycleId, ex.Message))
                    return;
            }

            BindEventPanels();
        }

        private async Task RefreshNoticesAsync()
        {
            var generation = _eventView.BeginNoticeLoad();
            var epoch = _eventView.AccessEpoch;
            BindEventPanels();
            try
            {
                var snapshot = await _events.LoadRecentChangesAsync();
                if (!_eventView.TryApplyNotices(generation, epoch, snapshot))
                    return;
            }
            catch (UnauthorizedAccessException ex)
            {
                if (_eventView.ShouldIgnoreLateNotices(generation, epoch))
                    return;
                _eventView.NoteAccessLost(ex.Message);
            }
            catch (Exception ex)
            {
                if (!_eventView.TryApplyNoticeError(generation, epoch, ex.Message))
                    return;
            }

            BindEventPanels();
        }

        private void BindEventPanels()
        {
            NoticeLoadingText.Visibility = _eventView.NoticeLoading && !_eventView.KeepNoticesWhileLoading
                ? Visibility.Visible
                : Visibility.Collapsed;
            NoticeErrorText.Text = _eventView.NoticeErrorText ?? string.Empty;
            if (_eventView.Notices == null)
            {
                NoticeItems.ItemsSource = null;
                NoticeEmptyText.Visibility = Visibility.Collapsed;
            }
            else
            {
                NoticeItems.ItemsSource = _eventView.Notices.Notices;
                NoticeEmptyText.Text = _eventView.Notices.EmptyLabel;
                NoticeEmptyText.Visibility = _eventView.Notices.Notices.Count == 0 && string.IsNullOrWhiteSpace(_eventView.NoticeErrorText)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }

            var selected = _eventView.SelectedCycleId != null;
            HistoryCycleTitleText.Text = _eventView.SelectedCycleTitle ?? string.Empty;
            HistoryCycleTitleText.Visibility = selected && !string.IsNullOrWhiteSpace(_eventView.SelectedCycleTitle)
                ? Visibility.Visible
                : Visibility.Collapsed;
            HistoryHintText.Visibility = _eventView.ShowHistoryHint ? Visibility.Visible : Visibility.Collapsed;
            HistoryLoadingText.Visibility = selected && _eventView.HistoryLoading && !_eventView.KeepHistoryWhileLoading
                ? Visibility.Visible
                : Visibility.Collapsed;
            HistoryErrorText.Text = _eventView.HistoryErrorText ?? string.Empty;
            if (!selected || _eventView.History == null)
            {
                HistoryItems.ItemsSource = null;
                HistoryEmptyText.Visibility = Visibility.Collapsed;
            }
            else
            {
                HistoryItems.ItemsSource = _eventView.History.Events;
                HistoryEmptyText.Text = _eventView.History.EmptyLabel;
                HistoryEmptyText.Visibility = !_eventView.History.HistoryRecorded
                    && string.IsNullOrWhiteSpace(_eventView.HistoryErrorText)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            }
        }
    }
}
