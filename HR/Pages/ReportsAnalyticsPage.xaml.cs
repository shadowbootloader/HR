using System.IO;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace HR.Pages
{
    public partial class ReportsAnalyticsPage : Page
    {
        private readonly ReportsAnalyticsWorkspaceService _workspace;
        private ReportsAnalyticsSnapshot? _snapshot;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;

        public ReportsAnalyticsPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _workspace = new ReportsAnalyticsWorkspaceService(dbContextFactory);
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
                _snapshot = await _workspace.LoadSnapshotAsync(ReadFilter());
                BindSnapshot(_snapshot);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                EmptyState.Visibility = Visibility.Visible;
                EmptyTitle.Text = "بارگذاری گزارش انجام نشد.";
                EmptyHint.Text = ex.Message;
                ContentScroll.Visibility = Visibility.Collapsed;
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

        private void BindSnapshot(ReportsAnalyticsSnapshot snapshot)
        {
            RoleBadgeText.Text = snapshot.RoleBadge;
            ScopeHintText.Text = snapshot.ScopeHint;
            BindLookups(snapshot);
            KpiItems.ItemsSource = snapshot.Kpis;
            GapItems.ItemsSource = snapshot.Gaps;
            CoverageItems.ItemsSource = snapshot.Coverage;
            DistributionItems.ItemsSource = snapshot.Distribution;
            NineBoxItems.ItemsSource = snapshot.NineBox;
            NineBoxHintText.Text = snapshot.NineBoxHint;
            GapCountText.Text = ReportsAnalyticsUiLabels.ToPersianDigits(snapshot.Gaps.Count) + " ردیف";
            GapAccessNoticeText.Text = snapshot.CompetencyAccessNotice;
            GapAccessNoticeText.Visibility = string.IsNullOrWhiteSpace(snapshot.CompetencyAccessNotice)
                ? Visibility.Collapsed
                : Visibility.Visible;
            GapSnapshotNoticeText.Text = snapshot.GapSnapshotNotice;
            GapSnapshotNoticeText.Visibility = string.IsNullOrWhiteSpace(snapshot.GapSnapshotNotice)
                ? Visibility.Collapsed
                : Visibility.Visible;
            GapEmptyText.Visibility = snapshot.Gaps.Count == 0 && string.IsNullOrWhiteSpace(snapshot.GapSnapshotNotice)
                ? Visibility.Visible
                : Visibility.Collapsed;
            CoverageEmptyText.Visibility = snapshot.Coverage.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CoverageManagerCompareNoticeText.Text = snapshot.ManagerScoreCompareNotice;
            CoverageManagerCompareNoticeText.Visibility = string.IsNullOrWhiteSpace(snapshot.ManagerScoreCompareNotice)
                ? Visibility.Collapsed
                : Visibility.Visible;
            ManagerScoreWarningItems.ItemsSource = snapshot.ManagerScoreWarnings;
            CoverageManagerScoreInsufficientText.Text = snapshot.ManagerScoreInsufficientNotice;
            CoverageManagerScoreInsufficientText.Visibility = string.IsNullOrWhiteSpace(snapshot.ManagerScoreInsufficientNotice)
                ? Visibility.Collapsed
                : Visibility.Visible;
            CoverageManagerScoreNeutralText.Text = snapshot.ManagerScoreNeutralNotice;
            CoverageManagerScoreNeutralText.Visibility = string.IsNullOrWhiteSpace(snapshot.ManagerScoreNeutralNotice)
                ? Visibility.Collapsed
                : Visibility.Visible;
            DistributionEmptyText.Visibility = snapshot.Distribution.All(item => item.Count == 0)
                ? Visibility.Visible
                : Visibility.Collapsed;

            var empty = snapshot.IsEmpty;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            ContentScroll.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            if (empty)
            {
                EmptyTitle.Text = snapshot.EmptyTitle;
                EmptyHint.Text = snapshot.EmptyHint;
            }

            var exportVisibility = snapshot.CanExport ? Visibility.Visible : Visibility.Collapsed;
            ExportCsvButton.Visibility = exportVisibility;
            ExportTextButton.Visibility = exportVisibility;
        }

        private void BindLookups(ReportsAnalyticsSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                CycleFilterCombo.ItemsSource = snapshot.Cycles;
                CycleFilterCombo.SelectedItem = snapshot.Cycles.FirstOrDefault(item => item.Id == snapshot.SelectedCycleId)
                    ?? snapshot.Cycles.FirstOrDefault();
                DepartmentFilterCombo.ItemsSource = snapshot.Departments;
                DepartmentFilterCombo.SelectedItem = snapshot.Departments.FirstOrDefault(item => item.Id == snapshot.SelectedDepartmentId)
                    ?? snapshot.Departments.FirstOrDefault();
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private ReportsAnalyticsFilter ReadFilter()
            => new()
            {
                EvaluationCycleId = (CycleFilterCombo.SelectedItem as ReportsCycleOption)?.Id,
                DepartmentId = (DepartmentFilterCombo.SelectedItem as ReportsDepartmentOption)?.Id
            };

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            await ReloadAsync();
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
            => await ReloadAsync();

        private async void ResetFilter_Click(object sender, RoutedEventArgs e)
        {
            _suppressFilter = true;
            try
            {
                if (CycleFilterCombo.Items.Count > 0)
                    CycleFilterCombo.SelectedIndex = 0;
                if (DepartmentFilterCombo.Items.Count > 0)
                    DepartmentFilterCombo.SelectedIndex = 0;
            }
            finally
            {
                _suppressFilter = false;
            }

            await ReloadAsync();
        }

        private void ExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot == null)
                return;

            var dialog = new SaveFileDialog
            {
                Filter = "CSV|*.csv",
                FileName = "hr-reports-analytics.csv",
                AddExtension = true,
                DefaultExt = ".csv"
            };
            if (dialog.ShowDialog() != true)
                return;

            try
            {
                File.WriteAllBytes(dialog.FileName, _workspace.BuildCsvUtf8Bom(_snapshot));
                NotificationService.Success("خروجی CSV", "گزارش با موفقیت ذخیره شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void ExportText_Click(object sender, RoutedEventArgs e)
        {
            if (_snapshot == null)
                return;

            var dialog = new SaveFileDialog
            {
                Filter = "متن|*.txt",
                FileName = "hr-reports-summary.txt",
                AddExtension = true,
                DefaultExt = ".txt"
            };
            if (dialog.ShowDialog() != true)
                return;

            try
            {
                File.WriteAllText(dialog.FileName, _workspace.BuildTextSummary(_snapshot));
                NotificationService.Success("خلاصه متنی", "خلاصه اجرایی با موفقیت ذخیره شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }
    }
}
