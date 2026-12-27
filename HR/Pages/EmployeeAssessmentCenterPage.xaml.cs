using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HR.Controls;
using HR.Controls.Assessment;
using HR.Data;
using HR.Data.Entities;
using HR.Models;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using MaterialDesignThemes.Wpf;
using SkiaSharp;

namespace HR.Pages
{
    public partial class EmployeeAssessmentCenterPage : Page
    {
        public event Action<Page>? NavigationRequested;
        public ObservableCollection<AssessmentActivityItem> Activities { get; } = new();
        private readonly List<AssessmentTestRow> _allRows = new();
        private readonly List<EmployeeModel> _roster = new();
        private EmployeeModel? _selected;
        private List<AssessmentRecord> _definitions = new();
        private List<AttemptSummary> _history = new();
        private List<AttemptSummary> _pending = new();
        private int _pageIndex;
        private const int PageSize = 6;
        private int _pickerPage = 1;
        private const int PickerPageSize = 8;
        private bool _loadingPeople;
        private int _peopleLoadVersion;
        private int _assessmentLoadGeneration;
        private Guid? _recordingChoicesEmployeeId;
        private int _recordingLoadGeneration;
        private int _assessorLoadGeneration;
        private int _nonResponseLoadGeneration;
        private bool _nonResponseSaving;
        private Guid? _chosenAssessorId;
        private bool _choseNoAssessor;
        private bool _assessorChoiceMade;
        private bool _bindingAssessor;
        private List<RecordingAssessorOption> _assessorOptions = new();
        private LiveChartsCore.SkiaSharpView.WPF.CartesianChart? _scoreChart;
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public EmployeeAssessmentCenterPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            Hero.Medals = new ObservableCollection<MedalItem>();
            SidePanel.Medals = new ObservableCollection<SideMedalItem>();
            SidePanel.Activities = new ObservableCollection<SideActivityItem>();
            SidePanel.XpMax = 100;
            if (!AssessmentAccess.CanManageAssessments)
            {
                BtnNewTest.Visibility = Visibility.Collapsed;
                AssignPanel.Visibility = Visibility.Collapsed;
                RecordingPanel.Visibility = Visibility.Collapsed;
                NonResponsePanel.Visibility = Visibility.Collapsed;
            }
            AssignDue.SelectedDate = DateTime.Today.AddDays(30);
            ApplyScoreExplanationVisibility();
            Loaded += async (_, _) => await LoadPeopleAsync();
        }

