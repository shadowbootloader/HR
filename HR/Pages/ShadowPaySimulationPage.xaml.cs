using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Compensation;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class ShadowPaySimulationPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly IShadowPaySimulationService _workspace;
        private ShadowPayScenarioRecord? _selected;
        private Guid? _selectedScenarioId;
        private Guid? _selectedEmployeeId;
        private bool _busy;
        private bool _writeBusy;
        private bool _reloadQueued;
        private int _loadSeq;
        private int _detailLoadSeq;
        private int _compareLoadSeq;

        public event Action<Page>? NavigationRequested;

        public ShadowPaySimulationPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new ShadowPaySimulationService(dbContextFactory);
            InitializeComponent();
            AsOfDateBox.Text = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ApplyWriteVisibility();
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
                var lookups = await _workspace.LoadLookupsAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;

                BindLookups(lookups);
                ApplyWriteVisibility();
                if (!IsCurrentLoad(loadSeq))
                    return;
                if (_selectedScenarioId is Guid scenarioId)
                    await LoadDetailAsync(scenarioId);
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

        private void BindLookups(ShadowPayLookups lookups)
        {
            var cycles = new List<ShadowPayCycleOption>
            {
                new() { Id = Guid.Empty, Label = ShadowPaySimulationLabels.AllCycles }
            };
            cycles.AddRange(lookups.Cycles);
            CycleBox.ItemsSource = cycles;
            if (CycleBox.SelectedValue == null)
                CycleBox.SelectedValue = Guid.Empty;

            var departments = new List<ShadowPayDepartmentOption>
            {
                new() { Id = 0, Label = ShadowPaySimulationLabels.AllDepartments }
            };
            departments.AddRange(lookups.Departments);
            DepartmentBox.ItemsSource = departments;
            if (DepartmentBox.SelectedValue == null)
                DepartmentBox.SelectedValue = (short)0;

            ScenarioList.ItemsSource = lookups.Scenarios;
            CompareBaseBox.ItemsSource = lookups.Scenarios;
            CompareOtherBox.ItemsSource = lookups.Scenarios;
        }

        private async Task LoadDetailAsync(Guid scenarioId)
        {
            var loadSeq = _loadSeq;
            var detailSeq = ++_detailLoadSeq;
            try
            {
                var record = await _workspace.GetAsync(scenarioId);
                if (!IsCurrentDetailLoad(loadSeq, detailSeq, scenarioId))
                    return;

                _selected = record;
                _selectedScenarioId = record.Id;
                BindDetail(record);
            }
            catch (Exception ex)
            {
                if (!IsCurrentDetailLoad(loadSeq, detailSeq, scenarioId))
                    return;
                StatusText.Text = ex.Message;
            }
        }

        private void BindDetail(ShadowPayScenarioRecord record)
        {
            KpiEmployees.Text = record.EmployeeCount.ToString(CultureInfo.InvariantCulture);
            KpiCurrent.Text = CompensationUiLabels.Money(record.TotalCurrentSalary);
            KpiSimulated.Text = CompensationUiLabels.Money(record.TotalSimulated);
            KpiDelta.Text = CompensationUiLabels.Money(record.TotalDelta);
            BudgetSummaryText.Text = record.BudgetCap is decimal cap
                ? "سقف بودجه: " + CompensationUiLabels.Money(cap)
                    + " · مجموع تغییر: " + CompensationUiLabels.Money(record.TotalDelta)
                    + " · " + record.BudgetStatusLabel
                : record.BudgetStatusLabel;
            ScoreSourceSummaryText.Text = record.ScoreSourceSummaryLabel;
            DetailTitleText.Text = record.Title + " · " + record.Code
                + (string.IsNullOrWhiteSpace(record.EvaluationCycleTitle) ? string.Empty : " · " + record.EvaluationCycleTitle)
                + (string.IsNullOrWhiteSpace(record.TargetDepartmentTitle) ? string.Empty : " · " + record.TargetDepartmentTitle);
            EmployeeItems.ItemsSource = record.Employees;

            if (_selectedEmployeeId is Guid employeeId)
            {
                var employee = record.Employees.FirstOrDefault(item => item.EmployeeId == employeeId);
                if (employee != null)
                {
                    BindBreakdown(employee);
                    return;
                }
            }

            ClearBreakdown();
        }

        private void BindBreakdown(ShadowPayScenarioEmployeeRecord employee)
        {
            _selectedEmployeeId = employee.EmployeeId;
            BreakdownEmployeeText.Text = employee.EmployeeName + " · " + employee.InputScoreSourceLabel
                + " · " + employee.CurrentSalarySourceLabel;
            BreakdownItems.ItemsSource = employee.Lines;
        }

        private void ClearDetail()
        {
            _selected = null;
            KpiEmployees.Text = "۰";
            KpiCurrent.Text = CompensationUiLabels.Money(0m);
            KpiSimulated.Text = CompensationUiLabels.Money(0m);
            KpiDelta.Text = CompensationUiLabels.Money(0m);
            BudgetSummaryText.Text = "سناریویی انتخاب نشده است.";
            ScoreSourceSummaryText.Text = string.Empty;
            DetailTitleText.Text = string.Empty;
            EmployeeItems.ItemsSource = null;
            ClearBreakdown();
        }

        private void ClearBreakdown()
        {
            BreakdownEmployeeText.Text = "یک کارمند را از فهرست سناریو انتخاب کنید.";
            BreakdownItems.ItemsSource = null;
        }

        private void ApplyWriteVisibility()
        {
            var canRun = ShadowPaySimulationService.CanRun;
            RunFormCard.Visibility = canRun ? Visibility.Visible : Visibility.Collapsed;
            ApplyWriteButtonState();
        }

        private void ApplyWriteButtonState()
        {
            var writesEnabled = !_writeBusy && ShadowPaySimulationService.CanRun;
            TitleBox.IsEnabled = writesEnabled;
            CodeBox.IsEnabled = writesEnabled;
            CycleBox.IsEnabled = writesEnabled;
            DepartmentBox.IsEnabled = writesEnabled;
            AsOfDateBox.IsEnabled = writesEnabled;
            BudgetCapBox.IsEnabled = writesEnabled;
            RunScenarioButton.IsEnabled = writesEnabled;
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
            ++_compareLoadSeq;
            return ++_loadSeq;
        }

        private bool IsCurrentLoad(int loadSeq) => loadSeq == _loadSeq;

        private bool IsCurrentDetailLoad(int loadSeq, int detailSeq, Guid scenarioId)
            => loadSeq == _loadSeq
                && detailSeq == _detailLoadSeq
                && _selectedScenarioId == scenarioId;

        private bool IsCurrentCompareLoad(int compareSeq) => compareSeq == _compareLoadSeq;

        private async void Reload_Click(object sender, RoutedEventArgs e)
            => await ReloadAsync();

        private void BackToCompensation_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new CompensationPoliciesPage(_dbContextFactory));

        private async void ScenarioRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid scenarioId)
                return;
            StatusText.Text = string.Empty;
            _selectedScenarioId = scenarioId;
            _selectedEmployeeId = null;
            await LoadDetailAsync(scenarioId);
        }

        private void EmployeeRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid employeeId)
                return;
            var employee = _selected?.Employees.FirstOrDefault(item => item.EmployeeId == employeeId);
            if (employee == null)
                return;
            BindBreakdown(employee);
        }

        private async void RunScenario_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;

            await RunWriteAsync(async () =>
            {
                try
                {
                    StatusText.Text = string.Empty;
                    var draft = ReadDraft();
                    if (draft == null)
                        return;

                    var created = await _workspace.RunAsync(draft);
                    _selectedScenarioId = created.Id;
                    _selectedEmployeeId = null;
                    await ReloadAsync();
                }
                catch (Exception ex)
                {
                    StatusText.Text = ex.Message;
                }
            });
        }

        private ShadowPayScenarioDraft? ReadDraft()
        {
            var title = (TitleBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(title))
            {
                StatusText.Text = ShadowPaySimulationService.MissingTitleMessage;
                return null;
            }

            DateTime? asOf = null;
            var asOfText = (AsOfDateBox.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(asOfText))
            {
                if (!DateTime.TryParseExact(asOfText, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed)
                    && !DateTime.TryParse(asOfText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed))
                {
                    StatusText.Text = "تاریخ مبنا باید به شکل سال-ماه-روز باشد.";
                    return null;
                }

                asOf = DateTime.SpecifyKind(parsed.Date, DateTimeKind.Utc);
            }

            decimal? budgetCap = null;
            var budgetText = (BudgetCapBox.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(budgetText))
            {
                if (!decimal.TryParse(budgetText, NumberStyles.Number, CultureInfo.InvariantCulture, out var cap) || cap < 0m)
                {
                    StatusText.Text = ShadowPaySimulationService.InvalidBudgetCapMessage;
                    return null;
                }

                budgetCap = cap;
            }

            Guid? cycleId = CycleBox.SelectedValue is Guid cycle && cycle != Guid.Empty ? cycle : null;
            short? departmentId = DepartmentBox.SelectedValue is short department && department > 0 ? department : null;

            return new ShadowPayScenarioDraft
            {
                Title = title,
                Code = string.IsNullOrWhiteSpace(CodeBox.Text) ? null : CodeBox.Text.Trim(),
                EvaluationCycleId = cycleId,
                TargetDepartmentId = departmentId,
                AsOfDateUtc = asOf,
                BudgetCap = budgetCap
            };
        }

        private async void Compare_Click(object sender, RoutedEventArgs e)
        {
            if (CompareBaseBox.SelectedValue is not Guid baseId || baseId == Guid.Empty
                || CompareOtherBox.SelectedValue is not Guid otherId || otherId == Guid.Empty)
            {
                CompareSummaryText.Text = "دو سناریو را برای مقایسه انتخاب کنید.";
                return;
            }

            var compareSeq = ++_compareLoadSeq;
            try
            {
                var comparison = await _workspace.CompareAsync(baseId, otherId);
                if (!IsCurrentCompareLoad(compareSeq))
                    return;
                CompareSummaryText.Text = comparison.SummaryLabel
                    + " · تعداد مبنا: " + comparison.BaseEmployeeCount.ToString(CultureInfo.InvariantCulture)
                    + " · تعداد مقایسه: " + comparison.CompareEmployeeCount.ToString(CultureInfo.InvariantCulture);
                CompareItems.ItemsSource = comparison.Employees;
            }
            catch (Exception ex)
            {
                if (!IsCurrentCompareLoad(compareSeq))
                    return;
                CompareSummaryText.Text = ex.Message;
                CompareItems.ItemsSource = null;
            }
        }
    }
}
