using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class OrgChartPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private bool _reloadInProgress;

        public OrgChartPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            Loaded += async (_, _) => await ReloadAsync();
        }

        private async Task ReloadAsync()
        {
            if (_reloadInProgress) return;
            _reloadInProgress = true;
            try
            {
                using var orgChart = new OrgChartService(_dbContextFactory);
                var snapshot = await orgChart.LoadAsync(ensureHeadquarters: true);
                var tree = OrgChartLayout.Build(snapshot.Departments, snapshot.People);
                Board.Show(tree);
            }
            catch (Exception ex)
            {
                Board.Show(new OrgBox { Title = "چارت", Subtitle = ex.Message, Kind = "empty" });
            }
            finally
            {
                _reloadInProgress = false;
            }
        }

        private void Zoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Board != null) Board.SetZoom(e.NewValue);
        }

        private void Back_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new DepartmentsPage(_dbContextFactory));
    }
}
