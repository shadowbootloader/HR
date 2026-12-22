using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Ai;
using HR.Services.Logging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace HR.Pages
{
    public partial class SkillsVerificationPage : Page
    {
        private readonly SkillsVerificationWorkspaceService _workspace;
        private readonly ObservableCollection<ResumeSkillItem> _skills = new();
        private ResumeExtractionResult? _draft;
        private bool _busy;

        public SkillsVerificationPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _workspace = new SkillsVerificationWorkspaceService(dbContextFactory);
            InitializeComponent();
            SkillItems.ItemsSource = _skills;
            ContextCombo.ItemsSource = new[]
            {
                new ContextOption(SkillsReviewContexts.Hiring, "جذب"),
                new ContextOption(SkillsReviewContexts.ProfileCompletion, "تکمیل پرونده"),
                new ContextOption(SkillsReviewContexts.PeriodicReview, "بازبینی دوره‌ای")
            };
            ContextCombo.DisplayMemberPath = "Label";
            ContextCombo.SelectedIndex = 1;
            ManualCategoryCombo.ItemsSource = new[]
            {
                ResumeSkillCategories.Technical,
                ResumeSkillCategories.Soft,
                ResumeSkillCategories.Competency
            };
            ManualCategoryCombo.SelectedIndex = 0;
            ManualLevelCombo.ItemsSource = new[] { 1, 2, 3, 4, 5 };
            ManualLevelCombo.SelectedItem = 3;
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
                EmployeeCombo.ItemsSource = await _workspace.ListEmployeesAsync();
                ApplyButton.IsEnabled = SkillsVerificationWorkspaceService.CanManage;
                RefreshHeader();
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

        private void EmployeeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshHeader();

        private void ContextCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshHeader();

        private async void ExtractResume_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetEmployee(out var employee))
                return;

            var dialog = new OpenFileDialog
            {
                Filter = "رزومه (*.pdf;*.docx;*.txt)|*.pdf;*.docx;*.txt",
                CheckFileExists = true
            };
            if (dialog.ShowDialog() != true)
                return;

            try
            {
                StatusText.Text = string.Empty;
                _draft = await _workspace.ExtractDraftAsync(employee.Id, dialog.FileName);
                BindDraft(_draft);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void ManualDraft_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetEmployee(out var employee))
                return;

            try
            {
                StatusText.Text = string.Empty;
                _draft = await _workspace.CreateManualDraftAsync(employee.Id, SelectedContext());
                BindDraft(_draft);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void AddManual_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = string.Empty;
                EnsureDraft();
                var level = ManualLevelCombo.SelectedItem is int value ? value : 3;
                var skill = _workspace.AddManualSkill(
                    ManualNameBox.Text,
                    ManualCategoryCombo.SelectedItem as string,
                    level);
                _skills.Add(skill);
                _draft!.Skills.Add(skill);
                ManualNameBox.Text = string.Empty;
                InfoText.Text = "مهارت خوداظهاری اضافه شد. گواهی برای ادامه کار لازم نیست.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void VerifyRow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not ResumeSkillItem skill)
                return;

            try
            {
                StatusText.Text = string.Empty;
                if (string.IsNullOrWhiteSpace(skill.EvidenceType))
                    skill.EvidenceType = FindEvidenceType(button);
                _workspace.VerifyWithEvidence(
                    skill,
                    skill.EvidenceType ?? string.Empty,
                    skill.EvidenceQuote,
                    skill.ReferencePathOrUrl,
                    skill.ReviewNote,
                    _draft?.RawText);
                RebindSkills();
                InfoText.Text = "مهارت با شاهد تأیید شد.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void RejectRow_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not ResumeSkillItem skill)
                return;

            try
            {
                StatusText.Text = string.Empty;
                _workspace.RejectWithReason(skill, RejectReasonBox.Text);
                RebindSkills();
                InfoText.Text = "مهارت رد شد.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private async void Apply_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetEmployee(out var employee))
                return;

            try
            {
                StatusText.Text = string.Empty;
                if (_draft != null)
                    _workspace.RefreshGrounding(_draft);
                var result = await _workspace.ApplyToFileAsync(employee.Id, _skills.ToList());
                InfoText.Text = result.Message;
                AppLog.Info("skills.ui.apply", "ثبت مهارت از فرم بازبینی انجام شد.");
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void BindDraft(ResumeExtractionResult draft)
        {
            _skills.Clear();
            foreach (var skill in draft.Skills)
                _skills.Add(skill);
            SourceBadgeText.Text = ResumeSkillSources.ToPersian(draft.DraftSource);
            InfoText.Text = draft.Summary;
            WarningText.Text = draft.Warning ?? (draft.HasGroundingWarnings
                ? "هشدار: نقل‌قول نیازمند بررسی یا کد شایستگی ناشناخته. تأیید خودکار مسدود است."
                : string.Empty);
            RefreshHeader();
        }

        private void RebindSkills()
        {
            var snapshot = _skills.ToList();
            _skills.Clear();
            foreach (var skill in snapshot)
                _skills.Add(skill);
        }

        private void RefreshHeader()
        {
            var employee = EmployeeCombo.SelectedItem as EmployeeLookupOption;
            var context = ContextCombo.SelectedItem as ContextOption;
            HeaderContextText.Text = (employee?.Label ?? "کارمند انتخاب نشده")
                + " · "
                + (context?.Label ?? "تکمیل پرونده");
            if (_draft != null)
                SourceBadgeText.Text = ResumeSkillSources.ToPersian(_draft.DraftSource);
        }

        private bool TryGetEmployee(out EmployeeLookupOption employee)
        {
            if (EmployeeCombo.SelectedItem is EmployeeLookupOption selected)
            {
                employee = selected;
                return true;
            }

            employee = null!;
            StatusText.Text = SkillsVerificationWorkspaceService.MissingEmployeeMessage;
            return false;
        }

        private void EnsureDraft()
        {
            if (_draft != null)
                return;
            if (!TryGetEmployee(out var employee))
                throw new InvalidOperationException(SkillsVerificationWorkspaceService.MissingEmployeeMessage);
            _draft = new ResumeExtractionResult
            {
                EmployeeId = employee.Id,
                DraftSource = ResumeSkillSources.Manual,
                SourceLabel = ResumeSkillSources.ToPersian(ResumeSkillSources.Manual)
            };
            SourceBadgeText.Text = _draft.SourceLabel;
        }

        private string SelectedContext()
            => (ContextCombo.SelectedItem as ContextOption)?.Id ?? SkillsReviewContexts.ProfileCompletion;

        private static string? FindEvidenceType(Button button)
        {
            DependencyObject? current = button;
            while (current != null)
            {
                if (current is Border border)
                {
                    var combo = FindChild<ComboBox>(border);
                    if (combo?.SelectedItem is ComboBoxItem item)
                        return item.Tag as string;
                    if (combo?.SelectedValue is string value)
                        return value;
                }

                current = System.Windows.Media.VisualTreeHelper.GetParent(current);
            }

            return null;
        }

        private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
        {
            var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (var i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                var nested = FindChild<T>(child);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private sealed record ContextOption(string Id, string Label);
    }
}
