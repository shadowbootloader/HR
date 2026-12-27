using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Auth;
using HR.Services.Compensation;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class CompensationPoliciesPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly CompensationPolicyWorkspaceService _workspace;
        private CompensationPoliciesSnapshot? _snapshot;
        private Guid? _editingId;
        private bool _busy;

        public event Action<Page>? NavigationRequested;

        public CompensationPoliciesPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new CompensationPolicyWorkspaceService(dbContextFactory);
            InitializeComponent();
            RuleTypeBox.ItemsSource = CompensationRuleTypes.All.Select(CompensationUiLabels.RuleType).ToList();
            ModeBox.ItemsSource = CompensationCalculationModes.All.Select(CompensationUiLabels.CalculationMode).ToList();
            RuleTypeBox.SelectedIndex = 0;
            ModeBox.SelectedIndex = 0;
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.CompensationWrite));
            ApplyShadowPayVisibility();
            Loaded += async (_, _) => await ReloadAsync();
        }

        private void ApplyManageVisibility(bool canManage)
        {
            var visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            NewRuleBtn.Visibility = visibility;
            SaveRuleBtn.Visibility = visibility;
            ToggleRuleBtn.Visibility = visibility;
            DeleteRuleBtn.Visibility = visibility;
            ReevaluateBtn.Visibility = visibility;
        }

        private void ApplyShadowPayVisibility()
        {
            ShadowPayBtn.Visibility = PermissionRuntime.Has(PermissionKeys.CompensationRead)
                && EmployeeReadAccess.CanReadFullEmployeeFile
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        private void ShadowPayBtn_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new ShadowPaySimulationPage(_dbContextFactory));

        private async Task ReloadAsync()
        {
            if (_busy)
                return;
            _busy = true;
            try
            {
                _snapshot = await _workspace.LoadAsync();
                RulesList.ItemsSource = _snapshot.Rules;
                LogsList.ItemsSource = _snapshot.Logs;
                EmployeeBox.ItemsSource = _snapshot.Employees;
                SummaryText.Text = $"{_snapshot.ActiveRuleCount} قانون فعال · {_snapshot.EmployeeCount} کارمند قابل محاسبه";
            }
            catch (Exception ex)
            {
                NotificationService.Error("حقوق و مزایا", ex.Message);
            }
            finally
            {
                _busy = false;
            }
        }

        private void NewRuleBtn_Click(object sender, RoutedEventArgs e)
        {
            _editingId = null;
            NameBox.Text = string.Empty;
            ElementTitleBox.Text = string.Empty;
            AmountBox.Text = "0";
            PercentBox.Text = "0";
            PriorityBox.Text = "100";
            TiersBox.Text = string.Empty;
            FormulaBox.Text = string.Empty;
            ActiveBox.IsChecked = true;
            FormErrorText.Text = string.Empty;
        }

        private void RuleRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: CompensationPolicyListItem item })
                return;
            _editingId = item.Id;
            NameBox.Text = item.Rule.Name;
            ElementTitleBox.Text = item.Rule.ElementTitle;
            AmountBox.Text = item.Rule.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PercentBox.Text = item.Rule.Percentage.ToString(System.Globalization.CultureInfo.InvariantCulture);
            PriorityBox.Text = item.Rule.Priority.ToString(System.Globalization.CultureInfo.InvariantCulture);
            TiersBox.Text = item.Rule.TiersJson ?? string.Empty;
            FormulaBox.Text = item.Rule.Formula ?? string.Empty;
            ActiveBox.IsChecked = item.Rule.IsActive;
            RuleTypeBox.SelectedItem = CompensationUiLabels.RuleType(item.Rule.RuleType);
            ModeBox.SelectedItem = CompensationUiLabels.CalculationMode(item.Rule.CalculationMode);
            FormErrorText.Text = string.Empty;
        }

        private async void SaveRuleBtn_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadDraft();
            var error = CompensationPolicyWorkspaceService.ValidateDraft(draft);
            if (error != null)
            {
                FormErrorText.Text = error;
                return;
            }

            try
            {
                await _workspace.SaveAsync(draft);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void ToggleRuleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId is not Guid id)
                return;
            try
            {
                var current = _snapshot?.Rules.FirstOrDefault(item => item.Id == id);
                await _workspace.SetActiveAsync(id, current?.IsActive != true);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void DeleteRuleBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId is not Guid id)
                return;
            try
            {
                await _workspace.DeleteAsync(id);
                NewRuleBtn_Click(sender, e);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void SimulateBtn_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeeBox.SelectedValue is not Guid employeeId)
            {
                PreviewTotalText.Text = CompensationPolicyWorkspaceService.MissingEmployeeMessage;
                return;
            }

            try
            {
                var result = await _workspace.SimulateAsync(employeeId);
                PreviewTotalText.Text = "جمع کل: " + CompensationUiLabels.Money(result.TotalPackage)
                    + " — تغییر: " + CompensationUiLabels.Money(result.Delta);
                PreviewBreakdownText.Text = result.BreakdownText;
            }
            catch (Exception ex)
            {
                PreviewTotalText.Text = ex.Message;
                PreviewBreakdownText.Text = string.Empty;
            }
        }

        private async void ReevaluateBtn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var count = await _workspace.ReevaluateAsync();
                NotificationService.Info("حقوق و مزایا", count + " پرونده دوباره محاسبه شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                NotificationService.Error("حقوق و مزایا", ex.Message);
            }
        }

        private CompensationPolicyFormDraft ReadDraft()
            => new()
            {
                Id = _editingId ?? Guid.Empty,
                Name = NameBox.Text,
                RuleType = MapRuleType(RuleTypeBox.SelectedItem as string),
                CalculationMode = MapMode(ModeBox.SelectedItem as string),
                ElementTitle = ElementTitleBox.Text,
                AmountText = AmountBox.Text,
                PercentageText = PercentBox.Text,
                MultiplierText = "1",
                PriorityText = PriorityBox.Text,
                TiersJson = TiersBox.Text,
                Formula = FormulaBox.Text,
                IsActive = ActiveBox.IsChecked == true
            };

        private static string MapRuleType(string? label)
        {
            foreach (var value in CompensationRuleTypes.All)
            {
                if (CompensationUiLabels.RuleType(value) == label)
                    return value;
            }

            return CompensationRuleTypes.CustomFormula;
        }

        private static string MapMode(string? label)
        {
            foreach (var value in CompensationCalculationModes.All)
            {
                if (CompensationUiLabels.CalculationMode(value) == label)
                    return value;
            }

            return CompensationCalculationModes.FixedAmount;
        }
    }
}
