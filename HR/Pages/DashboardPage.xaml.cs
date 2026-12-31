using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class DashboardPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly DashboardWorkspaceService _workspace;
        private int _loadGeneration;

        public DashboardPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _workspace = new DashboardWorkspaceService(_dbContextFactory);
            InitializeComponent();
            ApplyPanelChrome();
            Loaded += async (_, _) => await LoadAsync();
        }

        public event Action<Page>? NavigationRequested;

        private async void Refresh_Click(object sender, RoutedEventArgs e)
            => await LoadAsync();

        private async Task LoadAsync()
        {
            var generation = System.Threading.Interlocked.Increment(ref _loadGeneration);
            try
            {
                StatusText.Text = string.Empty;
                var snapshot = await _workspace.LoadWorkspaceAsync();
                if (generation != System.Threading.Volatile.Read(ref _loadGeneration)) return;
                ApplySnapshot(snapshot);
            }
            catch (Exception ex)
            {
                if (generation != System.Threading.Volatile.Read(ref _loadGeneration)) return;
                StatusText.Text = ex.Message;
                KpiEmployees.Text = "—";
                KpiEmployeesSub.Text = "بارگذاری ناموفق";
            }
        }

        private void ApplyPanelChrome()
        {
            var sidebar = PermissionCatalog.SidebarFor(PermissionRuntime.Has);
            var selfOnly = PermissionRuntime.Has(PermissionKeys.DashboardSelf)
                && !PermissionRuntime.Has(PermissionKeys.DashboardExecutive);
            DashboardTitle.Text = selfOnly ? "داشبورد فردی کارمند" : "داشبورد منابع انسانی";
            LaunchEmployees.Visibility = sidebar.Employees ? Visibility.Visible : Visibility.Collapsed;
            LaunchDepartments.Visibility = sidebar.Departments ? Visibility.Visible : Visibility.Collapsed;
            LaunchProjects.Visibility = sidebar.Projects ? Visibility.Visible : Visibility.Collapsed;
            LaunchAssessments.Visibility = sidebar.Assessments ? Visibility.Visible : Visibility.Collapsed;
            LaunchCycles.Visibility = sidebar.EvaluationCycles ? Visibility.Visible : Visibility.Collapsed;
            LaunchCareer.Visibility = sidebar.Career ? Visibility.Visible : Visibility.Collapsed;
            LaunchReports.Visibility = sidebar.Reports ? Visibility.Visible : Visibility.Collapsed;
            LaunchRecommendations.Visibility = sidebar.Recommendations ? Visibility.Visible : Visibility.Collapsed;
            LaunchCompetencies.Visibility = PermissionRuntime.Has(PermissionKeys.CompetenciesRead) ? Visibility.Visible : Visibility.Collapsed;
            LaunchKpiProvenance.Visibility = HR.Services.Assessments.KpiObservationService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
            LaunchCommittee.Visibility = HR.Services.Assessments.DecisionCommitteeService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ApplySnapshot(DashboardWorkspaceSnapshot snapshot)
        {
            RoleBadge.Text = snapshot.RoleLabel + " · " + (AuthSession.Current?.PanelLabel ?? "");
            CycleBadge.Text = snapshot.CycleBadge;
            KpiEmployees.Text = DashboardUiLabels.ToPersianDigits(snapshot.ActiveEmployeeCount);
            KpiEmployeesSub.Text = "بدون حذف‌شده و پایان‌همکاری";
            KpiOrg.Text = DashboardUiLabels.ToPersianDigits(snapshot.DepartmentCount);
            KpiOrgSub.Text = DashboardUiLabels.ToPersianDigits(snapshot.OrgPositionCount) + " جایگاه · "
                + DashboardUiLabels.ToPersianDigits(snapshot.VacantSeatCount) + " خالی";
            KpiProjects.Text = DashboardUiLabels.ToPersianDigits(snapshot.ActiveProjectCount);
            KpiProjectsSub.Text = snapshot.ProjectsAreEmpty ? "پروژه فعالی ثبت نشده" : "در حال اجرا";
            KpiCycles.Text = DashboardUiLabels.ToPersianDigits(snapshot.ActiveEvaluationCycleCount);
            KpiCyclesSub.Text = DashboardUiLabels.ToPersianDigits(snapshot.CompetencyCatalogCount) + " شایستگی فعال در کاتالوگ";
            GovernanceSummary.Text = snapshot.GovernanceSummary;
            GovernanceSummary.Visibility = snapshot.CanViewGovernance ? Visibility.Visible : Visibility.Collapsed;

            BindProjects(snapshot);
            BindCycles(snapshot);
            BindDepartments(snapshot);
        }

        private void BindProjects(DashboardWorkspaceSnapshot snapshot)
        {
            ProjectsList.Children.Clear();
            ProjectsEmpty.Visibility = snapshot.ProjectsAreEmpty ? Visibility.Visible : Visibility.Collapsed;
            ProjectsEmpty.Text = snapshot.ProjectsEmptyTitle + " — " + snapshot.ProjectsEmptyHint;
            foreach (var item in snapshot.ActiveProjects)
            {
                var card = new Border { Style = (Style)FindResource("RowCard") };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold });
                stack.Children.Add(new TextBlock
                {
                    Text = item.Meta + " · " + item.StatusLabel + " · " + item.ProgressLabel,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                card.Child = stack;
                ProjectsList.Children.Add(card);
            }
        }

        private void BindCycles(DashboardWorkspaceSnapshot snapshot)
        {
            CyclesList.Children.Clear();
            CyclesEmpty.Visibility = snapshot.CyclesAreEmpty ? Visibility.Visible : Visibility.Collapsed;
            CyclesEmpty.Text = snapshot.CyclesEmptyTitle + " — " + snapshot.CyclesEmptyHint;
            foreach (var item in snapshot.EvaluationCycles)
            {
                var card = new Border { Style = (Style)FindResource("RowCard") };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = item.Title, FontWeight = FontWeights.SemiBold });
                stack.Children.Add(new TextBlock
                {
                    Text = item.Code + " · " + item.StatusLabel + " · " + item.DateRange,
                    Foreground = new SolidColorBrush(Color.FromRgb(item.IsActive ? (byte)0x67 : (byte)0x94, item.IsActive ? (byte)0xE8 : (byte)0xA3, item.IsActive ? (byte)0xF9 : (byte)0xB8)),
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 0)
                });
                card.Child = stack;
                CyclesList.Children.Add(card);
            }
        }

        private void BindDepartments(DashboardWorkspaceSnapshot snapshot)
        {
            DepartmentsList.Children.Clear();
            DepartmentsEmpty.Visibility = snapshot.DepartmentsAreEmpty ? Visibility.Visible : Visibility.Collapsed;
            DepartmentsEmpty.Text = snapshot.DepartmentsEmptyTitle + " — " + snapshot.DepartmentsEmptyHint;
            foreach (var item in snapshot.DepartmentDistribution.Take(6))
            {
                var card = new Border { Style = (Style)FindResource("RowCard") };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeights.SemiBold });
                stack.Children.Add(new TextBlock
                {
                    Text = item.Meta,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
                    FontSize = 12,
                    Margin = new Thickness(0, 4, 0, 6)
                });
                stack.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = item.SharePercent,
                    Height = 6,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
                    Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)),
                    BorderThickness = new Thickness(0)
                });
                card.Child = stack;
                DepartmentsList.Children.Add(card);
            }
        }

        private void Launch_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string key)
                return;

            if (!CanLaunch(key))
            {
                NavigationRequested?.Invoke(new AccessDeniedPage());
                return;
            }

            Page? page = key switch
            {
                "employees" => new EmployeeListPage(_dbContextFactory),
                "departments" => new DepartmentsPage(_dbContextFactory),
                "projects" => new ProjectsPage(_dbContextFactory),
                "assessments" => new EmployeeAssessmentCenterPage(_dbContextFactory),
                "cycles" => new EvaluationCyclesPage(_dbContextFactory),
                "career" => new CareerDevelopmentPage(_dbContextFactory),
                "reports" => new ReportsAnalyticsPage(_dbContextFactory),
                "recommendations" => new RecommendationsPage(_dbContextFactory),
                "competencies" => new CompetenciesPage(_dbContextFactory),
                "kpi-provenance" => new KpiObservationProvenancePage(_dbContextFactory, AuthSession.Current?.EmployeeId),
                "committee" => new DecisionCommitteePage(_dbContextFactory),
                _ => null
            };
            if (page != null)
                NavigationRequested?.Invoke(page);
        }

        private static bool CanLaunch(string key) => key switch
        {
            "employees" => PermissionRuntime.Has(PermissionKeys.EmployeesRead) || PermissionRuntime.Has(PermissionKeys.DashboardSelf),
            "departments" => PermissionRuntime.Has(PermissionKeys.DepartmentsRead),
            "projects" => PermissionRuntime.Has(PermissionKeys.ProjectsRead),
            "assessments" => PermissionRuntime.Has(PermissionKeys.AssessmentsRead),
            "cycles" => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesRead),
            "career" => PermissionRuntime.Has(PermissionKeys.CareerDevelopmentRead),
            "reports" => PermissionRuntime.Has(PermissionKeys.ReportsRead),
            "recommendations" => PermissionRuntime.Has(PermissionKeys.RecommendationsRead),
            "competencies" => PermissionRuntime.Has(PermissionKeys.CompetenciesRead),
            "kpi-provenance" => HR.Services.Assessments.KpiObservationService.CanOpenScreen,
            "committee" => HR.Services.Assessments.DecisionCommitteeService.CanOpenScreen,
            _ => false
        };

        private void Page_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            KpiGrid.Columns = e.NewSize.Width < 980 ? 2 : 4;
            LaunchGrid.Columns = e.NewSize.Width < 900 ? 1 : e.NewSize.Width < 1280 ? 2 : 3;
        }
    }
}
