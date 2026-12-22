using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class CompetenciesPage : Page
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly CompetenciesWorkspaceService _workspace;
        private CompetenciesListSnapshot? _snapshot;
        private Guid? _editingId;
        private bool _editingActive = true;
        private string _statusFilter = CompetencyUiLabels.AllFilter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;

        public CompetenciesPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _dbContextFactory = dbContextFactory;
            _workspace = new CompetenciesWorkspaceService(dbContextFactory);
            InitializeComponent();
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.CompetenciesWrite));

            Loaded += async (_, _) => await ReloadAsync();
            IsVisibleChanged += async (_, _) =>
            {
                if (IsVisible && IsLoaded)
                    await ReloadAsync();
            };
        }

        public async Task ReloadAsync()
        {
            if (_busy)
            {
                _reloadQueued = true;
                return;
            }

            _busy = true;
            LoadingText.Visibility = Visibility.Visible;
            try
            {
                StatusText.Text = string.Empty;
                _snapshot = await _workspace.LoadListAsync(ReadFilter());
                ApplyManageVisibility(_snapshot.CanManage);
                BindLookups(_snapshot);
                BindMetrics(_snapshot.Metrics);
                CompetencyItems.ItemsSource = _snapshot.Competencies;
                CountText.Text = CompetencyUiLabels.ToPersianDigits(_snapshot.Competencies.Count) + " شایستگی";
                BindEmptyState(_snapshot);
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
            finally
            {
                LoadingText.Visibility = Visibility.Collapsed;
                _busy = false;
            }

            if (_reloadQueued)
            {
                _reloadQueued = false;
                await ReloadAsync();
            }
        }

        private void ApplyManageVisibility(bool canManage)
        {
            var visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            NewCompetencyButton.Visibility = visibility;
            SaveButton.Visibility = visibility;
            FormCard.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            FormColumn.Width = canManage ? new GridLength(360) : new GridLength(0);
            FormGapColumn.Width = canManage ? new GridLength(16) : new GridLength(0);
            if (!canManage)
                SeedCatalogButton.Visibility = Visibility.Collapsed;
        }

        private void BindLookups(CompetenciesListSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                var selectedCategory = (CategoryFilterCombo.SelectedItem as CompetencyCategoryOption)?.Name;
                CategoryFilterCombo.ItemsSource = snapshot.Categories;
                CategoryFilterCombo.SelectedItem = snapshot.Categories.FirstOrDefault(item => item.Name == selectedCategory)
                    ?? snapshot.Categories.FirstOrDefault();

                var selectedChoice = CategoryBox.Text;
                CategoryBox.ItemsSource = snapshot.CategoryChoices;
                if (!string.IsNullOrWhiteSpace(selectedChoice))
                    CategoryBox.Text = selectedChoice;
                else if (CategoryBox.SelectedIndex < 0 && snapshot.CategoryChoices.Count > 0)
                    CategoryBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(CompetencyListMetrics metrics)
        {
            KpiTotal.Text = metrics.TotalLabel;
            KpiActive.Text = metrics.ActiveLabel;
            KpiInactive.Text = metrics.InactiveLabel;
            KpiCategories.Text = metrics.CategoryCountLabel;
        }

        private void BindEmptyState(CompetenciesListSnapshot snapshot)
        {
            var empty = snapshot.Competencies.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty)
                return;

            if (snapshot.CatalogIsEmpty)
            {
                EmptyTitle.Text = "هنوز شایستگی‌ای ثبت نشده است.";
                EmptyHint.Text = snapshot.CanManage
                    ? "کاتالوگ پیش‌فرض را بارگذاری کنید یا یک شایستگی جدید بسازید."
                    : "پس از ثبت کاتالوگ توسط منابع انسانی، فهرست اینجا نمایش داده می‌شود.";
                SeedCatalogButton.Visibility = snapshot.CanManage ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                EmptyTitle.Text = "شایستگی‌ای با این فیلتر پیدا نشد.";
                EmptyHint.Text = "عبارت جستجو، دسته یا وضعیت را تغییر دهید.";
                SeedCatalogButton.Visibility = Visibility.Collapsed;
            }
        }

        private CompetencyListFilter ReadFilter()
        {
            var category = (CategoryFilterCombo.SelectedItem as CompetencyCategoryOption)?.Name;
            return new CompetencyListFilter
            {
                SearchText = SearchBox.Text,
                Category = string.IsNullOrWhiteSpace(category) || category == CompetencyUiLabels.AllFilter ? null : category,
                Status = _statusFilter
            };
        }

        private async void Filter_Changed(object sender, EventArgs e)
        {
            if (_suppressFilter || !IsLoaded)
                return;
            await ReloadAsync();
        }

        private async void StatusFilter_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button button || button.Tag is not string status)
                return;

            _statusFilter = status;
            StatusAllButton.Style = (Style)FindResource(status == CompetencyUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            StatusActiveButton.Style = (Style)FindResource(status == CompetencyUiLabels.ActiveFilter ? "FilterPillActive" : "FilterPill");
            StatusInactiveButton.Style = (Style)FindResource(status == CompetencyUiLabels.InactiveFilter ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private void NewCompetency_Click(object sender, RoutedEventArgs e)
        {
            _editingId = null;
            _editingActive = true;
            FormTitle.Text = "شایستگی جدید";
            FormHint.Text = "شناسه لاتین یکتا، عنوان فارسی و دسته را وارد کنید.";
            CodeBox.Text = string.Empty;
            TitleBox.Text = string.Empty;
            DescriptionBox.Text = string.Empty;
            ActiveCheck.IsChecked = true;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ثبت شایستگی";
            ArchiveButton.Visibility = Visibility.Collapsed;
            if (CategoryBox.Items.Count > 0 && string.IsNullOrWhiteSpace(CategoryBox.Text))
                CategoryBox.SelectedIndex = 0;
            CodeBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadDraft();
            var validation = CompetenciesWorkspaceService.ValidateDraft(draft);
            if (validation != null)
            {
                FormErrorText.Text = validation;
                return;
            }

            try
            {
                FormErrorText.Text = string.Empty;
                if (_editingId == null)
                {
                    var created = await _workspace.CreateAsync(draft);
                    NotificationService.Success("شایستگی ثبت شد", created.Title);
                }
                else
                {
                    await _workspace.UpdateAsync(draft);
                    NotificationService.Success("شایستگی به‌روز شد", draft.Title);
                }

                NewCompetency_Click(sender, e);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void Archive_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;

            var nextActive = !_editingActive;
            if (!nextActive)
            {
                var answer = MessageBox.Show(
                    "این شایستگی بایگانی شود؟ پس از بایگانی در فهرست فعال ارزیابی دیده نمی‌شود.",
                    "بایگانی شایستگی",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return;
            }

            try
            {
                await _workspace.SetActiveAsync(_editingId.Value, nextActive);
                NotificationService.Success(
                    nextActive ? "فعال شد" : "بایگانی شد",
                    nextActive ? "شایستگی دوباره فعال شد." : "شایستگی به وضعیت بایگانی منتقل شد.");
                NewCompetency_Click(sender, e);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void SeedCatalog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                StatusText.Text = string.Empty;
                await _workspace.SeedDefaultsAsync();
                NotificationService.Success("کاتالوگ شایستگی", "شایستگی‌های پیش‌فرض بارگذاری شد.");
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void CompetencyRow_Click(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is Guid id)
                BeginEdit(id);
        }

        private void EditRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement element && element.Tag is Guid id)
                BeginEdit(id);
        }

        private async void ToggleRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not CompetencyListRow row)
                return;

            if (row.IsActive)
            {
                var answer = MessageBox.Show(
                    "شایستگی «" + row.Title + "» بایگانی شود؟",
                    "بایگانی شایستگی",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                    return;
            }

            try
            {
                await _workspace.SetActiveAsync(row.Id, !row.IsActive);
                NotificationService.Success(
                    row.IsActive ? "بایگانی شد" : "فعال شد",
                    row.Title);
                if (_editingId == row.Id)
                    NewCompetency_Click(sender, e);
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void BeginEdit(Guid id)
        {
            var row = _snapshot?.Competencies.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;
            if (_snapshot?.CanManage != true)
                return;

            _editingId = row.Id;
            _editingActive = row.IsActive;
            FormTitle.Text = row.IsActive ? "ویرایش شایستگی" : "شایستگی بایگانی‌شده";
            FormHint.Text = "شناسه پس از ثبت هم قابل اصلاح است؛ یکتایی دوباره بررسی می‌شود.";
            CodeBox.Text = row.Code;
            TitleBox.Text = row.Title;
            CategoryBox.Text = row.Category;
            DescriptionBox.Text = row.Description ?? string.Empty;
            ActiveCheck.IsChecked = row.IsActive;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ذخیره تغییرات";
            ArchiveButton.Visibility = Visibility.Visible;
            ArchiveButton.Content = row.IsActive ? "بایگانی شایستگی" : "فعال‌سازی شایستگی";
            TitleBox.Focus();
        }

        private CompetencyFormDraft ReadDraft()
            => new()
            {
                Id = _editingId ?? Guid.Empty,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                Category = string.IsNullOrWhiteSpace(CategoryBox.Text)
                    ? (CategoryBox.SelectedItem as string ?? string.Empty)
                    : CategoryBox.Text,
                Description = DescriptionBox.Text,
                IsActive = ActiveCheck.IsChecked == true
            };

        private void AiWorkspace_Click(object sender, RoutedEventArgs e)
            => NavigationRequested?.Invoke(new AiWorkspacePage(_dbContextFactory));
    }
}
