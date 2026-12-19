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

        private static bool CanWriteLeave => AuthSession.Current?.CanManagePeople == true;

        private LeaveService CreateService() => new(_dbContextFactory);

        private void ApplyWriteAccess()
        {
            var canWrite = CanWriteLeave;
            RegisterButton.Visibility = canWrite ? Visibility.Visible : Visibility.Collapsed;
            RegisterButton.IsEnabled = canWrite;
            TypeBox.IsEnabled = canWrite;
            StartPicker.IsEnabled = canWrite;
            EndPicker.IsEnabled = canWrite;
            if (!canWrite)
            {
                EndButton.Visibility = Visibility.Collapsed;
                EndButton.IsEnabled = false;
            }
        }

        private async System.Threading.Tasks.Task LoadCurrentAsync()
        {
            using var leaves = CreateService();
            var open = await leaves.OpenAsync(_employeeId, DateTime.Today);
            _openId = open?.LeaveId;
            if (open == null)
            {
                CurrentText.Text = "مرخصی بازی ثبت نشده است.";
                EndButton.Visibility = Visibility.Collapsed;
                return;
            }

            CurrentText.Text = $"مرخصی {open.LeaveType} از {open.StartDate:yyyy/MM/dd} تا {open.EndDate:yyyy/MM/dd}";
            EndButton.Visibility = CanWriteLeave ? Visibility.Visible : Visibility.Collapsed;
            EndButton.IsEnabled = CanWriteLeave;
        }

        private async void Register_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;
            try
            {
                AccessGuard.RequirePeopleManagement();

                if (StartPicker.SelectedDate is not DateTime start || EndPicker.SelectedDate is not DateTime end)
                {
                    ErrorText.Text = "تاریخ شروع و پایان لازم است.";
                    return;
                }

                if (!LeaveService.IsValidRange(start, end))
                {
                    ErrorText.Text = LeaveService.InvalidRangeMessage;
                    return;
                }

                using var leaves = CreateService();
                await leaves.RegisterAsync(_employeeId, TypeBox.SelectedItem as string ?? "", start, end);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private async void End_Click(object sender, RoutedEventArgs e)
        {
            if (_openId == null) return;
            ErrorText.Text = string.Empty;
            try
            {
                AccessGuard.RequirePeopleManagement();
                using var leaves = CreateService();
                await leaves.EndAsync(_openId.Value);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }
    }
}
