using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using HR.Controls;
using HR.Data;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using MaterialDesignThemes.Wpf;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EmployeeListPage : Page, INotifyPropertyChanged
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public IDbContextFactory<PersonnelDbContext> DbContextFactory => _dbContextFactory;

        private const int PageSize = 10;

        private readonly List<EmployeeModel> _all = new();
        private readonly ObservableCollection<EmployeeModel> _visible = new();
        // سرویس برای هر عملیات جداگانه ساخته می‌شود: این صفحه در MainWindow کش می‌شود و
        // DbContext بلندمدتِ بسته‌شده در Unloaded هنگام بازگشت به صفحه خطای ObjectDisposed می‌داد.

        private int _currentPage = 1;
        private int _totalPages = 1;
        private string _searchTerm = string.Empty;
        private string _statusFilter = "همه";
        private int _reloadVersion;
        private bool _canWrite;
        private readonly HR.Services.SearchDebounce _searchDebounce = new();

        public int FromIndex { get; private set; }
        public int ToIndex { get; private set; }
        public int TotalCount { get; private set; }
        public int RosterCount { get; private set; }
        public int ActiveCount { get; private set; }
        public int NewHireCount { get; private set; }
        public string RosterCountText { get; private set; } = "0";
        public string ActiveCountText { get; private set; } = "0";
        public string NewHireCountText { get; private set; } = "0";
        public string ActiveShareText { get; private set; } = "—";
        public string NewHireText { get; private set; } = "—";

        public string PaginationText => TotalCount == 0
            ? "موردی یافت نشد"
            : $"نمایش {FromIndex} تا {ToIndex} از {TotalCount} کارکنان";

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

        /// <summary>با نگه‌داشتن Shift، چرخ ماوس جدول را افقی جابه‌جا می‌کند.</summary>
        private void TableHScroll_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0) return;
            TableHScroll.ScrollToHorizontalOffset(TableHScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        }

        public EmployeeListPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();

            DataContext = this;
            EmployeeItems.ItemsSource = _visible;

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            ApplyWritePermission();
            Loaded += async (_, _) => await LoadEmployeesAsync();
        }

        // ==================== چرخه عمر ====================

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            EmployeeRowControl.NavigationRequested -= OnRowNavigationRequested;
            EmployeeRowControl.NavigationRequested += OnRowNavigationRequested;
            EmployeeRowControl.ListRefreshRequested -= OnListRefreshRequested;
            EmployeeRowControl.ListRefreshRequested += OnListRefreshRequested;
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            EmployeeRowControl.NavigationRequested -= OnRowNavigationRequested;
            EmployeeRowControl.ListRefreshRequested -= OnListRefreshRequested;
        }

        private async void OnListRefreshRequested()
            => await LoadEmployeesAsync();

        private void OnRowNavigationRequested(Page page)
            => NavigationRequested?.Invoke(page);

        // ==================== خواندن از پایگاه داده ====================

        private async Task LoadEmployeesAsync()
        {
            var version = ++_reloadVersion;
            var hadRows = _all.Count > 0;
            var horizontal = TableHScroll?.HorizontalOffset ?? 0;
            var vertical = TableVScroll?.VerticalOffset ?? 0;

            try
            {
                using var service = new EmployeeService(_dbContextFactory);
                var employees = await service.GetRosterAsync(includeDeleted: true);
                if (version != _reloadVersion)
                    return;

                var next = employees.Select(MapToModel).ToList();
                await ApplyRosterMetricsAsync(next, _dbContextFactory);
                if (version != _reloadVersion)
                    return;

                MergeRoster(next);
                ApplyWritePermission();
                ApplyFilter(resetPage: !hadRows);
                TableHScroll?.ScrollToHorizontalOffset(horizontal);
                TableVScroll?.ScrollToVerticalOffset(vertical);
            }
            catch (Exception ex)
            {
                if (version != _reloadVersion)
                    return;
                if (ex is UnauthorizedAccessException)
                {
                    _all.Clear();
                    _visible.Clear();
                    ApplyFilter(resetPage: true);
                }

                MessageBox.Show("خطا در بارگذاری لیست کارکنان:\n" + ex.Message, "خطا",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MergeRoster(List<EmployeeModel> next)
        {
            var previous = _all.ToDictionary(item => item.Id);
            var permissionChanged = _canWrite != (PermissionRuntime.Has(PermissionKeys.EmployeesWrite) == true);
            _all.Clear();
            foreach (var incoming in next)
            {
                if (!permissionChanged
                    && previous.TryGetValue(incoming.Id, out var existing)
                    && SameDisplayed(existing, incoming))
                    _all.Add(existing);
                else
                    _all.Add(incoming);
            }
        }

        private static bool SameDisplayed(EmployeeModel left, EmployeeModel right)
            => left.FullName == right.FullName
               && left.Email == right.Email
               && left.NationalCode == right.NationalCode
               && left.PersonnelCode == right.PersonnelCode
               && left.Position == right.Position
               && left.Department == right.Department
               && left.DepartmentIcon == right.DepartmentIcon
               && left.DepartmentLogoPath == right.DepartmentLogoPath
               && left.Status == right.Status
               && left.IsDeleted == right.IsDeleted
               && left.Gender == right.Gender
               && left.PerformanceValue == right.PerformanceValue
               && left.PerformanceLabel == right.PerformanceLabel
               && left.CompletenessPercent == right.CompletenessPercent
               && left.CompletenessLabel == right.CompletenessLabel
               && left.PhotoPath == right.PhotoPath
               && left.HireDate == right.HireDate;

        private void ApplyWritePermission()
        {
            _canWrite = PermissionRuntime.Has(PermissionKeys.EmployeesWrite) == true;
            if (BtnAddEmployee != null)
                BtnAddEmployee.Visibility = _canWrite ? Visibility.Visible : Visibility.Collapsed;
        }

        public static async Task ApplyRosterMetricsAsync(
            IList<EmployeeModel> rows,
            IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            await using var completenessDb = dbContextFactory.CreateDbContext();
            using (var completeness = new ProfileCompletenessReader(completenessDb))
            {
                var reports = await completeness.ReadAllAsync();
                foreach (var row in rows)
                {
                    if (!reports.TryGetValue(row.Id, out var report)) continue;
                    row.CompletenessPercent = report.Percent;
                    row.CompletenessLabel = report.Percent + "٪";
                }
            }

            using var assessments = new AssessmentService(dbContextFactory);
            var scores = await assessments.ScoreAveragesAsync();
            foreach (var row in rows)
            {
                if (!scores.TryGetValue(row.Id, out var average)) continue;
                row.PerformanceValue = average;
                row.PerformanceLabel = Math.Round(average).ToString("0") + "٪";
            }
        }

        public static EmployeeModel MapToModel(HR.Data.Entities.Employee e)
        {
            return new EmployeeModel
            {
                Id = e.EmployeeId,
                FullName = $"{e.FirstName} {e.LastName}".Trim(),
                Email = e.Email,
                NationalCode = EmployeeReadAccess.CanReadFullEmployeeFile ? e.NationalCode : string.Empty,
                PersonnelCode = e.Supplement?.PersonnelCode ?? "—",
                Position = e.Supplement?.PositionTitle ?? "—",
                Department = e.Supplement?.Department?.Title ?? "—",
                DepartmentIcon = DepartmentMark(e.Supplement?.Department?.Title),
                DepartmentLogoPath = e.Supplement?.Department?.LogoPath ?? string.Empty,
                Status = StatusOf(e),
                IsDeleted = e.IsDeleted,
                Gender = e.Gender?.Title ?? "—",
                PerformanceValue = PerformanceOf(e).Value,
                PerformanceLabel = PerformanceOf(e).Label,
                HireDate = e.Supplement?.StartDate,
                PhotoPath = EmployeePhotos.PortraitPath(e.PersonFiles) ?? string.Empty,
                AvatarUrl = PackIconKind.Account
            };
        }

        private static string StatusOf(HR.Data.Entities.Employee employee)
        {
            var onLeave = employee.Leaves?.Any(leave => LeaveService.Covers(leave, DateTime.Today)) == true;
            return RosterStatus.Resolve(
                employee.IsDeleted,
                employee.Supplement?.EndDate,
                onLeave,
                employee.Supplement?.StartDate,
                DateTime.Today);
        }

        private static string DepartmentMark(string? title)
        {
            var text = title?.Trim();
            if (string.IsNullOrEmpty(text)) return "—";
            return text[0].ToString();
        }

        private static (double Value, string Label) PerformanceOf(HR.Data.Entities.Employee _)
            => (0, "—");

        // ==================== فیلتر و صفحه‌بندی ====================

        private void ApplyFilter(bool resetPage)
        {
            var query = _all.AsEnumerable();

            // جستجوی سمت‌کلاینت روی نتایج بارگذاری‌شده
            // (اگر SearchAsync از سرور آمده، این فیلتر تکمیلی است)
            if (!string.IsNullOrWhiteSpace(_searchTerm))
            {
                query = query.Where(x =>
                    x.FullName.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    x.Position.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    x.Department.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    (EmployeeReadAccess.CanReadFullEmployeeFile && x.NationalCode.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase)) ||
                    x.PersonnelCode.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase) ||
                    x.Email.Contains(_searchTerm, StringComparison.OrdinalIgnoreCase));
            }

            query = _statusFilter == "همه"
                ? query.Where(x => x.Status != "حذف‌شده")
                : query.Where(x => x.Status == _statusFilter);

            var filtered = query.ToList();

            if (resetPage) _currentPage = 1;

            _totalPages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
            if (_currentPage > _totalPages) _currentPage = _totalPages;

            SyncVisible(filtered.Skip((_currentPage - 1) * PageSize).Take(PageSize).ToList());

            TotalCount = filtered.Count;
            FromIndex = TotalCount == 0 ? 0 : (_currentPage - 1) * PageSize + 1;
            ToIndex = Math.Min(_currentPage * PageSize, TotalCount);
            UpdateSummary();

            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(FromIndex));
            OnPropertyChanged(nameof(ToIndex));
            OnPropertyChanged(nameof(PaginationText));

            UpdatePaginationUI();
        }

        private void SyncVisible(List<EmployeeModel> page)
        {
            for (var i = _visible.Count - 1; i >= 0; i--)
            {
                if (page.All(item => item.Id != _visible[i].Id))
                    _visible.RemoveAt(i);
            }

            for (var i = 0; i < page.Count; i++)
            {
                if (i < _visible.Count && _visible[i].Id == page[i].Id)
                {
                    if (!ReferenceEquals(_visible[i], page[i]))
                        _visible[i] = page[i];
                    continue;
                }

                var existing = -1;
                for (var j = i; j < _visible.Count; j++)
                {
                    if (_visible[j].Id == page[i].Id)
                    {
                        existing = j;
                        break;
                    }
                }

                if (existing >= 0)
                    _visible.Move(existing, i);
                else
                    _visible.Insert(i, page[i]);

                if (!ReferenceEquals(_visible[i], page[i]))
                    _visible[i] = page[i];
            }

            while (_visible.Count > page.Count)
                _visible.RemoveAt(_visible.Count - 1);
        }

        private void UpdateSummary()
        {
            var roster = _all.Where(x => x.Status != "حذف‌شده").ToList();
            RosterCount = roster.Count;
            ActiveCount = roster.Count(x => x.Status == "فعال");
            var cutoff = DateTime.Today.AddDays(-30);
            NewHireCount = roster.Count(x => x.HireDate.HasValue && x.HireDate.Value.Date >= cutoff);
            ActiveShareText = RosterCount == 0
                ? "—"
                : $"{(ActiveCount * 100.0 / RosterCount):0.#}٪ از نیروها";
            NewHireText = "شروع همکاری در ۳۰ روز اخیر";
            RosterCountText = RosterCount.ToString();
            ActiveCountText = ActiveCount.ToString();
            NewHireCountText = NewHireCount.ToString();

            OnPropertyChanged(nameof(RosterCount));
            OnPropertyChanged(nameof(ActiveCount));
            OnPropertyChanged(nameof(NewHireCount));
            OnPropertyChanged(nameof(RosterCountText));
            OnPropertyChanged(nameof(ActiveCountText));
            OnPropertyChanged(nameof(NewHireCountText));
            OnPropertyChanged(nameof(ActiveShareText));
            OnPropertyChanged(nameof(NewHireText));
        }

        private void UpdatePaginationUI()
        {
            // فیلتر وضعیت هنگام InitializeComponent و قبل از ساخته‌شدن دکمه‌های پایین صفحه صدا زده می‌شود.
            if (BtnPrevious == null || BtnNext == null || BtnCurrent == null
                || BtnPage2 == null || BtnPage3 == null || BtnLast == null || TxtDots == null)
                return;

            BtnPrevious.IsEnabled = _currentPage > 1;
            BtnPrevious.Opacity = BtnPrevious.IsEnabled ? 1 : 0.4;

            BtnNext.IsEnabled = _currentPage < _totalPages;
            BtnNext.Opacity = BtnNext.IsEnabled ? 1 : 0.4;

            BtnCurrent.Content = _currentPage.ToString();
            ShowPageButton(BtnPage2, _currentPage + 1);
            ShowPageButton(BtnPage3, _currentPage + 2);

            var showLast = _totalPages > _currentPage + 2;
            BtnLast.Visibility = showLast ? Visibility.Visible : Visibility.Collapsed;
            BtnLast.Content = _totalPages.ToString();
            TxtDots.Visibility = BtnLast.Visibility;
        }

        private void ShowPageButton(Button button, int page)
        {
            var visible = page <= _totalPages;
            button.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (visible)
                button.Content = page.ToString();
        }

        private void GoToPage(int page)
        {
            if (page < 1 || page > _totalPages || page == _currentPage) return;
            _currentPage = page;
            ApplyFilter(resetPage: false);
        }

        // ==================== رویدادها ====================

        private void BtnPrevious_Click(object sender, RoutedEventArgs e) => GoToPage(_currentPage - 1);

        private void BtnNext_Click(object sender, RoutedEventArgs e) => GoToPage(_currentPage + 1);

        private void PageButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Content?.ToString(), out var page))
                GoToPage(page);
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            _searchTerm = SearchBox.Text?.Trim() ?? string.Empty;
            _searchDebounce.Schedule(() => ApplyFilter(resetPage: true));
        }

        private void StatusFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _statusFilter = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "همه";
            ApplyFilter(resetPage: true);
        }

        private void SummaryCardControl_Loaded(object sender, RoutedEventArgs e) { }

        private void BtnAddEmployee_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AddEmployeePage(_dbContextFactory));

        /// <summary>بارگذاری مجدد لیست از پایگاه داده (مثلاً بعد از ثبت کارمند جدید).</summary>
        public Task RefreshAsync() => LoadEmployeesAsync();
    }

    public class EmployeeModel
    {
        public Guid Id { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string NationalCode { get; set; } = string.Empty;
        public string PersonnelCode { get; set; } = string.Empty;
        public string Position { get; set; } = string.Empty;
        public string Department { get; set; } = string.Empty;
        public string DepartmentIcon { get; set; } = string.Empty;
        public string DepartmentLogoPath { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public bool IsDeleted { get; set; }
        public DateTime? HireDate { get; set; }
        public string Gender { get; set; } = string.Empty;
        public double PerformanceValue { get; set; }
        public string PerformanceLabel { get; set; } = string.Empty;
        public double CompletenessPercent { get; set; }
        public string CompletenessLabel { get; set; } = "—";
        public string PhotoPath { get; set; } = string.Empty;
        public PackIconKind AvatarUrl { get; set; }
    }
}
