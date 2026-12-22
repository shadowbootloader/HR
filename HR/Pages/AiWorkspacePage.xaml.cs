using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Ai;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace HR.Pages
{
    public partial class AiWorkspacePage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly AiWorkspaceService _workspace;
        private readonly ObservableCollection<ResumeSkillItem> _skills = new();
        private RoleCompetencyInferenceResult? _inference;
        private bool _busy;

        public AiWorkspacePage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new AiWorkspaceService(dbContextFactory);
            InitializeComponent();
            ResumeSkillItems.ItemsSource = _skills;
            Loaded += async (_, _) => await ReloadAsync();
        }

        public async Task ReloadAsync()
        {
            if (_busy)
                return;

            _busy = true;
            try
            {
                StatusText.Text = string.Empty;
                BindSettings(_workspace.LoadSettings());
                await RefreshStatusAsync();
                EmployeeCombo.ItemsSource = await _workspace.ListEmployeesAsync();
                JobProfileCombo.ItemsSource = await _workspace.ListJobProfilesAsync();
                OrgPositionCombo.ItemsSource = await _workspace.ListOrgPositionsAsync();
                ApplyManageVisibility(AiWorkspaceService.CanManage);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                _busy = false;
            }
        }

        private void BindSettings(AiConnectionSettings settings)
        {
            EnabledCheck.IsChecked = settings.Enabled;
            BaseUrlBox.Text = settings.BaseUrl;
            ModelNameBox.Text = settings.ModelName;
            TimeoutBox.Text = settings.NormalizedTimeoutSeconds.ToString();
            if (!string.IsNullOrWhiteSpace(settings.ApiKey))
                ApiKeyBox.Password = settings.ApiKey;
        }

        private AiConnectionSettings ReadSettings()
        {
            _ = int.TryParse(TimeoutBox.Text, out var timeout);
            return new AiConnectionSettings
            {
                Enabled = EnabledCheck.IsChecked == true,
                BaseUrl = BaseUrlBox.Text,
                ModelName = ModelNameBox.Text,
                ApiKey = string.IsNullOrWhiteSpace(ApiKeyBox.Password) ? null : ApiKeyBox.Password,
                TimeoutSeconds = timeout <= 0 ? AiConnectionSettings.DefaultTimeoutSeconds : timeout
            };
        }

        private async Task RefreshStatusAsync()
        {
            try
            {
                var status = await _workspace.GetStatusAsync();
                StatusPillText.Text = status.PillText;
                InfoText.Text = status.Detail;
            }
            catch (Exception)
            {
                StatusPillText.Text = AiConnectionStatus.OfflinePillText;
                InfoText.Text = "منطق داخلی فعال است.";
            }
        }

        private void ApplyManageVisibility(bool canManage)
        {
            SaveSettingsButton.IsEnabled = canManage;
            ApplyResumeButton.IsEnabled = canManage;
            ApplySuggestionsButton.IsEnabled = canManage;
        }

        private void OpenSkillsVerification_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new SkillsVerificationPage(_dbContextFactory));

        private void Tab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string tab)
                return;

            SettingsTabButton.Style = (Style)FindResource(tab == "settings" ? "FilterPillActive" : "FilterPill");
            ResumeTabButton.Style = (Style)FindResource(tab == "resume" ? "FilterPillActive" : "FilterPill");
            RoleFitTabButton.Style = (Style)FindResource(tab == "rolefit" ? "FilterPillActive" : "FilterPill");
            SettingsPanel.Visibility = tab == "settings" ? Visibility.Visible : Visibility.Collapsed;
            ResumePanel.Visibility = tab == "resume" ? Visibility.Visible : Visibility.Collapsed;
            RoleFitPanel.Visibility = tab == "rolefit" ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void TestConnection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = string.Empty;
                var status = await _workspace.TestConnectionAsync(ReadSettings());
                StatusPillText.Text = status.PillText;
                InfoText.Text = status.Detail;
            }
            catch (Exception)
            {
                StatusPillText.Text = AiConnectionStatus.OfflinePillText;
                InfoText.Text = "آزمایش اتصال انجام نشد. منطق داخلی فعال است.";
            }
        }

        private async void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = string.Empty;
                _workspace.SaveSettings(ReadSettings());
                await RefreshStatusAsync();
                InfoText.Text = "تنظیمات ذخیره شد. " + InfoText.Text;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void PickResume_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeeCombo.SelectedItem is not EmployeeLookupOption employee)
            {
                StatusText.Text = "ابتدا کارمند را انتخاب کنید.";
                return;
            }

            var dialog = new OpenFileDialog
            {
                Filter = "رزومه (*.pdf;*.docx;*.txt)|*.pdf;*.docx;*.txt",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() != true)
                return;

            ResumeFileText.Text = dialog.SafeFileName;
            try
            {
                StatusText.Text = string.Empty;
                var extracted = await _workspace.ExtractResumeAsync(employee.Id, dialog.FileName);
                _skills.Clear();
                foreach (var skill in extracted.Skills)
                    _skills.Add(skill);
                ResumeSourceText.Text = extracted.SourceLabel;
                ResumeSummaryText.Text = extracted.Summary
                    + (string.IsNullOrWhiteSpace(extracted.Warning) ? string.Empty : " — " + extracted.Warning);
                await RefreshStatusAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void ApplyResume_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeeCombo.SelectedItem is not EmployeeLookupOption employee)
            {
                StatusText.Text = "ابتدا کارمند را انتخاب کنید.";
                return;
            }

            try
            {
                StatusText.Text = string.Empty;
                var result = await _workspace.ApplyResumeSkillsAsync(employee.Id, _skills.ToList());
                InfoText.Text = result.Message;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Infer_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = string.Empty;
                if (OrgPositionCombo.SelectedItem is RoleFitLookupOption position && JobProfileCombo.SelectedItem is not RoleFitLookupOption)
                    _inference = await _workspace.InferOrgPositionAsync(position.Id);
                else if (JobProfileCombo.SelectedItem is RoleFitLookupOption profile)
                    _inference = await _workspace.InferJobProfileAsync(profile.Id);
                else if (OrgPositionCombo.SelectedItem is RoleFitLookupOption onlyPosition)
                    _inference = await _workspace.InferOrgPositionAsync(onlyPosition.Id);
                else
                {
                    StatusText.Text = "شناسنامه شغل یا جایگاه سازمانی را انتخاب کنید.";
                    return;
                }

                InferenceSourceText.Text = _inference.SourceLabel
                    + (string.IsNullOrWhiteSpace(_inference.Warning) ? string.Empty : " — " + _inference.Warning);
                var rows = _inference.Requirements.Concat(_inference.AiSuggestions).ToList();
                RequirementItems.ItemsSource = rows;
                await RefreshStatusAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Rank_Click(object sender, RoutedEventArgs e)
        {
            if (JobProfileCombo.SelectedItem is not RoleFitLookupOption profile)
            {
                StatusText.Text = "برای رتبه‌بندی، شناسنامه شغل را انتخاب کنید.";
                return;
            }

            try
            {
                StatusText.Text = string.Empty;
                var ranking = await _workspace.RankCandidatesAsync(profile.Id);
                CandidateItems.ItemsSource = ranking.Candidates;
                InfoText.Text = ranking.Disclaimer;
                await RefreshStatusAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void ApplySuggestions_Click(object sender, RoutedEventArgs e)
        {
            if (JobProfileCombo.SelectedItem is not RoleFitLookupOption profile)
            {
                StatusText.Text = "شناسنامه شغل را انتخاب کنید.";
                return;
            }

            if (_inference == null || _inference.AiSuggestions.Count == 0)
            {
                StatusText.Text = "پیشنهاد هوش مصنوعی برای اعمال وجود ندارد.";
                return;
            }

            try
            {
                StatusText.Text = string.Empty;
                await _workspace.ApplyRoleSuggestionsAsync(profile.Id, _inference.AiSuggestions);
                InfoText.Text = "پیشنهادهای تأییدشده به شناسنامه شغل اضافه شد.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }
    }
}
