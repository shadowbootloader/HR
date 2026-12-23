using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using HR.Controls;
using HR.Controls.Department;
using HR.Data;
using HR.Models;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Org;
using MaterialDesignThemes.Wpf;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class DepartmentDetailPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly DepartmentModel? _department;
        private static readonly PersianCalendar Calendar = new();
        private readonly List<EmployeeModel> _staff = new();
        private int _staffPage = 1;
        private const int StaffPageSize = 8;
        private bool _staffLoaded;
        private bool _staffReloading;
        private bool _staffReloadPending;
        private bool _departmentBinding;
        private bool _departmentBindPending;
        private bool _departmentBindResetTab;
        private bool _chartLoaded;
        private bool _chartReloading;
        private OrgBox? _deptChartTree;

        public DepartmentDetailPage(IDbContextFactory<PersonnelDbContext> dbContextFactory, DepartmentModel? department = null)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            _department = department;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            Loaded += async (_, _) => await BindDepartmentAsync();
        }

        // EmployeeRowControl.NavigationRequested رویداد static است؛ اشتراک باید به طول عمر نمایش صفحه گره بخورد.
        // -= پیش از += اشتراک را idempotent می‌کند و به داده‌های پرسنل وابسته نیست.
        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            EmployeeRowControl.NavigationRequested -= OnStaffNavigate;
            EmployeeRowControl.NavigationRequested += OnStaffNavigate;
            EmployeeRowControl.ListRefreshRequested -= OnStaffListRefreshRequested;
            EmployeeRowControl.ListRefreshRequested += OnStaffListRefreshRequested;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            EmployeeRowControl.NavigationRequested -= OnStaffNavigate;
            EmployeeRowControl.ListRefreshRequested -= OnStaffListRefreshRequested;
        }

        // ردیف‌ها پس از حذف/بازیابی/حذف دائمی/مرخصی موفق این رویداد static را منتشر می‌کنند.
        // اگر تب پرسنل هنوز بارگذاری نشده باشد، بار اول خودش داده تازه می‌خواند.
        private async void OnStaffListRefreshRequested()
        {
            if (!_staffLoaded && !_staffReloading) return;

            // KPIهای سربرگ و لیست پرسنل داده و کنترل‌های جدا دارند؛ هرکدام صف تک‌پرواز خودش را دارد.
            var kpis = RefreshDepartmentKpisAsync();
            await ReloadStaffAsync();
            await kpis;
        }

        private async System.Threading.Tasks.Task RefreshDepartmentKpisAsync()
        {
            try
            {
                await BindDepartmentAsync(preserveTab: true);
            }
            catch (Exception ex)
            {
                NotificationService.Warning("تازه‌سازی دپارتمان", ex.Message);
            }
        }

        /// <summary>
        /// تازه‌سازی لیست پرسنل با استفاده از LoadStaffAsync. حداکثر یک بارگذاری فعال و یک درخواست در صف؛
        /// درخواست‌های هم‌زمان ادغام می‌شوند و هیچ درخواستی که حین بارگذاری برسد گم نمی‌شود.
        /// </summary>
        private async System.Threading.Tasks.Task ReloadStaffAsync()
        {
            if (_staffReloading)
            {
                _staffReloadPending = true;
                return;
            }

            _staffReloading = true;
            try
            {
                do
                {
                    _staffReloadPending = false;
                    var previous = _staff.ToList(); // LoadStaffAsync لیست را پیش از خواندن معیارها پاک و پر می‌کند.
                    _staffLoaded = false; // LoadStaffAsync فقط وقتی از پایگاه داده می‌خواند که این پرچم false باشد.
                    try
                    {
                        await LoadStaffAsync();
                    }
                    catch (Exception ex)
                    {
                        // داده قبلی دقیقاً بازگردانده می‌شود تا لیست و ردیف‌های نمایش‌داده‌شده هم‌خوان بمانند.
                        _staff.Clear();
                        _staff.AddRange(previous);
                        _staffLoaded = true;
                        NotificationService.Warning("تازه‌سازی پرسنل", ex.Message);
                    }
                }
                while (_staffReloadPending);
            }
            finally
            {
                _staffReloading = false;
            }
        }

        /// <summary>
        /// اتصال سربرگ/KPIها به داده. حداکثر یک اجرای فعال و یک اجرای در صف؛ درخواست‌های هم‌زمان ادغام می‌شوند.
        /// preserveTab=true (تازه‌سازی) زبانهٔ فعلی را به «خلاصه» برنمی‌گرداند؛ فراخوانی هنگام Loaded مثل قبل برمی‌گرداند.
        /// </summary>
        private async System.Threading.Tasks.Task BindDepartmentAsync(bool preserveTab = false)
        {
            if (_departmentBinding)
            {
                _departmentBindPending = true;
                if (!preserveTab) _departmentBindResetTab = true;
                return;
            }

            _departmentBinding = true;
            try
            {
                var resetTab = !preserveTab;
                do
                {
                    _departmentBindPending = false;
                    _departmentBindResetTab = false;
                    await BindDepartmentCoreAsync(resetTab);
                    resetTab = _departmentBindResetTab;
                }
                while (_departmentBindPending);
            }
            finally
            {
                _departmentBinding = false;
            }
        }

        private async System.Threading.Tasks.Task BindDepartmentCoreAsync(bool resetTab)
        {
            if (PermissionRuntime.Has(PermissionKeys.DepartmentsWrite) != true)
            {
                EditDepartmentBtn.Visibility = Visibility.Collapsed;
                DeleteDepartmentBtn.Visibility = Visibility.Collapsed;
            }

            if (_department == null)
            {
                DeptTitleText.Text = "دپارتمانی انتخاب نشده";
                return;
            }

            try
            {
                using var service = new DepartmentService(_dbContextFactory);
                var dept = await service.GetByIdAsync(_department.Id);
                var members = dept == null
                    ? new List<DepartmentMemberRow>()
                    : await service.ListMembersAsync(_department.Id);

                if (dept == null)
                {
                    DeptTitleText.Text = _department.Name;
                    return;
                }

                DeptTitleText.Text = dept.Title;
                var manager = Person(dept.Manager);
                var deputy = Person(dept.Deputy);
                var cashier = Person(dept.CashCustodian);
                ManagerNameText.Text = "مدیر: " + manager;
                PerformanceLabelText.Text = dept.IsActive ? "فعال" : "غیرفعال";

                var logo = ImagePicker.Load(dept.LogoPath);
                DeptLogoBrush.ImageSource = logo;
                DeptLogoEllipse.Visibility = logo == null ? Visibility.Collapsed : Visibility.Visible;

                var capacity = dept.ApprovedCapacity?.ToString() ?? "—";
                KpiMembers.Title = "تعداد کارکنان";
                KpiMembers.ValueText = members.Count.ToString();
                KpiMembers.SubText = "از ظرفیت " + capacity;

                KpiPerformance.Title = "رده حفاظتی";
                KpiPerformance.ValueText = string.IsNullOrWhiteSpace(dept.SecurityLevel) ? "—" : dept.SecurityLevel;
                KpiPerformance.SubText = "ثبت‌شده در پرونده";

                var office = dept.Offices.FirstOrDefault();
                KpiEvaluation.Title = "محل";
                KpiEvaluation.ValueText = office == null ? "—" : office.Name;
                KpiEvaluation.SubText = office == null ? "دفتری ثبت نشده" : string.Join("، ", new[] { office.City, office.Address }.Where(text => !string.IsNullOrWhiteSpace(text)));

                KpiProjects.Title = "زیرمجموعه";
                KpiProjects.ValueText = dept.Children.Count.ToString();
                KpiProjects.SubText = "دپارتمان فرزند";

                var recent = members.Count(item => item.StartDate.HasValue && item.StartDate.Value.Date >= DateTime.Today.AddDays(-30));
                KpiProjectProgress.Title = "استخدام اخیر";
                KpiProjectProgress.ValueText = recent.ToString();
                KpiProjectProgress.SubText = "۳۰ روز اخیر";

                KpiStatus.Title = "وضعیت دپارتمان";
                KpiStatus.ValueText = dept.IsActive ? "فعال" : "غیرفعال";
                KpiStatus.SubText = dept.Parent == null ? "بدون والد" : "والد: " + dept.Parent.Title;

                LeaderPanel.ManagerName = manager;
                LeaderPanel.ManagerTitle = "مدیر " + dept.Title;
                LeaderPanel.DeputyName = deputy;
                LeaderPanel.PettyCashName = cashier;
                LeaderPanel.LeadershipScore = 0;
                LeaderPanel.SatisfactionScore = 0;
                LeaderPanel.GrowthScore = 0;
                LeaderPanel.SetActivities(members
                    .Where(item => item.StartDate.HasValue)
                    .OrderByDescending(item => item.StartDate)
                    .Take(5)
                    .Select(item => new DeptActivityItem
                    {
                        Title = item.FullName,
                        Subtitle = string.IsNullOrWhiteSpace(item.Position) ? "شروع همکاری" : item.Position,
                        Date = ToPersian(item.StartDate),
                        IconKind = PackIconKind.AccountPlus
                    }));

                FinanceCard.Budget = (long)(dept.AnnualBudget ?? 0);
                FinanceCard.Spent = 0;
                FillSummary(dept, members);
                if (resetTab) ShowTab(0);
            }
            catch (Exception ex)
            {
                NotificationService.Warning("دپارتمان", ex.Message);
            }
        }

        private void FillSummary(HR.Data.Entities.Department dept, IReadOnlyList<DepartmentMemberRow> members)
        {
            var preview = members.Take(5).ToList();
            PeopleList.ItemsSource = preview;
            PeopleEmpty.Visibility = members.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PeopleMore.Visibility = members.Count > preview.Count ? Visibility.Visible : Visibility.Collapsed;
            PeopleMore.Text = members.Count > preview.Count
                ? "و " + (members.Count - preview.Count) + " نفر دیگر در زبانه کارکنان"
                : string.Empty;

            ProjectsCard.Projects.Clear();
            foreach (var child in dept.Children.OrderBy(item => item.Title))
            {
                ProjectsCard.Projects.Add(new DeptProjectItem
                {
                    Name = child.Title,
                    Status = child.IsActive ? "فعال" : "غیرفعال",
                    Progress = 0,
                    DueDate = "—",
                    Color = child.IsActive ? DepartmentProjectsCard.ProjectNeonType.Green : DepartmentProjectsCard.ProjectNeonType.Purple,
                    ProgressBrush = System.Windows.Media.Brushes.Transparent
                });
            }

            var recent = members
                .Where(item => item.StartDate.HasValue && item.StartDate.Value.Date >= DateTime.Today.AddDays(-30))
                .OrderByDescending(item => item.StartDate)
                .Take(5)
                .ToList();
            AchievementsCard.Achievements.Clear();
            foreach (var hire in recent)
            {
                AchievementsCard.Achievements.Add(new DeptAchievementItem
                {
                    Title = hire.FullName,
                    SubTitle = string.IsNullOrWhiteSpace(hire.Position) ? "شروع همکاری" : hire.Position,
                    Date = ToPersian(hire.StartDate),
                    IconKind = PackIconKind.AccountPlus,
                    AccentBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x22, 0xD3, 0xEE))
                });
            }

            var office = dept.Offices.FirstOrDefault();
            var owner = Person(dept.Manager);
            RisksCard.Risks.Clear();
            void Risk(string title, string severity)
            {
                RisksCard.Risks.Add(new DeptRiskItem
                {
                    Title = title,
                    Severity = severity,
                    Owner = owner,
                    OwnerRole = dept.Manager == null ? "بدون مدیر" : "مدیر"
                });
            }
            if (dept.Manager == null) Risk("مدیر مشخص نشده است", "بالا");
            if (dept.Deputy == null) Risk("جانشین مشخص نشده است", "متوسط");
            if (dept.CashCustodian == null) Risk("تنخواه‌دار مشخص نشده است", "متوسط");
            if (dept.ApprovedCapacity is int capacity && members.Count > capacity) Risk("تعداد کارکنان از ظرفیت مصوب بیشتر است", "بالا");
            if (dept.ApprovedCapacity == null) Risk("ظرفیت مصوب ثبت نشده است", "پایین");
            if (string.IsNullOrWhiteSpace(dept.LogoPath)) Risk("لوگو ندارد", "پایین");
            if (dept.Parent == null && dept.Title != OrgChartLayout.HeadquartersTitle) Risk("دپارتمان والد ندارد", "متوسط");
            if (office == null) Risk("دفتر یا محل ثبت نشده است", "متوسط");
            if (string.IsNullOrWhiteSpace(dept.SecurityLevel)) Risk("رده حفاظتی ثبت نشده است", "متوسط");
            if (dept.AnnualBudget == null) Risk("بودجه سالانه ثبت نشده است", "پایین");
        }

        private static string Person(HR.Data.Entities.Employee? employee)
            => employee == null ? "—" : $"{employee.FirstName} {employee.LastName}".Trim();

        private static string ToPersian(DateTime? date)
        {
            if (date == null) return "—";
            var value = date.Value;
            return $"{Calendar.GetYear(value):0000}/{Calendar.GetMonth(value):00}/{Calendar.GetDayOfMonth(value):00}";
        }

        private void EditDepartment_Click(object sender, RoutedEventArgs e)
        {
            if (_department == null) return;
            NavigationRequested?.Invoke(new AddDepartmentPage(_dbContextFactory, _department.Id));
        }

        private async void DeleteDepartment_Click(object sender, RoutedEventArgs e)
        {
            if (_department == null) return;

            var answer = MessageBox.Show(
                $"دپارتمان «{_department.Name}» حذف شود؟",
                "حذف دپارتمان",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;

            try
            {
                using var service = new DepartmentService(_dbContextFactory);
                var ok = await service.DeleteAsync(_department.Id);
                if (!ok)
                {
                    NotificationService.Warning("حذف دپارتمان", "دپارتمان یافت نشد.");
                    return;
                }

                NotificationService.Success("حذف شد", $"«{_department.Name}» حذف شد.");
                NavigationRequested?.Invoke(new DepartmentsPage(_dbContextFactory));
            }
            catch (Exception ex)
            {
                NotificationService.Warning("حذف دپارتمان", ex.Message);
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (NavigationService?.CanGoBack == true)
                NavigationService.GoBack();
        }

        private async void DeptTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || DeptTabs == null) return;
            var index = DeptTabs.SelectedIndex;
            ShowTab(index);
            if (index == 1)
            {
                // هنگام تازه‌سازی، بارگذاری هم‌زمان دوم ممکن است با نتیجهٔ قدیمی‌تر روی داده جدید بنویسد؛
                // حلقهٔ تازه‌سازی خودش در پایان رندر می‌کند.
                if (_staffReloading) RenderStaff();
                else await LoadStaffAsync();
            }
            if (index == 2)
            {
                _chartLoaded = false;
                await LoadChartAsync();
            }
        }

        private void ShowTab(int index)
        {
            if (SummaryPanel == null) return;
            var summary = index == 0;
            SummaryPanel.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
            PeoplePreview.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
            LeaderPanel.Visibility = summary ? Visibility.Visible : Visibility.Collapsed;
            StaffPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            ChartPanel.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            var projects = index == 3;
            var finance = index == 4;
            WorkPanel.Visibility = summary || projects || finance ? Visibility.Visible : Visibility.Collapsed;
            ProjectsCard.Visibility = summary || projects ? Visibility.Visible : Visibility.Collapsed;
            FinanceCard.Visibility = summary || finance ? Visibility.Visible : Visibility.Collapsed;
            ContractsCard.Visibility = summary || finance ? Visibility.Visible : Visibility.Collapsed;
            ReportsPanel.Visibility = summary || index == 5 ? Visibility.Visible : Visibility.Collapsed;
        }

        private async System.Threading.Tasks.Task LoadStaffAsync()
        {
            if (_department == null || _staffLoaded) 
            {
                RenderStaff();
                return;
            }
            using var people = new EmployeeService(_dbContextFactory);
            var rows = await people.GetAllAsync(includeDeleted: true);
            _staff.Clear();
            foreach (var employee in rows.Where(item => item.Supplement?.DepartmentId == _department.Id))
                _staff.Add(EmployeeListPage.MapToModel(employee));
            await EmployeeListPage.ApplyRosterMetricsAsync(_staff, _dbContextFactory);
            _staffLoaded = true;
            RenderStaff();
        }

        private void OnStaffNavigate(Page page) => NavigationRequested?.Invoke(page);

        private void RenderStaff()
        {
            var term = StaffSearch.Text?.Trim() ?? string.Empty;
            var filtered = _staff.Where(item =>
                string.IsNullOrWhiteSpace(term) ||
                item.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.PersonnelCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                item.Position.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            var pages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)StaffPageSize));
            if (_staffPage > pages) _staffPage = pages;
            StaffList.Items.Clear();
            foreach (var item in filtered.Skip((_staffPage - 1) * StaffPageSize).Take(StaffPageSize))
                StaffList.Items.Add(new EmployeeRowControl { DbContextFactory = _dbContextFactory, DataContext = item });
            StaffEmpty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StaffPageText.Text = filtered.Count == 0
                ? "موردی یافت نشد"
                : $"صفحه {_staffPage} از {pages} · {filtered.Count} نفر";
        }

        private void StaffSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            _staffPage = 1;
            if (_staffLoaded) RenderStaff();
        }

        private void StaffPrev_Click(object sender, RoutedEventArgs e)
        {
            if (_staffPage > 1) { _staffPage--; RenderStaff(); }
        }

        private void StaffNext_Click(object sender, RoutedEventArgs e)
        {
            _staffPage++;
            RenderStaff();
        }

        private async System.Threading.Tasks.Task LoadChartAsync()
        {
            if (_department == null || _chartLoaded || _chartReloading) return;
            _chartReloading = true;
            try
            {
                using var orgChart = new OrgChartService(_dbContextFactory);
                var snapshot = await orgChart.LoadDepartmentAsync(_department.Id);
                var tree = OrgChartLayout.Build(
                    snapshot.Departments,
                    snapshot.People,
                    _department.Id,
                    snapshot.Positions,
                    CurrentChartViewMode());
                _deptChartTree = tree;
                ShowDepartmentChart();
                await BindPositionEditorAsync();
                _chartLoaded = true;
            }
            catch (Exception ex)
            {
                DeptChart.Show(new OrgBox { Title = "چارت", Subtitle = ex.Message, Kind = "empty" });
            }
            finally
            {
                _chartReloading = false;
            }
        }

        private async void ChartViewMode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || ChartPanel?.Visibility != Visibility.Visible) return;
            _chartLoaded = false;
            await LoadChartAsync();
        }

        private void ShowDepartmentChart()
        {
            if (_deptChartTree == null) return;
            var tree = DeptVacantOnly?.IsChecked == true
                ? ApprovedChartVacancy.FilterVacantOnly(_deptChartTree)
                : _deptChartTree;
            DeptChart.Show(tree);
        }

        private void DeptVacantOnly_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            ShowDepartmentChart();
        }

        private void OpenApprovedChart_Click(object sender, RoutedEventArgs e)
        {
            if (_department == null) return;
            NavigationRequested?.Invoke(new ApprovedChartEditorPage(_dbContextFactory, _department.Id, _department.Name, this));
        }

        private OrgChartViewMode CurrentChartViewMode()
        {
            var tag = (ChartViewMode?.SelectedItem as ComboBoxItem)?.Tag as string;
            return tag switch
            {
                "Positions" => OrgChartViewMode.Positions,
                "People" => OrgChartViewMode.People,
                _ => OrgChartViewMode.Both
            };
        }

        private async System.Threading.Tasks.Task BindPositionEditorAsync()
        {
            if (_department == null) return;
            var canManage = PermissionRuntime.Has(PermissionKeys.DepartmentsWrite);
            AddPositionBtn.IsEnabled = canManage;
            PositionTitleTB.IsEnabled = canManage;

            var positions = new OrgPositionService(_dbContextFactory);
            var rows = await positions.ListAsync(_department.Id);
            PositionList.ItemsSource = rows.Select(item => new PositionRow(item)).ToList();
            PositionEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var pick = rows.Select(item => new PositionPick(item.Id, item.Title + (item.IsVacant ? " — خالی" : " — " + item.OccupantName))).ToList();
            pick.Insert(0, new PositionPick(Guid.Empty, "— جایگاه —"));
            PositionPickCB.ItemsSource = pick;
            PositionPickCB.DisplayMemberPath = nameof(PositionPick.Title);
            PositionPickCB.SelectedValuePath = nameof(PositionPick.Id);
            PositionPickCB.SelectedIndex = 0;

            var reports = rows.Select(item => new PositionPick(item.Id, item.Title)).ToList();
            reports.Insert(0, new PositionPick(Guid.Empty, "— بدون بالادستی —"));
            PositionReportsToCB.ItemsSource = reports;
            PositionReportsToCB.DisplayMemberPath = nameof(PositionPick.Title);
            PositionReportsToCB.SelectedValuePath = nameof(PositionPick.Id);
            PositionReportsToCB.SelectedIndex = 0;

            var profiles = await new JobProfileService(_dbContextFactory).ListAsync();
            var profileItems = profiles
                .Where(item => item.DepartmentId == null || item.DepartmentId == _department.Id)
                .Select(item => new PositionPick(item.Id, item.Title))
                .ToList();
            profileItems.Insert(0, new PositionPick(Guid.Empty, "— بدون شناسنامه شغل —"));
            PositionJobProfileCB.ItemsSource = profileItems;
            PositionJobProfileCB.DisplayMemberPath = nameof(PositionPick.Title);
            PositionJobProfileCB.SelectedValuePath = nameof(PositionPick.Id);
            PositionJobProfileCB.SelectedIndex = 0;

            using var employees = new EmployeeService(_dbContextFactory);
            var members = (await employees.GetAllAsync())
                .Where(item => item.Supplement?.DepartmentId == _department.Id && !item.IsDeleted)
                .Select(item => new OccupantPick(item.EmployeeId, (item.FirstName + " " + item.LastName).Trim()))
                .OrderBy(item => item.Name)
                .ToList();
            members.Insert(0, new OccupantPick(Guid.Empty, "— فرد —"));
            PositionOccupantCB.ItemsSource = members;
            PositionOccupantCB.DisplayMemberPath = nameof(OccupantPick.Name);
            PositionOccupantCB.SelectedValuePath = nameof(OccupantPick.Id);
            PositionOccupantCB.SelectedIndex = 0;
        }

        private async void AddPosition_Click(object sender, RoutedEventArgs e)
        {
            if (_department == null) return;
            try
            {
                var title = PositionTitleTB.Text?.Trim();
                var jobProfileId = PositionJobProfileCB.SelectedValue as Guid?;
                var reportsTo = PositionReportsToCB.SelectedValue as Guid?;
                await new OrgPositionService(_dbContextFactory).CreateAsync(new OrgPositionRecord
                {
                    DepartmentId = _department.Id,
                    Title = title ?? string.Empty,
                    JobProfileId = jobProfileId == Guid.Empty ? null : jobProfileId,
                    ReportsToPositionId = reportsTo == Guid.Empty ? null : reportsTo,
                    IsActive = true
                });
                PositionTitleTB.Text = string.Empty;
                _chartLoaded = false;
                await LoadChartAsync();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("جایگاه", ex.Message);
            }
        }

        private async void AssignPosition_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (PositionPickCB.SelectedValue is not Guid positionId || positionId == Guid.Empty)
                    throw new InvalidOperationException("جایگاه را انتخاب کنید.");
                if (PositionOccupantCB.SelectedValue is not Guid employeeId || employeeId == Guid.Empty)
                    throw new InvalidOperationException("فرد را انتخاب کنید.");
                await new OrgPositionService(_dbContextFactory).AssignAsync(positionId, employeeId);
                _chartLoaded = false;
                await LoadChartAsync();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("انتصاب", ex.Message);
            }
        }

        private async void UnassignPosition_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (PositionPickCB.SelectedValue is not Guid positionId || positionId == Guid.Empty)
                    throw new InvalidOperationException("جایگاه را انتخاب کنید.");
                await new OrgPositionService(_dbContextFactory).UnassignAsync(positionId);
                _chartLoaded = false;
                await LoadChartAsync();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("خروج از جایگاه", ex.Message);
            }
        }

        private async void DeletePosition_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (PositionPickCB.SelectedValue is not Guid positionId || positionId == Guid.Empty)
                    throw new InvalidOperationException("جایگاه را انتخاب کنید.");
                await new OrgPositionService(_dbContextFactory).DeleteAsync(positionId);
                _chartLoaded = false;
                await LoadChartAsync();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("حذف جایگاه", ex.Message);
            }
        }

        private sealed class PositionRow
        {
            public PositionRow(OrgPositionRecord record)
            {
                Title = record.Title;
                OccupantLabel = record.IsVacant ? "جایگاه خالی" : record.OccupantName ?? "متصدی";
                JobProfileTitle = record.JobProfileTitle ?? "—";
            }

            public string Title { get; }
            public string OccupantLabel { get; }
            public string JobProfileTitle { get; }
        }

        private sealed class PositionPick
        {
            public PositionPick(Guid id, string title)
            {
                Id = id;
                Title = title;
            }

            public Guid Id { get; }
            public string Title { get; }
        }

        private sealed class OccupantPick
        {
            public OccupantPick(Guid id, string name)
            {
                Id = id;
                Name = name;
            }

            public Guid Id { get; }
            public string Name { get; }
        }
    }
}
