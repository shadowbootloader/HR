using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class JobProfilesPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly JobProfilesWorkspaceService _workspace;
        private JobProfilesListSnapshot? _snapshot;
        private Guid? _editingId;
        private bool _editingActive = true;
        private string _statusFilter = JobProfileUiLabels.AllFilter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;
        private readonly SearchDebounce _searchDebounce = new();
        private readonly ObservableCollection<JobProfileKpiEditorRow> _kpis = new();
        private readonly ObservableCollection<JobProfileCompetencyEditorRow> _competencies = new();

        public JobProfilesPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _workspace = new JobProfilesWorkspaceService(dbContextFactory);
            InitializeComponent();
            KpiItems.ItemsSource = _kpis;
            CompetencyItems.ItemsSource = _competencies;
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.JobProfilesWrite));
            ResetForm();

            Loaded += async (_, _) => await ReloadAsync();
        }

        public async Task ReloadAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                _snapshot = await _workspace.LoadListAsync(ReadFilter());
                ApplyManageVisibility(_snapshot.CanManage);
                BindLookups(_snapshot);
                BindMetrics(_snapshot.Metrics);
                ProfileItems.ItemsSource = _snapshot.Profiles;
                CountText.Text = JobProfileUiLabels.ToPersianDigits(_snapshot.Profiles.Count) + " شناسنامه";
                BindEmptyState(_snapshot);
                if (_editingId is Guid editingId)
                    await BindDetailAsync(editingId, keepFormTab: true);
            }
            catch (Exception ex)
            {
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

        private void ApplyManageVisibility(bool canManage)
        {
            var visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            NewProfileButton.Visibility = visibility;
            SaveButton.Visibility = visibility;
            SaveKpisButton.Visibility = visibility;
            SaveCompetenciesButton.Visibility = visibility;
            AddKpiButton.Visibility = visibility;
            AddCompetencyButton.Visibility = visibility;
            ToggleActiveButton.Visibility = canManage && _editingId != null ? Visibility.Visible : Visibility.Collapsed;
            SetFormEnabled(canManage);
        }

        private void BindLookups(JobProfilesListSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                var selectedDepartment = (DepartmentFilterCombo.SelectedItem as JobProfileDepartmentOption)?.Id;
                DepartmentFilterCombo.ItemsSource = snapshot.Departments;
                DepartmentFilterCombo.SelectedItem = snapshot.Departments.FirstOrDefault(item => item.Id == selectedDepartment)
                    ?? snapshot.Departments.FirstOrDefault();

                var selectedFamily = (FamilyFilterCombo.SelectedItem as JobProfileFamilyOption)?.Value;
                FamilyFilterCombo.ItemsSource = snapshot.JobFamilies;
                FamilyFilterCombo.SelectedItem = snapshot.JobFamilies.FirstOrDefault(item => item.Value == selectedFamily)
                    ?? snapshot.JobFamilies.FirstOrDefault();

                FamilyBox.ItemsSource = snapshot.JobFamilyChoices;
                TrackBox.ItemsSource = snapshot.CareerTrackChoices;
                LevelBox.ItemsSource = snapshot.LevelChoices;

                var formDepartments = new List<JobProfileDepartmentOption>
                {
                    new() { Id = null, Title = "بدون واحد" }
                };
                formDepartments.AddRange(snapshot.Departments.Where(item => item.Id != null));
                var selectedFormDepartment = (DepartmentBox.SelectedItem as JobProfileDepartmentOption)?.Id;
                DepartmentBox.ItemsSource = formDepartments;
                DepartmentBox.SelectedItem = formDepartments.FirstOrDefault(item => item.Id == selectedFormDepartment)
                    ?? formDepartments[0];

                if (FamilyBox.SelectedValue == null && snapshot.JobFamilyChoices.Count > 0)
                    FamilyBox.SelectedValue = JobFamilies.Technical;
                if (TrackBox.SelectedValue == null && snapshot.CareerTrackChoices.Count > 0)
                    TrackBox.SelectedValue = CareerTracks.Specialist;
                if (LevelBox.SelectedValue == null)
                    LevelBox.SelectedValue = "1";
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(JobProfileListMetrics metrics)
        {
            KpiTotal.Text = metrics.TotalLabel;
            KpiActive.Text = metrics.ActiveLabel;
            KpiCoverage.Text = metrics.CoverageLabel;
            KpiConfigured.Text = metrics.KpiAndCriticalLabel;
        }

        private void BindEmptyState(JobProfilesListSnapshot snapshot)
        {
            var empty = snapshot.Profiles.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty)
                return;

            if (snapshot.CatalogIsEmpty)
            {
                EmptyTitle.Text = "هنوز شناسنامه شغلی ثبت نشده است.";
                EmptyHint.Text = snapshot.CanManage
                    ? "با «شناسنامه شغل جدید» اولین نقش سازمانی را بسازید."
                    : "پس از ثبت شناسنامه توسط منابع انسانی، فهرست اینجا نمایش داده می‌شود.";
            }
            else
            {
                EmptyTitle.Text = "شناسنامه‌ای با این فیلتر پیدا نشد.";
                EmptyHint.Text = "عبارت جستجو، واحد، خانواده شغلی یا وضعیت را تغییر دهید.";
            }
        }

        private JobProfileListFilter ReadFilter()
        {
            var department = DepartmentFilterCombo.SelectedItem as JobProfileDepartmentOption;
            var family = FamilyFilterCombo.SelectedItem as JobProfileFamilyOption;
            return new JobProfileListFilter
            {
                SearchText = SearchBox.Text,
                DepartmentId = department?.Id,
                JobFamily = family?.Value,
                Status = _statusFilter
            };
        }

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(ReloadAsync);
        }

        private async void StatusFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string status)
                return;

            _statusFilter = status;
            StatusAllButton.Style = (Style)FindResource(status == JobProfileUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            StatusActiveButton.Style = (Style)FindResource(status == JobProfileUiLabels.ActiveFilter ? "FilterPillActive" : "FilterPill");
            StatusInactiveButton.Style = (Style)FindResource(status == JobProfileUiLabels.InactiveFilter ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new DepartmentsPage(_dbContextFactory));

        private void AiRoleFit_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AiWorkspacePage(_dbContextFactory));

        private void KpiProvenance_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new KpiObservationProvenancePage(_dbContextFactory));

        private void NewProfile_Click(object sender, RoutedEventArgs e) => ResetForm();

        private void ResetForm()
        {
            _editingId = null;
            _editingActive = true;
            FormTitle.Text = "شناسنامه شغل جدید";
            FormHint.Text = "شناسه یکتا، عنوان، خانواده شغلی و سطح را وارد کنید. پس از ثبت می‌توانید KPI و شایستگی را ذخیره کنید.";
            AssignmentText.Text = string.Empty;
            CodeBox.Text = string.Empty;
            TitleBox.Text = string.Empty;
            PurposeBox.Text = string.Empty;
            ResponsibilitiesBox.Text = string.Empty;
            AuthorityBox.Text = string.Empty;
            ActiveCheck.IsChecked = true;
            FamilyBox.SelectedValue = JobFamilies.Technical;
            TrackBox.SelectedValue = CareerTracks.Specialist;
            LevelBox.SelectedValue = "1";
            if (DepartmentBox.Items.Count > 0)
                DepartmentBox.SelectedIndex = 0;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ثبت شناسنامه شغل";
            ToggleActiveButton.Visibility = Visibility.Collapsed;
            _kpis.Clear();
            _competencies.Clear();
            UpdateWeightBadge();
            FormTabs.SelectedIndex = 0;
            SetChildEditorsEnabled(false);
            CodeBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadDraft();
            var validation = JobProfilesWorkspaceService.ValidateDraft(draft);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                if (_editingId == null)
                {
                    var created = await _workspace.CreateAsync(draft);
                    NotificationService.Success("شناسنامه شغل ثبت شد", created.Title);
                    _editingId = created.Id;
                    await ReloadAsync();
                    await BindDetailAsync(created.Id, keepFormTab: false);
                }
                else
                {
                    await _workspace.UpdateAsync(draft);
                    NotificationService.Success("شناسنامه شغل به‌روز شد", draft.Title);
                    await ReloadAsync();
                }
            }
            catch (Exception ex)
            {
                FormErrorText.Text = SaveErrorText(ex);
            }
        }

        private async void SaveKpis_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
            {
                FormErrorText.Text = "ابتدا شناسنامه شغل را ثبت کنید.";
                return;
            }

            var drafts = new List<JobProfileKpiDraft>();
            foreach (var row in _kpis)
            {
                if (!row.TryRead(out var draft, out var error))
                {
                    FormErrorText.Text = error;
                    return;
                }

                drafts.Add(draft);
            }

            var validation = JobProfilesWorkspaceService.ValidateKpis(drafts);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                await _workspace.SetKpisAsync(_editingId.Value, drafts);
                NotificationService.Success("KPIها ذخیره شد", TitleBox.Text);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = SaveErrorText(ex);
            }
        }

        private async void SaveCompetencies_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
            {
                FormErrorText.Text = "ابتدا شناسنامه شغل را ثبت کنید.";
                return;
            }

            var drafts = _competencies.Select(item => item.ToDraft()).ToList();
            var validation = JobProfilesWorkspaceService.ValidateCompetencies(drafts);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                await _workspace.SetCompetencyRequirementsAsync(_editingId.Value, drafts);
                NotificationService.Success("شایستگی‌ها ذخیره شد", TitleBox.Text);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = SaveErrorText(ex);
            }
        }

        private async void ToggleActive_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;
            await ToggleAsync(_editingId.Value, TitleBox.Text, _editingActive);
        }

        private void ProfileRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Guid id)
                _ = BeginEditAsync(id);
        }

        private void EditRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement element && element.Tag is Guid id)
                _ = BeginEditAsync(id);
        }

        private async void ToggleRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not JobProfileListRow row)
                return;
            await ToggleAsync(row.Id, row.Title, row.IsActive);
        }

        private async Task ToggleAsync(Guid id, string title, bool currentlyActive)
        {
            if (currentlyActive)
            {
                var answer = MessageBox.Show(
                    "شناسنامه «" + title + "» غیرفعال شود؟ پس از آن قابل انتصاب نخواهد بود.",
                    "غیرفعال‌سازی شناسنامه شغل",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return;
            }

            try
            {
                await _workspace.SetActiveAsync(id, !currentlyActive);
                NotificationService.Success(
                    currentlyActive ? "غیرفعال شد" : "فعال شد",
                    title);
                if (_editingId == id)
                    ResetForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                var message = SaveErrorText(ex);
                FormErrorText.Text = message;
                StatusText.Text = message;
            }
        }

        private static string SaveErrorText(Exception ex)
            => EmployeeSaveDeadlock.IsSqlDeadlock(ex)
                ? EmployeeSaveDeadlock.NothingSavedRetryMessage
                : ex.Message;

        private async Task BeginEditAsync(Guid id)
        {
            try
            {
                FormErrorText.Text = string.Empty;
                await BindDetailAsync(id, keepFormTab: false);
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
            }
        }

        private async Task BindDetailAsync(Guid id, bool keepFormTab)
        {
            var detail = await _workspace.LoadDetailAsync(id);
            var selectedTab = FormTabs.SelectedIndex;
            _editingId = detail.Profile.Id;
            _editingActive = detail.Profile.IsActive;
            FormTitle.Text = detail.Profile.IsActive ? "ویرایش شناسنامه شغل" : "شناسنامه غیرفعال";
            FormHint.Text = detail.CanManage
                ? "اطلاعات نقش را ذخیره کنید؛ KPI و شایستگی پس از ثبت شناسنامه قابل ویرایش هستند."
                : "این شناسنامه فقط برای مشاهده است.";
            AssignmentText.Text = detail.ActiveAssignmentLabel + " · " + detail.DepartmentLabel;
            CodeBox.Text = detail.Profile.Code;
            TitleBox.Text = detail.Profile.Title;
            FamilyBox.SelectedValue = detail.Profile.JobFamily;
            TrackBox.SelectedValue = detail.Profile.CareerTrack;
            LevelBox.SelectedValue = detail.Profile.Level.ToString(CultureInfo.InvariantCulture);
            PurposeBox.Text = detail.Profile.Purpose ?? string.Empty;
            ResponsibilitiesBox.Text = detail.Profile.Responsibilities ?? string.Empty;
            AuthorityBox.Text = detail.Profile.AuthorityLimits ?? string.Empty;
            ActiveCheck.IsChecked = detail.Profile.IsActive;
            if (DepartmentBox.ItemsSource is IEnumerable<JobProfileDepartmentOption> departments)
            {
                DepartmentBox.SelectedItem = departments.FirstOrDefault(item => item.Id == detail.Profile.DepartmentId)
                    ?? departments.FirstOrDefault();
            }

            SaveButton.Content = "ذخیره تغییرات";
            ToggleActiveButton.Visibility = detail.CanManage ? Visibility.Visible : Visibility.Collapsed;
            ToggleActiveButton.Content = detail.Profile.IsActive ? "غیرفعال‌سازی شناسنامه" : "فعال‌سازی شناسنامه";

            _kpis.Clear();
            foreach (var kpi in detail.Kpis)
                _kpis.Add(JobProfileKpiEditorRow.From(kpi, _snapshot));
            _competencies.Clear();
            foreach (var req in detail.Competencies)
                _competencies.Add(JobProfileCompetencyEditorRow.From(req, _snapshot));
            UpdateWeightBadge();
            SetChildEditorsEnabled(true);
            SetFormEnabled(detail.CanManage);
            FormTabs.SelectedIndex = keepFormTab ? selectedTab : 0;
        }

        private void AddKpi_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
            {
                FormErrorText.Text = "ابتدا شناسنامه شغل را ثبت کنید.";
                return;
            }

            _kpis.Add(JobProfileKpiEditorRow.Create(_snapshot));
            UpdateWeightBadge();
        }

        private void RemoveKpi_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is JobProfileKpiEditorRow row)
                _kpis.Remove(row);
            UpdateWeightBadge();
        }

        private void AddCompetency_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
            {
                FormErrorText.Text = "ابتدا شناسنامه شغل را ثبت کنید.";
                return;
            }

            _competencies.Add(JobProfileCompetencyEditorRow.Create(_snapshot));
        }

        private void RemoveCompetency_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is JobProfileCompetencyEditorRow row)
                _competencies.Remove(row);
        }

        private void KpiWeight_Changed(object sender, TextChangedEventArgs e) => UpdateWeightBadge();

        private void Critical_Changed(object sender, RoutedEventArgs e)
        {
            if (sender is CheckBox check && check.DataContext is JobProfileCompetencyEditorRow row)
                row.RefreshCriticalBadge();
        }

        private void UpdateWeightBadge()
        {
            decimal total = 0m;
            foreach (var row in _kpis)
            {
                if (JobProfileKpiEditorRow.TryParseDecimal(row.WeightText, out var weight))
                    total += weight;
            }

            WeightTotalText.Text = "مجموع وزن: " + JobProfileUiLabels.PercentLabel(total);
            WeightTotalText.Foreground = total == 100m || _kpis.Count == 0
                ? System.Windows.Media.Brushes.Cyan
                : System.Windows.Media.Brushes.Orange;
        }

        private void SetChildEditorsEnabled(bool enabled)
        {
            AddKpiButton.IsEnabled = enabled;
            SaveKpisButton.IsEnabled = enabled;
            AddCompetencyButton.IsEnabled = enabled;
            SaveCompetenciesButton.IsEnabled = enabled;
        }

        private void SetFormEnabled(bool enabled)
        {
            CodeBox.IsEnabled = enabled;
            TitleBox.IsEnabled = enabled;
            FamilyBox.IsEnabled = enabled;
            TrackBox.IsEnabled = enabled;
            LevelBox.IsEnabled = enabled;
            DepartmentBox.IsEnabled = enabled;
            PurposeBox.IsEnabled = enabled;
            ResponsibilitiesBox.IsEnabled = enabled;
            AuthorityBox.IsEnabled = enabled;
            ActiveCheck.IsEnabled = enabled;
        }

        private JobProfileFormDraft ReadDraft()
        {
            var levelText = LevelBox.SelectedValue as string ?? "1";
            _ = int.TryParse(levelText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level);
            return new JobProfileFormDraft
            {
                Id = _editingId ?? Guid.Empty,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                JobFamily = FamilyBox.SelectedValue as string ?? JobFamilies.Technical,
                CareerTrack = TrackBox.SelectedValue as string ?? CareerTracks.Specialist,
                Level = level,
                Purpose = PurposeBox.Text,
                Responsibilities = ResponsibilitiesBox.Text,
                AuthorityLimits = AuthorityBox.Text,
                DepartmentId = (DepartmentBox.SelectedItem as JobProfileDepartmentOption)?.Id,
                IsActive = ActiveCheck.IsChecked == true
            };
        }
    }

    public sealed class JobProfileKpiEditorRow : INotifyPropertyChanged
    {
        private string _code = string.Empty;
        private string _title = string.Empty;
        private string _dimension = JobProfileKpiDimensions.Quantity;
        private string _weightText = "0";
        private bool _isReverseScored;
        private string _minText = "0";
        private string _targetText = "0";
        private string _maxText = "0";
        private string? _dataSource;
        private string? _unit;
        private string _missingDataPolicy = JobProfileMissingDataPolicies.Zero;

        public Guid Id { get; set; }
        public IReadOnlyList<JobProfileChoiceOption> DimensionChoices { get; init; } = JobProfileUiLabels.DimensionChoices();
        public IReadOnlyList<JobProfileChoiceOption> PolicyChoices { get; init; } = JobProfileUiLabels.MissingDataPolicyChoices();

        public string Code
        {
            get => _code;
            set => SetField(ref _code, value);
        }

        public string Title
        {
            get => _title;
            set => SetField(ref _title, value);
        }

        public string Dimension
        {
            get => _dimension;
            set => SetField(ref _dimension, value);
        }

        public string WeightText
        {
            get => _weightText;
            set => SetField(ref _weightText, value);
        }

        public bool IsReverseScored
        {
            get => _isReverseScored;
            set => SetField(ref _isReverseScored, value);
        }

        public string MinText
        {
            get => _minText;
            set => SetField(ref _minText, value);
        }

        public string TargetText
        {
            get => _targetText;
            set => SetField(ref _targetText, value);
        }

        public string MaxText
        {
            get => _maxText;
            set => SetField(ref _maxText, value);
        }

        public string? DataSource
        {
            get => _dataSource;
            set => SetField(ref _dataSource, value);
        }

        public string? Unit
        {
            get => _unit;
            set => SetField(ref _unit, value);
        }

        public string MissingDataPolicy
        {
            get => _missingDataPolicy;
            set => SetField(ref _missingDataPolicy, value);
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public static JobProfileKpiEditorRow Create(JobProfilesListSnapshot? snapshot)
            => new()
            {
                DimensionChoices = snapshot?.DimensionChoices ?? JobProfileUiLabels.DimensionChoices(),
                PolicyChoices = snapshot?.MissingDataPolicyChoices ?? JobProfileUiLabels.MissingDataPolicyChoices()
            };

        public static JobProfileKpiEditorRow From(JobProfileKpiRow row, JobProfilesListSnapshot? snapshot)
        {
            var editor = Create(snapshot);
            editor.Id = row.Id;
            editor.Code = row.Code;
            editor.Title = row.Title;
            editor.Dimension = row.Dimension;
            editor.WeightText = row.WeightPercent.ToString(CultureInfo.InvariantCulture);
            editor.IsReverseScored = row.IsReverseScored;
            editor.MinText = row.MinAcceptableValue.ToString(CultureInfo.InvariantCulture);
            editor.TargetText = row.TargetValue.ToString(CultureInfo.InvariantCulture);
            editor.MaxText = row.MaxScoreValue.ToString(CultureInfo.InvariantCulture);
            editor.DataSource = row.DataSource;
            editor.Unit = row.Unit;
            editor.MissingDataPolicy = row.MissingDataPolicy;
            return editor;
        }

        public bool TryRead(out JobProfileKpiDraft draft, out string? error)
        {
            draft = new JobProfileKpiDraft();
            if (!TryParseDecimal(WeightText, out var weight) ||
                !TryParseDecimal(MinText, out var min) ||
                !TryParseDecimal(TargetText, out var target) ||
                !TryParseDecimal(MaxText, out var max))
            {
                error = "مقادیر عددی شاخص باید عدد معتبر باشند.";
                return false;
            }

            draft = new JobProfileKpiDraft
            {
                Id = Id,
                Code = Code,
                Title = Title,
                Dimension = Dimension,
                WeightPercent = weight,
                IsReverseScored = IsReverseScored,
                MinAcceptableValue = min,
                TargetValue = target,
                MaxScoreValue = max,
                DataSource = DataSource,
                Unit = Unit,
                MissingDataPolicy = MissingDataPolicy
            };
            error = null;
            return true;
        }

        public static bool TryParseDecimal(string? text, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(text))
                return false;

            var normalized = text.Trim()
                .Replace('۰', '0').Replace('۱', '1').Replace('۲', '2').Replace('۳', '3').Replace('۴', '4')
                .Replace('۵', '5').Replace('۶', '6').Replace('۷', '7').Replace('۸', '8').Replace('۹', '9')
                .Replace('٫', '.').Replace('/', '.');
            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
        }

        private void SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (Equals(field, value))
                return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public sealed class JobProfileCompetencyEditorRow : INotifyPropertyChanged
    {
        private Guid _competencyId;
        private string _requiredLevelValue = "3";
        private bool _isCritical;

        public Guid Id { get; set; }
        public IReadOnlyList<JobProfileCompetencyOption> CompetencyChoices { get; init; } = Array.Empty<JobProfileCompetencyOption>();
        public IReadOnlyList<JobProfileChoiceOption> LevelChoices { get; init; } = JobProfileUiLabels.RequiredLevelChoices();

        public Guid CompetencyId
        {
            get => _competencyId;
            set => SetField(ref _competencyId, value);
        }

        public string RequiredLevelValue
        {
            get => _requiredLevelValue;
            set => SetField(ref _requiredLevelValue, value);
        }

        public bool IsCritical
        {
            get => _isCritical;
            set
            {
                if (!SetField(ref _isCritical, value))
                    return;
                RefreshCriticalBadge();
            }
        }

        public string CriticalLabel { get; private set; } = JobProfileUiLabels.OptionalCompetencyLabel;
        public string CriticalForeground { get; private set; } = "#93C5FD";
        public string CriticalBackground { get; private set; } = "#1E3A8A";
        public string CriticalBorder { get; private set; } = "#3B82F6";

        public event PropertyChangedEventHandler? PropertyChanged;

        public static JobProfileCompetencyEditorRow Create(JobProfilesListSnapshot? snapshot)
            => new()
            {
                CompetencyChoices = snapshot?.Competencies ?? Array.Empty<JobProfileCompetencyOption>(),
                LevelChoices = snapshot?.RequiredLevelChoices ?? JobProfileUiLabels.RequiredLevelChoices(),
                CompetencyId = snapshot?.Competencies.FirstOrDefault()?.Id ?? Guid.Empty
            };

        public static JobProfileCompetencyEditorRow From(JobProfileCompetencyRow row, JobProfilesListSnapshot? snapshot)
        {
            var editor = Create(snapshot);
            editor.Id = row.Id;
            editor.CompetencyId = row.CompetencyId;
            editor.RequiredLevelValue = row.RequiredLevel.ToString(CultureInfo.InvariantCulture);
            editor.IsCritical = row.IsCritical;
            editor.RefreshCriticalBadge();
            return editor;
        }

        public JobProfileCompetencyDraft ToDraft()
        {
            _ = int.TryParse(RequiredLevelValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level);
            return new JobProfileCompetencyDraft
            {
                Id = Id,
                CompetencyId = CompetencyId,
                RequiredLevel = level,
                IsCritical = IsCritical
            };
        }

        public void RefreshCriticalBadge()
        {
            CriticalLabel = IsCritical ? JobProfileUiLabels.CriticalLabel : JobProfileUiLabels.OptionalCompetencyLabel;
            CriticalForeground = IsCritical ? "#FCA5A5" : "#93C5FD";
            CriticalBackground = IsCritical ? "#7F1D1D" : "#1E3A8A";
            CriticalBorder = IsCritical ? "#F87171" : "#3B82F6";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CriticalLabel)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CriticalForeground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CriticalBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CriticalBorder)));
        }

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string? name = null)
        {
            if (Equals(field, value))
                return false;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            return true;
        }
    }
}
