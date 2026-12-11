using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HR.Data;
using HR.Models;
using HR.Services;
using HR.Services.Data;
using Microsoft.EntityFrameworkCore;

namespace HR.Controls.AddEmployees
{
    public partial class Citizenship : UserControl, IEmployeeSection
    {
        private readonly SectionList<CitizenshipRecord> _list = new();
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public string SectionTitle => "تابعیت";

        public Citizenship(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            _list.Attach(PersonalCitizenshipList);

            Loaded += Citizenship_Loaded;
        }

        private async void Citizenship_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= Citizenship_Loaded;

            try
            {
                using var geo = new GeoService(_dbContextFactory);
                var countries = await geo.GetCountriesAsync();
                if (countries.Count == 0) return;

                Citizenship_CountryNameCombo.ItemsSource = countries.Select(c => c.Name).ToList();
                Citizenship_CountryNameCombo.SelectedIndex = 0;
            }
            catch
            {
                // دیتابیس در دسترس نیست → لیست خالی می‌ماند
            }
        }

        private void AddCitizenshipDataBtn_Click(object sender, RoutedEventArgs e)
        {
            var country = Citizenship_CountryNameCombo.SelectedItem as string
                          ?? Citizenship_CountryNameCombo.Text?.Trim();

            if (string.IsNullOrWhiteSpace(country))
            {
                Warn("کشور را انتخاب کنید.");
                return;
            }

            _list.Commit(new CitizenshipRecord
            {
                Country = country,
                Reason = Citizenship_ReasonTB.Text?.Trim() ?? string.Empty,
                StartDate = Citizenship_StartDateDP.SelectedDate,
                Note = NullIfEmpty(Citizenship_NoteTB.Text)
            });

            ClearForm();
        }

        private void DeleteCitizenshipDataBtn_Click(object sender, RoutedEventArgs e) => _list.DeleteSelected();
        private void PersonalCitizenshipList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PersonalCitizenshipList.SelectedItem is not CitizenshipRecord item) return;
            LookupBinder.Select(Citizenship_CountryNameCombo, item.Country);
            Citizenship_ReasonTB.Text = item.Reason;
            Citizenship_NoteTB.Text = item.Note ?? string.Empty;
            Citizenship_StartDateDP.SelectedDate = item.StartDate;
        }

        public void LoadFrom(EmployeeProfile profile) => _list.Replace(profile.Citizenships);
        public void SaveTo(EmployeeProfile profile) => _list.CopyTo(profile.Citizenships);

        public bool Validate(out string message) { message = string.Empty; return true; }

        private void ClearForm()
        {
            Citizenship_ReasonTB.Clear();
            Citizenship_NoteTB.Clear();
            Citizenship_StartDateDP.SelectedDate = null;
            if (Citizenship_CountryNameCombo.Items.Count > 0)
                Citizenship_CountryNameCombo.SelectedIndex = 0;
        }

        private static string? NullIfEmpty(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

        private static void Warn(string t)
            => MessageBox.Show(t, "تابعیت", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}