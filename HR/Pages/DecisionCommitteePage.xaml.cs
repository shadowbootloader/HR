using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Data.Entities;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class DecisionCommitteePage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly DecisionCommitteeService _committee;
        private DecisionCommitteeRecord? _defaultCommittee;
        private bool _busy;
        private bool _reloadQueued;
        private bool _suppressSelection;
        private int _loadSeq;

        public event Action<Page>? NavigationRequested;

        public DecisionCommitteePage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _committee = new DecisionCommitteeService(dbContextFactory);
            InitializeComponent();
            CaseTypeBox.ItemsSource = new[]
            {
                DecisionCaseTypes.Promotion,
                DecisionCaseTypes.Bonus,
                DecisionCaseTypes.Succession,
                DecisionCaseTypes.Other
            };
            CaseTypeBox.SelectedIndex = 0;
            VoteBox.ItemsSource = new[]
            {
                DecisionCaseVotes.Approve,
                DecisionCaseVotes.Reject,
                DecisionCaseVotes.Abstain
            };
            VoteBox.SelectedIndex = 0;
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
                ApplyPermissionChrome();
                if (PermissionRuntime.Has(PermissionKeys.CommitteeDecide))
                    _defaultCommittee = await _committee.EnsureDefaultCommitteeAsync();

                var committees = await _committee.ListCommitteesAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;
                _defaultCommittee ??= committees.FirstOrDefault(item => item.Code == DecisionCommitteeService.DefaultCommitteeCode)
                    ?? committees.FirstOrDefault();
                BindCommittee(_defaultCommittee);

                var employees = await _committee.ListEmployeesAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;
                MemberEmployeeBox.ItemsSource = employees;
                CaseEmployeeBox.ItemsSource = employees;

                var cycles = await _committee.ListWritableCyclesAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;
                CaseCycleBox.ItemsSource = cycles;

                var cases = await _committee.ListCasesAsync();
                if (!IsCurrentLoad(loadSeq))
                    return;
                BindCases(cases);
            }
            catch (UnauthorizedAccessException ex)
            {
                if (!IsCurrentLoad(loadSeq))
                    return;
                StatusText.Text = ex.Message;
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
                if (_reloadQueued)
                {
                    _reloadQueued = false;
                    _ = ReloadCoreAsync();
                }
            }
        }

        private void ApplyPermissionChrome()
        {
            var canDecide = PermissionRuntime.Has(PermissionKeys.CommitteeDecide);
            var canVote = PermissionRuntime.Has(PermissionKeys.CommitteeVote);
            AddMemberButton.IsEnabled = canDecide;
            OpenCaseButton.IsEnabled = canDecide;
            CloseCaseButton.IsEnabled = canDecide;
            ReturnCaseButton.IsEnabled = canDecide;
            MinutesButton.IsEnabled = canDecide;
            VoteButton.IsEnabled = canVote;
            DeclareConflictButton.IsEnabled = canDecide || canVote;
            OpenCard.Visibility = canDecide ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BindCommittee(DecisionCommitteeRecord? committee)
        {
            if (committee == null)
            {
                CommitteeSummaryText.Text = "کمیته تصمیم هنوز ساخته نشده است.";
                MemberItems.ItemsSource = Array.Empty<DecisionCommitteeMemberRecord>();
                return;
            }

            CommitteeSummaryText.Text = committee.Title + " · حد نصاب " + committee.Quorum
                + " · حداقل موافق " + committee.MinApproveVotes
                + " · abstain موافق حساب نمی‌شود";
            MemberItems.ItemsSource = committee.Members;
        }

        private void BindCases(IReadOnlyList<DecisionCaseRecord> cases)
        {
            _suppressSelection = true;
            CaseBox.ItemsSource = cases;
            EmptyCasesText.Visibility = cases.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (cases.Count > 0)
            {
                CaseBox.SelectedIndex = 0;
                BindCase(cases[0]);
            }
            else
            {
                DetailCard.Visibility = Visibility.Collapsed;
            }

            _suppressSelection = false;
        }

        private void BindCase(DecisionCaseRecord record)
        {
            DetailCard.Visibility = Visibility.Visible;
            CaseHeaderText.Text = record.DisplayLabel;
            CaseTallyText.Text = "آرای واجد شرایط " + record.EligibleVoteCount
                + " از حد نصاب " + record.Quorum
                + " · موافق " + record.ApproveVoteCount
                + " از حداقل " + record.MinApproveVotes;
            ConflictItems.ItemsSource = record.OutcomeOnly ? Array.Empty<DecisionCaseConflictRecord>() : record.Conflicts;
            VoteItems.ItemsSource = record.OutcomeOnly ? Array.Empty<DecisionCaseVoteRecord>() : record.Votes;
            MinutesItems.ItemsSource = record.OutcomeOnly ? Array.Empty<DecisionCaseMinutesRecord>() : record.Minutes;
        }

        private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new DashboardPage(_dbContextFactory));

        private async void AddMember_Click(object sender, RoutedEventArgs e)
        {
            if (_defaultCommittee == null || MemberEmployeeBox.SelectedValue is not Guid employeeId)
                return;
            try
            {
                StatusText.Text = string.Empty;
                await _committee.AddMemberAsync(new DecisionCommitteeMemberDraft
                {
                    CommitteeId = _defaultCommittee.Id,
                    EmployeeId = employeeId,
                    Role = MemberRoleBox.Text,
                    IsActive = true
                });
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void OpenCase_Click(object sender, RoutedEventArgs e)
        {
            if (_defaultCommittee == null || CaseEmployeeBox.SelectedValue is not Guid employeeId)
                return;
            if (CaseCycleBox.SelectedValue is not Guid cycleId)
            {
                StatusText.Text = DecisionCommitteeService.MissingCycleMessage;
                return;
            }

            try
            {
                StatusText.Text = string.Empty;
                await _committee.OpenAsync(new DecisionCaseDraft
                {
                    CommitteeId = _defaultCommittee.Id,
                    EmployeeId = employeeId,
                    EvaluationCycleId = cycleId,
                    CaseType = CaseTypeBox.SelectedItem as string ?? DecisionCaseTypes.Other
                }, CancellationToken.None);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void CaseBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection || CaseBox.SelectedValue is not Guid caseId)
                return;
            try
            {
                var record = await _committee.GetCaseAsync(caseId);
                BindCase(record);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void DeclareConflict_Click(object sender, RoutedEventArgs e)
        {
            if (CaseBox.SelectedValue is not Guid caseId)
                return;
            var memberId = AuthSession.Current?.EmployeeId;
            if (memberId is not Guid id)
            {
                StatusText.Text = DecisionCommitteeService.MissingSessionEmployeeMessage;
                return;
            }

            try
            {
                StatusText.Text = string.Empty;
                await _committee.DeclareConflictAsync(caseId, id, ConflictReasonBox.Text, CancellationToken.None);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Vote_Click(object sender, RoutedEventArgs e)
        {
            if (CaseBox.SelectedValue is not Guid caseId)
                return;
            try
            {
                StatusText.Text = string.Empty;
                await _committee.VoteAsync(caseId, new DecisionVoteDraft
                {
                    MemberEmployeeId = AuthSession.Current?.EmployeeId ?? Guid.Empty,
                    Vote = VoteBox.SelectedItem as string ?? string.Empty,
                    Reason = VoteReasonBox.Text
                }, CancellationToken.None);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Minutes_Click(object sender, RoutedEventArgs e)
        {
            if (CaseBox.SelectedValue is not Guid caseId)
                return;
            try
            {
                StatusText.Text = string.Empty;
                await _committee.RecordMinutesAsync(caseId, MinutesBox.Text);
                MinutesBox.Text = string.Empty;
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void CloseCase_Click(object sender, RoutedEventArgs e)
        {
            if (CaseBox.SelectedValue is not Guid caseId)
                return;
            try
            {
                StatusText.Text = string.Empty;
                await _committee.CloseAsync(caseId, CancellationToken.None);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void ReturnCase_Click(object sender, RoutedEventArgs e)
        {
            if (CaseBox.SelectedValue is not Guid caseId)
                return;
            try
            {
                StatusText.Text = string.Empty;
                var reason = string.IsNullOrWhiteSpace(MinutesBox.Text)
                    ? "بازگرداندن پرونده توسط کمیته"
                    : MinutesBox.Text;
                await _committee.ReturnAsync(caseId, reason, CancellationToken.None);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private int BeginLoad() => ++_loadSeq;

        private bool IsCurrentLoad(int loadSeq) => loadSeq == _loadSeq;
    }
}
