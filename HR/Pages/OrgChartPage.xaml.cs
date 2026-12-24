using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services;
using HR.Services.Data;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace HR.Pages
{
    public partial class OrgChartPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private bool _reloadInProgress;
        private string? _shownKey;
        private OrgChartSnapshot? _snapshot;
        private Guid? _focusSeatId;

        public OrgChartPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            Board.PositionClicked += id =>
            {
                _focusSeatId = id;
                Board.Highlight(id);
            };
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            if (_reloadInProgress) return;
            _reloadInProgress = true;
            try
            {
                using var orgChart = new OrgChartService(_dbContextFactory);
                var snapshot = await orgChart.LoadAsync(ensureHeadquarters: true);
                _snapshot = snapshot;
                var vacancyKey = await BindVacanciesAsync();
                var key = DisplayedPageComparison.OrgChartKey(
                    snapshot,
                    CurrentViewMode().ToString(),
                    VacantOnly.IsChecked == true,
                    vacancyKey);
                if (key == _shownKey)
                    return;

                _shownKey = key;
                BindDepartments(snapshot);
                ShowTree();
                if (_focusSeatId is Guid focus)
                    Board.Highlight(focus);
            }
            catch (Exception ex)
            {
                Board.Show(new OrgBox { Title = "چارت", Subtitle = ex.Message, Kind = "empty" });
            }
            finally
            {
                _reloadInProgress = false;
            }
        }

        private void ShowTree()
        {
            if (_snapshot == null) return;
            var tree = OrgChartLayout.Build(
                _snapshot.Departments,
                _snapshot.People,
                focusDepartmentId: null,
                _snapshot.Positions,
                CurrentViewMode());
            if (VacantOnly.IsChecked == true)
                tree = ApprovedChartVacancy.FilterVacantOnly(tree);
            Board.Show(tree);
        }

        private void BindDepartments(OrgChartSnapshot snapshot)
        {
            var items = snapshot.Departments
                .OrderBy(item => item.Title)
                .Select(item => new DeptPick(item.Id, item.Title))
                .ToList();
            items.Insert(0, new DeptPick(0, "— واحد سازمانی —"));
            DepartmentPick.ItemsSource = items;
            DepartmentPick.DisplayMemberPath = nameof(DeptPick.Title);
            DepartmentPick.SelectedValuePath = nameof(DeptPick.Id);
            if (DepartmentPick.SelectedIndex < 0)
                DepartmentPick.SelectedIndex = 0;
        }

        private async Task<string> BindVacanciesAsync()
        {
            try
            {
                var service = ApprovedChartComposition.CreateService(_dbContextFactory);
                var summary = await service.GetVacancySummaryAsync();
                var vacancies = await service.ListVacanciesAsync();
                var board = ApprovedChartVacancy.BuildBoard(summary, vacancies);
                OrgVacancyText.Text = board.OrganizationLabel;
                VacancyStatus.Text = "";
                DepartmentVacancyList.ItemsSource = board.Departments.Select(item => new DeptVacancyPick(item)).ToList();
                DepartmentVacancyList.DisplayMemberPath = nameof(DeptVacancyPick.Label);
                VacancyList.ItemsSource = board.Vacancies.Select(item => new VacancyPick(item)).ToList();
                VacancyList.DisplayMemberPath = nameof(VacancyPick.Label);
                return board.OrganizationLabel + "#" +
                       string.Join(";", board.Departments.Select(item => item.DepartmentId + ":" + item.DepartmentTitle + ":" + item.CountLabel)) + "#" +
                       string.Join(";", board.Vacancies.Select(item => item.SeatId + ":" + item.DepartmentTitle + ":" + item.Title + ":" + item.ReportsToTitle));
            }
            catch (Exception ex)
            {
                OrgVacancyText.Text = "";
                VacancyStatus.Text = ex.Message;
                DepartmentVacancyList.ItemsSource = null;
                VacancyList.ItemsSource = null;
                return "error:" + ex.Message;
            }
        }

        private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Board != null) Board.SetZoom(e.NewValue);
        }

        private async void ViewMode_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            await ReloadAsync();
        }

        private void VacantOnly_Changed(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            ShowTree();
        }

        private OrgChartViewMode CurrentViewMode()
        {
            var tag = (ViewMode?.SelectedItem as ComboBoxItem)?.Tag as string;
            return tag switch
            {
                "Positions" => OrgChartViewMode.Positions,
                "People" => OrgChartViewMode.People,
                _ => OrgChartViewMode.Both
            };
        }

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new DepartmentsPage(_dbContextFactory));

        private void OpenApproved_Click(object sender, RoutedEventArgs e)
        {
            if (DepartmentPick.SelectedItem is not DeptPick pick || pick.Id == 0)
            {
                NotificationService.Warning("چارت مصوب", "واحد سازمانی را انتخاب کنید.");
                return;
            }

            NavigationRequested?.Invoke(new ApprovedChartEditorPage(_dbContextFactory, pick.Id, pick.Title, this));
        }

        private async void ExportAll_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var service = ApprovedChartComposition.CreateService(_dbContextFactory);
                var charts = await ApprovedChartExport.LoadAllApprovedAsync(service);
                if (charts.Count == 0)
                    throw new InvalidOperationException(ApprovedChartExport.NoApprovedChartMessage);

                var dialog = new SaveFileDialog
                {
                    Filter = "Visio (*.vsdx)|*.vsdx",
                    FileName = "org-charts-approved.vsdx"
                };
                if (dialog.ShowDialog() != true) return;
                var exporter = ApprovedChartComposition.CreateExporter();
                using var stream = System.IO.File.Create(dialog.FileName);
                exporter.Write(charts, stream);
                NotificationService.Success("خروجی Visio", "فایل ذخیره شد.");
            }
            catch (Exception ex)
            {
                NotificationService.Warning("خروجی Visio", ex.Message);
            }
        }

        private void VacancyList_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => FocusSelectedVacancy();

        private void VacancyList_Open(object sender, System.Windows.Input.MouseButtonEventArgs e)
            => FocusSelectedVacancy();

        private void FocusSelectedVacancy()
        {
            if (VacancyList.SelectedItem is not VacancyPick pick)
                return;
            _focusSeatId = pick.SeatId;
            if (ViewMode.SelectedIndex != 1)
                ViewMode.SelectedIndex = 1;
            else
                ShowTree();
            Board.Highlight(pick.SeatId);
        }

        private void DepartmentVacancy_Open(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (DepartmentVacancyList.SelectedItem is not DeptVacancyPick pick)
                return;
            NavigationRequested?.Invoke(new ApprovedChartEditorPage(_dbContextFactory, pick.DepartmentId, pick.DepartmentTitle, this));
        }

        private sealed class DeptPick
        {
            public DeptPick(short id, string title)
            {
                Id = id;
                Title = title;
            }

            public short Id { get; }
            public string Title { get; }
        }

        private sealed class DeptVacancyPick
        {
            public DeptVacancyPick(VacancyDepartmentCard card)
            {
                DepartmentId = card.DepartmentId;
                DepartmentTitle = card.DepartmentTitle;
                Label = card.DepartmentTitle + " · " + card.CountLabel;
            }

            public short DepartmentId { get; }
            public string DepartmentTitle { get; }
            public string Label { get; }
        }

        private sealed class VacancyPick
        {
            public VacancyPick(VacantSeatRow row)
            {
                SeatId = row.SeatId;
                Label = row.DepartmentTitle + " · " + row.Title
                    + (string.IsNullOrWhiteSpace(row.ReportsToTitle) ? "" : " · گزارش به " + row.ReportsToTitle);
            }

            public Guid SeatId { get; }
            public string Label { get; }
        }
    }
}
