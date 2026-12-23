using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Auth;
using HR.Services.Projects;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class ProjectsPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly ProjectsWorkspaceService _workspace;
        private ProjectsListSnapshot? _snapshot;
        private int? _editingId;
        private bool _suppressFilter;
        private bool _lookupsBound;
        private readonly SearchDebounce _searchDebounce = new();
        private int _reloadVersion;

        public ProjectsPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _workspace = new ProjectsWorkspaceService(_dbContextFactory);
            InitializeComponent();
            if (PermissionRuntime.Has(PermissionKeys.ProjectsWrite) != true)
            {
                NewProjectButton.Visibility = Visibility.Collapsed;
                SaveButton.Visibility = Visibility.Collapsed;
                ArchiveButton.Visibility = Visibility.Collapsed;
            }

            Loaded += async (_, _) => await ReloadAsync();
        }

        public async Task ReloadAsync()
        {
            var version = ++_reloadVersion;
            try
            {
                StatusText.Text = string.Empty;
                var snapshot = await _workspace.LoadListAsync(ReadFilter());
                if (version != _reloadVersion)
                    return;
                _snapshot = snapshot;
                BindLookups(_snapshot);
                BindMetrics(_snapshot.Metrics);
                ProjectItems.ItemsSource = _snapshot.Projects;
                CountText.Text = _snapshot.Projects.Count + " پروژه";
                EmptyText.Visibility = _snapshot.Projects.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex)
            {
                if (version != _reloadVersion)
                    return;
                StatusText.Text = ex.Message;
            }
        }

        private void BindLookups(ProjectsListSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                if (!_lookupsBound)
                {
                    StatusFilterCombo.Items.Clear();
                    StatusFilterCombo.Items.Add(new ComboBoxItem { Content = ProjectUiLabels.AllFilter, Tag = "" });
                    foreach (var status in ProjectStatuses.All)
                        StatusFilterCombo.Items.Add(new ComboBoxItem { Content = ProjectUiLabels.Status(status), Tag = status });
                    StatusFilterCombo.SelectedIndex = 0;

                    StatusBox.Items.Clear();
                    foreach (var status in ProjectStatuses.All)
                        StatusBox.Items.Add(new ComboBoxItem { Content = ProjectUiLabels.Status(status), Tag = status });
                    StatusBox.SelectedIndex = 0;
                    _lookupsBound = true;
                }

                var departments = new List<ProjectDepartmentOption> { new() { DepartmentId = 0, Title = ProjectUiLabels.AllFilter } };
                departments.AddRange(snapshot.Departments);
                DepartmentFilterCombo.ItemsSource = departments;
                if (DepartmentFilterCombo.SelectedIndex < 0)
                    DepartmentFilterCombo.SelectedIndex = 0;

                var managers = new List<ProjectEmployeeOption> { new() { EmployeeId = Guid.Empty, FullName = ProjectUiLabels.AllFilter } };
                managers.AddRange(snapshot.Managers);
                ManagerFilterCombo.ItemsSource = managers;
                if (ManagerFilterCombo.SelectedIndex < 0)
                    ManagerFilterCombo.SelectedIndex = 0;

                var formDepartments = new List<ProjectDepartmentOption> { new() { DepartmentId = 0, Title = "بدون دپارتمان" } };
                formDepartments.AddRange(snapshot.Departments);
                DepartmentBox.ItemsSource = formDepartments;
                if (DepartmentBox.SelectedIndex < 0)
                    DepartmentBox.SelectedIndex = 0;

                var formManagers = new List<ProjectEmployeeOption> { new() { EmployeeId = Guid.Empty, FullName = "بدون مدیر" } };
                formManagers.AddRange(snapshot.Employees);
                ManagerBox.ItemsSource = formManagers;
                if (ManagerBox.SelectedIndex < 0)
                    ManagerBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(ProjectListMetrics metrics)
        {
            KpiActive.Text = metrics.ActiveProjects.ToString();
            KpiActiveSub.Text = metrics.PlannedProjects + " برنامه‌ریزی‌شده · " + metrics.OnHoldProjects + " متوقف";
            KpiMembers.Text = metrics.AssignedMembers.ToString();
            KpiRequirements.Text = metrics.OpenRoleRequirements.ToString();
            KpiRequirementsSub.Text = metrics.OpenRoles + " نقش باز در پروژه‌های جاری";
            KpiProgress.Text = metrics.AverageActiveProgress.ToString("0.#") + "٪";
            KpiTotalSub.Text = metrics.TotalProjects + " پروژه · " + metrics.ArchivedProjects + " بایگانی";
        }

        private ProjectListFilter ReadFilter()
        {
            var status = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string;
            short? departmentId = DepartmentFilterCombo.SelectedItem is ProjectDepartmentOption department && department.DepartmentId > 0
                ? department.DepartmentId
                : null;
            Guid? managerId = ManagerFilterCombo.SelectedItem is ProjectEmployeeOption manager && manager.EmployeeId != Guid.Empty
                ? manager.EmployeeId
                : null;

            return new ProjectListFilter
            {
                Status = string.IsNullOrWhiteSpace(status) ? null : status,
                DepartmentId = departmentId,
                ManagerEmployeeId = managerId,
                SearchText = SearchBox.Text
            };
        }

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            _searchDebounce.Schedule(ReloadAsync);
        }

        private async void Filter_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

        private void NewProject_Click(object sender, RoutedEventArgs e)
        {
            _editingId = null;
            FormTitle.Text = "پروژه جدید";
            CodeBox.Text = string.Empty;
            TitleBox.Text = string.Empty;
            DescriptionBox.Text = string.Empty;
            ProgressBox.Text = "0";
            StartDatePicker.SelectedDate = null;
            PlannedEndPicker.SelectedDate = null;
            StatusBox.SelectedIndex = 0;
            DepartmentBox.SelectedIndex = 0;
            ManagerBox.SelectedIndex = 0;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ثبت پروژه";
            ArchiveButton.Visibility = Visibility.Collapsed;
            CodeBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!ProjectsWorkspaceService.TryParseProgress(ProgressBox.Text, out var progress))
            {
                FormErrorText.Text = ProjectsWorkspaceService.InvalidProgressInputMessage;
                return;
            }

            var draft = new ProjectFormDraft
            {
                Id = _editingId ?? 0,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                Description = DescriptionBox.Text,
                DepartmentId = DepartmentBox.SelectedItem is ProjectDepartmentOption department && department.DepartmentId > 0
                    ? department.DepartmentId
                    : null,
                ManagerEmployeeId = ManagerBox.SelectedItem is ProjectEmployeeOption manager && manager.EmployeeId != Guid.Empty
                    ? manager.EmployeeId
                    : null,
                Status = (StatusBox.SelectedItem as ComboBoxItem)?.Tag as string ?? ProjectStatuses.Planned,
                ProgressPercent = progress,
                StartDate = StartDatePicker.SelectedDate,
                PlannedEndDate = PlannedEndPicker.SelectedDate
            };

            var validation = ProjectsWorkspaceService.ValidateProjectDraft(draft);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                if (_editingId == null)
                {
                    var created = await _workspace.CreateProjectAsync(draft);
                    NotificationService.Success("پروژه ثبت شد", created.Title);
                    OpenDetail(created.Id);
                }
                else
                {
                    await _workspace.UpdateProjectAsync(draft);
                    NotificationService.Success("پروژه به‌روز شد", draft.Title);
                }

                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void Archive_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;

            var answer = MessageBox.Show(
                "این پروژه بایگانی (لغو) شود؟ پس از بایگانی امکان تخصیص عضو جدید وجود ندارد.",
                "بایگانی پروژه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.ArchiveProjectAsync(_editingId.Value);
                NotificationService.Success("بایگانی شد", "پروژه به وضعیت بایگانی منتقل شد.");
                NewProject_Click(sender, e);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private void ProjectRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is int id)
                OpenDetail(id);
        }

        private void OpenDetail_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is int id)
                OpenDetail(id);
        }

        private void OpenDetail(int projectId)
            => NavigationRequested?.Invoke(new ProjectDetailPage(_dbContextFactory, projectId));
    }
}