        private async System.Threading.Tasks.Task LoadPeopleAsync()
        {
            var version = ++_peopleLoadVersion;
            var pickerScroll = PickerScroll?.VerticalOffset ?? 0;
            _loadingPeople = true;
            try
            {
                using var employees = new EmployeeService(_dbContextFactory);
                var rows = await employees.GetRosterAsync();
                if (version != _peopleLoadVersion)
                    return;

                var next = rows.Select(EmployeeListPage.MapToModel).ToList();
                await EmployeeListPage.ApplyRosterMetricsAsync(next, _dbContextFactory);
                if (version != _peopleLoadVersion)
                    return;

                _roster.Clear();
                _roster.AddRange(next);

                var keep = _selected?.Id;
                var currentDepartment = PickerDepartment.SelectedItem as string;
                var departments = _roster
                    .Select(person => person.Department)
                    .Where(name => !string.IsNullOrWhiteSpace(name) && name != "—")
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToList();
                PickerDepartment.Items.Clear();
                PickerDepartment.Items.Add("همه");
                foreach (var name in departments)
                    PickerDepartment.Items.Add(name);
                PickerDepartment.SelectedItem = currentDepartment != null && PickerDepartment.Items.Contains(currentDepartment)
                    ? currentDepartment
                    : "همه";
                _selected = keep == null ? null : _roster.FirstOrDefault(person => person.Id == keep);
                ApplyManageVisibility();
                ApplyScoreExplanationVisibility();
                ApplyRecordingDefaultsIfPersonChanged();
            }
            catch (Exception ex)
            {
                if (version != _peopleLoadVersion)
                    return;
                if (ex is UnauthorizedAccessException)
                {
                    _roster.Clear();
                    _selected = null;
                }

                MessageBox.Show(ex.Message, "فهرست پرسنل", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                if (version == _peopleLoadVersion)
                    _loadingPeople = false;
            }

            if (version != _peopleLoadVersion)
                return;

            if (_selected == null)
            {
                ShowNoSelection();
                PickerScroll?.ScrollToVerticalOffset(pickerScroll);
                return;
            }

            PickerPanel.Visibility = Visibility.Collapsed;
            BindSelectedPerson(_selected);
            await ReloadAssessmentsAsync();
        }

        private void ApplyManageVisibility()
        {
            var canManage = AssessmentAccess.CanManageAssessments;
            BtnNewTest.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            AssignPanel.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            RecordingPanel.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            ApplyNonResponseVisibility();
            ApplyScoreExplanationVisibility();
        }

        private void ApplyScoreExplanationVisibility()
        {
            if (BtnScoreExplanation == null)
                return;

            BtnScoreExplanation.Visibility = EvaluationScoreExplanationService.CanOpenScreen
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ApplyNonResponseVisibility()
        {
            if (NonResponsePanel == null)
                return;
            var canManage = AssessmentAccess.CanManageAssessments;
            var viewingSelf = _selected != null && AuthSession.Current?.EmployeeId == _selected.Id;
            NonResponsePanel.Visibility = canManage && _selected != null && !viewingSelf
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void PickerSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_loadingPeople || !IsLoaded) return;
            _pickerPage = 1;
            RenderPicker();
        }

        private void PickerFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingPeople || !IsLoaded) return;
            _pickerPage = 1;
            RenderPicker();
        }

        private void PickerPrev_Click(object sender, RoutedEventArgs e)
        {
            if (_pickerPage <= 1) return;
            _pickerPage--;
            RenderPicker();
        }

        private void PickerNext_Click(object sender, RoutedEventArgs e)
        {
            _pickerPage++;
            RenderPicker();
        }

        private void ChangePerson_Click(object sender, RoutedEventArgs e)
        {
            PickerPanel.Visibility = Visibility.Visible;
            RenderPicker();
        }

        private void RenderPicker()
        {
            if (PickerRows == null || PickerSearch == null || PickerStatus == null || PickerDepartment == null) return;
            var term = PickerSearch.Text?.Trim() ?? string.Empty;
            var status = (PickerStatus.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "همه";
            var department = PickerDepartment.SelectedItem as string ?? "همه";
            var filtered = _roster.Where(person =>
                (status == "همه" || person.Status == status) &&
                (department == "همه" || person.Department == department) &&
                (term.Length == 0 ||
                 person.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 (person.PersonnelCode ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 (person.Department ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 (person.Position ?? "").Contains(term, StringComparison.OrdinalIgnoreCase) ||
                 (person.Email ?? "").Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            var pages = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PickerPageSize));
            if (_pickerPage > pages) _pickerPage = pages;
            if (_pickerPage < 1) _pickerPage = 1;
            PickerRows.Children.Clear();
            foreach (var person in filtered.Skip((_pickerPage - 1) * PickerPageSize).Take(PickerPageSize))
            {
                var row = new EmployeeRowControl { SelectionOnly = true, DataContext = person };
                row.EmployeeChosen += (_, _) => SelectPerson(person);
                PickerRows.Children.Add(row);
            }

            var from = filtered.Count == 0 ? 0 : (_pickerPage - 1) * PickerPageSize + 1;
            var to = Math.Min(_pickerPage * PickerPageSize, filtered.Count);
            PickerPageText.Text = filtered.Count == 0
                ? "موردی یافت نشد"
                : $"نمایش {from} تا {to} از {filtered.Count} کارکنان";
            PickerPrev.IsEnabled = _pickerPage > 1;
            PickerNext.IsEnabled = _pickerPage < pages;
        }

        private async void SelectPerson(EmployeeModel person)
        {
            var changed = _selected?.Id != person.Id;
            _selected = person;
            if (changed)
                ClearSelectedPersonRows();
            ApplyRecordingDefaultsIfPersonChanged();
            PickerPanel.Visibility = Visibility.Collapsed;
            BindSelectedPerson(person);
            Hero.EmployeeName = person.FullName;
            Hero.Department = person.Department;
            await ReloadAssessmentsAsync();
        }

        private void ClearSelectedPersonRows()
        {
            _definitions = new();
            _history = new();
            _pending = new();
            _allRows.Clear();
            RefreshList();
            if (_scoreChart != null)
                _scoreChart.Series = Array.Empty<ISeries>();
            BindSide(Array.Empty<AttemptSummary>());
            UpdateFooterStats();
            ApplyNonResponseVisibility();
            NonResponseList?.Children.Clear();
        }

        private void ShowNoSelection()
        {
            _selected = null;
            ApplyRecordingDefaultsIfPersonChanged();
            _definitions = new();
            _history = new();
            _pending = new();
            _allRows.Clear();
            RefreshList();
            Hero.EmployeeName = "کارمندی انتخاب نشده";
            Hero.Role = "";
            PickerPanel.Visibility = Visibility.Visible;
            BindSelectedPerson(null);
            RenderPicker();
            if (_scoreChart != null)
                _scoreChart.Series = Array.Empty<ISeries>();
            BindSide(Array.Empty<AttemptSummary>());
            UpdateFooterStats();
        }

        private async System.Threading.Tasks.Task ReloadAssessmentsAsync()
        {
            var generation = ++_assessmentLoadGeneration;
            var employeeId = _selected?.Id;
            List<AssessmentRecord> definitions;
            List<AttemptSummary> history;
            List<AttemptSummary> pending;
            using var assessments = new AssessmentService(_dbContextFactory);
            try
            {
                definitions = (await assessments.ListAsync()).ToList();
                history = employeeId == null
                    ? new List<AttemptSummary>()
                    : (await assessments.HistoryAsync(employeeId.Value)).ToList();
                pending = employeeId == null
                    ? new List<AttemptSummary>()
                    : (await assessments.PendingAsync(employeeId.Value)).ToList();
            }
            catch (Exception ex)
            {
                if (!AssessmentCenterPersonLoad.ShouldApply(generation, _assessmentLoadGeneration, employeeId, _selected?.Id))
                    return;
                MessageBox.Show(ex.Message, "آزمون‌ها", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!AssessmentCenterPersonLoad.ShouldApply(generation, _assessmentLoadGeneration, employeeId, _selected?.Id))
                return;

            NonResponseList?.Children.Clear();

            _definitions = definitions;
            _history = history;
            _pending = pending;
            if (NonResponseTest != null)
                NonResponseTest.ItemsSource = _definitions.ToList();
            ApplyNonResponseVisibility();

            var person = _selected;
            if (person == null)
            {
                ShowNoSelection();
                return;
            }
            PickerPanel.Visibility = Visibility.Collapsed;
            BindSelectedPerson(person);
            Hero.EmployeeName = person.FullName;
            Hero.Role = AuthSession.Current?.RoleLabel ?? "";
            AssignTest.ItemsSource = _definitions.ToList();
            await BindRecordingChoicesAsync();
            if (!AssessmentCenterPersonLoad.ShouldApply(generation, _assessmentLoadGeneration, employeeId, _selected?.Id))
                return;
            BindRows();
            BindChart(_history);
            BindSide(_history);
            UpdateFooterStats();
            await BindNonResponsesAsync();
            if (!AssessmentCenterPersonLoad.ShouldApply(generation, _assessmentLoadGeneration, employeeId, _selected?.Id))
                return;
        }

        private void BindRows()
        {
            _allRows.Clear();
            foreach (var definition in _definitions)
            {
                var latest = _history.FirstOrDefault(item => item.AssessmentCode == definition.Code);
                var pending = _pending.FirstOrDefault(item => item.AssessmentCode == definition.Code);
                var state = AttemptStatus.Of(latest);
                if (state == "none" && pending != null)
                    state = pending.Status == "Overdue" ? "outlier" : "in-progress";
                var done = state == "completed";
                _allRows.Add(CreateRow(
                    definition.Title,
                    definition.Description ?? definition.Category,
                    definition.Category,
                    PackIconKind.ClipboardText,
                    "#38BDF8",
                    state,
                    done ? (int)Math.Round(latest!.TotalScore ?? 0) : 0,
                    done ? $"{latest!.SubmittedAt:yyyy/MM/dd} · {latest.LevelLabel}" : pending == null ? string.Empty : "موعد " + pending.LevelLabel,
                    definition.Code));
            }

            _pageIndex = 0;
            RefreshList();
        }

        private LiveChartsCore.SkiaSharpView.WPF.CartesianChart EnsureScoreChart()
        {
            if (_scoreChart != null)
                return _scoreChart;

            _scoreChart = new LiveChartsCore.SkiaSharpView.WPF.CartesianChart
            {
                Height = 150,
                Margin = new Thickness(0, 0, 8, 8),
                Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(_scoreChart, Dock.Top);
            if (ScoreChartHost.Parent is DockPanel dock)
            {
                var index = dock.Children.IndexOf(ScoreChartHost);
                dock.Children.Insert(index, _scoreChart);
                dock.Children.Remove(ScoreChartHost);
            }

            return _scoreChart;
        }

        private void BindChart(IReadOnlyList<AttemptSummary> history)
        {
            var chart = EnsureScoreChart();
            chart.Series = new ISeries[]
            {
                new ColumnSeries<double>
                {
                    Values = history.Take(8).Select(item => item.TotalScore ?? 0).Reverse().ToArray(),
                    Fill = new SolidColorPaint(SKColor.Parse("#38BDF8")),
                    Name = "نمره"
                }
            };
            chart.XAxes = new[]
            {
                new Axis
                {
                    Labels = history.Take(8).Select(item => item.Title).Reverse().ToArray(),
                    LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8"))
                }
            };
            chart.YAxes = new[]
            {
                new Axis { MinLimit = 0, MaxLimit = 100, LabelsPaint = new SolidColorPaint(SKColor.Parse("#94A3B8")) }
            };
        }

        private void BindSide(IReadOnlyList<AttemptSummary> history)
        {
            var average = history.Count == 0 ? 0 : (int)Math.Round(history.Average(item => item.TotalScore ?? 0));
            SidePanel.Xp = average;
            SidePanel.NextGoalTitle = history.FirstOrDefault()?.Title ?? "آزمونی ثبت نشده";
            SidePanel.NextGoalDesc = history.FirstOrDefault()?.LevelLabel ?? "نتیجه‌ای برای این کارمند نیست";
            SidePanel.NextGoalPoints = (int)Math.Round(history.FirstOrDefault()?.TotalScore ?? 0);
            SidePanel.Activities = new ObservableCollection<SideActivityItem>(history.Take(6).Select(item => new SideActivityItem
            {
                Time = item.SubmittedAt?.ToString("MM/dd HH:mm") ?? "",
                Title = item.Title,
                Detail = item.TotalScore is double score ? score.ToString("0.#") : "",
                IconKind = PackIconKind.ClipboardCheck,
                IconBrush = (Brush)new BrushConverter().ConvertFrom("#38BDF8")!
            }));
        }

        private AssessmentTestRow CreateRow(
            string title, string subtitle, string categoryText,
            PackIconKind categoryIcon, string categoryColor,
            string status, int progress, string lastDate,
            string definitionId,
            int outlierCount = 0)
        {
            AssessmentTestRow NewRow = new AssessmentTestRow
            {
                Title = title,
                Subtitle = subtitle,
                CategoryText = categoryText,
                CategoryIcon = categoryIcon,
                CategoryBrush = new BrushConverter().ConvertFrom(categoryColor) as Brush ?? Brushes.Transparent,
                Status = status,
                Progress = progress,
                LastDate = lastDate,
                OutlierCount = outlierCount,
                DefinitionId = definitionId
            };
            if (AssessmentAccess.CanStartAttempt)
                NewRow.RowClick += NewRow_RowClick;
            else
                NewRow.IsHitTestVisible = false;
            return NewRow;
        }

        private void UpdateFooterStats()
        {
            if (FooterStats == null) return;
            var scored = _history.Where(item => item.TotalScore.HasValue).Select(item => item.TotalScore!.Value).ToList();
            FooterStats.OverallPercent = scored.Count == 0 ? 0 : (int)Math.Round(scored.Average());
            FooterStats.TotalTests = _allRows.Count;
            FooterStats.PsychologyCount = _allRows.Count(r => r.CategoryText == "روانشناسی");
            FooterStats.JobCount = _allRows.Count(r => r.CategoryText == "شغلی");
            FooterStats.SkillCount = _allRows.Count(r => r.CategoryText == "مهارتی");
            FooterStats.OutlierCount = 0;
            FooterStats.LockedCount = 0;
        }

        private async void NewRow_RowClick(object sender, RoutedEventArgs e)
        {
            if (!AssessmentAccess.CanStartAttempt)
            {
                MessageBox.Show(AssessmentAccess.TakeDeniedMessage);
                return;
            }
            if (sender is not AssessmentTestRow target) return;
            if (_selected == null)
            {
                MessageBox.Show("ابتدا کارمند را انتخاب کنید.");
                return;
            }
            var person = _selected;

            var record = _definitions.FirstOrDefault(item => item.Code == target.DefinitionId);
            if (record == null)
            {
                using var lookup = new AssessmentService(_dbContextFactory);
                record = await lookup.GetByCodeAsync(target.DefinitionId);
            }
            if (record == null)
            {
                MessageBox.Show("تعریف این آزمون پیدا نشد.");
                return;
            }

            var definition = AssessmentDefinitionMapper.ToDefinition(record);
            var cycleId = SelectedRecordingCycleId();
            var evaluationType = SelectedRecordingEvaluationType();
            var pickerVisible = AssessorPickerVisible();
            Guid? evaluatorId;
            try
            {
                var prepared = await ResolveRecordingAssessorAsync(
                    person.Id, definition.Id, cycleId, evaluationType, pickerVisible, "ثبت ارزیابی", checkRecordingAllowed: true);
                if (prepared == null)
                    return;
                evaluatorId = prepared.Value.EvaluatorId;
                if (!string.IsNullOrWhiteSpace(prepared.Value.Notice))
                {
                    MessageBox.Show(
                        prepared.Value.Notice,
                        "ثبت ارزیابی",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                await ShowAssessorRefusalAsync(pickerVisible, ex.Message, "ثبت ارزیابی");
                return;
            }

            var session = new AssessmentSession
            {
                DefinitionId = definition.Id,
                EmployeeId = person.Id.ToString(),
                Status = AssessmentStatus.NotStarted
            };
            var recovery = AssessmentTestSaveRecovery.Start(
                person.Id,
                AuthSession.Current?.EmployeeId,
                AuthSession.Current?.Roles,
                evaluationType,
                cycleId,
                evaluatorId,
                DateTime.Now);
            var shell = new AssessmentTestShellPage(
                definition,
                session,
                recovery,
                async () =>
                {
                    using var optionsService = new AssessmentService(_dbContextFactory);
                    return await optionsService.ListRecordingAssessorOptionsAsync(person.Id, evaluationType);
                });
            shell.Submitted += async submitted =>
            {
                var result = submitted.Result ?? AssessmentScoringEngine.Compute(definition, submitted);
                using var assessments = new AssessmentService(_dbContextFactory);
                await assessments.SaveAttemptAsync(new AttemptSave
                {
                    AttemptId = recovery.AttemptId,
                    AssessmentCode = definition.Id,
                    EmployeeId = recovery.EmployeeId,
                    StartedAt = submitted.StartedAt ?? recovery.StartedAt,
                    SubmittedAt = submitted.CompletedAt ?? DateTime.UtcNow,
                    TotalScore = result.TotalScore,
                    LevelLabel = result.LevelLabel,
                    Summary = result.Summary,
                    EvaluationCycleId = cycleId,
                    EvaluationType = evaluationType,
                    EvaluatorEmployeeId = recovery.EvaluatorForSave(),
                    Answers = submitted.Answers.Select(pair => new AnswerSave
                    {
                        QuestionCode = pair.Key,
                        OptionCode = pair.Value.SelectedOptionIds.FirstOrDefault(),
                        NumericValue = pair.Value.Numeric,
                        TextValue = pair.Value.Text,
                        Score = result.QuestionScores.TryGetValue(pair.Key, out var score) ? score : 0
                    }).ToList()
                });
                recovery.RememberStoredResult(assessments.LastSavedAttempt);
                recovery.MarkSaved();

                if (!string.IsNullOrWhiteSpace(assessments.LastRecordingAuditWarning))
                {
                    MessageBox.Show(
                        assessments.LastRecordingAuditWarning,
                        "ثبت ارزیابی",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            };
            NavigationService?.Navigate(shell);
        }

        /// <summary>فیلتر + مرتب‌سازی + صفحه</summary>
        private void RefreshList()
        {
            IEnumerable<AssessmentTestRow> q = _allRows;

            // تب دسته
            if (CategoryTabs?.SelectedItem is TabItem tab)
            {
                var cat = ExtractTabTitle(tab);
                if (!string.IsNullOrEmpty(cat) && cat != "همه")
                    q = q.Where(r => r.CategoryText == cat);
            }

            // جستجو
            var term = TestSearchBox?.Text?.Trim();
            if (!string.IsNullOrEmpty(term))
            {
                q = q.Where(r =>
                    (r.Title?.Contains(term) ?? false) ||
                    (r.Subtitle?.Contains(term) ?? false) ||
                    (r.CategoryText?.Contains(term) ?? false));
            }

            // وضعیت
            if (StatusFilter?.SelectedItem is ComboBoxItem st && st.Content is string sc)
            {
                if (sc.Contains("تکمیل")) q = q.Where(r => r.Status == "completed");
                else if (sc.Contains("حال انجام")) q = q.Where(r => r.Status == "in-progress");
                else if (sc.Contains("پرت")) q = q.Where(r => r.Status == "outlier");
                else if (sc.Contains("قفل")) q = q.Where(r => r.Status == "locked");
                // "همه" → بدون فیلتر
            }

            // مرتب‌سازی
            if (SortFilter?.SelectedItem is ComboBoxItem so && so.Content is string ss)
            {
                if (ss.Contains("امتیاز") || ss.Contains("پیشرفت"))
                    q = q.OrderByDescending(r => r.Progress);
                // "جدیدترین" → ترتیب فعلی لیست
            }

            var filtered = q.ToList();
            var pageCount = Math.Max(1, (int)Math.Ceiling(filtered.Count / (double)PageSize));
            if (_pageIndex >= pageCount) _pageIndex = pageCount - 1;
            if (_pageIndex < 0) _pageIndex = 0;

            var page = filtered.Skip(_pageIndex * PageSize).Take(PageSize).ToList();

            TestList.Children.Clear();
            foreach (var row in page)
                TestList.Children.Add(row);

            TxtPage.Text = $"{ToFa(_pageIndex + 1)} / {ToFa(pageCount)}";
            TxtCount.Text = $"{ToFa(filtered.Count)} آزمون";
            BtnPrev.IsEnabled = _pageIndex > 0;
            BtnNext.IsEnabled = _pageIndex < pageCount - 1;
        }

        private static string ExtractTabTitle(TabItem tab)
        {
            // اگر Header متن ساده باشد
            if (tab.Header is string s) return s;

            // اگر Header = StackPanel با TextBlock + PackIcon باشد
            if (tab.Header is FrameworkElement fe)
            {
                var tb = FindVisualChild<TextBlock>(fe);
                if (tb != null) return tb.Text;
            }
            return "همه";
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T t) return t;
                var nested = FindVisualChild<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private void BtnPrev_Click(object sender, RoutedEventArgs e)
        {
            if (_pageIndex <= 0) return;
            _pageIndex--;
            RefreshList();
        }

        private void BtnNext_Click(object sender, RoutedEventArgs e)
        {
            _pageIndex++;
            RefreshList();
        }

        private void CategoryTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            _pageIndex = 0;
            RefreshList();
        }

        private void StatusFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            _pageIndex = 0;
            RefreshList();
        }

        private void SortFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            _pageIndex = 0;
            RefreshList();
        }

        private void TestSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            _pageIndex = 0;
            RefreshList();
        }

        private void ApplyRecordingDefaultsIfPersonChanged()
        {
            if (_selected?.Id == _recordingChoicesEmployeeId)
                return;

            _recordingLoadGeneration++;
            _recordingChoicesEmployeeId = _selected?.Id;
            ClearAssessorChoice();
            SelectRecordingCycle(null);
            SelectEvaluationType(AssessmentRecordingChoices.DefaultEvaluationType(
                _selected?.Id, AuthSession.Current?.EmployeeId));
            UpdateRecordingCycleHint(OpenRecordingCycleCount());
        }

        private async System.Threading.Tasks.Task BindRecordingChoicesAsync()
        {
            if (RecordingCycle == null || RecordingEvalType == null)
                return;

            var generation = ++_recordingLoadGeneration;
            var employeeId = _selected?.Id;
            var openCycles = new List<RecordingCycleOption>
            {
                new() { Id = Guid.Empty, Title = "بدون چرخه" }
            };
            string? loadError = null;
            try
            {
                var cycles = new EvaluationCycleService(_dbContextFactory);
                foreach (var cycle in await cycles.ListCyclesAsync(EvaluationCycleStatuses.Active))
                {
                    if (!cycle.IsActive || cycle.EndDate.Date < DateTime.Today)
                        continue;
                    openCycles.Add(new RecordingCycleOption
                    {
                        Id = cycle.Id,
                        Title = string.IsNullOrWhiteSpace(cycle.Title) ? cycle.Code : cycle.Title
                    });
                }
            }
            catch (Exception ex)
            {
                loadError = ex.Message;
            }

            if (!AssessmentRecordingChoices.ShouldApplyLoad(
                    generation, _recordingLoadGeneration, employeeId, _selected?.Id))
                return;

            if (loadError != null)
                MessageBox.Show(loadError, "چرخه ارزیابی", MessageBoxButton.OK, MessageBoxImage.Warning);

            var currentCycle = SelectedRecordingCycleId();
            RecordingCycle.ItemsSource = openCycles;
            var restore = AssessmentRecordingChoices.CycleToRestore(
                currentCycle, openCycles.Where(item => item.Id != Guid.Empty).Select(item => item.Id).ToList());
            SelectRecordingCycle(restore);
            UpdateRecordingCycleHint(openCycles.Count - 1);

            if (RecordingEvalType.SelectedItem == null)
            {
                SelectEvaluationType(AssessmentRecordingChoices.DefaultEvaluationType(
                    _selected?.Id, AuthSession.Current?.EmployeeId));
            }

            await BindAssessorOptionsAsync();
        }

        private async void RecordingEvalType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || _loadingPeople)
                return;
            ClearAssessorChoice();
            await BindAssessorOptionsAsync();
        }

        private void AssessorSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_bindingAssessor) return;
            RenderAssessorOptions();
        }

        private void RecordingAssessor_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_bindingAssessor) return;
            if (RecordingAssessor?.SelectedItem is RecordingAssessorOption option)
            {
                _assessorChoiceMade = true;
                _choseNoAssessor = option.IsNoAssessor;
                _chosenAssessorId = option.IsNoAssessor ? null : option.EmployeeId;
            }
        }

        private async System.Threading.Tasks.Task BindAssessorOptionsAsync()
        {
            if (AssessorPickerPanel == null || RecordingAssessor == null)
                return;

            var pickerVisible = AssessorPickerVisible();
            AssessorPickerPanel.Visibility = pickerVisible ? Visibility.Visible : Visibility.Collapsed;
            if (!pickerVisible)
            {
                ClearAssessorChoice();
                RecordingAssessor.ItemsSource = null;
                return;
            }

            var generation = ++_assessorLoadGeneration;
            var employeeId = _selected?.Id;
            var evaluationType = SelectedRecordingEvaluationType();
            IReadOnlyList<RecordingAssessorOption> options = Array.Empty<RecordingAssessorOption>();
            string? loadError = null;
            try
            {
                using var assessments = new AssessmentService(_dbContextFactory);
                options = await assessments.ListRecordingAssessorOptionsAsync(employeeId!.Value, evaluationType);
            }
            catch (Exception ex)
            {
                loadError = ex.Message;
            }

            if (!AssessmentAssessorPicker.ShouldApplyOptionsLoad(
                    generation, _assessorLoadGeneration, employeeId, _selected?.Id,
                    evaluationType, SelectedRecordingEvaluationType()))
                return;

            if (loadError != null)
            {
                MessageBox.Show(loadError, "ثبت ارزیابی", MessageBoxButton.OK, MessageBoxImage.Warning);
                ClearAssessorChoice();
                _assessorOptions = new();
                RenderAssessorOptions();
                return;
            }

            _assessorOptions = options.ToList();
            if (_assessorChoiceMade
                && !AssessmentAssessorPicker.ChoiceStillValid(_chosenAssessorId, _choseNoAssessor, _assessorOptions))
            {
                ClearAssessorChoice();
            }

            RenderAssessorOptions();
        }

        private void RenderAssessorOptions()
        {
            if (RecordingAssessor == null) return;
            var term = AssessorSearch?.Text;
            var visible = AssessmentAssessorPicker.FilterVisibleOptions(
                _assessorOptions, term, _assessorChoiceMade, _choseNoAssessor, _chosenAssessorId);
            _bindingAssessor = true;
            try
            {
                RecordingAssessor.ItemsSource = visible;
                RecordingAssessor.SelectedItem = AssessmentAssessorPicker.CurrentChoice(
                    visible, _assessorChoiceMade, _choseNoAssessor, _chosenAssessorId);
            }
            finally
            {
                _bindingAssessor = false;
            }
        }

        private bool AssessorPickerVisible()
            => AssessmentAssessorPicker.ShouldShow(
                AuthSession.Current?.Roles,
                _selected?.Id,
                AuthSession.Current?.EmployeeId,
                SelectedRecordingEvaluationType());

        private void ClearAssessorChoice()
        {
            _assessorLoadGeneration++;
            _chosenAssessorId = null;
            _choseNoAssessor = false;
            _assessorChoiceMade = false;
            _assessorOptions = new();
            if (AssessorSearch != null)
                AssessorSearch.Text = string.Empty;
            if (RecordingAssessor != null)
            {
                _bindingAssessor = true;
                try
                {
                    RecordingAssessor.ItemsSource = null;
                    RecordingAssessor.SelectedItem = null;
                }
                finally
                {
                    _bindingAssessor = false;
                }
            }
        }

        private void RecordingCycle_SelectionChanged(object sender, SelectionChangedEventArgs e)
            => UpdateRecordingCycleHint(OpenRecordingCycleCount());

        private void UpdateRecordingCycleHint(int openCount)
        {
            if (RecordingCycleHint == null) return;
            RecordingCycleHint.Visibility = AssessmentRecordingChoices.ShouldShowCycleHint(
                openCount, SelectedRecordingCycleId())
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private int OpenRecordingCycleCount()
            => RecordingCycle?.Items.Count > 0 ? RecordingCycle.Items.Count - 1 : 0;

        private void SelectRecordingCycle(Guid? cycleId)
        {
            if (RecordingCycle == null) return;
            foreach (var item in RecordingCycle.Items)
            {
                if (item is RecordingCycleOption cycle && cycle.Id == (cycleId ?? Guid.Empty))
                {
                    RecordingCycle.SelectedItem = cycle;
                    return;
                }
            }
        }

        private void SelectEvaluationType(string evaluationType)
        {
            if (RecordingEvalType == null) return;
            foreach (ComboBoxItem item in RecordingEvalType.Items)
            {
                if (item.Tag as string == evaluationType)
                {
                    RecordingEvalType.SelectedItem = item;
                    return;
                }
            }
        }

        private Guid? SelectedRecordingCycleId()
        {
            if (RecordingCycle?.SelectedItem is RecordingCycleOption cycle && cycle.Id != Guid.Empty)
                return cycle.Id;
            return null;
        }

        private string SelectedRecordingEvaluationType()
            => (RecordingEvalType?.SelectedItem as ComboBoxItem)?.Tag as string ?? EvaluationTypes.Self;

        private string SelectedNonResponseDisposition()
            => (NonResponseDisposition?.SelectedItem as ComboBoxItem)?.Tag as string
                ?? AssessmentResponseDispositions.Missing;

        private async System.Threading.Tasks.Task BindNonResponsesAsync()
        {
            if (NonResponseList == null)
                return;

            var generation = ++_nonResponseLoadGeneration;
            var employeeId = _selected?.Id;
            if (employeeId == null || NonResponsePanel?.Visibility != Visibility.Visible)
            {
                if (AssessmentCenterPersonLoad.ShouldApply(generation, _nonResponseLoadGeneration, employeeId, _selected?.Id))
                    NonResponseList.Children.Clear();
                return;
            }

            IReadOnlyList<NonResponseSummary> rows;
            try
            {
                using var assessments = new AssessmentService(_dbContextFactory);
                rows = await assessments.ListNonResponsesAsync(employeeId.Value);
            }
            catch (UnauthorizedAccessException)
            {
                if (!AssessmentCenterPersonLoad.ShouldApply(generation, _nonResponseLoadGeneration, employeeId, _selected?.Id))
                    return;
                NonResponsePanel.Visibility = Visibility.Collapsed;
                NonResponseList.Children.Clear();
                return;
            }
            catch (Exception ex)
            {
                if (!AssessmentCenterPersonLoad.ShouldApply(generation, _nonResponseLoadGeneration, employeeId, _selected?.Id))
                    return;
                NonResponseList.Children.Clear();
                MessageBox.Show(ex.Message, "ثبت بدون پاسخ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!AssessmentCenterPersonLoad.ShouldApply(generation, _nonResponseLoadGeneration, employeeId, _selected?.Id))
                return;

            NonResponseList.Children.Clear();
            foreach (var row in rows)
            {
                NonResponseList.Children.Add(new TextBlock
                {
                    Text = AssessmentNonResponseUi.FormatListRow(
                        row.Title, row.DispositionLabel, row.RecordedAt, row.EvaluationType),
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 13,
                    Margin = new Thickness(0, 0, 0, 4)
                });
            }
        }

        private async void NonResponseRecord_Click(object sender, RoutedEventArgs e)
        {
            if (_nonResponseSaving)
                return;
            if (!AssessmentAccess.CanManageAssessments)
            {
                MessageBox.Show(AssessmentAccess.TakeDeniedMessage);
                return;
            }
            if (_selected == null)
            {
                MessageBox.Show("ابتدا کارمند را انتخاب کنید.");
                return;
            }
            if (AuthSession.Current?.EmployeeId == _selected.Id)
                return;
            if (NonResponseTest?.SelectedItem is not AssessmentRecord test)
            {
                MessageBox.Show("آزمونی را برای ثبت بدون پاسخ انتخاب کنید.", "ثبت بدون پاسخ");
                return;
            }

            var person = _selected;
            var cycleId = SelectedRecordingCycleId();
            var evaluationType = SelectedRecordingEvaluationType();
            var pickerVisible = AssessorPickerVisible();
            Guid? evaluatorId;
            string? notice;
            try
            {
                var prepared = await ResolveRecordingAssessorAsync(
                    person.Id, test.Code, cycleId, evaluationType, pickerVisible, "ثبت بدون پاسخ", checkRecordingAllowed: false);
                if (prepared == null)
                    return;
                evaluatorId = prepared.Value.EvaluatorId;
                notice = prepared.Value.Notice;
            }
            catch (Exception ex)
            {
                await ShowAssessorRefusalAsync(pickerVisible, ex.Message, "ثبت بدون پاسخ");
                return;
            }

            var disposition = SelectedNonResponseDisposition();
            var label = AssessmentResponseDispositions.Label(disposition);
            var confirm = MessageBox.Show(
                AssessmentNonResponseUi.ConfirmMessage(label, test.Title, notice),
                "ثبت بدون پاسخ",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            var attemptId = Guid.NewGuid();
            _nonResponseSaving = true;
            if (NonResponseRecordButton != null)
                NonResponseRecordButton.IsEnabled = false;
            try
            {
                using var assessments = new AssessmentService(_dbContextFactory);
                await assessments.RecordNonResponseAsync(new NonResponseSave
                {
                    AttemptId = attemptId,
                    EmployeeId = person.Id,
                    AssessmentCode = test.Code,
                    EvaluationType = evaluationType,
                    EvaluationCycleId = cycleId,
                    EvaluatorEmployeeId = evaluatorId,
                    Disposition = disposition
                });

                if (!string.IsNullOrWhiteSpace(assessments.LastRecordingAuditWarning))
                {
                    MessageBox.Show(
                        assessments.LastRecordingAuditWarning,
                        "ثبت بدون پاسخ",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }

                MessageBox.Show(
                    AssessmentNonResponseUi.SuccessMessage,
                    "ثبت بدون پاسخ",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                await ShowAssessorRefusalAsync(pickerVisible, ex.Message, "ثبت بدون پاسخ");
                return;
            }
            finally
            {
                _nonResponseSaving = false;
                if (NonResponseRecordButton != null)
                    NonResponseRecordButton.IsEnabled = true;
            }

            if (AssessmentNonResponseUi.ShouldRefreshAfterSave(person.Id, _selected?.Id))
                await BindNonResponsesAsync();
        }

        private async System.Threading.Tasks.Task<(Guid? EvaluatorId, string? Notice)?> ResolveRecordingAssessorAsync(
            Guid employeeId,
            string assessmentCode,
            Guid? cycleId,
            string evaluationType,
            bool pickerVisible,
            string dialogTitle,
            bool checkRecordingAllowed)
        {
            var choiceRefusal = AssessmentAssessorPicker.StartRefusal(pickerVisible, _assessorChoiceMade);
            if (choiceRefusal != null)
            {
                MessageBox.Show(choiceRefusal, dialogTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }

            using var gate = new AssessmentService(_dbContextFactory);
            Guid? preparedEvaluator = null;
            string? notice;
            if (pickerVisible)
            {
                notice = AssessmentAssessorPicker.NoticeForChoice(true, _choseNoAssessor, null);
            }
            else
            {
                var decision = await gate.PrepareRecordingAssessorAsync(employeeId, evaluationType);
                preparedEvaluator = decision.EvaluatorEmployeeId;
                notice = decision.Notice;
            }

            var evaluatorId = AssessmentNonResponseUi.ChosenEvaluator(
                pickerVisible, _choseNoAssessor, _chosenAssessorId, preparedEvaluator);
            if (checkRecordingAllowed)
                await gate.EnsureRecordingAllowedAsync(employeeId, assessmentCode, cycleId, evaluationType, evaluatorId);
            else
                await gate.PrepareRecordingAssessorAsync(employeeId, evaluationType);
            return (evaluatorId, notice);
        }

        private async System.Threading.Tasks.Task ShowAssessorRefusalAsync(
            bool pickerVisible,
            string serviceMessage,
            string dialogTitle)
        {
            var choseNamedAssessor = pickerVisible && _assessorChoiceMade && !_choseNoAssessor;
            var message = AssessmentAssessorPicker.MessageForChosenAssessorRefusal(choseNamedAssessor, serviceMessage);
            MessageBox.Show(message, dialogTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            if (choseNamedAssessor && message == AssessmentAssessorPicker.ChosenAssessorNoLongerEligibleMessage)
                await BindAssessorOptionsAsync();
        }

        private void BindSelectedPerson(EmployeeModel? person)
        {
            if (person == null)
            {
                SelectedPersonCard.Visibility = Visibility.Collapsed;
                ChangePersonButton.Visibility = Visibility.Collapsed;
                SelectedNameText.Text = "کارمندی انتخاب نشده";
                SelectedCodeText.Text = "کد پرسنلی —";
                SelectedDepartmentText.Text = "بدون دپارتمان";
                SelectedAvatarBrush.ImageSource = null;
                SelectedAvatarIcon.Visibility = Visibility.Visible;
                return;
            }

            SelectedPersonCard.Visibility = Visibility.Visible;
            ChangePersonButton.Visibility = Visibility.Visible;
            SelectedNameText.Text = person.FullName;
            SelectedCodeText.Text = string.IsNullOrWhiteSpace(person.PersonnelCode) || person.PersonnelCode == "—"
                ? "کد پرسنلی —"
                : "کد پرسنلی " + person.PersonnelCode;
            SelectedDepartmentText.Text = string.IsNullOrWhiteSpace(person.Department) || person.Department == "—"
                ? "بدون دپارتمان"
                : person.Department;
            var image = ImagePicker.Load(person.PhotoPath);
            SelectedAvatarBrush.ImageSource = image;
            SelectedAvatarIcon.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void Assign_Click(object sender, RoutedEventArgs e)
        {
            if (_selected == null)
            {
                MessageBox.Show("ابتدا یک نفر را از فهرست انتخاب کنید.", "اختصاص آزمون");
                return;
            }
            if (AssignTest.SelectedItem is not AssessmentRecord test || string.IsNullOrWhiteSpace(test.Code))
            {
                MessageBox.Show("آزمونی را برای اختصاص انتخاب کنید.", "اختصاص آزمون");
                return;
            }

            var due = AssignDue.SelectedDate?.Date ?? DateTime.Today.AddDays(30);
            try
            {
                using var assessments = new AssessmentService(_dbContextFactory);
                await assessments.AssignAsync(_selected.Id, test.Code, due);
                var assigned = $"آزمون «{test.Title}» تا {due:yyyy/MM/dd} به {_selected.FullName} اختصاص داده شد و در نمای کلی او دیده می‌شود.";
                if (!string.IsNullOrWhiteSpace(assessments.LastAssignmentNotice))
                    assigned += Environment.NewLine + Environment.NewLine + assessments.LastAssignmentNotice;
                MessageBox.Show(assigned, "اختصاص آزمون");
                await ReloadAssessmentsAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "اختصاص آزمون");
            }
        }

        private void BtnCompetencies_Click(object sender, RoutedEventArgs e)
        {
            NavigationRequested?.Invoke(new CompetenciesPage(_dbContextFactory));
        }

        private void BtnEvaluationCycles_Click(object sender, RoutedEventArgs e)
        {
            NavigationRequested?.Invoke(new EvaluationCyclesPage(_dbContextFactory));
        }

        private void BtnEvidenceExecution_Click(object sender, RoutedEventArgs e)
        {
            NavigationRequested?.Invoke(new AssessmentEvidenceExecutionPage(_dbContextFactory));
        }

        private void BtnScoreExplanation_Click(object sender, RoutedEventArgs e)
        {
            if (!EvaluationScoreExplanationService.CanOpenScreen)
                return;

            Guid? targetEmployeeId = AppRoles.CanManagePeople(AuthSession.Current?.Roles)
                ? _selected?.Id
                : AuthSession.Current?.EmployeeId;
            if (targetEmployeeId is not Guid employeeId || employeeId == Guid.Empty)
            {
                MessageBox.Show("برای دیدن توضیح نمره ابتدا یک کارمند را انتخاب کنید.", "توضیح نمره نهایی");
                return;
            }

            NavigationRequested?.Invoke(new EvaluationScoreExplanationPage(_dbContextFactory, employeeId));
        }

        private void BtnNewTest_Click(object sender, RoutedEventArgs e)
        {
            if (!AssessmentAccess.CanOpenEditor)
            {
                MessageBox.Show(AssessmentAccess.EditDeniedMessage);
                return;
            }

            NavigationService?.Navigate(new AssessmentEditorPage(_dbContextFactory));
        }

        private void ProfileHeroControl_NextMedalClick(object sender, RoutedEventArgs e) { }

        private static string ToFa(int n)
        {
            const string fa = "۰۱۲۳۴۵۶۷۸۹";
            return string.Concat(n.ToString().Select(c => fa[c - '0']));
        }
    }

    public class AssessmentActivityItem
    {
        public string Time { get; set; } = "";
        public string Title { get; set; } = "";
    }

    public sealed class RecordingCycleOption
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
    }

}