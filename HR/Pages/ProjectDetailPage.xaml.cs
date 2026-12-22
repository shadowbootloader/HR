using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class ProjectDetailPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly ProjectsWorkspaceService _workspace;
        private readonly int _projectId;
        private readonly ObservableCollection<ProjectRequirementDraft> _requirementDrafts = new();
        private ProjectDetailSnapshot? _detail;
        private int? _editingMemberId;

        public ProjectDetailPage(IDbContextFactory<PersonnelDbContext> dbContextFactory, int projectId)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _workspace = new ProjectsWorkspaceService(_dbContextFactory);
            _projectId = projectId;
            InitializeComponent();
            RequirementDraftItems.ItemsSource = _requirementDrafts;
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            try
            {
                StatusText.Text = string.Empty;
                _detail = await _workspace.LoadDetailAsync(_projectId, IncludeInactiveCheck.IsChecked == true);
                Bind(_detail);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void Bind(ProjectDetailSnapshot detail)
        {
            HeaderTitle.Text = detail.Code + " — " + detail.Title;
            HeaderMeta.Text = detail.StatusLabel + "  ·  " + detail.DepartmentName + "  ·  مدیر: " + detail.ManagerName
                + "  ·  پیشرفت " + detail.ProgressPercent + "٪";
            HeaderProgress.Value = detail.ProgressPercent;

            OverviewStatus.Text = detail.StatusLabel;
            OverviewMembers.Text = detail.ActiveMemberCount.ToString();
            OverviewReadiness.Text = detail.TeamReadinessScore.ToString("0.#");
            OverviewDescription.Text = string.IsNullOrWhiteSpace(detail.Description) ? "شرحی ثبت نشده است." : detail.Description;
            OverviewDepartment.Text = "دپارتمان: " + detail.DepartmentName;
            OverviewManager.Text = "مدیر پروژه: " + detail.ManagerName;
            OverviewDates.Text = "شروع: " + detail.StartDateLabel + "   پایان برنامه: " + detail.PlannedEndLabel
                + "   پایان واقعی: " + detail.ActualEndLabel;
            OverviewCoverage.Text = "پوشش شایستگی: " + detail.CoveredRequirements + " از "
                + (detail.CoveredRequirements + detail.UncoveredRequirements)
                + (detail.MandatoryRequirementsMet ? "  · الزامات اجباری برقرار است" : "  · الزامات اجباری ناقص است");

            CodeBox.Text = detail.Code;
            TitleBox.Text = detail.Title;
            DescriptionBox.Text = detail.Description ?? string.Empty;
            ProgressBox.Text = detail.ProgressPercent.ToString();
            StartDatePicker.SelectedDate = detail.StartDate;
            PlannedEndPicker.SelectedDate = detail.PlannedEndDate;

            var departments = new List<ProjectDepartmentOption> { new() { DepartmentId = 0, Title = "بدون دپارتمان" } };
            departments.AddRange(detail.Departments);
            DepartmentBox.ItemsSource = departments;
            DepartmentBox.SelectedItem = departments.FirstOrDefault(item => item.DepartmentId == (detail.DepartmentId ?? 0)) ?? departments[0];

            var managers = new List<ProjectEmployeeOption> { new() { EmployeeId = Guid.Empty, FullName = "بدون مدیر" } };
            managers.AddRange(detail.Employees);
            ManagerBox.ItemsSource = managers;
            ManagerBox.SelectedItem = managers.FirstOrDefault(item => item.EmployeeId == (detail.ManagerEmployeeId ?? Guid.Empty)) ?? managers[0];

            NextStatusBox.Items.Clear();
            foreach (var status in detail.AllowedNextStatuses)
                NextStatusBox.Items.Add(new ComboBoxItem { Content = ProjectUiLabels.Status(status), Tag = status });
            if (NextStatusBox.Items.Count > 0)
                NextStatusBox.SelectedIndex = 0;

            MemberItems.ItemsSource = detail.Members;
            MemberEmployeeBox.ItemsSource = detail.Employees;
            MemberRoleBox.ItemsSource = detail.ExistingRoleTitles;
            RoleGroupItems.ItemsSource = detail.RoleGroups;
            RequirementCompetencyBox.ItemsSource = detail.Competencies;

            CoverageCovered.Text = detail.CoveredRequirements.ToString();
            CoverageGap.Text = detail.UncoveredRequirements.ToString();
            CoverageReadiness.Text = detail.TeamReadinessScore.ToString("0.#");
            CoverageItems.ItemsSource = detail.Coverage;
            CandidateGroupItems.ItemsSource = detail.CandidateMatches;

            AssignmentItems.ItemsSource = detail.Assignments;
            AttemptItems.ItemsSource = detail.Attempts;
            AssessmentBox.ItemsSource = detail.Assessments;
            if (EvaluationTypeBox.Items.Count == 0)
            {
                foreach (var type in EvaluationTypes.All)
                    EvaluationTypeBox.Items.Add(new ComboBoxItem { Content = ProjectUiLabels.EvaluationType(type), Tag = type });
                EvaluationTypeBox.SelectedIndex = 0;
            }

            var assessmentMembers = new List<ProjectEmployeeOption> { new() { EmployeeId = Guid.Empty, FullName = "همه اعضای فعال" } };
            assessmentMembers.AddRange(detail.Members.Where(item => item.IsActive)
                .Select(item => new ProjectEmployeeOption { EmployeeId = item.EmployeeId, FullName = item.EmployeeName }));
            AssessmentMemberBox.ItemsSource = assessmentMembers;
            AssessmentMemberBox.SelectedIndex = 0;
            if (AssessmentDuePicker.SelectedDate == null)
                AssessmentDuePicker.SelectedDate = DateTime.Today.AddDays(14);

            ApplyManageVisibility(detail);
        }

        private void ApplyManageVisibility(ProjectDetailSnapshot detail)
        {
            var canManage = detail.CanManage;
            SaveOverviewButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            UpdateProgressButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            ChangeStatusButton.Visibility = canManage && detail.AllowedNextStatuses.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ArchiveButton.Visibility = canManage && !detail.IsTerminal ? Visibility.Visible : Visibility.Collapsed;
            SaveMemberButton.Visibility = canManage && !detail.IsTerminal ? Visibility.Visible : Visibility.Collapsed;
            SaveRoleButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            SeedCompetencyButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            AssignAssessmentButton.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;

            CodeBox.IsEnabled = canManage;
            TitleBox.IsEnabled = canManage;
            DescriptionBox.IsEnabled = canManage;
            DepartmentBox.IsEnabled = canManage;
            ManagerBox.IsEnabled = canManage;
            StartDatePicker.IsEnabled = canManage;
            PlannedEndPicker.IsEnabled = canManage;
            ProgressBox.IsEnabled = canManage;
        }

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new ProjectsPage(_dbContextFactory));

        private async void SaveOverview_Click(object sender, RoutedEventArgs e)
        {
            if (_detail == null)
                return;
            if (!ProjectsWorkspaceService.TryParseProgress(ProgressBox.Text, out var progress))
            {
                StatusText.Text = ProjectsWorkspaceService.InvalidProgressInputMessage;
                return;
            }

            var draft = new ProjectFormDraft
            {
                Id = _detail.Id,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                Description = DescriptionBox.Text,
                DepartmentId = DepartmentBox.SelectedItem is ProjectDepartmentOption department && department.DepartmentId > 0
                    ? department.DepartmentId
                    : null,
                ManagerEmployeeId = ManagerBox.SelectedItem is ProjectEmployeeOption manager && manager.EmployeeId != Guid.Empty
                    ? manager.EmployeeId
                    : null,
                Status = _detail.Status,
                ProgressPercent = progress,
                StartDate = StartDatePicker.SelectedDate,
                PlannedEndDate = PlannedEndPicker.SelectedDate,
                ActualEndDate = _detail.ActualEndDate
            };

            var validation = ProjectsWorkspaceService.ValidateProjectDraft(draft);
            if (validation != null)
            {
                StatusText.Text = validation;
                return;
            }

            try
            {
                await _workspace.UpdateProjectAsync(draft);
                NotificationService.Success("ذخیره شد", "اطلاعات پروژه به‌روز شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void UpdateProgress_Click(object sender, RoutedEventArgs e)
        {
            if (!ProjectsWorkspaceService.TryParseProgress(ProgressBox.Text, out var progress))
            {
                StatusText.Text = ProjectsWorkspaceService.InvalidProgressInputMessage;
                return;
            }

            try
            {
                await _workspace.UpdateProgressAsync(_projectId, progress);
                NotificationService.Success("پیشرفت", "درصد پیشرفت به‌روز شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void ChangeStatus_Click(object sender, RoutedEventArgs e)
        {
            var status = (NextStatusBox.SelectedItem as ComboBoxItem)?.Tag as string;
            if (string.IsNullOrWhiteSpace(status))
            {
                StatusText.Text = ProjectService.InvalidStatusMessage;
                return;
            }

            try
            {
                await _workspace.ChangeStatusAsync(_projectId, status);
                NotificationService.Success("وضعیت", "وضعیت پروژه تغییر کرد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Archive_Click(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(
                "این پروژه بایگانی (لغو) شود؟",
                "بایگانی پروژه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.ArchiveProjectAsync(_projectId);
                NotificationService.Success("بایگانی شد", "پروژه بایگانی شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void IncludeInactive_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoaded)
                await ReloadAsync();
        }

        private void ResetMemberForm_Click(object sender, RoutedEventArgs e) => ResetMemberForm();

        private void ResetMemberForm()
        {
            _editingMemberId = null;
            MemberFormTitle.Text = "افزودن عضو";
            MemberEmployeeBox.IsEnabled = true;
            MemberEmployeeBox.SelectedIndex = -1;
            MemberRoleBox.Text = string.Empty;
            MemberAllocationBox.Text = "100";
            MemberNotesBox.Text = string.Empty;
            SaveMemberButton.Content = "ثبت عضو";
        }

        private void EditMember_Click(object sender, RoutedEventArgs e)
        {
            if (_detail == null || sender is not FrameworkElement element || element.Tag is not int memberId)
                return;
            var member = _detail.Members.FirstOrDefault(item => item.Id == memberId);
            if (member == null)
                return;

            _editingMemberId = member.Id;
            MemberFormTitle.Text = "ویرایش عضو";
            MemberEmployeeBox.SelectedItem = _detail.Employees.FirstOrDefault(item => item.EmployeeId == member.EmployeeId);
            MemberEmployeeBox.IsEnabled = false;
            MemberRoleBox.Text = member.RoleTitle;
            MemberAllocationBox.Text = member.AllocationPercent.ToString();
            MemberNotesBox.Text = member.Notes ?? string.Empty;
            SaveMemberButton.Content = "ذخیره عضو";
        }

        private async void SaveMember_Click(object sender, RoutedEventArgs e)
        {
            if (!ProjectsWorkspaceService.TryParseAllocation(MemberAllocationBox.Text, out var allocation))
            {
                StatusText.Text = ProjectsWorkspaceService.InvalidAllocationInputMessage;
                return;
            }

            var employeeId = MemberEmployeeBox.SelectedItem is ProjectEmployeeOption employee
                ? employee.EmployeeId
                : Guid.Empty;
            var draft = new ProjectMemberDraft
            {
                MemberId = _editingMemberId ?? 0,
                EmployeeId = employeeId,
                RoleTitle = MemberRoleBox.Text,
                AllocationPercent = allocation,
                Notes = MemberNotesBox.Text
            };

            try
            {
                if (_editingMemberId == null)
                    await _workspace.AssignMemberAsync(_projectId, draft);
                else
                    await _workspace.UpdateMemberAsync(draft);

                NotificationService.Success("اعضای تیم", "عضویت پروژه ذخیره شد.");
                ResetMemberForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void RemoveMember_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not int memberId)
                return;
            var answer = MessageBox.Show("این عضو از پروژه خارج شود؟", "حذف عضو", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.RemoveMemberAsync(memberId);
                NotificationService.Success("اعضای تیم", "عضو از پروژه خارج شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void AddRequirementDraft_Click(object sender, RoutedEventArgs e)
        {
            if (RequirementCompetencyBox.SelectedItem is not ProjectCompetencyOption competency)
            {
                StatusText.Text = ProjectsWorkspaceService.MissingCompetencySelectionMessage;
                return;
            }

            if (!ProjectsWorkspaceService.TryParseScore(RequirementScoreBox.Text, out var score))
            {
                StatusText.Text = ProjectsWorkspaceService.InvalidMinimumScoreInputMessage;
                return;
            }

            if (!ProjectsWorkspaceService.TryParseWeight(RequirementWeightBox.Text, out var weight))
            {
                StatusText.Text = ProjectsWorkspaceService.InvalidWeightInputMessage;
                return;
            }

            if (_requirementDrafts.Any(item => string.Equals(item.CompetencyCode, competency.Code, StringComparison.OrdinalIgnoreCase)))
            {
                StatusText.Text = ProjectsWorkspaceService.DuplicateDraftCompetencyMessage;
                return;
            }

            _requirementDrafts.Add(new ProjectRequirementDraft
            {
                CompetencyCode = competency.Code,
                MinimumScore = score,
                Weight = weight,
                IsMandatory = RequirementMandatoryCheck.IsChecked == true
            });
            StatusText.Text = string.Empty;
        }

        private void RemoveRequirementDraft_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not string code)
                return;
            var existing = _requirementDrafts.FirstOrDefault(item => item.CompetencyCode == code);
            if (existing != null)
                _requirementDrafts.Remove(existing);
        }

        private void EditRole_Click(object sender, RoutedEventArgs e)
        {
            if (_detail == null || sender is not FrameworkElement element || element.Tag is not string roleTitle)
                return;
            var group = _detail.RoleGroups.FirstOrDefault(item => item.RoleTitle == roleTitle);
            if (group == null)
                return;

            RoleTitleBox.Text = group.RoleTitle;
            _requirementDrafts.Clear();
            foreach (var requirement in group.Requirements)
            {
                _requirementDrafts.Add(new ProjectRequirementDraft
                {
                    CompetencyCode = requirement.CompetencyCode,
                    MinimumScore = requirement.MinimumScore,
                    Weight = requirement.Weight,
                    IsMandatory = requirement.IsMandatory
                });
            }
        }

        private async void SaveRole_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await _workspace.SaveRoleRequirementsAsync(_projectId, RoleTitleBox.Text, _requirementDrafts.ToList());
                NotificationService.Success("نقش پروژه", "نیازمندی‌های نقش ذخیره شد.");
                _requirementDrafts.Clear();
                RoleTitleBox.Text = string.Empty;
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void DeleteRole_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not string roleTitle)
                return;
            var answer = MessageBox.Show("نیازمندی‌های این نقش حذف شود؟", "حذف نقش", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.ClearRoleRequirementsAsync(_projectId, roleTitle);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void SeedCompetencies_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await _workspace.SeedCompetencyCatalogAsync();
                NotificationService.Success("شایستگی", "کاتالوگ پیش‌فرض شایستگی بارگذاری شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void AssignCandidate_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.DataContext is not ProjectCandidateRow candidate)
                return;

            try
            {
                await _workspace.AssignMemberAsync(_projectId, new ProjectMemberDraft
                {
                    EmployeeId = candidate.EmployeeId,
                    RoleTitle = candidate.RoleTitle,
                    AllocationPercent = 100
                });
                NotificationService.Success("تخصیص", candidate.EmployeeName + " به نقش " + candidate.RoleTitle + " اضافه شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void AssignAssessment_Click(object sender, RoutedEventArgs e)
        {
            if (AssessmentBox.SelectedItem is not ProjectAssessmentOption assessment)
            {
                StatusText.Text = ProjectsWorkspaceService.MissingAssessmentSelectionMessage;
                return;
            }

            var due = AssessmentDuePicker.SelectedDate ?? DateTime.Today.AddDays(14);
            var evaluationType = (EvaluationTypeBox.SelectedItem as ComboBoxItem)?.Tag as string;
            var memberId = AssessmentMemberBox.SelectedItem is ProjectEmployeeOption member ? member.EmployeeId : Guid.Empty;

            try
            {
                if (memberId == Guid.Empty)
                {
                    var created = await _workspace.AssignProjectAssessmentAsync(_projectId, assessment.Code, due, evaluationType);
                    NotificationService.Success("ارزیابی پروژه", created.Count + " اختصاص ثبت شد.");
                }
                else
                {
                    await _workspace.AssignMemberAssessmentAsync(_projectId, memberId, assessment.Code, due, evaluationType);
                    NotificationService.Success("ارزیابی پروژه", "اختصاص برای عضو انتخاب‌شده ثبت شد.");
                }

                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void CancelAssignment_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement element || element.Tag is not Guid assignmentId)
                return;

            try
            {
                await _workspace.CancelAssignmentAsync(assignmentId);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }
    }
}
