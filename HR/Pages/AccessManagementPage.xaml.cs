using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class AccessManagementPage : Page
    {
        private readonly AccessManagementWorkspaceService _workspace;
        private readonly ObservableCollection<RoleMatrixEditRow> _roleRows = new();
        private readonly ObservableCollection<UserOverrideEditRow> _userRows = new();
        private bool _suppress;
        private Guid? _selectedUserId;

        public AccessManagementPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _workspace = new AccessManagementWorkspaceService(dbContextFactory);
            InitializeComponent();
            RoleMatrixGrid.ItemsSource = _roleRows;
            UserOverrideGrid.ItemsSource = _userRows;
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            try
            {
                AccessGuard.RequirePermission(PermissionKeys.UsersAndAccessManage);
                StatusText.Text = string.Empty;
                await LoadRoleMatrixAsync();
                await LoadUsersAsync();
                await LoadAuditAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async Task LoadRoleMatrixAsync()
        {
            _suppress = true;
            _roleRows.Clear();
            EnsureRoleColumns();
            foreach (var row in await _workspace.LoadRoleMatrixAsync())
            {
                var edit = new RoleMatrixEditRow
                {
                    PermissionKey = row.PermissionKey,
                    ModuleTitle = row.ModuleTitle,
                    PersianTitle = row.PersianTitle
                };
                foreach (var role in AppRoles.All)
                    edit.Set(role, row.Grants[role]);
                edit.PropertyChanged += RoleRow_PropertyChanged;
                _roleRows.Add(edit);
            }
            _suppress = false;
        }

        private void EnsureRoleColumns()
        {
            if (RoleMatrixGrid.Columns.Count > 2)
                return;

            foreach (var role in AppRoles.All)
            {
                var captured = role;
                RoleMatrixGrid.Columns.Add(new DataGridCheckBoxColumn
                {
                    Header = AppRoles.PersianName(role),
                    Binding = new System.Windows.Data.Binding("Grant" + role) { Mode = System.Windows.Data.BindingMode.TwoWay, UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged },
                    Width = 110
                });
                _ = captured;
            }
        }

        private async void RoleRow_PropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_suppress || sender is not RoleMatrixEditRow row || e.PropertyName == null || !e.PropertyName.StartsWith("Grant", StringComparison.Ordinal))
                return;

            var role = e.PropertyName["Grant".Length..];
            try
            {
                await _workspace.SetRoleGrantAsync(role, row.PermissionKey, row.Get(role));
                await LoadAuditAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                await LoadRoleMatrixAsync();
            }
        }

        private async Task LoadUsersAsync()
        {
            var users = await _workspace.LoadUsersAsync();
            UserBox.ItemsSource = users;
            if (users.Count > 0 && UserBox.SelectedItem == null)
                UserBox.SelectedIndex = 0;
        }

        private async void UserBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (UserBox.SelectedItem is not AccessUserOption option)
                return;
            _selectedUserId = option.UserId;
            await LoadUserPreviewAsync();
        }

        private async Task LoadUserPreviewAsync()
        {
            if (_selectedUserId is not Guid userId)
                return;

            _suppress = true;
            var preview = await _workspace.PreviewUserAsync(userId);
            PreviewPanelText.Text = preview.PanelLabel;
            PreviewSidebarText.Text = "منوی قابل مشاهده: " + string.Join("، ", preview.SidebarItems);
            _userRows.Clear();
            foreach (var item in preview.Permissions)
            {
                _userRows.Add(new UserOverrideEditRow
                {
                    PermissionKey = item.PermissionKey,
                    ModuleTitle = item.ModuleTitle,
                    PersianTitle = item.PersianTitle,
                    EffectiveLabel = item.Allowed ? "مجاز" : "غیرمجاز",
                    Source = item.Source,
                    OverrideEffect = item.OverrideEffect
                });
            }
            _suppress = false;
        }

        private async void OverrideCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppress || _selectedUserId is not Guid userId)
                return;
            if (sender is not ComboBox combo || combo.DataContext is not UserOverrideEditRow row)
                return;
            if (combo.SelectedItem is not ComboBoxItem item || item.Tag is not string effect)
                return;
            if (string.Equals(row.OverrideEffect, effect, StringComparison.Ordinal) && e.RemovedItems.Count == 0)
                return;

            try
            {
                await _workspace.SetUserOverrideAsync(userId, row.PermissionKey, effect);
                await LoadUserPreviewAsync();
                await LoadAuditAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                await LoadUserPreviewAsync();
            }
        }

        private async void ResetOverrides_Click(object sender, RoutedEventArgs e)
        {
            if (_selectedUserId is not Guid userId)
            {
                StatusText.Text = "کاربر را انتخاب کنید.";
                return;
            }

            try
            {
                await _workspace.ResetUserOverridesAsync(userId);
                NotificationService.Success("دسترسی", "استثناهای این کاربر به پیش‌فرض نقش بازگشت.");
                await LoadUserPreviewAsync();
                await LoadAuditAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async Task LoadAuditAsync()
        {
            AuditGrid.ItemsSource = await _workspace.LoadAuditAsync();
        }

        private sealed class RoleMatrixEditRow : INotifyPropertyChanged
        {
            private readonly Dictionary<string, bool> _grants = new(StringComparer.Ordinal);
            public string PermissionKey { get; init; } = string.Empty;
            public string ModuleTitle { get; init; } = string.Empty;
            public string PersianTitle { get; init; } = string.Empty;

            public bool GrantAdmin { get => Get(AppRoles.Admin); set => Set(AppRoles.Admin, value); }
            public bool GrantHR { get => Get(AppRoles.Hr); set => Set(AppRoles.Hr, value); }
            public bool GrantDepartmentManager { get => Get(AppRoles.DepartmentManager); set => Set(AppRoles.DepartmentManager, value); }
            public bool GrantViewer { get => Get(AppRoles.Viewer); set => Set(AppRoles.Viewer, value); }
            public bool GrantEmployee { get => Get(AppRoles.Employee); set => Set(AppRoles.Employee, value); }

            public bool Get(string role) => _grants.TryGetValue(role, out var value) && value;

            public void Set(string role, bool value)
            {
                _grants[role] = value;
                OnPropertyChanged("Grant" + role);
            }

            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnPropertyChanged([CallerMemberName] string? name = null)
                => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public sealed class UserOverrideEditRow
        {
            public string PermissionKey { get; init; } = string.Empty;
            public string ModuleTitle { get; init; } = string.Empty;
            public string PersianTitle { get; init; } = string.Empty;
            public string EffectiveLabel { get; init; } = string.Empty;
            public string Source { get; init; } = string.Empty;
            public string OverrideEffect { get; set; } = PermissionOverrideEffects.Inherit;
        }
    }
}
