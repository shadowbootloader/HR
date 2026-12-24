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
        private bool _closeWhenShown;

        public LoginWindow(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _auth = new AuthService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) =>
            {
                if (_closeWhenShown)
                {
                    CloseForSchemaCheck();
                    return;
                }

                await PrepareAsync();
            };
            Closed += (_, _) =>
            {
                _closed = true;
                _auth.Dispose();
            };
        }

        internal void CloseForSchemaCheck()
        {
            if (_closed)
                return;

            if (!IsVisible)
            {
                _closeWhenShown = true;
                return;
            }

            try
            {
                DialogResult = false;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        }

        private async System.Threading.Tasks.Task PrepareAsync()
        {
            try
            {
                _bootstrap = !await _auth.HasUsersAsync();
            }
            catch (Exception ex)
            {
                var decision = await DatabaseSchemaLogin.HandlePrepareFailureAsync();
                if (decision.BlockSignIn)
                    return;

                ErrorText.Text = decision.Message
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
            DatabaseSchemaLogin.BeginSubmit();
            try
            {
                var gate = await DatabaseSchemaLogin.HandleSubmitGateAsync();
                if (gate.BlockSignIn)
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
                    DatabaseSchemaLogin.NotifySignedIn();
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
                DatabaseSchemaLogin.NotifySignedIn();
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
            finally
            {
                DatabaseSchemaLogin.EndSubmit();
                if (!_closed)
                    SubmitButton.IsEnabled = true;
            }
        }
    }
}
