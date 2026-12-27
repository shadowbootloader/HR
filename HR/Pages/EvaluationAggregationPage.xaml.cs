using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EvaluationAggregationPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly EvaluationAggregationWorkspaceService _workspace;
        private EvaluationAggregationWorkspaceSnapshot? _workspaceSnapshot;
        private EvaluationAggregationReadinessSnapshot? _readiness;
        private Guid? _selectedEmployeeId;
        private Guid? _displayedAggregateId;
        private bool _busy;
        private bool _writeBusy;
        private bool _reloadQueued;
        private bool _suppressCycleChange;
        private int _cycleLoadSeq;
        private int _detailLoadSeq;

        public event Action<Page>? NavigationRequested;

        public EvaluationAggregationPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new EvaluationAggregationWorkspaceService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            var cycleSeq = BeginCycleLoad();
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                var snapshot = await _workspace.LoadWorkspaceAsync();
                if (!IsCurrentCycleLoad(cycleSeq))
                    return;

                _workspaceSnapshot = snapshot;
                BindWorkspace(snapshot);
                if (!IsCurrentCycleLoad(cycleSeq))
                    return;
                if (CycleBox.SelectedValue is Guid cycleId)
                    await LoadCycleAsync(cycleId);
                else
                    ClearCyclePanels();
            }
            catch (UnauthorizedAccessException ex)
            {
                if (!IsCurrentCycleLoad(cycleSeq))
                    return;
                StatusText.Text = ex.Message;
            }
            catch (Exception ex)
            {
                if (!IsCurrentCycleLoad(cycleSeq))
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

        private void BindWorkspace(EvaluationAggregationWorkspaceSnapshot snapshot)
        {
            PolicyItems.ItemsSource = snapshot.Policies;
            MissingSourcePolicyBox.ItemsSource = snapshot.MissingSourcePolicies;
            LateResponsePolicyBox.ItemsSource = snapshot.LateResponsePolicies;
            AttachPolicyBox.ItemsSource = snapshot.Policies;
            var selectedCycle = CycleBox.SelectedValue as Guid?;
            _suppressCycleChange = true;
            try
            {
                CycleBox.ItemsSource = snapshot.Cycles;
                if (selectedCycle is Guid id && snapshot.Cycles.Any(item => item.Id == id))
                    CycleBox.SelectedValue = id;
                else if (snapshot.Cycles.Count > 0)
                    CycleBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressCycleChange = false;
            }

            ApplyPolicyFormEnabled(snapshot.CanManagePolicies && !_writeBusy);
            ApplyWriteButtonState();
        }

        private async Task LoadCycleAsync(Guid cycleId)
        {
            var cycleSeq = BeginCycleLoad();
            var readiness = await _workspace.LoadCycleReadinessAsync(cycleId);
            if (!IsCurrentCycleLoad(cycleSeq, cycleId))
                return;

            _readiness = readiness;
            CycleStatusText.Text = readiness.CycleTitle + " · " + readiness.CycleStatusLabel
                + " · " + readiness.PolicyLabel;
            CycleLockText.Text = string.IsNullOrWhiteSpace(readiness.AttachBlockedReason)
                ? (readiness.PolicyLocked ? EvaluationAggregationUiLabels.PolicyLocked : string.Empty)
                : readiness.AttachBlockedReason;
            AttachPolicyBox.IsEnabled = readiness.CanAttachPolicy && !_writeBusy;
            if (readiness.AggregationPolicyVersionId is Guid versionId)
                AttachPolicyBox.SelectedValue = versionId;

            EmployeeItems.ItemsSource = readiness.Employees;
            QualityBannerText.Text = string.IsNullOrWhiteSpace(readiness.QualitySummary.SummaryLabel)
                ? AssessmentQualityLabels.EmptyCycleSummary
                : readiness.QualitySummary.SummaryLabel;
            ComputeHintText.Text = string.IsNullOrWhiteSpace(readiness.ComputeBlockedReason)
                ? (readiness.ReadinessNotice ?? "کارمند را انتخاب کنید، پیش‌نویس را محاسبه کنید و سپس نتیجه را منتشر کنید.")
                : readiness.ComputeBlockedReason;
            ApplyWriteButtonState();
            if (_selectedEmployeeId is Guid employeeId
                && readiness.Employees.Any(item => item.EmployeeId == employeeId))
            {
                await LoadEmployeeDetailAsync(cycleId, employeeId);
            }
            else
            {
                _selectedEmployeeId = null;
                ClearBreakdown();
                ApplyWriteButtonState();
            }
        }

        private async Task LoadEmployeeDetailAsync(Guid cycleId, Guid employeeId)
        {
            _selectedEmployeeId = employeeId;
            var cycleSeq = _cycleLoadSeq;
            var detailSeq = ++_detailLoadSeq;
            ApplyWriteButtonState();

            var breakdown = await _workspace.LoadHrBreakdownAsync(cycleId, employeeId);
            if (!IsCurrentDetailLoad(cycleSeq, detailSeq, cycleId, employeeId))
                return;

            BindBreakdown(breakdown);
            ApplyWriteButtonState();
        }

        private void BindBreakdown(EvaluationAggregationHrBreakdown breakdown)
        {
            BreakdownEmptyText.Visibility = breakdown.AggregateId == null ? Visibility.Visible : Visibility.Collapsed;
            BreakdownEmployeeText.Text = breakdown.EmployeeName;
            BreakdownStatusText.Text = breakdown.StatusLabel
                + (breakdown.SourceChangedSincePublish ? " · " + EvaluationAggregationUiLabels.StaleStatus : string.Empty);
            BreakdownTotalText.Text = "نمره کل: " + breakdown.TotalScoreLabel;
            var warnings = breakdown.WarningLabels.ToList();
            if (!string.IsNullOrWhiteSpace(breakdown.OpenAppealNotice) && !warnings.Contains(breakdown.OpenAppealNotice))
                warnings.Add(breakdown.OpenAppealNotice);
            BreakdownWarningText.Text = string.Join(" ", warnings);
            BreakdownSourceItems.ItemsSource = breakdown.Sources;
            BreakdownExcludedItems.ItemsSource = breakdown.ExcludedAttempts;
            QualityDetailText.Text = breakdown.QualityDetailLabel;
            QualitySourceItems.ItemsSource = breakdown.QualitySources;
            QualityDisagreementItems.ItemsSource = breakdown.QualityDisagreementPairs;
            ExplanationLineItems.ItemsSource = breakdown.ExplanationLines;
            _displayedAggregateId = breakdown.AggregateId;
            ViewScoreExplanationButton.Visibility = breakdown.AggregateId == null
                ? Visibility.Collapsed
                : Visibility.Visible;
            if (breakdown.CurrentDraft != null)
            {
                BreakdownStatusText.Text += " · پیش‌نویس جاری: " + breakdown.CurrentDraft.TotalScoreLabel;
            }
        }

        private void ClearCyclePanels()
        {
            _readiness = null;
            EmployeeItems.ItemsSource = null;
            CycleStatusText.Text = string.Empty;
            CycleLockText.Text = string.Empty;
            QualityBannerText.Text = AssessmentQualityLabels.EmptyCycleSummary;
            ComputeHintText.Text = "یک چرخه را انتخاب کنید.";
            ClearBreakdown();
            ApplyWriteButtonState();
        }

        private void ClearBreakdown()
        {
            BreakdownEmployeeText.Text = string.Empty;
            BreakdownStatusText.Text = string.Empty;
            BreakdownTotalText.Text = string.Empty;
            BreakdownWarningText.Text = string.Empty;
            BreakdownSourceItems.ItemsSource = null;
            BreakdownExcludedItems.ItemsSource = null;
            QualityDetailText.Text = string.Empty;
            QualitySourceItems.ItemsSource = null;
            QualityDisagreementItems.ItemsSource = null;
            ExplanationLineItems.ItemsSource = null;
            _displayedAggregateId = null;
            ViewScoreExplanationButton.Visibility = Visibility.Collapsed;
            BreakdownEmptyText.Visibility = Visibility.Visible;
        }

        private void ViewScoreExplanation_Click(object sender, RoutedEventArgs e)
        {
            if (CycleBox.SelectedValue is not Guid cycleId || _selectedEmployeeId is not Guid employeeId)
                return;

            NavigationRequested?.Invoke(new EvaluationScoreExplanationPage(
                _dbContextFactory,
                employeeId,
                cycleId,
                _displayedAggregateId));
        }

        private void ApplyPolicyFormEnabled(bool enabled)
        {
            PolicyCodeBox.IsEnabled = enabled;
            PolicyTitleBox.IsEnabled = enabled;
            SelfWeightBox.IsEnabled = enabled;
            ManagerWeightBox.IsEnabled = enabled;
            PeerWeightBox.IsEnabled = enabled;
            ThreeSixtyWeightBox.IsEnabled = enabled;
            TechnicalWeightBox.IsEnabled = enabled;
            MinPeerCountBox.IsEnabled = enabled;
            MissingSourcePolicyBox.IsEnabled = enabled;
            LateResponsePolicyBox.IsEnabled = enabled;
            DisagreementThresholdBox.IsEnabled = enabled;
            ConfirmLowPeerBox.IsEnabled = enabled;
        }

        private void ApplyWriteButtonState()
        {
            var writesEnabled = !_writeBusy;
            var canManage = writesEnabled && _workspaceSnapshot?.CanManagePolicies == true;
            PublishPolicyButton.IsEnabled = canManage;
            LoadStartingDraftButton.IsEnabled = canManage;

            var canAttach = canManage && _readiness?.CanAttachPolicy == true;
            AttachPolicyButton.IsEnabled = canAttach && _readiness?.AggregationPolicyVersionId == null;
            ChangePolicyButton.IsEnabled = canAttach && _readiness?.AggregationPolicyVersionId != null;
            RemovePolicyButton.IsEnabled = canAttach && _readiness?.AggregationPolicyVersionId != null;
            AttachPolicyBox.IsEnabled = canAttach;

            var row = _readiness?.Employees.FirstOrDefault(item => item.EmployeeId == _selectedEmployeeId);
            var canCompute = writesEnabled && _workspaceSnapshot?.CanComputeAndPublish == true;
            ComputeButton.IsEnabled = canCompute && row?.CanCompute == true;
            PublishAggregateButton.IsEnabled = canCompute && row?.CanPublish == true;
        }

        private async Task RunWriteAsync(Func<Task> action)
        {
            if (_writeBusy)
                return;

            _writeBusy = true;
            ApplyWriteButtonState();
            try
            {
                await action();
            }
            finally
            {
                _writeBusy = false;
                ApplyWriteButtonState();
            }
        }

        private int BeginCycleLoad()
        {
            ++_detailLoadSeq;
            return ++_cycleLoadSeq;
        }

        private bool IsCurrentCycleLoad(int cycleSeq, Guid? cycleId = null)
        {
            if (cycleSeq != _cycleLoadSeq)
                return false;
            if (cycleId is Guid expected)
                return CycleBox.SelectedValue is Guid current && current == expected;
            return true;
        }

        private bool IsCurrentDetailLoad(int cycleSeq, int detailSeq, Guid cycleId, Guid employeeId)
            => cycleSeq == _cycleLoadSeq
                && detailSeq == _detailLoadSeq
                && CycleBox.SelectedValue is Guid currentCycle
                && currentCycle == cycleId
                && _selectedEmployeeId == employeeId;

        private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void BackToCycles_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new EvaluationCyclesPage(_dbContextFactory));

        private void LoadStartingDraft_Click(object sender, RoutedEventArgs e)
        {
            var draft = EvaluationAggregationWorkspaceService.CreateStartingDraft(PolicyCodeBox.Text, PolicyTitleBox.Text);
            ApplyDraft(draft);
            PolicyErrorText.Text = "پیش‌نویس شروع ۲۰/۵۰/۳۰ بارگذاری شد. انتشار خودکار انجام نمی‌شود.";
        }

        private void ApplyDraft(AggregationPolicyDraft draft)
        {
            PolicyCodeBox.Text = draft.Code;
            PolicyTitleBox.Text = draft.Title;
            SelfWeightBox.Text = WeightText(draft, EvaluationTypes.Self);
            ManagerWeightBox.Text = WeightText(draft, EvaluationTypes.Manager);
            PeerWeightBox.Text = WeightText(draft, EvaluationTypes.Peer);
            ThreeSixtyWeightBox.Text = WeightText(draft, EvaluationTypes.ThreeSixty);
            TechnicalWeightBox.Text = WeightText(draft, EvaluationTypes.TechnicalExam);
            MinPeerCountBox.Text = draft.MinPeerCount.ToString(CultureInfo.InvariantCulture);
            MissingSourcePolicyBox.SelectedValue = draft.MissingSourcePolicy;
            LateResponsePolicyBox.SelectedValue = draft.LateResponsePolicy;
            DisagreementThresholdBox.Text = draft.DisagreementThreshold?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ConfirmLowPeerBox.IsChecked = draft.ConfirmLowPeerCount;
        }

        private async void PublishPolicy_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;

            await RunWriteAsync(PublishPolicyCoreAsync);
        }

        private async Task PublishPolicyCoreAsync()
        {
            try
            {
                PolicyErrorText.Text = string.Empty;
                var draft = ReadPolicyDraft();
                var published = await _workspace.PublishPolicyVersionAsync(draft);
                NotificationService.Success("سیاست منتشر شد", published.Code + " نسخه " + published.VersionNumber);
                await ReloadAsync();
            }
            catch (LowPeerCountConfirmationRequiredException ex)
            {
                var answer = MessageBox.Show(ex.Message, "تأیید حداقل همتا", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                {
                    PolicyErrorText.Text = ex.Message;
                    return;
                }

                ConfirmLowPeerBox.IsChecked = true;
                try
                {
                    var draft = ReadPolicyDraft();
                    draft.ConfirmLowPeerCount = true;
                    var published = await _workspace.PublishPolicyVersionAsync(draft);
                    NotificationService.Success("سیاست منتشر شد", published.Code + " نسخه " + published.VersionNumber);
                    await ReloadAsync();
                }
                catch (Exception retry)
                {
                    PolicyErrorText.Text = retry.Message;
                }
            }
            catch (Exception ex)
            {
                PolicyErrorText.Text = ex.Message;
            }
        }

        private async void CycleBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressCycleChange || CycleBox.SelectedValue is not Guid cycleId)
                return;

            try
            {
                AttachErrorText.Text = string.Empty;
                ComputeErrorText.Text = string.Empty;
                await LoadCycleAsync(cycleId);
            }
            catch (Exception ex)
            {
                if (CycleBox.SelectedValue is Guid current && current != cycleId)
                    return;
                AttachErrorText.Text = ex.Message;
            }
        }

        private async void AttachPolicy_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            await RunWriteAsync(AttachSelectedPolicyAsync);
        }

        private async void ChangePolicy_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            await RunWriteAsync(AttachSelectedPolicyAsync);
        }

        private async void RemovePolicy_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            if (CycleBox.SelectedValue is not Guid cycleId)
                return;
            await RunWriteAsync(() => AttachPolicyAsync(cycleId, null));
        }

        private async Task AttachSelectedPolicyAsync()
        {
            if (CycleBox.SelectedValue is not Guid cycleId)
                return;
            if (AttachPolicyBox.SelectedValue is not Guid versionId)
            {
                AttachErrorText.Text = EvaluationCycleAggregationPolicyService.MissingVersionMessage;
                return;
            }

            await AttachPolicyAsync(cycleId, versionId);
        }

        private async Task AttachPolicyAsync(Guid cycleId, Guid? versionId)
        {
            try
            {
                AttachErrorText.Text = string.Empty;
                await _workspace.AttachPolicyToCycleAsync(cycleId, versionId);
                NotificationService.Success("سیاست چرخه به‌روز شد", versionId == null ? "سیاست حذف شد." : "سیاست وصل شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                AttachErrorText.Text = ex.Message;
            }
        }

        private async void EmployeeRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid employeeId)
                return;
            if (CycleBox.SelectedValue is not Guid cycleId)
                return;

            try
            {
                ComputeErrorText.Text = string.Empty;
                await LoadEmployeeDetailAsync(cycleId, employeeId);
            }
            catch (Exception ex)
            {
                if (_selectedEmployeeId != employeeId
                    || CycleBox.SelectedValue is not Guid current
                    || current != cycleId)
                {
                    return;
                }

                ComputeErrorText.Text = ex.Message;
            }
        }

        private async void Compute_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;
            if (CycleBox.SelectedValue is not Guid cycleId || _selectedEmployeeId is not Guid employeeId)
                return;

            await RunWriteAsync(() => ComputeCoreAsync(cycleId, employeeId));
        }

        private async Task ComputeCoreAsync(Guid cycleId, Guid employeeId)
        {
            try
            {
                ComputeErrorText.Text = string.Empty;
                var draft = await _workspace.ComputeAggregateAsync(cycleId, employeeId);
                NotificationService.Success("پیش‌نویس محاسبه شد", EvaluationAggregationUiLabels.Score(draft.TotalScore));
                if (CycleBox.SelectedValue is Guid current && current == cycleId)
                    await LoadCycleAsync(cycleId);
            }
            catch (Exception ex)
            {
                ComputeErrorText.Text = ex.Message;
            }
        }

        private async void PublishAggregate_Click(object sender, RoutedEventArgs e)
        {
            if (_writeBusy)
                return;

            var row = _readiness?.Employees.FirstOrDefault(item => item.EmployeeId == _selectedEmployeeId);
            if (row?.DraftAggregateId is not Guid aggregateId)
                return;

            await RunWriteAsync(() => PublishAggregateCoreAsync(row, aggregateId));
        }

        private async Task PublishAggregateCoreAsync(EvaluationAggregationEmployeeRow row, Guid aggregateId)
        {
            if (row.HasOpenAppeal)
            {
                var appeal = MessageBox.Show(
                    EvaluationAggregationLabels.OpenAppealLabel + " انتشار نتیجه ادامه یابد؟",
                    "اعتراض باز",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (appeal != MessageBoxResult.Yes)
                    return;
            }

            if (row.HasPublishedResult)
            {
                var republish = MessageBox.Show(
                    "نتیجه منتشرشده قبلی با این پیش‌نویس جایگزین شود؟",
                    "انتشار دوباره",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (republish != MessageBoxResult.Yes)
                    return;
            }
            else
            {
                var confirm = MessageBox.Show(
                    "نتیجه این کارمند منتشر شود؟",
                    "انتشار نتیجه",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes)
                    return;
            }

            try
            {
                ComputeErrorText.Text = string.Empty;
                var published = await _workspace.PublishAggregateAsync(aggregateId);
                var notice = published.WarningLabels.Count == 0
                    ? "نتیجه منتشر شد."
                    : string.Join(" ", published.WarningLabels);
                if (!string.IsNullOrWhiteSpace(published.Notice))
                    notice += " " + published.Notice;
                NotificationService.Success("انتشار نتیجه", notice);
                if (CycleBox.SelectedValue is Guid cycleId)
                    await LoadCycleAsync(cycleId);
            }
            catch (Exception ex)
            {
                ComputeErrorText.Text = ex.Message;
            }
        }

        private AggregationPolicyDraft ReadPolicyDraft()
        {
            var sources = new List<AggregationPolicySourceWeightDraft>();
            AddWeight(sources, EvaluationTypes.Self, SelfWeightBox.Text);
            AddWeight(sources, EvaluationTypes.Manager, ManagerWeightBox.Text);
            AddWeight(sources, EvaluationTypes.Peer, PeerWeightBox.Text);
            AddWeight(sources, EvaluationTypes.ThreeSixty, ThreeSixtyWeightBox.Text);
            AddWeight(sources, EvaluationTypes.TechnicalExam, TechnicalWeightBox.Text);

            return new AggregationPolicyDraft
            {
                Code = PolicyCodeBox.Text,
                Title = PolicyTitleBox.Text,
                EvaluationTypeScope = AggregationPolicyScopes.All,
                MinPeerCount = ParseInt(MinPeerCountBox.Text),
                MinCoveragePercent = 0m,
                MissingSourcePolicy = MissingSourcePolicyBox.SelectedValue as string ?? AggregationMissingSourcePolicies.Fail,
                LateResponsePolicy = LateResponsePolicyBox.SelectedValue as string ?? AggregationLateResponsePolicies.Reject,
                DisagreementThreshold = ParseOptionalDecimal(DisagreementThresholdBox.Text),
                ConfirmLowPeerCount = ConfirmLowPeerBox.IsChecked == true,
                Sources = sources
            };
        }

        private static void AddWeight(List<AggregationPolicySourceWeightDraft> sources, string type, string? text)
        {
            var weight = ParseOptionalDecimal(text);
            if (weight is not decimal value || value <= 0m)
                return;
            sources.Add(new AggregationPolicySourceWeightDraft
            {
                EvaluationType = type,
                WeightPercent = value
            });
        }

        private static string WeightText(AggregationPolicyDraft draft, string type)
        {
            var match = draft.Sources.FirstOrDefault(item => item.EvaluationType == type);
            return match == null ? string.Empty : match.WeightPercent.ToString(CultureInfo.InvariantCulture);
        }

        private static int ParseInt(string? text)
        {
            var normalized = NormalizeNumber(text);
            return int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
                ? value
                : 0;
        }

        private static decimal? ParseOptionalDecimal(string? text)
        {
            var normalized = NormalizeNumber(text);
            if (string.IsNullOrWhiteSpace(normalized))
                return null;
            return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                ? value
                : null;
        }

        private static string NormalizeNumber(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;
            var chars = text.Trim().ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (chars[i] is >= '۰' and <= '۹')
                    chars[i] = (char)('0' + (chars[i] - '۰'));
            }

            return new string(chars);
        }
    }
}
