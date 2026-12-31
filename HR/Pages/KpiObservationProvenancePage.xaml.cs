using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class KpiObservationProvenancePage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly KpiObservationService _observations;
        private readonly Guid? _initialEmployeeId;
        private bool _busy;
        private bool _reloadQueued;
        private bool _suppressSelection;
        private int _loadSeq;

        public event Action<Page>? NavigationRequested;

        public KpiObservationProvenancePage(
            IDbContextFactory<PersonnelDbContext> dbContextFactory,
            Guid? employeeId = null)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _initialEmployeeId = employeeId;
            _observations = new KpiObservationService(dbContextFactory);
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
                var employees = await _observations.ListEmployeesAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;

                BindEmployees(employees);
                if (EmployeeBox.SelectedValue is Guid employeeId)
                    await LoadEmployeeAsync(employeeId, loadSeq);
                else
                    ShowEmpty();
            }
            catch (UnauthorizedAccessException ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
                ShowEmpty();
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
                await ReloadAsync();
            }
        }

        private void BindEmployees(IReadOnlyList<KpiObservationEmployeeOption> employees)
        {
            _suppressSelection = true;
            try
            {
                EmployeeBox.ItemsSource = employees;
                if (employees.Count == 0)
                {
                    EmployeeBox.SelectedIndex = -1;
                    return;
                }

                if (_initialEmployeeId is Guid initial && employees.Any(item => item.EmployeeId == initial))
                    EmployeeBox.SelectedValue = initial;
                else if (AuthSession.Current?.EmployeeId is Guid self
                    && employees.Any(item => item.EmployeeId == self))
                    EmployeeBox.SelectedValue = self;
                else if (EmployeeBox.SelectedValue is Guid current
                    && employees.Any(item => item.EmployeeId == current))
                    EmployeeBox.SelectedValue = current;
                else
                    EmployeeBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressSelection = false;
            }
        }

        private async Task LoadEmployeeAsync(Guid employeeId, int loadSeq)
        {
            var cycles = await _observations.ListCyclesAsync(employeeId);
            if (!IsCurrentLoad(loadSeq))
                return;

            BindCycles(cycles);
            if (CycleBox.SelectedValue is Guid cycleId)
                await LoadProvenanceAsync(employeeId, cycleId, loadSeq);
            else
                ShowEmpty();
        }

        private void BindCycles(IReadOnlyList<KpiObservationCycleOption> cycles)
        {
            _suppressSelection = true;
            try
            {
                CycleBox.ItemsSource = cycles;
                EmptyCyclesText.Visibility = cycles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                CycleBox.Visibility = cycles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (cycles.Count == 0)
                {
                    CycleBox.SelectedIndex = -1;
                    return;
                }

                if (CycleBox.SelectedValue is Guid current && cycles.Any(item => item.CycleId == current))
                    CycleBox.SelectedValue = current;
                else
                    CycleBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressSelection = false;
            }
        }

        private async Task LoadProvenanceAsync(Guid employeeId, Guid cycleId, int loadSeq)
        {
            var provenance = await _observations.GetProvenanceAsync(employeeId, cycleId);
            if (!IsCurrentLoad(loadSeq))
                return;

            HeaderCard.Visibility = Visibility.Visible;
            EmployeeNameText.Text = provenance.EmployeeName + " · " + provenance.CycleTitle;
            VersionText.Text = "نسخه " + provenance.VersionNumber + " · " + provenance.ProfileCode + " · " + provenance.ProfileTitle
                + " · شناسه نسخه " + provenance.JobProfileVersionId;
            ScoreText.Text = provenance.Evaluation == null
                ? "نمره محاسبه نشد."
                : "نمره وزنی: " + provenance.Evaluation.WeightedScore.ToString("0.####", CultureInfo.InvariantCulture);
            ReproduceText.Text = "بازتولید از نسخه " + provenance.JobProfileVersionId
                + " و مشاهده‌ها: " + string.Join(", ", provenance.ObservationIds);
            ObservationItems.ItemsSource = provenance.Observations;
            EmptyObservationsText.Visibility = provenance.Observations.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            RecordCard.Visibility = provenance.CanRecord ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowEmpty()
        {
            HeaderCard.Visibility = Visibility.Collapsed;
            RecordCard.Visibility = Visibility.Collapsed;
            ObservationItems.ItemsSource = null;
            EmptyObservationsText.Visibility = Visibility.Visible;
            EmployeeNameText.Text = string.Empty;
            VersionText.Text = string.Empty;
            ScoreText.Text = string.Empty;
            ReproduceText.Text = string.Empty;
        }

        private int BeginLoad() => ++_loadSeq;

        private bool IsCurrentLoad(int loadSeq) => _loadSeq == loadSeq;

        private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (PermissionRuntime.Has(PermissionKeys.JobProfilesRead))
                NavigationRequested?.Invoke(new JobProfilesPage(_dbContextFactory));
            else
                NavigationRequested?.Invoke(new DashboardPage(_dbContextFactory));
        }

        private async void EmployeeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection || EmployeeBox.SelectedValue is not Guid employeeId)
                return;

            var loadSeq = BeginLoad();
            try
            {
                StatusText.Text = string.Empty;
                await LoadEmployeeAsync(employeeId, loadSeq);
            }
            catch (Exception ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
            }
        }

        private async void CycleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection
                || EmployeeBox.SelectedValue is not Guid employeeId
                || CycleBox.SelectedValue is not Guid cycleId)
                return;

            var loadSeq = BeginLoad();
            try
            {
                StatusText.Text = string.Empty;
                await LoadProvenanceAsync(employeeId, cycleId, loadSeq);
            }
            catch (Exception ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
            }
        }

        private async void Record_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeeBox.SelectedValue is not Guid employeeId || CycleBox.SelectedValue is not Guid cycleId)
                return;

            try
            {
                StatusText.Text = string.Empty;
                decimal? raw = null;
                if (!string.IsNullOrWhiteSpace(RawValueBox.Text))
                {
                    if (!decimal.TryParse(RawValueBox.Text.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                        && !decimal.TryParse(RawValueBox.Text.Trim(), NumberStyles.Number, CultureInfo.CurrentCulture, out parsed))
                    {
                        StatusText.Text = "مقدار خام معتبر نیست.";
                        return;
                    }

                    raw = parsed;
                }

                var start = DateTime.UtcNow.Date;
                var end = DateTime.UtcNow.Date;
                await using (var db = await _dbContextFactory.CreateDbContextAsync())
                {
                    var stored = await db.EvaluationCycles.AsNoTracking()
                        .FirstOrDefaultAsync(item => item.Id == cycleId);
                    if (stored != null)
                    {
                        start = stored.StartDate;
                        end = stored.EndDate;
                    }
                }

                await _observations.RecordAsync(new KpiObservationDraft
                {
                    EmployeeId = employeeId,
                    EvaluationCycleId = cycleId,
                    KpiCode = KpiCodeBox.Text,
                    PeriodStart = start,
                    PeriodEnd = end,
                    RawValue = raw,
                    Unit = UnitBox.Text,
                    SourceKind = KpiObservationSourceKinds.Manual,
                    ObservedAt = DateTime.UtcNow
                });
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }
    }
}
