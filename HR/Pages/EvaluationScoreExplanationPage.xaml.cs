using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Assessments;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EvaluationScoreExplanationPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly EvaluationScoreExplanationService _explanation;
        private readonly Guid _employeeId;
        private readonly Guid? _initialCycleId;
        private Guid? _initialAggregateId;
        private bool _busy;
        private bool _reloadQueued;
        private bool _suppressCycleChange;
        private int _loadSeq;

        public event Action<Page>? NavigationRequested;

        public EvaluationScoreExplanationPage(
            IDbContextFactory<PersonnelDbContext> dbContextFactory,
            Guid employeeId,
            Guid? initialCycleId = null,
            Guid? initialAggregateId = null)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _employeeId = employeeId;
            _initialCycleId = initialCycleId;
            _initialAggregateId = initialAggregateId;
            _explanation = new EvaluationScoreExplanationService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) => await ReloadAsync();
        }

        public Task ReloadAsync() => ReloadCoreAsync();

        private async Task ReloadCoreAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            var loadSeq = BeginLoad();
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                var cycles = await _explanation.ListExplainableCyclesAsync(_employeeId);
                if (!IsCurrentLoad(loadSeq))
                    return;

                BindCycles(cycles);
                if (!IsCurrentLoad(loadSeq))
                    return;

                if (CycleBox.SelectedValue is Guid cycleId)
                    await LoadExplanationAsync(cycleId, ConsumeInitialAggregate(cycleId), loadSeq);
                else
                    ShowEmptyCycles();
            }
            catch (UnauthorizedAccessException ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
                ShowEmptyCycles();
            }
            catch (Exception ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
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

        private void BindCycles(IReadOnlyList<EvaluationScoreExplanationCycleOption> cycles)
        {
            _suppressCycleChange = true;
            try
            {
                CycleBox.ItemsSource = cycles;
                EmptyCyclesText.Visibility = cycles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                CycleBox.Visibility = cycles.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (cycles.Count == 0)
                {
                    CycleBox.SelectedIndex = -1;
                    return;
                }

                if (_initialCycleId is Guid initial && cycles.Any(item => item.CycleId == initial))
                    CycleBox.SelectedValue = initial;
                else if (CycleBox.SelectedValue is Guid current && cycles.Any(item => item.CycleId == current))
                    CycleBox.SelectedValue = current;
                else
                    CycleBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressCycleChange = false;
            }
        }

        private Guid? ConsumeInitialAggregate(Guid cycleId)
        {
            if (_initialAggregateId is not Guid aggregateId)
                return null;
            if (_initialCycleId is Guid initialCycle && initialCycle != cycleId)
                return null;
            _initialAggregateId = null;
            return aggregateId;
        }

        private async Task LoadExplanationAsync(Guid cycleId, Guid? aggregateId, int loadSeq)
        {
            var explanation = await _explanation.ExplainEmployeeCycleAsync(
                cycleId,
                _employeeId,
                aggregateId);
            if (!IsCurrentLoad(loadSeq) || CycleBox.SelectedValue is not Guid current || current != cycleId)
                return;

            if (explanation == null)
            {
                ShowEmptyAggregate();
                return;
            }

            BindExplanation(explanation);
        }

        private void BindExplanation(EvaluationScoreExplanation explanation)
        {
            EmptyAggregateText.Visibility = Visibility.Collapsed;
            HeaderCard.Visibility = Visibility.Visible;
            EmployeeNameText.Text = explanation.EmployeeName + " · " + explanation.CycleName;
            HeaderStatusText.Text = explanation.StatusLabel;
            TotalScoreText.Text = "نمره کل: " + explanation.TotalScoreLabel;
            var published = explanation.PublishedAtUtc is DateTime at
                ? "انتشار: " + at.ToString("yyyy/MM/dd HH:mm")
                : "زمان انتشار ثبت نشده است.";
            if (!string.IsNullOrWhiteSpace(explanation.PublishedBy))
                published += " · منتشرکننده: " + explanation.PublishedBy;
            PublishedMetaText.Text = published;
            PolicyMetaText.Text = "سیاست "
                + explanation.Policy.PolicyCode
                + " · نسخه "
                + explanation.Policy.VersionNumber
                + " · "
                + explanation.Policy.MissingSourcePolicyLabel
                + (explanation.Policy.WeightsRenormalized ? " · وزن‌ها دوباره توزیع شده‌اند" : string.Empty);
            ExplanationLineItems.ItemsSource = explanation.ExplanationLines;
            SourceItems.ItemsSource = explanation.Sources;
            QualityDetailText.Text = explanation.Quality.DetailLabel;
            QualitySourceItems.ItemsSource = explanation.Quality.Sources;
            DisagreementItems.ItemsSource = explanation.DisagreementPairs;
            ExcludedItems.ItemsSource = explanation.ExcludedAttempts;
            EmptyExcludedText.Visibility = explanation.ExcludedAttempts.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            VersionItems.ItemsSource = explanation.VersionChain;
        }

        private void ShowEmptyCycles()
        {
            EmptyCyclesText.Visibility = Visibility.Visible;
            CycleBox.Visibility = Visibility.Collapsed;
            ShowEmptyAggregate();
        }

        private void ShowEmptyAggregate()
        {
            HeaderCard.Visibility = Visibility.Collapsed;
            EmployeeNameText.Text = string.Empty;
            HeaderStatusText.Text = string.Empty;
            TotalScoreText.Text = string.Empty;
            PublishedMetaText.Text = string.Empty;
            PolicyMetaText.Text = string.Empty;
            ExplanationLineItems.ItemsSource = null;
            SourceItems.ItemsSource = null;
            QualityDetailText.Text = string.Empty;
            QualitySourceItems.ItemsSource = null;
            DisagreementItems.ItemsSource = null;
            ExcludedItems.ItemsSource = null;
            EmptyExcludedText.Visibility = Visibility.Collapsed;
            VersionItems.ItemsSource = null;
            EmptyAggregateText.Visibility = Visibility.Visible;
        }

        private int BeginLoad() => ++_loadSeq;

        private bool IsCurrentLoad(int loadSeq) => loadSeq == _loadSeq;

        private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (EvaluationAggregationWorkspaceService.CanOpenScreen)
                NavigationRequested?.Invoke(new EvaluationAggregationPage(_dbContextFactory));
            else
                NavigationRequested?.Invoke(new EmployeeAssessmentCenterPage(_dbContextFactory));
        }

        private async void CycleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressCycleChange || CycleBox.SelectedValue is not Guid cycleId)
                return;

            var loadSeq = BeginLoad();
            try
            {
                StatusText.Text = string.Empty;
                await LoadExplanationAsync(cycleId, aggregateId: null, loadSeq);
            }
            catch (Exception ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
            }
        }
    }
}
