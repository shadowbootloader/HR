using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EvaluationCycleWaiverPage : Page
    {
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly Guid _cycleId;
        private readonly EvaluationCycleLifecycleService _lifecycle;
        private IReadOnlyList<CycleGateWaiverScopeRow> _scope = Array.Empty<CycleGateWaiverScopeRow>();

        public event Action<Page>? NavigationRequested;

        public EvaluationCycleWaiverPage(IDbContextFactory<PersonnelDbContext> dbContextFactory, Guid cycleId, string cycleTitle)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _cycleId = cycleId;
            _lifecycle = new EvaluationCycleLifecycleService(dbContextFactory);
            InitializeComponent();
            CycleTitleText.Text = cycleTitle;
            AuthorText.Text = AuthSession.ActorName;
            Loaded += async (_, _) => await LoadAsync();
        }

        private async Task LoadAsync()
        {
            try
            {
                _scope = await _lifecycle.ListWaiverScopeAsync(_cycleId);
                EmployeeBox.ItemsSource = _scope;
                if (_scope.Count > 0)
                    EmployeeBox.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private void Kind_Changed(object sender, SelectionChangedEventArgs e) => BindCodes();

        private void Employee_Changed(object sender, SelectionChangedEventArgs e) => BindCodes();

        private void BindCodes()
        {
            var kind = SelectedKind();
            CodeLabel.Text = kind == "Kpi" ? "شاخص" : kind == "InsufficientData" ? "نیازی به معیار نیست" : "معیار";
            CodeBox.IsEnabled = kind != "InsufficientData";
            var row = EmployeeBox.SelectedItem as CycleGateWaiverScopeRow;
            CodeBox.ItemsSource = kind == "Kpi" ? row?.KpiCodes : row?.CriterionCodes;
            if (CodeBox.Items.Count > 0)
                CodeBox.SelectedIndex = 0;
        }

        private string SelectedKind()
            => (KindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Evidence";

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            if (EmployeeBox.SelectedValue is not Guid employeeId)
            {
                ErrorText.Text = "کارمند را انتخاب کنید.";
                return;
            }

            try
            {
                ErrorText.Text = string.Empty;
                var kind = SelectedKind();
                var reason = ReasonBox.Text;
                if (kind == "InsufficientData")
                    await _lifecycle.MarkInsufficientDataAsync(_cycleId, employeeId, reason, CancellationToken.None);
                else if (kind == "Kpi")
                    await _lifecycle.DecideKpiMissingAsync(_cycleId, employeeId, CodeBox.SelectedItem as string ?? string.Empty, reason, CancellationToken.None);
                else
                    await _lifecycle.WaiveEvidenceAsync(_cycleId, employeeId, CodeBox.SelectedItem as string ?? string.Empty, reason, CancellationToken.None);

                ErrorText.Text = "تصمیم ثبت شد. نویسنده: " + AuthSession.ActorName;
            }
            catch (Exception ex)
            {
                ErrorText.Text = ex.Message;
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new EvaluationCyclesPage(_dbContextFactory));
    }
}
