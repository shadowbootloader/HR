using System.Windows;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class LoginWindow : Window
    {
        private readonly AuthService _auth;
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private bool _bootstrap;
        private bool _closed;

        public LoginWindow(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _auth = new AuthService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) =>
            {
                await PrepareAsync();
                _ = WatchSchemaAsync();
            };
            Closed += (_, _) =>
            {
                _closed = true;
                _auth.Dispose();
            };
        }

        private async System.Threading.Tasks.Task PrepareAsync()
        {
            try
            {
                _bootstrap = !await _auth.HasUsersAsync();
            }
            catch (Exception ex)
            {
                if (await TryCloseIfOutdatedAsync())
                    return;

                ErrorText.Text = "اتصال به پایگاه برقرار نشد. اسکریپت ارتقای HR/DB/DbUpgrade.sql را اجرا کنید."
                    + Environment.NewLine + ex.GetBaseException().Message;
                SubmitButton.IsEnabled = false;
                HR.StartupTiming.Mark("login-usable");
                return;
            }

            HR.StartupTiming.Mark("login-usable");
            if (!_bootstrap) return;

            SubtitleText.Text = "هیچ کاربری نیست. مدیر اولیه را بسازید.";
            SubmitButton.Content = "ساخت مدیر";
            DisplayNameLabel.Visibility = Visibility.Visible;
            DisplayNameBox.Visibility = Visibility.Visible;
            ConfirmLabel.Visibility = Visibility.Visible;
            ConfirmBox.Visibility = Visibility.Visible;
        }

        private async void SubmitButton_Click(object sender, RoutedEventArgs e)
        {
            ErrorText.Text = string.Empty;
            SubmitButton.IsEnabled = false;
            try
            {
                if (await TryCloseIfOutdatedAsync())
                    return;

                if (_bootstrap)
                {
                    if (!string.Equals(PasswordBox.Password, ConfirmBox.Password, StringComparison.Ordinal))
                    {
                        ErrorText.Text = "تکرار رمز عبور یکسان نیست.";
                        return;
                    }

                    var created = await _auth.CreateInitialAdminAsync(UsernameBox.Text, PasswordBox.Password, DisplayNameBox.Text);
                    AuthSession.SignIn(created);
                    AuthSession.EnableStoreRefresh();
                    await new PermissionService(_dbContextFactory).LoadCurrentAsync();
                    EncryptedAudit.Write(new EncryptedAuditWrite
                    {
                        Category = "Auth.Login",
                        Operation = "BootstrapAdmin",
                        Outcome = "success",
                        ActorUser = created.Username,
                        ActorRole = created.RoleLabel
                    });
                    DialogResult = true;
                    return;
                }

                var result = await _auth.LoginAsync(UsernameBox.Text, PasswordBox.Password);
                if (result.Outcome != LoginOutcome.Success || result.User == null)
                {
                    EncryptedAudit.Write(new EncryptedAuditWrite
                    {
                        Level = "Warning",
                        Category = "Auth.Login",
                        Operation = "Login",
                        Outcome = result.Outcome.ToString(),
                        ActorUser = UsernameBox.Text
                    });
                    ErrorText.Text = result.Message;
                    return;
                }

                AuthSession.SignIn(result.User);
                AuthSession.EnableStoreRefresh();
                await new PermissionService(_dbContextFactory).LoadCurrentAsync();
                EncryptedAudit.Write(new EncryptedAuditWrite
                {
                    Category = "Auth.Login",
                    Operation = "Login",
                    Outcome = "success",
                    ActorUser = result.User.Username,
                    ActorRole = result.User.RoleLabel
                });
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
            finally
            {
                if (!_closed)
                    SubmitButton.IsEnabled = true;
            }
        }

        private async System.Threading.Tasks.Task WatchSchemaAsync()
        {
            try
            {
                await TryCloseIfOutdatedAsync();
            }
            catch (Exception)
            {
            }
        }

        private async System.Threading.Tasks.Task<bool> TryCloseIfOutdatedAsync()
        {
            if (_closed)
                return false;

            bool outdated;
            try
            {
                outdated = await DatabaseSchemaLogin.IsOutdatedAsync();
            }
            catch (Exception)
            {
                return false;
            }

            if (!outdated || _closed)
                return outdated && _closed;

            if (!DatabaseSchemaLogin.ShouldShowOutdatedMessage(!_closed))
                return true;

            if (_closed)
                return true;

            MessageBox.Show(
                DatabaseSchemaLogin.OutdatedDatabaseMessage,
                "پایگاه داده",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            if (!_closed)
            {
                DialogResult = false;
                Close();
            }

            return true;
        }
    }
}
