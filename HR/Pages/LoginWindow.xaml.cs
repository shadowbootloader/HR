using System.Windows;
using HR.Data;
using HR.Services.Auth;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class LoginWindow : Window
    {
        private readonly AuthService _auth;
        private bool _bootstrap;

        public LoginWindow(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _auth = new AuthService(dbContextFactory);
            InitializeComponent();
            Loaded += async (_, _) => await PrepareAsync();
            Closed += (_, _) => _auth.Dispose();
        }

        private async System.Threading.Tasks.Task PrepareAsync()
        {
            try
            {
                _bootstrap = !await _auth.HasUsersAsync();
            }
            catch (Exception ex)
            {
                ErrorText.Text = "اتصال به پایگاه برقرار نشد. بلوک ارتقای LastPersonnel.sql را اجرا کنید."
                    + Environment.NewLine + ex.GetBaseException().Message;
                SubmitButton.IsEnabled = false;
                return;
            }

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
                    AppLog.Info("auth.bootstrap", "مدیر اولیه ساخته شد.", new Dictionary<string, string?>
                    {
                        ["username"] = created.Username
                    });
                    DialogResult = true;
                    return;
                }

                var result = await _auth.LoginAsync(UsernameBox.Text, PasswordBox.Password);
                if (result.Outcome != LoginOutcome.Success || result.User == null)
                {
                    AppLog.Warning("auth.login", "ورود ناموفق بود.", new Dictionary<string, string?>
                    {
                        ["username"] = UsernameBox.Text,
                        ["outcome"] = result.Outcome.ToString()
                    });
                    ErrorText.Text = result.Message;
                    return;
                }

                AuthSession.SignIn(result.User);
                AuthSession.EnableStoreRefresh();
                AppLog.Info("auth.login", "ورود موفق بود.", new Dictionary<string, string?>
                {
                    ["username"] = result.User.Username
                });
                DialogResult = true;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
            finally
            {
                SubmitButton.IsEnabled = true;
            }
        }
    }
}
