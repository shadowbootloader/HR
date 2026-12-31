using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HR.Controls;
using HR.Data;
using HR.Services;
using HR.Services.Ai;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
namespace HR.Pages
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private readonly Dictionary<string, Page> _pages = new();
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private Button? _activeSideMenu;
        private bool _sideMenuOpen = true;

        public bool LogoutRequested { get; private set; }

        public MainWindow(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            var current = AuthSession.Current;
            CurrentUserName.Text = current?.DisplayName ?? current?.Username ?? "";
            CurrentUserRole.Text = current?.RoleLabel ?? "";
            CurrentPanelLabel.Text = current?.PanelLabel ?? "";
            PanelBadgeText.Text = current?.PanelLabel ?? "پنل کاربری";
            ApplySidebarPermissions();

            DataContext = this;

            _activeSideMenu = DashbordBynSide;
            NotificationService.Initialize(NotificationHost);

            ShowDashboard();
            _ = RefreshAiStatusAsync();
        }

        private async Task RefreshAiStatusAsync()
        {
            try
            {
                var status = await new AiOrchestratorService().GetStatusAsync();
                AiStatusPillText.Text = status.PillText;
            }
            catch (Exception)
            {
                AiStatusPillText.Text = AiConnectionStatus.OfflinePillText;
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        // ==================== ناوبری ====================

        private T GetPage<T>(Func<T> factory, string key) where T : Page
        {
            if (_pages.TryGetValue(key, out var existing) && existing is T typed)
                return typed;

            var page = factory();
            _pages[key] = page;
            return page;
        }

        private void Navigate(Page page, string title)
        {
            if (DataPanel.Content is ILeaveGuard leaving && !ReferenceEquals(leaving, page) && !leaving.ConfirmLeave())
                return;

            if (!CanOpen(page))
            {
                page = new AccessDeniedPage();
                title = "عدم دسترسی";
            }

            WireNavigation(page);
            PageName.Text = title;
            DataPanel.Navigate(page);
        }

        private void ApplySidebarPermissions()
        {
            var sidebar = PermissionCatalog.SidebarFor(PermissionRuntime.Has);
            DashbordBynSide.Visibility = sidebar.Dashboard ? Visibility.Visible : Visibility.Collapsed;
            AssessmentsBtn.Visibility = sidebar.Assessments ? Visibility.Visible : Visibility.Collapsed;
            EvaluationCyclesBtn.Visibility = sidebar.EvaluationCycles ? Visibility.Visible : Visibility.Collapsed;
            EmployeesBtn.Visibility = sidebar.Employees ? Visibility.Visible : Visibility.Collapsed;
            UsersBtn.Visibility = sidebar.Users ? Visibility.Visible : Visibility.Collapsed;
            AccessBtn.Visibility = sidebar.AccessManagement ? Visibility.Visible : Visibility.Collapsed;
            OrgChartBtn.Visibility = sidebar.OrgChart ? Visibility.Visible : Visibility.Collapsed;
            DepartmentsBtn.Visibility = sidebar.Departments ? Visibility.Visible : Visibility.Collapsed;
            ProjectsBtn.Visibility = sidebar.Projects ? Visibility.Visible : Visibility.Collapsed;
            RecommendedBtn.Visibility = sidebar.Recommendations ? Visibility.Visible : Visibility.Collapsed;
            CareerBtn.Visibility = sidebar.Career ? Visibility.Visible : Visibility.Collapsed;
            ReportsBtn.Visibility = sidebar.Reports ? Visibility.Visible : Visibility.Collapsed;
            CompensationBtn.Visibility = sidebar.Compensation ? Visibility.Visible : Visibility.Collapsed;
            SettingsBtn.Visibility = sidebar.Settings ? Visibility.Visible : Visibility.Collapsed;
        }

        private static bool CanOpen(Page page) => page switch
        {
            DashboardPage or AccessDeniedPage => true,
            EmployeeListPage or AddEmployeePage or EmployeOverview =>
                PermissionRuntime.Has(PermissionKeys.EmployeesRead) || PermissionRuntime.Has(PermissionKeys.DashboardSelf),
            DepartmentsPage or AddDepartmentPage or DepartmentDetailPage or OrgChartPage or ApprovedChartEditorPage =>
                PermissionRuntime.Has(PermissionKeys.DepartmentsRead),
            JobProfilesPage => PermissionRuntime.Has(PermissionKeys.JobProfilesRead),
            KpiObservationProvenancePage => KpiObservationService.CanOpenScreen,
            ProjectsPage or ProjectDetailPage => PermissionRuntime.Has(PermissionKeys.ProjectsRead),
            EmployeeAssessmentCenterPage or AssessmentEvidenceExecutionPage or AssessmentEditorPage or AssessmentTestShellPage =>
                PermissionRuntime.Has(PermissionKeys.AssessmentsRead),
            EvaluationScoreExplanationPage => EvaluationScoreExplanationService.CanOpenScreen,
            EvaluationCyclesPage => PermissionRuntime.Has(PermissionKeys.EvaluationCyclesRead),
            EvaluationAggregationPage => EvaluationAggregationWorkspaceService.CanOpenScreen,
            DecisionCommitteePage => DecisionCommitteeService.CanOpenScreen,
            AssessmentQualityQueuePage => AssessmentQualityQueueService.CanOpenScreen,
            CareerDevelopmentPage => PermissionRuntime.Has(PermissionKeys.CareerDevelopmentRead),
            ReportsAnalyticsPage => PermissionRuntime.Has(PermissionKeys.ReportsRead),
            CompensationPoliciesPage => PermissionRuntime.Has(PermissionKeys.CompensationRead) || EmployeeReadAccess.IsSelfScoped,
            ShadowPaySimulationPage => PermissionRuntime.Has(PermissionKeys.CompensationRead) && EmployeeReadAccess.CanReadFullEmployeeFile,
            RecommendationsPage => PermissionRuntime.Has(PermissionKeys.RecommendationsRead),
            CompetenciesPage => PermissionRuntime.Has(PermissionKeys.CompetenciesRead),
            AiWorkspacePage => PermissionRuntime.Has(PermissionKeys.AiWorkspaceUse) || PermissionRuntime.Has(PermissionKeys.AiWorkspaceConfigure),
            UsersPage or AccessManagementPage => PermissionRuntime.Has(PermissionKeys.UsersAndAccessManage),
            _ => true
        };

        private void OnChildNavigation(Page page)
        {
            var title = page switch
            {
                EmployeeListPage => "کارکنان",
                AddEmployeePage => "پرونده کارمند",
                DepartmentsPage => "دپارتمان‌ها",
                AddDepartmentPage => "دپارتمان",
                DepartmentDetailPage => "جزئیات دپارتمان",
                OrgChartPage => "چارت سازمانی",
                ApprovedChartEditorPage => "چارت مصوب",
                EmployeOverview => "پرونده کارمند",
                ProjectsPage => "لیست پروژه‌ها",
                ProjectDetailPage => "جزئیات پروژه",
                CompetenciesPage => "مدیریت شایستگی‌ها",
                EvaluationCyclesPage => "مدیریت چرخه‌های ارزیابی",
                EvaluationAggregationPage => "تجمیع نتایج ارزیابی",
                DecisionCommitteePage => "کمیته تصمیم",
                AssessmentQualityQueuePage => "صف بررسی کیفیت ارزیابی‌ها",
                EvaluationScoreExplanationPage => "توضیح نمره ارزیابی",
                RecommendationsPage => "پیشنهادها و تطبیق استعداد",
                CareerDevelopmentPage => "توسعه شغلی",
                ReportsAnalyticsPage => "گزارش‌ها و تحلیل‌های سرمایه انسانی",
                JobProfilesPage => "شناسنامه شغل و KPI چهاربعدی",
                KpiObservationProvenancePage => "ردپای مشاهده شاخص",
                AiWorkspacePage => "هوش مصنوعی منابع انسانی",
                CompensationPoliciesPage => "سیاست‌ها و قوانین محاسبه حقوق و مزایا",
                ShadowPaySimulationPage => "شبیه‌سازی حقوق (سایه)",
                AssessmentEvidenceExecutionPage => "شواهد، موانع بیرونی و اجرای ارزیابی",
                EmployeeAssessmentCenterPage => "آزمون‌ها",
                UsersPage => "کاربران",
                AccessManagementPage => "مدیریت دسترسی‌ها",
                AccessDeniedPage => "عدم دسترسی",
                EncryptedLoggingSettingsPage => "تنظیمات لاگ رمزنگاری‌شده",
                _ => PageName.Text
            };
            HighlightNavFor(page);
            Navigate(page, title);
        }

        private void HighlightNavFor(Page page)
        {
            Button? target = page switch
            {
                EmployeeListPage or AddEmployeePage or EmployeOverview => EmployeesBtn,
                DepartmentsPage or AddDepartmentPage or DepartmentDetailPage or OrgChartPage or ApprovedChartEditorPage or JobProfilesPage => DepartmentsBtn,
                KpiObservationProvenancePage when PermissionRuntime.Has(PermissionKeys.JobProfilesRead) => DepartmentsBtn,
                KpiObservationProvenancePage => DashbordBynSide,
                ProjectsPage or ProjectDetailPage => ProjectsBtn,
                EmployeeAssessmentCenterPage or AssessmentEvidenceExecutionPage or EvaluationScoreExplanationPage => AssessmentsBtn,
                EvaluationCyclesPage or EvaluationAggregationPage or AssessmentQualityQueuePage => EvaluationCyclesBtn,
                DecisionCommitteePage => EvaluationCyclesBtn,
                CareerDevelopmentPage => CareerBtn,
                ReportsAnalyticsPage => ReportsBtn,
                CompensationPoliciesPage or ShadowPaySimulationPage => CompensationBtn,
                RecommendationsPage => RecommendedBtn,
                CompetenciesPage or AiWorkspacePage or EncryptedLoggingSettingsPage => SettingsBtn,
                UsersPage => UsersBtn,
                AccessManagementPage => AccessBtn,
                _ => null
            };
            if (target == null)
                return;

            if (_activeSideMenu != null)
                _activeSideMenu.Style = (Style)FindResource("NavButton");
            target.Style = (Style)FindResource("NavButtonActive");
            _activeSideMenu = target;
        }

        private void WireNavigation(Page page)
        {
            switch (page)
            {
                case EmployeeListPage list:
                    list.NavigationRequested -= OnChildNavigation;
                    list.NavigationRequested += OnChildNavigation;
                    break;
                case AddEmployeePage addEmployee:
                    addEmployee.NavigationRequested -= OnChildNavigation;
                    addEmployee.NavigationRequested += OnChildNavigation;
                    break;
                case DepartmentsPage departments:
                    departments.NavigationRequested -= OnChildNavigation;
                    departments.NavigationRequested += OnChildNavigation;
                    break;
                case AddDepartmentPage addDepartment:
                    addDepartment.NavigationRequested -= OnChildNavigation;
                    addDepartment.NavigationRequested += OnChildNavigation;
                    break;
                case DepartmentDetailPage detail:
                    detail.NavigationRequested -= OnChildNavigation;
                    detail.NavigationRequested += OnChildNavigation;
                    break;
                case OrgChartPage chart:
                    chart.NavigationRequested -= OnChildNavigation;
                    chart.NavigationRequested += OnChildNavigation;
                    break;
                case ApprovedChartEditorPage approvedChart:
                    approvedChart.NavigationRequested -= OnChildNavigation;
                    approvedChart.NavigationRequested += OnChildNavigation;
                    break;
                case ProjectsPage projects:
                    projects.NavigationRequested -= OnChildNavigation;
                    projects.NavigationRequested += OnChildNavigation;
                    break;
                case ProjectDetailPage detail:
                    detail.NavigationRequested -= OnChildNavigation;
                    detail.NavigationRequested += OnChildNavigation;
                    break;
                case EmployeOverview overview:
                    overview.NavigationRequested -= OnChildNavigation;
                    overview.NavigationRequested += OnChildNavigation;
                    break;
                case EmployeeAssessmentCenterPage assessment:
                    assessment.NavigationRequested -= OnChildNavigation;
                    assessment.NavigationRequested += OnChildNavigation;
                    break;
                case JobProfilesPage jobProfiles:
                    jobProfiles.NavigationRequested -= OnChildNavigation;
                    jobProfiles.NavigationRequested += OnChildNavigation;
                    break;
                case KpiObservationProvenancePage kpiProvenance:
                    kpiProvenance.NavigationRequested -= OnChildNavigation;
                    kpiProvenance.NavigationRequested += OnChildNavigation;
                    break;
                case CompetenciesPage competencies:
                    competencies.NavigationRequested -= OnChildNavigation;
                    competencies.NavigationRequested += OnChildNavigation;
                    break;
                case EvaluationCyclesPage evaluationCycles:
                    evaluationCycles.NavigationRequested -= OnChildNavigation;
                    evaluationCycles.NavigationRequested += OnChildNavigation;
                    break;
                case EvaluationCycleWaiverPage waiver:
                    waiver.NavigationRequested -= OnChildNavigation;
                    waiver.NavigationRequested += OnChildNavigation;
                    break;
                case EvaluationAggregationPage aggregation:
                    aggregation.NavigationRequested -= OnChildNavigation;
                    aggregation.NavigationRequested += OnChildNavigation;
                    break;
                case DecisionCommitteePage committee:
                    committee.NavigationRequested -= OnChildNavigation;
                    committee.NavigationRequested += OnChildNavigation;
                    break;
                case AssessmentQualityQueuePage qualityQueue:
                    qualityQueue.NavigationRequested -= OnChildNavigation;
                    qualityQueue.NavigationRequested += OnChildNavigation;
                    break;
                case EvaluationScoreExplanationPage scoreExplanation:
                    scoreExplanation.NavigationRequested -= OnChildNavigation;
                    scoreExplanation.NavigationRequested += OnChildNavigation;
                    break;
                case CompensationPoliciesPage compensation:
                    compensation.NavigationRequested -= OnChildNavigation;
                    compensation.NavigationRequested += OnChildNavigation;
                    break;
                case ShadowPaySimulationPage shadowPay:
                    shadowPay.NavigationRequested -= OnChildNavigation;
                    shadowPay.NavigationRequested += OnChildNavigation;
                    break;
                case EncryptedLoggingSettingsPage logging:
                    logging.NavigationRequested -= OnChildNavigation;
                    logging.NavigationRequested += OnChildNavigation;
                    break;
                case RecommendationsPage recommendations:
                    recommendations.NavigationRequested -= OnChildNavigation;
                    recommendations.NavigationRequested += OnChildNavigation;
                    break;
            }

            _ = RefreshAiStatusAsync();
        }

        private void ShowDashboard()
        {
            PageName.Text = "داشبورد";
            DataPanel.Navigate(GetPage(() =>
            {
                var page = new DashboardPage(_dbContextFactory);
                page.NavigationRequested += OnChildNavigation;
                return page;
            }, "dashboard"));
        }

        private void BackBtn_Click(object sender, RoutedEventArgs e)
        {
            if (DataPanel.CanGoBack)
                DataPanel.GoBack();
            else
                ShowDashboard();
        }

        private void HamBtn_Click(object sender, RoutedEventArgs e)
        {
            _sideMenuOpen = !_sideMenuOpen;
            RightMenu.Width = _sideMenuOpen ? double.NaN : 60;

            foreach (var button in NavPanel.Children.OfType<Button>())
                SetButtonTextVisible(button, _sideMenuOpen);
        }

        /// <summary>متن دکمه‌های منو را مخفی/نمایان می‌کند (بدون وابستگی به sender).</summary>
        private static void SetButtonTextVisible(Button button, bool visible)
        {
            var stack = FindVisualChild<StackPanel>(button);
            if (stack == null) return;

            foreach (var child in stack.Children.OfType<TextBlock>())
                child.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private static T? FindVisualChild<T>(DependencyObject? parent) where T : DependencyObject
        {
            if (parent == null) return null;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);

                if (child is T typed) return typed;

                var nested = FindVisualChild<T>(child);
                if (nested != null) return nested;
            }

            return null;
        }

        private void SideMenu_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button target) return;

            _activeSideMenu?.Style = (Style)FindResource("NavButton");
            target.Style = (Style)FindResource("NavButtonActive");
            _activeSideMenu = target;

            if (ReferenceEquals(target, DashbordBynSide))
            {
                ShowDashboard();
                return;
            }

            if (ReferenceEquals(target, AssessmentsBtn))
            {
                Navigate(GetPage(() => new EmployeeAssessmentCenterPage(_dbContextFactory), "assessment"), "آزمون‌ها");
                return;
            }

            if (ReferenceEquals(target, EvaluationCyclesBtn))
            {
                Navigate(GetPage(() => new EvaluationCyclesPage(_dbContextFactory), "evaluation-cycles"), "مدیریت چرخه‌های ارزیابی");
                return;
            }

            if (ReferenceEquals(target, EmployeesBtn))
            {
                var page = GetPage(() => new EmployeeListPage(_dbContextFactory), "employees");

                Navigate(page, "کارکنان");
                return;
            }

            if (ReferenceEquals(target, DepartmentsBtn))
            {
                var page = GetPage(() => new DepartmentsPage(_dbContextFactory), "departments");

                Navigate(page, "دپارتمان‌ها");
                return;
            }

            if (ReferenceEquals(target, UsersBtn))
            {
                Navigate(GetPage(() => new UsersPage(_dbContextFactory), "users"), "کاربران");
                return;
            }

            if (ReferenceEquals(target, AccessBtn))
            {
                Navigate(GetPage(() => new AccessManagementPage(_dbContextFactory), "access"), "مدیریت دسترسی‌ها");
                return;
            }

            if (ReferenceEquals(target, OrgChartBtn))
            {
                Navigate(GetPage(() => new OrgChartPage(_dbContextFactory), "orgchart"), "چارت سازمانی");
                return;
            }

            if (ReferenceEquals(target, ProjectsBtn))
            {
                Navigate(GetPage(() => new ProjectsPage(_dbContextFactory), "projects"), "لیست پروژه‌ها");
                return;
            }

            if (ReferenceEquals(target, RecommendedBtn))
            {
                Navigate(GetPage(() => new RecommendationsPage(_dbContextFactory), "recommendations"), "پیشنهادها و تطبیق استعداد");
                return;
            }

            if (ReferenceEquals(target, ReportsBtn))
            {
                Navigate(GetPage(() => new ReportsAnalyticsPage(_dbContextFactory), "reports"), "گزارش‌ها و تحلیل‌های سرمایه انسانی");
                return;
            }

            if (ReferenceEquals(target, CompensationBtn))
            {
                Navigate(GetPage(() => new CompensationPoliciesPage(_dbContextFactory), "compensation"), "سیاست‌ها و قوانین محاسبه حقوق و مزایا");
                return;
            }

            if (ReferenceEquals(target, SettingsBtn))
            {
                ShowLoggingSettings();
                return;
            }

            if (ReferenceEquals(target, CareerBtn))
            {
                Navigate(GetPage(() => new CareerDevelopmentPage(_dbContextFactory), "career"), "توسعه شغلی");
                return;
            }

            NotificationService.Info("به‌زودی", "این بخش هنوز پیاده‌سازی نشده است.");
        }

        private void ShowCompetencies()
            => Navigate(GetPage(() => new CompetenciesPage(_dbContextFactory), "competencies"), "مدیریت شایستگی‌ها");

        private void ShowLoggingSettings()
        {
            var logger = EncryptedAudit.Current ?? new EncryptedAuditLoggerService();
            var workspace = new EncryptedLoggingWorkspaceService(
                logger is EncryptedAuditLoggerService concrete ? concrete.Store : new EncryptedLogStore(),
                logger);
            Navigate(
                GetPage(() => new EncryptedLoggingSettingsPage(workspace, _dbContextFactory), "encrypted-logging"),
                "تنظیمات لاگ رمزنگاری‌شده");
        }

        private void ProfileMenu_Click(object sender, RoutedEventArgs e)
            => NotificationService.Info("پروفایل", $"{CurrentUserName.Text} — {CurrentUserRole.Text}");

        private void SettingsMenu_Click(object sender, RoutedEventArgs e)
        {
            if (_activeSideMenu != null)
                _activeSideMenu.Style = (Style)FindResource("NavButton");
            SettingsBtn.Style = (Style)FindResource("NavButtonActive");
            _activeSideMenu = SettingsBtn;
            ShowLoggingSettings();
        }

        private void LogoutMenu_Click(object sender, RoutedEventArgs e)
        {
            EncryptedAudit.Info("Auth.Session", "Logout", outcome: "success");
            AuthSession.SignOut();
            LogoutRequested = true;
            Close();
        }

        public void NavigateTo(Page page) => DataPanel.Navigate(page);
    }
}