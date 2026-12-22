using System.Windows;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class LeaveWindow : Window
    {
        private readonly Guid _employeeId;
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly LeaveSubmitGuard _submitGuard = new();
        private Guid? _openId;

        public Guid EmployeeId => _employeeId;
        public IDbContextFactory<PersonnelDbContext> DbContextFactory => _dbContextFactory;

        public LeaveWindow(Guid employeeId, string fullName, IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            if (employeeId == Guid.Empty)
                throw new ArgumentException("شناسه کارمند برای مرخصی لازم است.", nameof(employeeId));

            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            _employeeId = employeeId;
            NameText.Text = fullName;
            TypeBox.ItemsSource = LeaveService.Types;
            TypeBox.SelectedIndex = 0;
            StartPicker.SelectedDate = DateTime.Today;
            EndPicker.SelectedDate = DateTime.Today;
            ApplyWriteAccess();
            Loaded += async (_, _) => await LoadCurrentAsync();
        }

        private static bool CanWriteLeave => PermissionRuntime.Has(PermissionKeys.EmployeesWrite);

        private LeaveService CreateService() => new(_dbContextFactory);

        private void ApplyWriteAccess()
        {
            var canWrite = CanWriteLeave;
            var canSubmit = canWrite && !_submitGuard.IsBusy;
            RegisterButton.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;
            RegisterButton.IsEnabled = canSubmit;
            TypeBox.IsEnabled = canSubmit;
            StartPicker.IsEnabled = canSubmit;
            EndPicker.IsEnabled = canSubmit;
            if (!canWrite)
            {
                EndButton.Visibility = Visibility.Collapsed;
                EndButton.IsEnabled = false;
                return;
            }

            EndButton.IsEnabled = canSubmit && _openId != null;
        }

        private void SetBusy(bool busy)
        {
            if (!busy)
                _submitGuard.Exit();
            ApplyWriteAccess();
        }

        private async System.Threading.Tasks.Task LoadCurrentAsync()
        {
            try
            {
                using var leaves = CreateService();
                var open = await leaves.OpenAsync(_employeeId, DateTime.Today);
                _openId = open?.LeaveId;
                if (open == null)
                {
                    CurrentText.Text = "مرخصی بازی ثبت نشده است.";
                    EndButton.Visibility = Visibility.Collapsed;
                    EndButton.IsEnabled = false;
                    return;
                }

                CurrentText.Text = $"مرخصی {open.LeaveType} از {open.StartDate:yyyy/MM/dd} تا {open.EndDate:yyyy/MM/dd}";
                EndButton.Visibility = CanWriteLeave ? Visibility.Visible : Visibility.Collapsed;
                EndButton.IsEnabled = CanWriteLeave && !_submitGuard.IsBusy;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private async void Register_Click(object sender, RoutedEventArgs e)
        {
            if (!_submitGuard.TryEnter())
                return;

            ErrorText.Text = string.Empty;
            ApplyWriteAccess();
            try
            {
                AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);

                var dateError = LeaveService.ValidateUiRange(
                    StartPicker.SelectedDate,
                    EndPicker.SelectedDate,
                    StartPicker.Text,
                    EndPicker.Text);
                if (dateError != null)
                {
                    ErrorText.Text = dateError;
                    return;
                }

                using var leaves = CreateService();
                await leaves.RegisterAsync(_employeeId, TypeBox.SelectedItem as string ?? "", StartPicker.SelectedDate!.Value, EndPicker.SelectedDate!.Value);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
                await LoadCurrentAsync();
                ApplyWriteAccess();
            }
            finally
            {
                if (DialogResult != true)
                    SetBusy(false);
            }
        }

        private async void End_Click(object sender, RoutedEventArgs e)
        {
            if (_openId == null) return;
            if (!_submitGuard.TryEnter())
                return;

            ErrorText.Text = string.Empty;
            ApplyWriteAccess();
            try
            {
                AccessGuard.RequirePermission(PermissionKeys.EmployeesWrite);
                using var leaves = CreateService();
                await leaves.EndAsync(_openId.Value);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
                await LoadCurrentAsync();
                ApplyWriteAccess();
            }
            finally
            {
                if (DialogResult != true)
                    SetBusy(false);
            }
        }
    }
}
