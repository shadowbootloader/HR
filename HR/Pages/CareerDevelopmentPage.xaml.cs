using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class CareerDevelopmentPage : Page
    {
        private readonly CareerDevelopmentWorkspaceService _workspace;
        private NineBoxGridSnapshot? _nineBox;
        private IdpListSnapshot? _idps;
        private AppealsCalibrationSnapshot? _appeals;
        private string _tab = "ninebox";
        private string _idpStatusFilter = CareerDevelopmentUiLabels.AllFilter;
        private string _appealStatusFilter = CareerDevelopmentUiLabels.AllFilter;
        private int? _editingIdpId;
        private int? _selectedAppealId;
        private readonly IdpGapFormState _gapForm = new();
        private readonly IdpProgressBarrierViewState _idpContext = new();
        private int? _selectedIdpId;
        private bool _suppressGapFill;
        private bool _suppressEmployeeChange;
        private string? _appealAuditWarning;
        private bool _preserveAppealAuditWarning;
        private TaskCompletionSource? _reloadWaiter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;
        private readonly SearchDebounce _searchDebounce = new();
        private string? _shownKey;
        private readonly CareerTabFill _nineBoxFill = new();
        private readonly CareerTabFill _idpFill = new();
        private readonly CareerTabFill _appealFill = new();
        private readonly Dictionary<int, string> _boxShownKeys = new();
        private readonly Dictionary<int, ObservableCollection<NineBoxEmployeeCard>> _boxCards = new();
        private readonly ObservableCollection<NineBoxEmployeeCard> _insufficientCards = new();
        private readonly ObservableCollection<AppealListRow> _appealCards = new();
        private readonly ObservableCollection<CalibrationHistoryRow> _historyCards = new();
        private string? _insufficientShownKey;
        private int _fillGeneration;

        public CareerDevelopmentPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _workspace = new CareerDevelopmentWorkspaceService(dbContextFactory);
            InitializeComponent();
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.CareerDevelopmentWrite));
            ResetIdpForm();

            Loaded += async (_, _) => await ReloadAsync();
            Unloaded += (_, _) =>
            {
                _fillGeneration++;
                _nineBoxFill.CancelFill();
                _idpFill.CancelFill();
                _appealFill.CancelFill();
            };
        }

        public async Task ReloadAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                _reloadWaiter ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                await _reloadWaiter.Task;
                return;
            }

            _busy = true;
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                _nineBox = await _workspace.LoadNineBoxAsync(ReadNineBoxFilter());
                _idps = await _workspace.LoadIdpsAsync(ReadIdpFilter());
                _appeals = await _workspace.LoadAppealsAsync(ReadAppealFilter());
                ApplyManageVisibility(_idps.CanManage);
                var key = DisplayedPageComparison.CareerKey(_tab, _idpStatusFilter, _appealStatusFilter, _nineBox, _idps, _appeals);
                var tabKey = OpenTabKey();
                if (OpenTabFill().ShouldSkipBind(_shownKey, key, tabKey))
                {
                    ShowPreservedAppealAuditWarning();
                    if (IdpProgressBarrierViewState.ShouldRefreshAfterUnchangedPageReload)
                        await RefreshSelectedIdpContextAfterReloadAsync();
                    return;
                }
                if (key == _shownKey)
                {
                    await BindVisibleTabAsync();
                    ShowPreservedAppealAuditWarning();
                    if (IdpProgressBarrierViewState.ShouldRefreshAfterUnchangedPageReload)
                        await RefreshSelectedIdpContextAfterReloadAsync();
                    return;
                }
                if (OpenTabFill().ShouldCancelFillForReload(loadedDataUnchanged: false))
                    _fillGeneration++;
                _shownKey = key;
                BindLookups();
                BindKpis();
                await BindVisibleTabAsync();
                ShowTab(_tab);
                ShowPreservedAppealAuditWarning();
                await RefreshSelectedIdpContextAfterReloadAsync();
            }
            catch (Exception ex)
            {
                if (ex is UnauthorizedAccessException)
                {
                    _nineBox = null;
                    _idps = null;
                    _appeals = null;
                    _shownKey = null;
                    _nineBoxFill.CancelFill();
                    _idpFill.CancelFill();
                    _appealFill.CancelFill();
                    _boxShownKeys.Clear();
                    _insufficientShownKey = null;
                    _fillGeneration++;
                    BindKpis();
                    ClearDeniedCareerView(ex.Message);
                    if (IdpGapFormState.ShouldClearFormOnReloadError(unauthorizedAccess: true))
                    {
                        _gapForm.NoteAccessLost();
                        ResetIdpForm();
                        ClearIdpContext(accessLost: true, refusalText: ex.Message);
                    }
                }

                StatusText.Text = ex.Message;
                ShowPreservedAppealAuditWarning();
            }
            finally
            {
                LoadingText.Visibility = Visibility.Collapsed;
                _busy = false;
            }

            if (_reloadQueued)
            {
                _reloadQueued = false;
                await ReloadAsync();
            }

            _reloadWaiter?.TrySetResult();
            _reloadWaiter = null;
        }

        private void ApplyManageVisibility(bool canManage)
        {
            NewIdpButton.Visibility = canManage && _tab == "idp" ? Visibility.Visible : Visibility.Collapsed;
            SaveIdpButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            IdpFormCard.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            IdpGapPanel.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            IdpFormColumn.Width = new GridLength(360);
            IdpFormGapColumn.Width = new GridLength(16);
            IdpContextCard.Visibility = Visibility.Visible;
            AssignReviewerButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            ResolveAppealButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            RecordCalibrationButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BindLookups()
        {
            _suppressFilter = true;
            try
            {
                if (_nineBox != null)
                {
                    BindCombo(CycleFilterCombo, _nineBox.Cycles, (CycleFilterCombo.SelectedItem as CareerLookupOption)?.Id);
                    BindDepartmentCombo();
                    _suppressEmployeeChange = true;
                    try
                    {
                        var selectedEmployeeId = (IdpEmployeeCombo.SelectedItem as CareerEmployeeOption)?.EmployeeId;
                        IdpEmployeeCombo.ItemsSource = _nineBox.Employees;
                        if (selectedEmployeeId.HasValue)
                            IdpEmployeeCombo.SelectedItem = _nineBox.Employees.FirstOrDefault(item => item.EmployeeId == selectedEmployeeId.Value);
                    }
                    finally
                    {
                        _suppressEmployeeChange = false;
                    }
                    ReviewerCombo.ItemsSource = _nineBox.Employees;
                }

                if (_idps != null)
                {
                    var selectedCycle = IdpCycleCombo.SelectedItem as CareerLookupOption;
                    var cycleBind = IdpCycleComboState.PreserveSelection(_idps.Cycles, selectedCycle);
                    IdpCycleCombo.ItemsSource = cycleBind.Options;
                    IdpCycleCombo.SelectedItem = cycleBind.Selected;
                    IdpTrackCombo.ItemsSource = _idps.CareerTracks;
                    IdpReadinessCombo.ItemsSource = _idps.ReadinessLevels;
                    IdpStatusCombo.ItemsSource = _idps.Statuses;
                    IdpActionTypeCombo.ItemsSource = _idps.ActionTypes;
                    if (IdpTrackCombo.SelectedValue == null)
                        IdpTrackCombo.SelectedValue = CareerTracks.Specialist;
                    if (IdpReadinessCombo.SelectedValue == null)
                        IdpReadinessCombo.SelectedValue = ReadinessLevels.NotYetAssessed;
                    if (IdpStatusCombo.SelectedValue == null)
                        IdpStatusCombo.SelectedValue = IdpStatuses.Draft;
                    if (IdpActionTypeCombo.SelectedValue == null)
                        IdpActionTypeCombo.SelectedValue = IdpActionTypes.Training;
                }

                if (_appeals != null)
                {
                    AppealEmployeeCombo.ItemsSource = _appeals.Employees;
                    CalibrationAttemptCombo.ItemsSource = _appeals.Attempts;
                    ResolutionStatusCombo.ItemsSource = _appeals.ResolutionStatuses;
                    BindAppealAttempts();
                    if (ResolutionStatusCombo.SelectedValue == null)
                        ResolutionStatusCombo.SelectedValue = AppealStatuses.Upheld;
                }
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindDepartmentCombo()
        {
            if (_nineBox == null)
                return;
            var selected = (DepartmentFilterCombo.SelectedItem as CareerLookupOption)?.DepartmentId;
            DepartmentFilterCombo.ItemsSource = _nineBox.Departments;
            DepartmentFilterCombo.SelectedItem = _nineBox.Departments.FirstOrDefault(item => item.DepartmentId == selected)
                ?? _nineBox.Departments.FirstOrDefault();
        }

        private static void BindCombo(ComboBox combo, IReadOnlyList<CareerLookupOption> options, Guid? selectedId)
        {
            combo.ItemsSource = options;
            combo.SelectedItem = options.FirstOrDefault(item => item.Id == selectedId) ?? options.FirstOrDefault();
        }

        private void BindKpis()
        {
            KpiPlaced.Text = _nineBox?.CanViewTalent == true
                ? _nineBox.Metrics.PlacedCountLabel
                : CareerDevelopmentUiLabels.ToPersianDigits(0);
            KpiInsufficient.Text = _nineBox?.CanViewTalent == true
                ? _nineBox.Metrics.InsufficientDataCountLabel
                : CareerDevelopmentUiLabels.ToPersianDigits(0);
            KpiActiveIdp.Text = _idps?.Metrics.ActiveIdpCountLabel ?? CareerDevelopmentUiLabels.ToPersianDigits(0);
            KpiOpenAppeals.Text = _appeals?.Metrics.OpenAppealCountLabel ?? CareerDevelopmentUiLabels.ToPersianDigits(0);
        }

        private void ClearDeniedCareerView(string? refusalText = null)
        {
            _boxCards.Clear();
            _insufficientCards.Clear();
            _appealCards.Clear();
            _historyCards.Clear();
            foreach (var items in new[] { Box1Items, Box2Items, Box3Items, Box4Items, Box5Items, Box6Items, Box7Items, Box8Items, Box9Items, InsufficientItems, IdpItems, AppealItems, CalibrationHistoryItems })
                items.ItemsSource = null;
            ClearIdpContext(accessLost: true, refusalText: refusalText);
            TalentDeniedState.Visibility = Visibility.Visible;
            TalentDeniedText.Text = CareerDevelopmentUiLabels.ConfidentialTalentMessage;
        }

        private async Task BindNineBoxAsync(int generation)
        {
            if (_nineBox == null)
                return;

            GovernanceDisclaimerText.Text = _nineBox.GovernanceDisclaimerFa;
            TalentDeniedState.Visibility = _nineBox.CanViewTalent ? Visibility.Collapsed : Visibility.Visible;
            TalentDeniedText.Text = _nineBox.AccessMessage ?? CareerDevelopmentUiLabels.ConfidentialTalentMessage;

            await BindBoxAsync(1, Box1Items, Box1Count, generation);
            await BindBoxAsync(2, Box2Items, Box2Count, generation);
            await BindBoxAsync(3, Box3Items, Box3Count, generation);
            await BindBoxAsync(4, Box4Items, Box4Count, generation);
            await BindBoxAsync(5, Box5Items, Box5Count, generation);
            await BindBoxAsync(6, Box6Items, Box6Count, generation);
            await BindBoxAsync(7, Box7Items, Box7Count, generation);
            await BindBoxAsync(8, Box8Items, Box8Count, generation);
            await BindBoxAsync(9, Box9Items, Box9Count, generation);
            if (generation != _fillGeneration)
                return;

            var insufficientKey = DisplayedPageComparison.NineBoxKey(new NineBoxGridSnapshot
            {
                InsufficientData = _nineBox.InsufficientData
            });
            if (insufficientKey != _insufficientShownKey)
            {
                _insufficientShownKey = null;
                InsufficientItems.ItemsSource = _insufficientCards;
                await FillAsync(_insufficientCards, _nineBox.InsufficientData, generation);
                if (generation != _fillGeneration)
                    return;
                _insufficientShownKey = insufficientKey;
            }
            InsufficientEmptyText.Visibility = _nineBox.InsufficientData.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async Task BindVisibleTabAsync()
        {
            var generation = ++_fillGeneration;
            var fill = OpenTabFill();
            fill.BeginFill();
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                if (_tab == "idp")
                {
                    var key = DisplayedPageComparison.IdpKey(_idps);
                    BindIdps();
                    if (generation == _fillGeneration)
                        fill.CompleteFill(key);
                    return;
                }

                if (_tab == "appeals")
                {
                    var key = DisplayedPageComparison.AppealKey(_appeals);
                    await BindAppealsAsync(generation);
                    if (generation == _fillGeneration)
                        fill.CompleteFill(key);
                    else
                        fill.CancelFill();
                    return;
                }

                var nineBoxKey = DisplayedPageComparison.NineBoxKey(_nineBox);
                var offset = NineBoxScroll?.VerticalOffset ?? 0;
                await BindNineBoxAsync(generation);
                if (generation != _fillGeneration)
                {
                    fill.CancelFill();
                    return;
                }
                fill.CompleteFill(nineBoxKey);
                NineBoxScroll?.ScrollToVerticalOffset(offset);
            }
            catch
            {
                fill.FailFill();
                throw;
            }
            finally
            {
                if (generation == _fillGeneration)
                    LoadingText.Visibility = Visibility.Collapsed;
            }
        }

        private CareerTabFill OpenTabFill()
            => _tab == "idp" ? _idpFill : _tab == "appeals" ? _appealFill : _nineBoxFill;

        private string OpenTabKey()
            => _tab == "idp"
                ? DisplayedPageComparison.IdpKey(_idps)
                : _tab == "appeals"
                    ? DisplayedPageComparison.AppealKey(_appeals)
                    : DisplayedPageComparison.NineBoxKey(_nineBox);

        private async Task BindBoxAsync(int boxNumber, ItemsControl items, TextBlock countText, int generation)
        {
            var cell = _nineBox?.Boxes.FirstOrDefault(item => item.BoxNumber == boxNumber);
            var key = cell == null
                ? ""
                : DisplayedPageComparison.NineBoxKey(new NineBoxGridSnapshot { Boxes = [cell] });
            countText.Text = (cell?.CountLabel ?? CareerDevelopmentUiLabels.ToPersianDigits(0)) + " نفر";
            if (_boxShownKeys.TryGetValue(boxNumber, out var shown) && shown == key)
                return;

            if (!_boxCards.TryGetValue(boxNumber, out var cards))
            {
                cards = new ObservableCollection<NineBoxEmployeeCard>();
                _boxCards[boxNumber] = cards;
            }

            items.ItemsSource = cards;
            _boxShownKeys.Remove(boxNumber);
            await FillAsync(cards, cell?.Employees ?? Array.Empty<NineBoxEmployeeCard>(), generation);
            if (generation == _fillGeneration)
                _boxShownKeys[boxNumber] = key;
        }

        private async Task FillAsync<T>(ObservableCollection<T> target, IReadOnlyList<T> source, int generation)
        {
            target.Clear();
            var started = Stopwatch.StartNew();
            var added = 0;
            for (var index = 0; index < source.Count; index++)
            {
                if (generation != _fillGeneration)
                    return;
                target.Add(source[index]);
                added++;
                if (!CareerCardFill.ShouldYield(started.Elapsed, added, index < source.Count - 1))
                    continue;
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                started.Restart();
                added = 0;
            }
        }

        private void BindIdps()
        {
            if (_idps == null)
                return;
            IdpItems.ItemsSource = _idps.Plans;
            IdpCountText.Text = CareerDevelopmentUiLabels.ToPersianDigits(_idps.Plans.Count) + " برنامه";
            var empty = _idps.Plans.Count == 0;
            IdpEmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (_selectedIdpId is int selected && _idps.Plans.All(item => item.Id != selected))
                ClearIdpContext(accessLost: false);
            if (!empty)
                return;
            if (_idps.CatalogIsEmpty)
            {
                IdpEmptyTitle.Text = "هنوز برنامه توسعه فردی ثبت نشده است.";
                IdpEmptyHint.Text = _idps.CanManage
                    ? "با «برنامه جدید» اولین IDP را بسازید."
                    : "پس از ثبت برنامه توسط منابع انسانی، فهرست اینجا نمایش داده می‌شود.";
            }
            else
            {
                IdpEmptyTitle.Text = "برنامه‌ای با این فیلتر پیدا نشد.";
                IdpEmptyHint.Text = "عبارت جستجو یا وضعیت را تغییر دهید.";
            }
        }

        private async Task BindAppealsAsync(int generation)
        {
            if (_appeals == null)
                return;
            AppealCountText.Text = CareerDevelopmentUiLabels.ToPersianDigits(_appeals.Appeals.Count) + " اعتراض";
            AppealEmptyState.Visibility = _appeals.Appeals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            AppealItems.ItemsSource = _appealCards;
            CalibrationHistoryItems.ItemsSource = _historyCards;
            await FillAsync(_appealCards, _appeals.Appeals, generation);
            await FillAsync(_historyCards, _appeals.History, generation);
            if (generation != _fillGeneration)
                return;
            AppealCountText.Text = CareerDevelopmentUiLabels.ToPersianDigits(_appeals.Appeals.Count) + " اعتراض";
            AppealEmptyState.Visibility = _appeals.Appeals.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private NineBoxGridFilter ReadNineBoxFilter()
        {
            var cycle = CycleFilterCombo.SelectedItem as CareerLookupOption;
            var department = DepartmentFilterCombo.SelectedItem as CareerLookupOption;
            return new NineBoxGridFilter
            {
                SearchText = SearchBox.Text,
                EvaluationCycleId = cycle?.Id,
                DepartmentId = department?.DepartmentId
            };
        }

        private IdpListFilter ReadIdpFilter()
        {
            var cycle = CycleFilterCombo.SelectedItem as CareerLookupOption;
            return new IdpListFilter
            {
                SearchText = SearchBox.Text,
                Status = _idpStatusFilter,
                EvaluationCycleId = cycle?.Id
            };
        }

        private AppealListFilter ReadAppealFilter()
            => new()
            {
                SearchText = SearchBox.Text,
                Status = _appealStatusFilter
            };

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(ReloadAsync);
        }

        private async void Tab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string tab)
                return;
            _tab = tab;
            ShowTab(tab);
            ApplyManageVisibility(_idps?.CanManage == true);
            if (_nineBox != null || _idps != null || _appeals != null)
                await BindVisibleTabAsync();
            await ReloadAsync();
        }

        private void ShowTab(string tab)
        {
            TabNineBoxButton.Style = (Style)FindResource(tab == "ninebox" ? "FilterPillActive" : "FilterPill");
            TabIdpButton.Style = (Style)FindResource(tab == "idp" ? "FilterPillActive" : "FilterPill");
            TabAppealsButton.Style = (Style)FindResource(tab == "appeals" ? "FilterPillActive" : "FilterPill");
            NineBoxPanel.Visibility = tab == "ninebox" ? Visibility.Visible : Visibility.Collapsed;
            IdpPanel.Visibility = tab == "idp" ? Visibility.Visible : Visibility.Collapsed;
            AppealsPanel.Visibility = tab == "appeals" ? Visibility.Visible : Visibility.Collapsed;
            DepartmentFilterCombo.Visibility = tab == "ninebox" ? Visibility.Visible : Visibility.Collapsed;
            CycleFilterCombo.Visibility = tab == "appeals" ? Visibility.Collapsed : Visibility.Visible;
            IdpStatusPills.Visibility = tab == "idp" ? Visibility.Visible : Visibility.Collapsed;
            AppealStatusPills.Visibility = tab == "appeals" ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void IdpStatusFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string status)
                return;
            _idpStatusFilter = status;
            IdpAllButton.Style = (Style)FindResource(status == CareerDevelopmentUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            IdpDraftButton.Style = (Style)FindResource(status == "پیش‌نویس" ? "FilterPillActive" : "FilterPill");
            IdpActiveButton.Style = (Style)FindResource(status == "فعال" ? "FilterPillActive" : "FilterPill");
            IdpCompletedButton.Style = (Style)FindResource(status == "تکمیل‌شده" ? "FilterPillActive" : "FilterPill");
            IdpReviewedButton.Style = (Style)FindResource(status == "بازبینی‌شده" ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private async void AppealStatusFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string status)
                return;
            _appealStatusFilter = status;
            AppealAllButton.Style = (Style)FindResource(status == CareerDevelopmentUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            AppealSubmittedButton.Style = (Style)FindResource(status == "ثبت‌شده" ? "FilterPillActive" : "FilterPill");
            AppealReviewButton.Style = (Style)FindResource(status == "در حال بررسی" ? "FilterPillActive" : "FilterPill");
            AppealResolvedButton.Style = (Style)FindResource(status == "تعدیل‌شده" ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private async void EmployeeCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid employeeId)
                return;
            try
            {
                var views = await _workspace.GetThreeViewsAsync(employeeId);
                SelectedEmployeeName.Text = views.EmployeeName;
                PerformanceScoreText.Text = views.PerformanceScoreLabel;
                PerformanceBandText.Text = "باند: " + views.PerformanceBandLabel;
                PerformanceDetailText.Text = views.PerformanceDetail;
                PotentialScoreText.Text = views.PotentialScoreLabel;
                PotentialBandText.Text = "باند: " + views.PotentialBandLabel;
                PotentialDetailText.Text = views.PotentialDetail;
                CriticalityScoreText.Text = views.CriticalityScoreLabel;
                RetentionRiskText.Text = views.RetentionRiskLabel;
                CriticalityDetailText.Text = views.CriticalityDetail;
                SelectedGuidanceText.Text = views.GuidanceFa + " " + views.GovernanceDisclaimerFa;
                ResultBasisText.Text = views.ResultBasisLabel;
                UncountedAttemptsText.Text = views.UncountedAttemptsNotice ?? string.Empty;
                SelfManagerDifferenceText.Text = views.SelfManagerDifferenceWarning ?? string.Empty;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void NewIdp_Click(object sender, RoutedEventArgs e)
        {
            ResetIdpForm();
            ClearSelectedPlanForNewForm();
        }

        private void ClearSelectedPlanForNewForm()
        {
            _selectedIdpId = null;
            _idpContext.NoteNewPlanForm();
            ApplyIdpContextToUi();
            var remainingEmployee = (IdpEmployeeCombo.SelectedItem as CareerEmployeeOption)?.EmployeeId ?? Guid.Empty;
            if (remainingEmployee != Guid.Empty)
            {
                _idpContext.NoteEmployeeOnlySelection(remainingEmployee);
                _ = LoadIdpContextAsync(planId: null, remainingEmployee);
            }
        }

        private void ResetIdpForm()
        {
            _editingIdpId = null;
            IdpFormTitle.Text = "برنامه توسعه فردی جدید";
            IdpRoleBox.Text = string.Empty;
            IdpActionBox.Text = string.Empty;
            IdpCurrentLevelBox.Text = "2";
            IdpTargetLevelBox.Text = "4";
            IdpReviewDatePicker.SelectedDate = DateTime.Today.AddMonths(3);
            IdpCycleCombo.SelectedItem = null;
            IdpTrackCombo.SelectedValue = CareerTracks.Specialist;
            IdpReadinessCombo.SelectedValue = ReadinessLevels.NotYetAssessed;
            IdpStatusCombo.SelectedValue = IdpStatuses.Draft;
            IdpActionTypeCombo.SelectedValue = IdpActionTypes.Training;
            IdpFormErrorText.Text = string.Empty;
            SaveIdpButton.Content = "ثبت برنامه";
            ActivateIdpButton.Visibility = Visibility.Collapsed;
            IdpActionItems.ItemsSource = null;
            IdpEmployeeCombo.IsEnabled = true;
            _gapForm.Reset();
            ApplyGapFormToUi();
        }

        private void IdpEmployee_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressEmployeeChange)
                return;
            var employeeId = (IdpEmployeeCombo.SelectedItem as CareerEmployeeOption)?.EmployeeId ?? Guid.Empty;
            _gapForm.ActionText = IdpActionBox.Text;
            _gapForm.CurrentLevelText = IdpCurrentLevelBox.Text;
            _gapForm.TargetLevelText = IdpTargetLevelBox.Text;
            _gapForm.EmployeeChanged(employeeId);
            ApplyGapFormToUi();
            if (_editingIdpId == null && employeeId != Guid.Empty)
            {
                _selectedIdpId = null;
                _idpContext.NoteEmployeeOnlySelection(employeeId);
                _ = LoadIdpContextAsync(planId: null, employeeId);
            }
        }

        private async void LoadIdpGaps_Click(object sender, RoutedEventArgs e)
        {
            var employee = IdpEmployeeCombo.SelectedItem as CareerEmployeeOption;
            if (employee == null || employee.EmployeeId == Guid.Empty)
            {
                IdpFormErrorText.Text = CareerDevelopmentWorkspaceService.MissingEmployeeMessage;
                return;
            }

            var generation = 0;
            try
            {
                IdpFormErrorText.Text = string.Empty;
                SyncGapFormFromUi();
                generation = _gapForm.BeginGapLoad(employee.EmployeeId, _editingIdpId);
                var gaps = await _workspace.LoadEmployeeCompetencyGapsAsync(employee.EmployeeId);
                if (!_gapForm.TryFinishGapLoad(
                        generation,
                        employee.EmployeeId,
                        _editingIdpId,
                        gaps,
                        IdpActionBox.Text,
                        IdpCurrentLevelBox.Text,
                        IdpTargetLevelBox.Text))
                    return;

                ApplyGapFormToUi();
                if (gaps.Count == 0)
                    IdpFormErrorText.Text = "شکاف ارزیابی‌شده‌ای برای این کارمند پیدا نشد.";
            }
            catch (Exception ex)
            {
                if (!_gapForm.ShouldApplyGapLoadError(generation))
                    return;
                if (ex is UnauthorizedAccessException)
                {
                    _gapForm.NoteAccessLost();
                    ResetIdpForm();
                }

                IdpFormErrorText.Text = ex.Message;
            }
        }

        private void IdpGap_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressGapFill)
                return;
            SyncGapFormFromUi();
            if (IdpGapCombo.SelectedItem is not EmployeeCompetencyGapRow gap)
            {
                _gapForm.ClearPick();
                ApplyGapFormToUi();
                return;
            }

            _gapForm.Pick(gap);
            ApplyGapFormToUi();
        }

        private void SyncGapFormFromUi()
        {
            _gapForm.ActionText = IdpActionBox.Text;
            _gapForm.CurrentLevelText = IdpCurrentLevelBox.Text;
            _gapForm.TargetLevelText = IdpTargetLevelBox.Text;
            _gapForm.SetFormEmployee((IdpEmployeeCombo.SelectedItem as CareerEmployeeOption)?.EmployeeId ?? Guid.Empty);
        }

        private void ApplyGapFormToUi()
        {
            IdpActionBox.Text = _gapForm.ActionText;
            IdpCurrentLevelBox.Text = _gapForm.CurrentLevelText;
            IdpTargetLevelBox.Text = _gapForm.TargetLevelText;
            _suppressGapFill = true;
            try
            {
                IdpGapCombo.ItemsSource = _gapForm.Gaps;
                IdpGapCombo.SelectedItem = _gapForm.SelectedCompetencyId is Guid selected
                    ? _gapForm.Gaps.FirstOrDefault(item => item.CompetencyId == selected)
                    : null;
            }
            finally
            {
                _suppressGapFill = false;
            }
        }

        private void EnterIdpEditState(IndividualDevelopmentPlanDto saved)
        {
            _editingIdpId = saved.Id;
            _gapForm.AfterPlanCreated(saved.Id, saved.EmployeeId);
            IdpFormTitle.Text = _gapForm.FormTitle;
            SaveIdpButton.Content = _gapForm.SaveButtonText;
            IdpEmployeeCombo.IsEnabled = !_gapForm.EmployeeLocked;
            ActivateIdpButton.Visibility = saved.Status == IdpStatuses.Draft ? Visibility.Visible : Visibility.Collapsed;
        }

        private void IdpRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is int id)
                SelectIdp(id);
        }

        private void EditIdpRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement element && element.Tag is int id)
                SelectIdp(id);
        }

        private void SelectIdp(int id)
        {
            var row = _idps?.Plans.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;

            _selectedIdpId = row.Id;
            _ = LoadIdpContextAsync(row.Id, row.EmployeeId);
            if (_idps?.CanManage == true)
                BeginEditIdp(id);
        }

        private void BeginEditIdp(int id)
        {
            var row = _idps?.Plans.FirstOrDefault(item => item.Id == id);
            if (row == null || _idps?.CanManage != true)
                return;

            _editingIdpId = row.Id;
            IdpFormTitle.Text = "ویرایش برنامه توسعه فردی";
            _suppressEmployeeChange = true;
            try
            {
                IdpEmployeeCombo.SelectedItem = _nineBox?.Employees.FirstOrDefault(item => item.EmployeeId == row.EmployeeId);
            }
            finally
            {
                _suppressEmployeeChange = false;
            }
            IdpEmployeeCombo.IsEnabled = false;
            IdpCycleCombo.SelectedItem = IdpCycleComboState.SelectForPlan(
                IdpCycleCombo.ItemsSource as IReadOnlyList<CareerLookupOption> ?? _idps?.Cycles,
                row.EvaluationCycleId);
            IdpRoleBox.Text = row.TargetRoleTitle;
            IdpTrackCombo.SelectedValue = row.TargetCareerTrack;
            IdpReadinessCombo.SelectedValue = row.ReadinessLevel;
            IdpStatusCombo.SelectedValue = row.Status;
            IdpReviewDatePicker.SelectedDate = row.NextReviewDate;
            IdpActionItems.ItemsSource = row.ActionItems;
            SyncGapFormFromUi();
            _gapForm.BeginEditPlan(row.Id, row.EmployeeId);
            ApplyGapFormToUi();
            IdpFormErrorText.Text = string.Empty;
            SaveIdpButton.Content = "ذخیره تغییرات";
            ActivateIdpButton.Visibility = row.Status == IdpStatuses.Draft ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void SaveIdp_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadIdpDraft();
            var validation = CareerDevelopmentWorkspaceService.ValidateIdpDraft(draft);
            if (validation != null)
            {
                IdpFormErrorText.Text = validation;
                return;
            }

            var planSavedThisClick = false;
            var actionSaveAttempted = false;
            var actionSaved = false;
            var session = _gapForm.CaptureSession();
            var accessEpoch = _gapForm.AccessEpoch;
            var typedAction = IdpActionBox.Text;
            var targetRole = draft.TargetRoleTitle;
            var createdNow = _editingIdpId == null;
            try
            {
                IdpFormErrorText.Text = string.Empty;
                SyncGapFormFromUi();
                var gapEmployeeError = _gapForm.ValidateGapSave(draft.EmployeeId);
                if (gapEmployeeError != null)
                {
                    IdpFormErrorText.Text = gapEmployeeError;
                    return;
                }

                var savingFromGap = _gapForm.ShouldSaveFromGap;
                var currentLevel = 0;
                var targetLevel = 0;
                if (savingFromGap &&
                    (!TryParseRequiredLevel(IdpCurrentLevelBox.Text, out currentLevel) ||
                     !TryParseRequiredLevel(IdpTargetLevelBox.Text, out targetLevel)))
                {
                    IdpFormErrorText.Text = "برای اقدام ساخته‌شده از شکاف، سطح فعلی و سطح هدف را بین ۱ تا ۵ انتخاب کنید.";
                    return;
                }

                IndividualDevelopmentPlanDto saved;
                if (createdNow)
                {
                    saved = await _workspace.CreateIdpAsync(draft);
                    planSavedThisClick = true;
                    if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, null))
                        return;
                    EnterIdpEditState(saved);
                    NotificationService.Success("برنامه ثبت شد", saved.TargetRoleTitle);
                }
                else
                {
                    saved = await _workspace.UpdateIdpAsync(draft);
                    planSavedThisClick = true;
                    if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, null))
                        return;
                    NotificationService.Success("برنامه به‌روز شد", saved.TargetRoleTitle);
                }

                planSavedThisClick = true;

                if (!string.IsNullOrWhiteSpace(IdpActionBox.Text))
                {
                    actionSaveAttempted = true;
                    if (_gapForm.ShouldSaveFromGap)
                    {
                        var gapInput = new IdpActionItemInput
                        {
                            PlanId = saved.Id,
                            EmployeeId = _gapForm.EmployeeIdForGapSave(),
                            CompetencyId = _gapForm.SelectedCompetencyId,
                            CurrentLevel = currentLevel,
                            TargetLevel = targetLevel,
                            ActionType = IdpActionTypeCombo.SelectedValue as string ?? IdpActionTypes.Training,
                            Description = IdpActionBox.Text,
                            FromCompetencyGap = true
                        };
                        var gapResult = await _workspace.SaveActionItemFromGapAsync(gapInput);
                        if (gapResult.Saved != null)
                            actionSaved = true;
                        if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, null))
                            return;
                        if (gapResult.DuplicateWarning)
                        {
                            _gapForm.BeginDuplicateConfirmation();
                            var answer = MessageBox.Show(
                                gapResult.DuplicateWarningMessage ?? "اقدام باز مشابهی وجود دارد.",
                                "اقدام تکراری",
                                MessageBoxButton.YesNo,
                                MessageBoxImage.Warning);
                            _gapForm.EndDuplicateConfirmation();
                            if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, null))
                                return;
                            if (answer != MessageBoxResult.Yes)
                            {
                                IdpFormErrorText.Text = IdpGapFormState.PlanSavedActionNotSavedMessage
                                    + " " + (gapResult.DuplicateWarningMessage ?? string.Empty);
                                return;
                            }

                            gapInput.ConfirmDuplicate = true;
                            gapResult = await _workspace.SaveActionItemFromGapAsync(gapInput);
                            if (gapResult.Saved != null)
                                actionSaved = true;
                            if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, null))
                                return;
                            if (gapResult.DuplicateWarning || gapResult.Saved == null)
                            {
                                IdpFormErrorText.Text = IdpGapFormState.PlanSavedActionNotSavedMessage
                                    + " " + (gapResult.DuplicateWarningMessage ?? "ذخیره اقدام انجام نشد.");
                                return;
                            }
                        }
                        else if (gapResult.Saved == null)
                        {
                            IdpFormErrorText.Text = IdpGapFormState.PlanSavedActionNotSavedMessage;
                            return;
                        }

                        actionSaved = true;
                    }
                    else
                    {
                        await _workspace.SaveActionItemAsync(new IdpActionItemInput
                        {
                            PlanId = saved.Id,
                            CurrentLevel = ParseLevel(IdpCurrentLevelBox.Text, 2),
                            TargetLevel = ParseLevel(IdpTargetLevelBox.Text, 4),
                            ActionType = IdpActionTypeCombo.SelectedValue as string ?? IdpActionTypes.Training,
                            Description = IdpActionBox.Text
                        });
                        if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, true, targetRole, null))
                            return;
                        actionSaved = true;
                    }
                }

                if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved || string.IsNullOrWhiteSpace(typedAction), targetRole, null))
                    return;
                var savedPlanId = saved.Id;
                var savedEmployeeId = saved.EmployeeId;
                ResetIdpForm();
                if (_idpContext.TrySelectSavedPlan(savedPlanId, savedEmployeeId, saveStillOnCurrentForm: true))
                    _selectedIdpId = savedPlanId;
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                if (await StopIfSaveLeftFormAsync(session, accessEpoch, createdNow, planSavedThisClick, typedAction, actionSaved, targetRole, ex.Message))
                    return;
                if (ex is UnauthorizedAccessException)
                {
                    _gapForm.NoteAccessLost();
                    ResetIdpForm();
                }

                IdpFormErrorText.Text = IdpGapFormState.SaveFailureMessage(
                    planSavedThisClick,
                    actionSaveAttempted,
                    actionSaved,
                    ex.Message);
            }
        }

        private async Task<bool> StopIfSaveLeftFormAsync(
            int session,
            int accessEpoch,
            bool created,
            bool planSaved,
            string typedAction,
            bool actionSaved,
            string targetRole,
            string? error)
        {
            var continuation = _gapForm.ClassifyContinuation(session, accessEpoch);
            if (continuation == IdpSaveContinuation.Current)
                return false;
            if (continuation == IdpSaveContinuation.AccessLost)
                return true;

            var notice = IdpGapFormState.MovedOnSaveNotice(
                created,
                planSaved,
                !string.IsNullOrWhiteSpace(typedAction),
                actionSaved,
                targetRole,
                error);
            if (notice.Success)
                NotificationService.Success(notice.Title, notice.Message);
            else
                NotificationService.Warning(notice.Title, notice.Message);
            await ReloadAsync();
            return true;
        }

        private async void ActivateIdp_Click(object sender, RoutedEventArgs e)
        {
            if (_editingIdpId == null)
                return;
            var session = _gapForm.CaptureSession();
            var accessEpoch = _gapForm.AccessEpoch;
            try
            {
                await _workspace.TransitionIdpStatusAsync(_editingIdpId.Value, IdpStatuses.Active);
                if (await StopIfActivateLeftFormAsync(session, accessEpoch, succeeded: true, error: null))
                    return;
                NotificationService.Success("فعال شد", "برنامه توسعه فردی فعال شد.");
                ResetIdpForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                if (await StopIfActivateLeftFormAsync(session, accessEpoch, succeeded: false, error: ex.Message))
                    return;
                IdpFormErrorText.Text = ex.Message;
            }
        }

        private async Task<bool> StopIfActivateLeftFormAsync(int session, int accessEpoch, bool succeeded, string? error)
        {
            var continuation = _gapForm.ClassifyContinuation(session, accessEpoch);
            if (continuation == IdpSaveContinuation.Current)
                return false;
            if (continuation == IdpSaveContinuation.AccessLost)
                return true;

            var notice = IdpGapFormState.MovedOnActivateNotice(succeeded, error);
            if (notice.Success)
                NotificationService.Success(notice.Title, notice.Message);
            else
                NotificationService.Warning(notice.Title, notice.Message);
            await ReloadAsync();
            return true;
        }

        private IdpFormDraft ReadIdpDraft()
        {
            var employee = IdpEmployeeCombo.SelectedItem as CareerEmployeeOption;
            var cycle = IdpCycleCombo.SelectedItem as CareerLookupOption;
            return new IdpFormDraft
            {
                Id = _editingIdpId ?? 0,
                EmployeeId = employee?.EmployeeId ?? Guid.Empty,
                EvaluationCycleId = cycle?.Id,
                TargetRoleTitle = IdpRoleBox.Text,
                TargetCareerTrack = IdpTrackCombo.SelectedValue as string ?? CareerTracks.Specialist,
                ReadinessLevel = IdpReadinessCombo.SelectedValue as string ?? ReadinessLevels.NotYetAssessed,
                Status = IdpStatusCombo.SelectedValue as string ?? IdpStatuses.Draft,
                NextReviewDate = IdpReviewDatePicker.SelectedDate
            };
        }

        private void AppealEmployee_Changed(object sender, SelectionChangedEventArgs e) => BindAppealAttempts();

        private void AppealAttempt_Changed(object sender, SelectionChangedEventArgs e) => BindAppealWindow();

        private void BindAppealAttempts()
        {
            if (_appeals == null)
                return;
            var employeeId = (AppealEmployeeCombo.SelectedItem as CareerEmployeeOption)?.EmployeeId;
            var attempts = employeeId == null
                ? _appeals.Attempts
                : _appeals.Attempts.Where(item => item.EmployeeId == employeeId.Value).ToList();
            AppealAttemptCombo.ItemsSource = attempts;
            if (AppealAttemptCombo.SelectedIndex < 0 && attempts.Count > 0)
                AppealAttemptCombo.SelectedIndex = 0;
            BindAppealWindow();
        }

        private void BindAppealWindow()
        {
            var attempt = AppealAttemptCombo.SelectedItem as CareerAttemptOption;
            var label = attempt?.AppealWindowLabel ?? string.Empty;
            AppealWindowText.Text = label;
            AppealWindowText.Visibility = string.IsNullOrWhiteSpace(label) ? Visibility.Collapsed : Visibility.Visible;
        }

        private async void SubmitAppeal_Click(object sender, RoutedEventArgs e)
        {
            ClearAppealAuditWarning();
            var employee = AppealEmployeeCombo.SelectedItem as CareerEmployeeOption;
            var attempt = AppealAttemptCombo.SelectedItem as CareerAttemptOption;
            var request = new SubmitAppealRequest
            {
                EmployeeId = employee?.EmployeeId ?? Guid.Empty,
                AttemptId = attempt?.AttemptId ?? Guid.Empty,
                Reason = AppealReasonBox.Text,
                EvidenceSummary = AppealEvidenceBox.Text
            };
            var validation = CareerDevelopmentWorkspaceService.ValidateAppealDraft(request);
            if (validation != null)
            {
                AppealFormErrorText.Text = validation;
                return;
            }

            try
            {
                AppealFormErrorText.Text = string.Empty;
                var created = await _workspace.SubmitAppealAsync(request);
                NotificationService.Success("اعتراض ثبت شد", created.EmployeeName);
                AppealReasonBox.Text = string.Empty;
                AppealEvidenceBox.Text = string.Empty;
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                AppealFormErrorText.Text = ex.Message;
            }
        }

        private void AppealRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not int id)
                return;
            var row = _appeals?.Appeals.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;
            var selectionChanged = _selectedAppealId != row.Id;
            if (selectionChanged)
                ClearAppealAuditWarning();
            _selectedAppealId = row.Id;
            SelectedAppealText.Text = row.EmployeeName + " · " + row.StatusLabel + " · " + row.ReasonPreview;
            if (!string.IsNullOrWhiteSpace(row.ReviewBlockedReason))
                SelectedAppealText.Text += " · " + row.ReviewBlockedReason;
            else if (!string.IsNullOrWhiteSpace(row.SelfReviewHint))
                SelectedAppealText.Text += " · " + row.SelfReviewHint;
            AssignReviewerButton.IsEnabled = row.CanAssignReviewer;
            ResolveAppealButton.IsEnabled = row.CanResolve;
            if (selectionChanged)
                ReviewNotesBox.Text = row.ReviewNotes ?? string.Empty;
            else if (string.IsNullOrWhiteSpace(ReviewNotesBox.Text))
                ReviewNotesBox.Text = row.ReviewNotes ?? string.Empty;
        }

        private async void AssignReviewer_Click(object sender, RoutedEventArgs e)
        {
            ClearAppealAuditWarning();
            if (_selectedAppealId == null)
            {
                AppealFormErrorText.Text = "ابتدا یک اعتراض را انتخاب کنید.";
                return;
            }

            var reviewer = ReviewerCombo.SelectedItem as CareerEmployeeOption;
            if (reviewer == null)
            {
                AppealFormErrorText.Text = "بازبین مستقل را انتخاب کنید.";
                return;
            }

            try
            {
                AppealFormErrorText.Text = string.Empty;
                var assigned = await _workspace.AssignReviewerAsync(_selectedAppealId.Value, reviewer.EmployeeId, ReviewNotesBox.Text);
                NotificationService.Success("ارجاع شد", reviewer.Name);
                await ReloadPreservingAppealAuditWarningAsync(assigned.AuditWarning);
            }
            catch (Exception ex)
            {
                AppealFormErrorText.Text = ex.Message;
            }
        }

        private async void ResolveAppeal_Click(object sender, RoutedEventArgs e)
        {
            ClearAppealAuditWarning();
            if (_selectedAppealId == null)
            {
                AppealFormErrorText.Text = "ابتدا یک اعتراض را انتخاب کنید.";
                return;
            }

            decimal? newScore = null;
            if (!string.IsNullOrWhiteSpace(AdjustedScoreBox.Text) &&
                decimal.TryParse(AdjustedScoreBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
            {
                newScore = parsed;
            }

            try
            {
                AppealFormErrorText.Text = string.Empty;
                var resolved = await _workspace.ResolveAppealAsync(new ResolveAppealRequest
                {
                    AppealId = _selectedAppealId.Value,
                    Status = ResolutionStatusCombo.SelectedValue as string ?? AppealStatuses.Upheld,
                    ReviewNotes = ReviewNotesBox.Text,
                    NewScore = newScore
                });
                NotificationService.Success("تصمیم ثبت شد", "وضعیت اعتراض به‌روز شد.");
                ReviewNotesBox.Text = string.Empty;
                AdjustedScoreBox.Text = string.Empty;
                await ReloadPreservingAppealAuditWarningAsync(resolved.AuditWarning);
            }
            catch (Exception ex)
            {
                AppealFormErrorText.Text = ex.Message;
            }
        }

        private async void RecordCalibration_Click(object sender, RoutedEventArgs e)
        {
            ClearAppealAuditWarning();
            var attempt = CalibrationAttemptCombo.SelectedItem as CareerAttemptOption;
            if (attempt == null)
            {
                AppealFormErrorText.Text = CareerDevelopmentWorkspaceService.MissingAttemptMessage;
                return;
            }

            if (!decimal.TryParse(CalibrationScoreBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var score))
            {
                AppealFormErrorText.Text = "نمره جدید معتبر نیست.";
                return;
            }

            try
            {
                AppealFormErrorText.Text = string.Empty;
                await _workspace.RecordCalibrationAsync(new CalibrationAdjustmentRequest
                {
                    AttemptId = attempt.AttemptId,
                    NewScore = score,
                    Reason = CalibrationReasonBox.Text,
                    ApprovedBy = CalibrationApproverBox.Text
                });
                NotificationService.Success("کالیبراسیون ثبت شد", attempt.Label);
                CalibrationScoreBox.Text = string.Empty;
                CalibrationReasonBox.Text = string.Empty;
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                AppealFormErrorText.Text = ex.Message;
            }
        }

        private async Task ReloadPreservingAppealAuditWarningAsync(string? warning)
        {
            _appealAuditWarning = warning;
            _preserveAppealAuditWarning = !string.IsNullOrWhiteSpace(warning);
            try
            {
                await ReloadAsync();
            }
            finally
            {
                _preserveAppealAuditWarning = false;
            }
        }

        private void ShowPreservedAppealAuditWarning()
        {
            if (_preserveAppealAuditWarning && !string.IsNullOrWhiteSpace(_appealAuditWarning))
                AppealFormErrorText.Text = _appealAuditWarning;
        }

        private void ClearAppealAuditWarning()
        {
            var previous = _appealAuditWarning;
            _appealAuditWarning = null;
            _preserveAppealAuditWarning = false;
            if (!string.IsNullOrWhiteSpace(previous) &&
                string.Equals(AppealFormErrorText.Text, previous, StringComparison.Ordinal))
            {
                AppealFormErrorText.Text = string.Empty;
            }
        }

        private async Task RefreshSelectedIdpContextAfterReloadAsync()
        {
            var planId = _idpContext.SelectedPlanId ?? _selectedIdpId;
            if (planId is int selectedPlanId)
            {
                var row = _idps?.Plans.FirstOrDefault(item => item.Id == selectedPlanId);
                if (row == null)
                {
                    ClearIdpContext(accessLost: false);
                    return;
                }

                _selectedIdpId = row.Id;
                await LoadIdpContextAsync(row.Id, row.EmployeeId);
                return;
            }

            if (_idpContext.SelectedEmployeeId != Guid.Empty && _editingIdpId == null)
                await LoadIdpContextAsync(null, _idpContext.SelectedEmployeeId);
        }

        private async Task LoadIdpContextAsync(int? planId, Guid employeeId)
        {
            var generation = 0;
            var accessEpoch = _idpContext.AccessEpoch;
            try
            {
                generation = _idpContext.BeginLoad(planId, employeeId);
                ApplyIdpContextToUi();
                var snapshot = await _workspace.LoadSelectedIdpContextAsync(planId, employeeId);
                if (!_idpContext.TryApply(generation, accessEpoch, planId, employeeId, snapshot))
                    return;
                ApplyIdpContextToUi();
            }
            catch (Exception ex)
            {
                if (_idpContext.ShouldIgnoreLateResult(generation, accessEpoch))
                    return;
                if (ex is UnauthorizedAccessException)
                {
                    ClearIdpContext(accessLost: true, refusalText: ex.Message);
                    ApplyIdpContextToUi();
                    return;
                }

                if (!_idpContext.TryApplyError(generation, accessEpoch, planId, employeeId, ex.Message))
                    return;
                ApplyIdpContextToUi();
            }
        }

        private void ClearIdpContext(bool accessLost, string? refusalText = null)
        {
            _selectedIdpId = null;
            if (accessLost)
                _idpContext.NoteAccessLost(refusalText);
            else
                _idpContext.Clear();
            ApplyIdpContextToUi();
        }

        private void ApplyIdpContextToUi()
        {
            if (IdpContextCard == null)
                return;

            IdpContextErrorText.Text = _idpContext.ErrorText ?? string.Empty;
            var snapshot = _idpContext.Snapshot;
            if (snapshot == null)
            {
                IdpContextBody.Visibility = Visibility.Collapsed;
                IdpContextOnlyText.Visibility = Visibility.Collapsed;
                IdpContextHintText.Visibility = string.IsNullOrWhiteSpace(_idpContext.ErrorText)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                IdpContextHintText.Text = _idpContext.IsLoading
                    ? "در حال بارگذاری زمینه برنامه و موانع..."
                    : IdpProgressBarrierLabels.SelectPlanOrEmployee;
                IdpContextDueItems.ItemsSource = null;
                IdpContextBarrierItems.ItemsSource = null;
                return;
            }

            IdpContextHintText.Visibility = Visibility.Collapsed;
            IdpContextOnlyText.Visibility = Visibility.Visible;
            IdpContextOnlyText.Text = snapshot.ContextOnlyLabel;
            IdpContextBody.Visibility = Visibility.Visible;
            IdpContextEmployeeText.Text = snapshot.EmployeeName;
            IdpContextCycleText.Text = snapshot.CycleContextLabel
                + " چرخه برنامه: " + snapshot.PlanCycleLabel
                + " · چرخه بعد: " + snapshot.NextCycleLabel;
            IdpContextStatusText.Text = "وضعیت برنامه: " + snapshot.PlanStatusLabel;
            IdpContextProgressText.Text = snapshot.ProgressSummaryLabel;
            IdpContextCancelledText.Text = snapshot.CancelledSummaryLabel;
            IdpContextOverdueText.Text = snapshot.OverdueSummaryLabel;
            IdpContextUnknownDueText.Text = snapshot.UnknownDueSummaryLabel;
            IdpContextDueItems.ItemsSource = snapshot.OpenActionDueRows;
            IdpContextBarrierSectionText.Text = snapshot.BarrierSectionLabel;
            IdpContextBarrierEmptyText.Text = snapshot.BarrierEmptyLabel;
            IdpContextBarrierEmptyText.Visibility = string.IsNullOrWhiteSpace(snapshot.BarrierEmptyLabel)
                ? Visibility.Collapsed
                : Visibility.Visible;
            IdpContextBarrierItems.ItemsSource = snapshot.Barriers;
        }

        private static int ParseLevel(string? text, int fallback)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : fallback;

        private static bool TryParseRequiredLevel(string? text, out int value)
            => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= 1 and <= 5;
    }
}
