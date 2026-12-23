using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EncryptedLoggingSettingsPage : Page
    {
        private readonly EncryptedLoggingWorkspaceService _workspace;
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public event Action<Page>? NavigationRequested;

        public EncryptedLoggingSettingsPage(
            EncryptedLoggingWorkspaceService workspace,
            IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            Loaded += (_, _) => Refresh();
        }

        private void Refresh()
        {
            ErrorText.Text = string.Empty;
            try
            {
                var status = _workspace.LoadStatus();
                StatusPillText.Text = status.StatusText;
                KeyIdText.Text = string.IsNullOrWhiteSpace(status.KeyId)
                    ? "اثر انگشت کلید: —"
                    : "اثر انگشت کلید: " + status.KeyId;
                FolderText.Text = "پوشه لاگ: " + status.LogFolder;
                FilesText.Text = $"فایل‌های چرخشی: {status.RotatedFileCount}  |  حجم: {status.TotalBytes} بایت";
                QueueText.Text = $"صف: {status.QueuedCount}  |  نوشته‌شده: {status.WrittenCount}  |  دورریخته: {status.DroppedCount}";
                EnabledCheck.IsChecked = status.Enabled;
                var canManage = EncryptedLoggingWorkspaceService.CanManage;
                EnabledCheck.IsEnabled = canManage;
                SaveEnabledButton.IsEnabled = canManage;
                HealthButton.IsEnabled = canManage;
                ImportButton.IsEnabled = canManage;
                PublicKeyBox.IsEnabled = canManage;
                if (!canManage)
                    InfoText.Text = "مشاهده وضعیت برای نشست جاری مجاز است. تغییر کلید فقط برای مدیر است.";
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;
            InfoText.Text = string.Empty;
            try
            {
                AccessGuard.RequireAdmin();
                _workspace.ImportPublicKey(PublicKeyBox.Text);
                PublicKeyBox.Clear();
                InfoText.Text = "کلید عمومی ذخیره شد.";
                Refresh();
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private void SaveEnabled_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;
            try
            {
                _workspace.SetEnabled(EnabledCheck.IsChecked == true);
                Refresh();
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private async void Health_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;
            try
            {
                InfoText.Text = await _workspace.WriteHealthRecordAsync();
                Refresh();
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private void OpenCompetencies_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new CompetenciesPage(_dbContextFactory));

        private void OpenAi_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AiWorkspacePage(_dbContextFactory));
    }
}
