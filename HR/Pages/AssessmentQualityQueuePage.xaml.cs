using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class AssessmentQualityQueuePage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly AssessmentQualityQueueService _workspace;
        private AssessmentQualityQueueSnapshot? _snapshot;
        private AssessmentQualityQueueItem? _selected;
        private Guid? _selectedFlagId;
        private bool _busy;
        private bool _writeBusy;
        private bool _reloadQueued;
        private bool _suppressFilter;
        private int _loadSeq;
        private int _detailLoadSeq;
        private int _manualAttemptsLoadSeq;
        private readonly SearchDebounce _searchDebounce = new();

        public event Action<Page>? NavigationRequested;

        public AssessmentQualityQueuePage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new AssessmentQualityQueueService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) => await ReloadAsync();
        }

        public Task ReloadAsync() => ReloadCoreAsync();

        private async Task ReloadCoreAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            var loadSeq = BeginLoad();
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                var snapshot = await _workspace.LoadQueueAsync(ReadFilter());
                if (!IsCurrentLoad(loadSeq))
                    return;

                _snapshot = snapshot;
                BindSnapshot(snapshot);
                if (!IsCurrentLoad(loadSeq))
                    return;
                if (_selectedFlagId is Guid flagId)
                    await LoadDetailAsync(flagId);
                else
                    ClearDetail();
            }
            catch (UnauthorizedAccessException ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
            }
            catch (Exception ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
            }
            finally
            {
                LoadingText.Visibility = Visibility.Collapsed;
                _busy = false;
            }

            if (_reloadQueued)
            {
                _reloadQueued = false;
                await ReloadCoreAsync();
            }
        }

        private void BindSnapshot(AssessmentQualityQueueSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                BindCycleFilters(snapshot);
                StatusFilterBox.ItemsSource = snapshot.Statuses;
                if (StatusFilterBox.SelectedValue == null)
                    StatusFilterBox.SelectedValue = string.Empty;
                FlagTypeFilterBox.ItemsSource = snapshot.FlagTypes;
                if (FlagTypeFilterBox.SelectedValue == null)
                    FlagTypeFilterBox.SelectedValue = string.Empty;
                ManualEmployeeBox.ItemsSource = snapshot.Employees;
                ManualFlagTypeBox.ItemsSource = snapshot.FlagTypes
                    .Where(item => !string.IsNullOrWhiteSpace(item.Value))
                    .ToList();
                if (ManualFlagTypeBox.SelectedValue == null)
                    ManualFlagTypeBox.SelectedValue = AssessmentQualityFlagTypes.ManualReview;
            }
            finally
            {
                _suppressFilter = false;
            }

            KpiTotal.Text = snapshot.Counts.TotalLabel;
            KpiOpen.Text = snapshot.Counts.OpenLabel;
            KpiInReview.Text = snapshot.Counts.InReviewLabel;
            KpiConfirmed.Text = snapshot.Counts.ConfirmedLabel;
            KpiDismissed.Text = snapshot.Counts.DismissedLabel;
            QueueItems.ItemsSource = snapshot.Items;
            QueueCountText.Text = AssessmentQualityQueueLabels.Count(snapshot.Items.Count) + " پرچم";
            QueueEmptyText.Visibility = snapshot.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            BindCycleQuality(snapshot.CycleQuality);
            ApplyWriteButtonState();
        }

        private void BindCycleQuality(CycleQualitySummary? quality)
        {
            if (quality == null)
            {
                CycleQualityBannerBorder.Visibility = Visibility.Collapsed;
                CycleQualityBannerText.Text = string.Empty;
                return;
            }

            CycleQualityBannerBorder.Visibility = Visibility.Visible;
            CycleQualityBannerText.Text = string.IsNullOrWhiteSpace(quality.SummaryLabel)
                ? AssessmentQualityLabels.EmptyCycleSummary
                : quality.SummaryLabel;
        }

        private void BindCycleFilters(AssessmentQualityQueueSnapshot snapshot)
        {
            var allCycles = new List<AssessmentQualityCycleOption>
            {
                new() { Id = Guid.Empty, Title = AssessmentQualityQueueLabels.AllFilter, DisplayLabel = AssessmentQualityQueueLabels.AllFilter }
            };
            allCycles.AddRange(snapshot.Cycles);

            var selectedFilter = CycleFilterBox.SelectedValue as Guid? ?? Guid.Empty;
            CycleFilterBox.ItemsSource = allCycles;
            CycleFilterBox.SelectedValue = allCycles.Any(item => item.Id == selectedFilter) ? selectedFilter : Guid.Empty;

            var selectedManual = ManualCycleBox.SelectedValue as Guid? ?? Guid.Empty;
            ManualCycleBox.ItemsSource = allCycles;
            ManualCycleBox.SelectedValue = allCycles.Any(item => item.Id == selectedManual) ? selectedManual : Guid.Empty;
        }

        private async Task LoadDetailAsync(Guid flagId)
        {
            _selectedFlagId = flagId;
            var loadSeq = _loadSeq;
            var detailSeq = ++_detailLoadSeq;
            try
            {
                var detail = await _workspace.LoadFlagAsync(flagId);
                if (!IsCurrentDetailLoad(loadSeq, detailSeq, flagId))
                    return;
                BindDetail(detail);
            }
            catch (Exception ex)
            {
                if (!IsCurrentDetailLoad(loadSeq, detailSeq, flagId))
                    return;
                ReviewErrorText.Text = ex.Message;
            }
        }

        private void BindDetail(AssessmentQualityQueueItem detail)
        {
            _selected = detail;
            DetailEmptyText.Visibility = Visibility.Collapsed;
            DetailPanel.Visibility = Visibility.Visible;
            DetailEmployeeText.Text = detail.EmployeeName + " — " + detail.EmployeeCode;
            DetailMetaText.Text = detail.CycleTitle + " · " + detail.StatusLabel + " · " + detail.FlagTypeLabel
                + " · ثبت " + detail.CreatedAtLabel;
            DetailAttemptText.Text = detail.AttemptSummary;
            DetailFlagText.Text = string.IsNullOrWhiteSpace(detail.Detail) ? AssessmentQualityQueueLabels.Unassigned : detail.Detail;
            DetailResolutionText.Text = "رسیدگی: " + detail.ResolvedAtLabel
                + " · "
                + (string.IsNullOrWhiteSpace(detail.ResolvedBy) ? AssessmentQualityQueueLabels.Unassigned : detail.ResolvedBy)
                + " · "
                + (string.IsNullOrWhiteSpace(detail.ResolutionReason) ? AssessmentQualityQueueLabels.Unassigned : detail.ResolutionReason);
            ApplyWriteButtonState();
        }

        private void ClearDetail()
        {
            _selected = null;
            _selectedFlagId = null;
            DetailPanel.Visibility = Visibility.Collapsed;
            DetailEmptyText.Visibility = Visibility.Visible;
            ReviewErrorText.Text = string.Empty;
            ApplyWriteButtonState();
        }

        private AssessmentQualityQueueFilter ReadFilter()
        {
            Guid? cycleId = CycleFilterBox.SelectedValue is Guid id && id != Guid.Empty ? id : null;
            var status = StatusFilterBox.SelectedValue as string;
            var flagType = FlagTypeFilterBox.SelectedValue as string;
            return new AssessmentQualityQueueFilter
            {
                EvaluationCycleId = cycleId,
                Status = string.IsNullOrWhiteSpace(status) ? null : status,
                FlagType = string.IsNullOrWhiteSpace(flagType) ? null : flagType,
                SearchText = SearchBox.Text
            };
        }

        private void ApplyWriteButtonState()
        {
            var writesEnabled = !_writeBusy;
            ScanSelectedCycleButton.IsEnabled = writesEnabled;
            ScanAllCyclesButton.IsEnabled = writesEnabled;
            CreateManualFlagButton.IsEnabled = writesEnabled;
            StartReviewButton.IsEnabled = writesEnabled && _selected?.CanStartReview == true;
            ConfirmButton.IsEnabled = writesEnabled && _selected?.CanConfirm == true;
            DismissButton.IsEnabled = writesEnabled && _selected?.CanDismiss == true;
            ReopenButton.IsEnabled = writesEnabled && _selected?.CanReopen == true;
            ResolutionReasonBox.IsEnabled = writesEnabled;
            ManualEmployeeBox.IsEnabled = writesEnabled;
            ManualCycleBox.IsEnabled = writesEnabled;
            ManualAttemptBox.IsEnabled = writesEnabled;
            ManualFlagTypeBox.IsEnabled = writesEnabled;
            ManualDetailBox.IsEnabled = writesEnabled;
        }

        private async Task RunWriteAsync(Func<Task> action)
        {
            if (_writeBusy)
                return;

            _writeBusy = true;
            ApplyWriteButtonState();
            try
            {
                await action();
            }
            finally
            {
                _writeBusy = false;
                ApplyWriteButtonState();
            }
        }

        private int BeginLoad()
        {
            ++_detailLoadSeq;
            return ++_loadSeq;
        }

        private bool IsCurrentLoad(int loadSeq) => loadSeq == _loadSeq;

        private bool IsCurrentDetailLoad(int loadSeq, int detailSeq, Guid flagId)
            => loadSeq == _loadSeq
                && detailSeq == _detailLoadSeq
                && _selectedFlagId == flagId;

        private async void Reload_Click(object sender, RoutedEventArgs e)
            => await ReloadAsync();

        private void BackToCycles_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new EvaluationCyclesPage(_dbContextFactory));

        private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            await ReloadAsync();
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(async () => await ReloadAsync());
        }

        private async void QueueRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid flagId)
                return;
            ReviewErrorText.Text = string.Empty;
            await LoadDetailAsync(flagId);
        }

        private async void ScanSelectedCycle_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            await RunWriteAsync(async () =>
            {
                try
                {
                    Guid? cycleId = CycleFilterBox.SelectedValue is Guid id && id != Guid.Empty ? id : null;
                    if (cycleId == null)
                    {
                        StatusText.Text = "برای پویش چرخه، ابتدا یک چرخه را انتخاب کنید.";
                        return;
                    }

                    var result = await _workspace.RunAdvisoryScanAsync(cycleId);
                    ScanResultText.Text = result.SummaryLabel;
                    StatusText.Text = string.Empty;
                    await ReloadAsync();
                }
                catch (Exception ex)
                {
                    StatusText.Text = ex.Message;
                }
            });
        }

        private async void ScanAllCycles_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            await RunWriteAsync(async () =>
            {
                try
                {
                    var result = await _workspace.RunAdvisoryScanAsync();
                    ScanResultText.Text = result.SummaryLabel;
                    StatusText.Text = string.Empty;
                    await ReloadAsync();
                }
                catch (Exception ex)
                {
                    StatusText.Text = ex.Message;
                }
            });
        }

        private async void StartReview_Click(object sender, RoutedEventArgs e)
            => await TransitionSelectedAsync(AssessmentQualityFlagStatuses.InReview);

        private async void Confirm_Click(object sender, RoutedEventArgs e)
            => await TransitionSelectedAsync(AssessmentQualityFlagStatuses.Confirmed);

        private async void Dismiss_Click(object sender, RoutedEventArgs e)
            => await TransitionSelectedAsync(AssessmentQualityFlagStatuses.Dismissed);

        private async void Reopen_Click(object sender, RoutedEventArgs e)
            => await TransitionSelectedAsync(AssessmentQualityFlagStatuses.Open);

        private async Task TransitionSelectedAsync(string toStatus)
        {
            if (_writeBusy || _selectedFlagId is not Guid flagId)
                return;

            await RunWriteAsync(async () =>
            {
                try
                {
                    ReviewErrorText.Text = string.Empty;
                    var updated = await _workspace.TransitionAsync(new AssessmentQualityTransitionRequest
                    {
                        FlagId = flagId,
                        ToStatus = toStatus,
                        ResolutionReason = ResolutionReasonBox.Text
                    });
                    ResolutionReasonBox.Text = string.Empty;
                    BindDetail(updated);
                    await ReloadAsync();
                }
                catch (Exception ex)
                {
                    ReviewErrorText.Text = ex.Message;
                }
            });
        }

        private async void ManualEmployee_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilter)
                return;
            await ReloadManualAttemptsAsync();
        }

        private async void ManualCycle_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilter)
                return;
            await ReloadManualAttemptsAsync();
        }

        private async Task ReloadManualAttemptsAsync()
        {
            var attemptsSeq = ++_manualAttemptsLoadSeq;
            try
            {
                if (ManualEmployeeBox.SelectedValue is not Guid employeeId || employeeId == Guid.Empty)
                {
                    ManualAttemptBox.ItemsSource = null;
                    return;
                }

                Guid? cycleId = ManualCycleBox.SelectedValue is Guid id && id != Guid.Empty ? id : null;
                var attempts = await _workspace.LoadEmployeeAttemptsAsync(employeeId, cycleId);
                if (attemptsSeq != _manualAttemptsLoadSeq)
                    return;

                var options = new List<AssessmentQualityAttemptOption>
                {
                    new() { AttemptId = Guid.Empty, DisplayLabel = AssessmentQualityQueueLabels.Unassigned }
                };
                options.AddRange(attempts);
                ManualAttemptBox.ItemsSource = options;
                ManualAttemptBox.SelectedValue = Guid.Empty;
            }
            catch (Exception ex)
            {
                if (attemptsSeq != _manualAttemptsLoadSeq)
                    return;
                ManualErrorText.Text = ex.Message;
            }
        }

        private async void CreateManualFlag_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;

            await RunWriteAsync(async () =>
            {
                try
                {
                    ManualErrorText.Text = string.Empty;
                    if (ManualEmployeeBox.SelectedValue is not Guid employeeId || employeeId == Guid.Empty)
                    {
                        ManualErrorText.Text = AssessmentQualityQueueService.MissingEmployeeMessage;
                        return;
                    }

                    Guid? cycleId = ManualCycleBox.SelectedValue is Guid cycle && cycle != Guid.Empty ? cycle : null;
                    Guid? attemptId = ManualAttemptBox.SelectedValue is Guid attempt && attempt != Guid.Empty ? attempt : null;
                    var created = await _workspace.CreateManualFlagAsync(new CreateManualQualityFlagRequest
                    {
                        EmployeeId = employeeId,
                        EvaluationCycleId = cycleId,
                        AttemptId = attemptId,
                        FlagType = ManualFlagTypeBox.SelectedValue as string,
                        Detail = ManualDetailBox.Text
                    });
                    ManualDetailBox.Text = string.Empty;
                    _selectedFlagId = created.Id;
                    await ReloadAsync();
                }
                catch (Exception ex)
                {
                    ManualErrorText.Text = ex.Message;
                }
            });
        }
    }
}
