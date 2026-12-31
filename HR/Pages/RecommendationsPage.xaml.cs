using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class RecommendationsPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly RecommendationsWorkspaceService _workspace;
        private RecommendationsWorkspaceSnapshot? _snapshot;
        private string _activeTab = "match";
        private string _targetKind = RecommendationUiLabels.JobProfileTarget;
        private string _talentKind = RecommendationUiLabels.AllFilter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;
        private readonly SearchDebounce _searchDebounce = new();
        private Guid? _selectedEmployeeId;

        public RecommendationsPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new RecommendationsWorkspaceService(dbContextFactory);
            InitializeComponent();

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
                _snapshot = await _workspace.LoadWorkspaceAsync(ReadFilter());
                BindLookups(_snapshot);
                BindMetrics(_snapshot.Metrics);
                BindLists(_snapshot);
                BindEmptyState(_snapshot);
                BindDetail();
                DisclaimerText.Text = _snapshot.GovernanceDisclaimer;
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

        private void BindLookups(RecommendationsWorkspaceSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                var selectedDepartment = (DepartmentFilterCombo.SelectedItem as RecommendationLookupOption)?.Id;
                DepartmentFilterCombo.ItemsSource = snapshot.Departments;
                DepartmentFilterCombo.SelectedItem = snapshot.Departments.FirstOrDefault(item => item.Id == selectedDepartment)
                    ?? snapshot.Departments.FirstOrDefault();

                var selectedCycle = (CycleFilterCombo.SelectedItem as RecommendationLookupOption)?.Id;
                CycleFilterCombo.ItemsSource = snapshot.Cycles;
                CycleFilterCombo.SelectedItem = snapshot.Cycles.FirstOrDefault(item => item.Id == selectedCycle)
                    ?? snapshot.Cycles.FirstOrDefault();

                var selectedProfile = (JobProfileCombo.SelectedItem as JobProfileMatchOption)?.Id ?? snapshot.SelectedJobProfileId;
                JobProfileCombo.ItemsSource = snapshot.JobProfiles;
                JobProfileCombo.SelectedItem = snapshot.JobProfiles.FirstOrDefault(item => item.Id == selectedProfile)
                    ?? snapshot.JobProfiles.FirstOrDefault();

                var selectedProject = (ProjectCombo.SelectedItem as ProjectMatchOption)?.Id ?? snapshot.SelectedProjectId;
                ProjectCombo.ItemsSource = snapshot.Projects;
                ProjectCombo.SelectedItem = snapshot.Projects.FirstOrDefault(item => item.Id == selectedProject)
                    ?? snapshot.Projects.FirstOrDefault();

                var selectedRole = RoleCombo.SelectedItem as string ?? snapshot.SelectedRoleTitle;
                RoleCombo.ItemsSource = snapshot.ProjectRoles;
                RoleCombo.SelectedItem = snapshot.ProjectRoles.FirstOrDefault(item =>
                    string.Equals(item, selectedRole, StringComparison.OrdinalIgnoreCase))
                    ?? snapshot.ProjectRoles.FirstOrDefault();

                ApplyTargetVisibility();
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(RecommendationsMetrics metrics)
        {
            KpiMatches.Text = metrics.MatchSuggestionsLabel;
            KpiRetention.Text = metrics.KeyTalentRetentionRiskLabel;
            KpiGaps.Text = metrics.PriorityCompetencyGapsLabel;
            KpiSuccession.Text = metrics.SuccessionOpportunitiesLabel;
        }

        private void BindLists(RecommendationsWorkspaceSnapshot snapshot)
        {
            MatchItems.ItemsSource = snapshot.Matches;
            TalentItems.ItemsSource = snapshot.TalentRecommendations;
            var talentTab = _activeTab == "talent";
            MatchItems.Visibility = talentTab ? Visibility.Collapsed : Visibility.Visible;
            TalentItems.Visibility = talentTab ? Visibility.Visible : Visibility.Collapsed;
            MatchTargetPanel.Visibility = talentTab ? Visibility.Collapsed : Visibility.Visible;
            TalentKindPanel.Visibility = talentTab ? Visibility.Visible : Visibility.Collapsed;
            CycleFilterCombo.Visibility = talentTab ? Visibility.Visible : Visibility.Collapsed;
            ListTitle.Text = talentTab ? "پیشنهادهای استعداد کلیدی" : "نامزدهای تطبیق";
            var count = talentTab ? snapshot.TalentRecommendations.Count : snapshot.Matches.Count;
            CountText.Text = RecommendationUiLabels.ToPersianDigits(count) + " مورد";
        }

        private void BindEmptyState(RecommendationsWorkspaceSnapshot snapshot)
        {
            var talentTab = _activeTab == "talent";
            var empty = talentTab ? snapshot.TalentIsEmpty : snapshot.MatchesAreEmpty;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty)
                return;

            EmptyTitle.Text = talentTab
                ? snapshot.TalentEmptyTitle ?? "پیشنهادی پیدا نشد."
                : snapshot.MatchEmptyTitle ?? "نامزدی پیدا نشد.";
            EmptyHint.Text = talentTab
                ? snapshot.TalentEmptyHint ?? "فیلتر را تغییر دهید."
                : snapshot.MatchEmptyHint ?? "فیلتر یا نقش انتخابی را تغییر دهید.";
        }

        private void BindDetail()
        {
            if (_snapshot == null || _selectedEmployeeId == null)
            {
                ShowEmptyDetail();
                return;
            }

            if (_activeTab == "talent")
            {
                var row = _snapshot.TalentRecommendations.FirstOrDefault(item => item.EmployeeId == _selectedEmployeeId);
                if (row == null)
                {
                    ShowEmptyDetail();
                    return;
                }

                DetailTitle.Text = "جزئیات پیشنهاد استعداد";
                DetailHint.Text = row.GovernanceDisclaimer;
                DetailName.Text = row.EmployeeName;
                DetailMeta.Text = row.DepartmentName + " · " + row.Summary;
                DetailBadge.Visibility = Visibility.Visible;
                DetailBadge.Background = BrushFrom(row.KindBackground);
                DetailBadge.BorderBrush = BrushFrom(row.KindBorder);
                DetailBadgeText.Text = row.KindLabel;
                DetailBadgeText.Foreground = BrushFrom(row.KindForeground);
                BindBreakdown(row.Breakdowns, row.BreakdownEmptyLabel);
                DetailNextStepItems.ItemsSource = row.NextSteps;
                return;
            }

            var match = _snapshot.Matches.FirstOrDefault(item => item.EmployeeId == _selectedEmployeeId);
            if (match == null)
            {
                ShowEmptyDetail();
                return;
            }

            DetailTitle.Text = "جزئیات تطبیق نامزد";
            DetailHint.Text = "تطبیق «" + match.TargetLabel + "» فقط پشتیبان تصمیم است.";
            DetailName.Text = match.EmployeeName;
            DetailMeta.Text = match.DepartmentName + " · نمره " + match.MatchScoreLabel + " · " + match.AssignmentLabel;
            DetailBadge.Visibility = Visibility.Visible;
            DetailBadge.Background = BrushFrom(match.RationaleBackground);
            DetailBadge.BorderBrush = BrushFrom(match.RationaleBorder);
            DetailBadgeText.Text = match.RationaleLabel;
            DetailBadgeText.Foreground = BrushFrom(match.RationaleForeground);
            BindBreakdown(match.Breakdowns);
            DetailNextStepItems.ItemsSource = match.NextSteps;
        }

        private void BindBreakdown(IReadOnlyList<CompetencyBreakdownRow> breakdowns, string? emptyLabel = null)
        {
            DetailBreakdownItems.ItemsSource = breakdowns;
            DetailBreakdownEmpty.Text = string.IsNullOrWhiteSpace(emptyLabel)
                ? RecommendationUiLabels.TalentBreakdownEmpty
                : emptyLabel;
            DetailBreakdownEmpty.Visibility = breakdowns.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowEmptyDetail()
        {
            DetailTitle.Text = "جزئیات پیشنهاد";
            DetailHint.Text = "یک نامزد یا پیشنهاد را از فهرست انتخاب کنید تا شکست شایستگی و گام بعدی مشورتی نمایش داده شود.";
            DetailName.Text = string.Empty;
            DetailMeta.Text = string.Empty;
            DetailBadge.Visibility = Visibility.Collapsed;
            DetailBreakdownItems.ItemsSource = null;
            DetailBreakdownEmpty.Visibility = Visibility.Collapsed;
            DetailNextStepItems.ItemsSource = null;
        }

        private RecommendationsWorkspaceFilter ReadFilter()
        {
            var department = DepartmentFilterCombo.SelectedItem as RecommendationLookupOption;
            var cycle = CycleFilterCombo.SelectedItem as RecommendationLookupOption;
            short? departmentId = null;
            if (department != null && !department.IsAll && short.TryParse(department.Id, out var parsedDept))
                departmentId = parsedDept;

            Guid? cycleId = null;
            if (_activeTab == "talent" && cycle != null && !cycle.IsAll && Guid.TryParse(cycle.Id, out var parsedCycle))
                cycleId = parsedCycle;

            return new RecommendationsWorkspaceFilter
            {
                SearchText = SearchBox.Text,
                DepartmentId = departmentId,
                EvaluationCycleId = cycleId,
                TargetKind = _targetKind,
                JobProfileId = (JobProfileCombo.SelectedItem as JobProfileMatchOption)?.Id,
                ProjectId = (ProjectCombo.SelectedItem as ProjectMatchOption)?.Id,
                ProjectRoleTitle = RoleCombo.SelectedItem as string,
                TalentKind = _talentKind
            };
        }

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(ReloadAsync);
        }

        private async void Project_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            RoleCombo.SelectedItem = null;
            await ReloadAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
            => await ReloadAsync();

        private async void Tab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string tab)
                return;

            _activeTab = tab;
            MatchTabButton.Style = (Style)FindResource(tab == "match" ? "FilterPillActive" : "FilterPill");
            TalentTabButton.Style = (Style)FindResource(tab == "talent" ? "FilterPillActive" : "FilterPill");
            _selectedEmployeeId = null;
            await ReloadAsync();
        }

        private async void TargetKind_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string kind)
                return;

            _targetKind = kind;
            JobProfileTargetButton.Style = (Style)FindResource(kind == RecommendationUiLabels.JobProfileTarget ? "FilterPillActive" : "FilterPill");
            ProjectTargetButton.Style = (Style)FindResource(kind == RecommendationUiLabels.ProjectRoleTarget ? "FilterPillActive" : "FilterPill");
            ApplyTargetVisibility();
            _selectedEmployeeId = null;
            await ReloadAsync();
        }

        private async void TalentKind_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string kind)
                return;

            _talentKind = kind;
            TalentAllButton.Style = (Style)FindResource(kind == RecommendationUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            TalentRetentionButton.Style = (Style)FindResource(kind == RecommendationUiLabels.RetentionKind ? "FilterPillActive" : "FilterPill");
            TalentDevelopmentButton.Style = (Style)FindResource(kind == RecommendationUiLabels.DevelopmentKind ? "FilterPillActive" : "FilterPill");
            TalentSuccessionButton.Style = (Style)FindResource(kind == RecommendationUiLabels.SuccessionKind ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private void MatchRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Guid id)
            {
                _selectedEmployeeId = id;
                BindDetail();
            }
        }

        private void TalentRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Guid id)
            {
                _selectedEmployeeId = id;
                BindDetail();
            }
        }

        private void ApplyTargetVisibility()
        {
            var project = _targetKind == RecommendationUiLabels.ProjectRoleTarget;
            JobProfileCombo.Visibility = project ? Visibility.Collapsed : Visibility.Visible;
            ProjectCombo.Visibility = project ? Visibility.Visible : Visibility.Collapsed;
            RoleCombo.Visibility = project ? Visibility.Visible : Visibility.Collapsed;
        }

        private static System.Windows.Media.Brush BrushFrom(string hex)
            => (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(hex)!;

        private void AiRoleFit_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AiWorkspacePage(_dbContextFactory));
    }
}
