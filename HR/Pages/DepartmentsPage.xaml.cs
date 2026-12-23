using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HR.Controls;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using MaterialDesignThemes.Wpf;
using Microsoft.EntityFrameworkCore;
using static HR.Controls.DepartmentCardControl;

namespace HR.Pages
{
    public partial class DepartmentsPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public ObservableCollection<DepartmentModel> Departments { get; set; } = new();
        private bool _loadedOnce;
        private bool _reloadOnReturn;

        public DepartmentsPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            DepartmentItems.ItemsSource = Departments;
            if (PermissionRuntime.Has(PermissionKeys.DepartmentsWrite) != true)
                BtnAddDepartment.Visibility = Visibility.Collapsed;
            Loaded += async (_, _) =>
            {
                if (_loadedOnce && !_reloadOnReturn)
                    return;
                _reloadOnReturn = false;
                await LoadDepartmentsAsync();
            };
        }

        private async Task LoadDepartmentsAsync()
        {
            try
            {
                // صفحه کش می‌شود؛ پس سرویس برای هر بارگذاری جداگانه ساخته و بسته می‌شود.
                using var service = new DepartmentService(_dbContextFactory);
                var list = await service.GetAllAsync();
                var counts = await service.CountMembersAsync();

                var next = new List<DepartmentModel>();

                // رنگ‌ها و آیکون‌ها را بر اساس نام یا به صورت چرخشی اختصاص می‌دهیم
                var styles = new[]
                {
                    (PackIconKind.AccountGroup, CircleColor.LawnGreen, "#14532D", "#86EFAC"),
                    (PackIconKind.DesktopClassic, CircleColor.Blue, "#1E3A5F", "#93C5FD"),
                    (PackIconKind.Cash, CircleColor.LawnGreen, "#14532D", "#86EFAC"),
                    (PackIconKind.CartOutline, CircleColor.Red, "#7F1D1D", "#FECACA"),
                    (PackIconKind.Headset, CircleColor.LawnGreen, "#14532D", "#86EFAC"),
                    (PackIconKind.School, CircleColor.Blue, "#1E3A5F", "#93C5FD"),
                };

                int i = 0;
                foreach (var d in list)
                {
                    var style = styles[i % styles.Length];
                    i++;

                    next.Add(new DepartmentModel
                    {
                        Id = d.DepartmentId,
                        Name = d.Title,
                        Manager = d.Manager != null ? $"{d.Manager.FirstName} {d.Manager.LastName}".Trim() : "—",
                        MembersCount = counts.TryGetValue(d.DepartmentId, out var members) ? members : 0,
                        ProjectsCount = 0,
                        Performance = 0,
                        EvaluationProgress = 0,
                        ProjectProgress = 0,
                        Status = d.IsActive ? "فعال" : "غیرفعال",
                        StatusBackground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(style.Item3)),
                        StatusForeground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(style.Item4)),
                        IconKind = style.Item1,
                        StatusCircle = style.Item2,
                        LogoPath = d.LogoPath
                    });
                }

                if (!SameDepartments(next))
                {
                    Departments.Clear();
                    foreach (var item in next)
                        Departments.Add(item);
                    UpdateSideCards();
                }
                _loadedOnce = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show("خطا در بارگذاری دپارتمان‌ها:\n" + ex.Message, "خطا", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool SameDepartments(List<DepartmentModel> next)
        {
            if (Departments.Count != next.Count)
                return false;
            for (var i = 0; i < next.Count; i++)
            {
                var left = Departments[i];
                var right = next[i];
                if (left.Id != right.Id || left.Name != right.Name || left.Manager != right.Manager
                    || left.MembersCount != right.MembersCount || left.Status != right.Status || left.LogoPath != right.LogoPath)
                    return false;
            }
            return true;
        }

        private void UpdateSideCards()
        {
            CardDepartmentsCount.ValueText = Departments.Count.ToString();
            CardTotalMembers.ValueText = Departments.Sum(d => d.MembersCount).ToString();
            CardAveragePerformance.ValueText = Departments.Any()
                ? Departments.Average(d => d.Performance).ToString("0") + "%"
                : "0%";
        }

        private void DeptTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
        }

        private void DepartmentCard_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element) return;

            var model = element.DataContext as DepartmentModel;
            if (model == null) return;

            _reloadOnReturn = true;
            NavigationRequested?.Invoke(new DepartmentDetailPage(_dbContextFactory, model));
        }

        private void BtnAddDepartment_Click(object sender, RoutedEventArgs e)
        {
            _reloadOnReturn = true;
            NavigationRequested?.Invoke(new AddDepartmentPage(_dbContextFactory));
        }

        private void OrgChart_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new OrgChartPage(_dbContextFactory));

        private void JobProfiles_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new JobProfilesPage(_dbContextFactory));
    }

    public class DepartmentModel
    {
        public short Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Manager { get; set; } = string.Empty;
        public int MembersCount { get; set; }
        public int ProjectsCount { get; set; }
        public double Performance { get; set; }
        public double EvaluationProgress { get; set; }
        public double ProjectProgress { get; set; }
        public string Status { get; set; } = string.Empty;
        public Brush StatusBackground { get; set; } = Brushes.Transparent;
        public Brush StatusForeground { get; set; } = Brushes.Black;
        public PackIconKind IconKind { get; set; }
        public CircleColor StatusCircle { get; set; }
        public string? LogoPath { get; set; }
    }
}
