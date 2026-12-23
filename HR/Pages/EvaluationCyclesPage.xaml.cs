using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Data.Entities;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Auth;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EvaluationCyclesPage : Page
    {
        private readonly EvaluationCyclesWorkspaceService _workspace;
        private EvaluationCyclesListSnapshot? _snapshot;
        private Guid? _editingId;
        private string _editingStatus = EvaluationCycleStatuses.Planned;
        private string _statusFilter = EvaluationCycleUiLabels.AllFilter;
        private bool _suppressFilter;
        private bool _busy;
        private bool _reloadQueued;

        public EvaluationCyclesPage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            ArgumentNullException.ThrowIfNull(dbContextFactory);
            _workspace = new EvaluationCyclesWorkspaceService(dbContextFactory);
            InitializeComponent();
            ApplyManageVisibility(PermissionRuntime.Has(PermissionKeys.EvaluationCyclesWrite));
            ResetForm();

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
                CycleItems.ItemsSource = _snapshot.Cycles;
                CountText.Text = EvaluationCycleUiLabels.ToPersianDigits(_snapshot.Cycles.Count) + " چرخه";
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
            NewCycleButton.Visibility = visibility;
            SaveButton.Visibility = visibility;
            FormCard.Visibility = canManage ? Visibility.Visible : Visibility.Collapsed;
            FormColumn.Width = canManage ? new GridLength(360) : new GridLength(0);
            FormGapColumn.Width = canManage ? new GridLength(16) : new GridLength(0);
        }

        private void BindLookups(EvaluationCyclesListSnapshot snapshot)
        {
            _suppressFilter = true;
            try
            {
                var selected = StatusBox.SelectedValue as string ?? EvaluationCycleStatuses.Planned;
                StatusBox.ItemsSource = snapshot.FormStatuses;
                StatusBox.SelectedValue = snapshot.FormStatuses.Any(item => item.Value == selected)
                    ? selected
                    : EvaluationCycleStatuses.Planned;
            }
            finally
            {
                _suppressFilter = false;
            }
        }

        private void BindMetrics(EvaluationCycleListMetrics metrics)
        {
            KpiTotal.Text = metrics.TotalLabel;
            KpiActive.Text = metrics.ActiveLabel;
            KpiPlanned.Text = metrics.PlannedLabel;
            KpiClosed.Text = metrics.ClosedLabel;
        }

        private void BindEmptyState(EvaluationCyclesListSnapshot snapshot)
        {
            var empty = snapshot.Cycles.Count == 0;
            EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (!empty)
                return;

            if (snapshot.CatalogIsEmpty)
            {
                EmptyTitle.Text = "هنوز چرخه ارزیابی ثبت نشده است.";
                EmptyHint.Text = snapshot.CanManage
                    ? "با «چرخه جدید» اولین دوره ارزیابی را بسازید."
                    : "پس از ثبت چرخه توسط منابع انسانی، فهرست اینجا نمایش داده می‌شود.";
            }
            else
            {
                EmptyTitle.Text = "چرخه‌ای با این فیلتر پیدا نشد.";
                EmptyHint.Text = "عبارت جستجو یا وضعیت را تغییر دهید.";
            }
        }

        private EvaluationCycleListFilter ReadFilter()
            => new()
            {
                SearchText = SearchBox.Text,
                Status = _statusFilter
            };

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
            StatusAllButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.AllFilter ? "FilterPillActive" : "FilterPill");
            StatusActiveButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.ActiveFilter ? "FilterPillActive" : "FilterPill");
            StatusPlannedButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.PlannedFilter ? "FilterPillActive" : "FilterPill");
            StatusClosedButton.Style = (Style)FindResource(status == EvaluationCycleUiLabels.ClosedFilter ? "FilterPillActive" : "FilterPill");
            await ReloadAsync();
        }

        private void NewCycle_Click(object sender, RoutedEventArgs e) => ResetForm();

        private void ResetForm()
        {
            _editingId = null;
            _editingStatus = EvaluationCycleStatuses.Planned;
            FormTitle.Text = "چرخه جدید";
            FormHint.Text = "شناسه یکتا، عنوان فارسی و بازه زمانی را وارد کنید.";
            FormStatusHint.Text = "پیش‌نویس را می‌توان فعال کرد. بستن چرخه پس از تأیید، ویرایش را قفل می‌کند.";
            CodeBox.Text = string.Empty;
            TitleBox.Text = string.Empty;
            StartDatePicker.SelectedDate = DateTime.Today;
            EndDatePicker.SelectedDate = DateTime.Today.AddMonths(3);
            StatusBox.SelectedValue = EvaluationCycleStatuses.Planned;
            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ثبت چرخه";
            SaveButton.IsEnabled = true;
            ActivateButton.Visibility = Visibility.Collapsed;
            CloseButton.Visibility = Visibility.Collapsed;
            SetFormEnabled(true);
            CodeBox.Focus();
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            var draft = ReadDraft();
            var validation = EvaluationCyclesWorkspaceService.ValidateDraft(draft);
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
                    NotificationService.Success("چرخه ثبت شد", created.Title);
                }
                else
                {
                    await _workspace.UpdateAsync(draft);
                    NotificationService.Success("چرخه به‌روز شد", draft.Title);
                }

                ResetForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
            }
        }

        private async void ActivateForm_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;
            await ActivateAsync(_editingId.Value, TitleBox.Text);
        }

        private async void CloseForm_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null)
                return;
            await CloseAsync(_editingId.Value, TitleBox.Text);
        }

        private void CycleRow_Click(object sender, MouseButtonEventArgs e)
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

        private async void ActivateRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not EvaluationCycleListRow row)
                return;
            await ActivateAsync(row.Id, row.Title);
        }

        private async void CloseRow_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is not FrameworkElement element || element.Tag is not EvaluationCycleListRow row)
                return;
            await CloseAsync(row.Id, row.Title);
        }

        private async Task ActivateAsync(Guid id, string title)
        {
            var answer = MessageBox.Show(
                "چرخه «" + title + "» فعال شود؟ پس از فعال‌سازی می‌توان ارزیابی را در این بازه اجرا کرد.",
                "فعال‌سازی چرخه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.ActivateAsync(id);
                NotificationService.Success("فعال شد", title);
                if (_editingId == id)
                    ResetForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
            }
        }

        private async Task CloseAsync(Guid id, string title)
        {
            var answer = MessageBox.Show(
                "چرخه «" + title + "» بسته شود؟ پس از بستن، ویرایش این دوره ممکن نیست.",
                "بستن چرخه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return;

            try
            {
                await _workspace.CloseAsync(id);
                NotificationService.Success("بسته شد", title);
                if (_editingId == id)
                    ResetForm();
                await ReloadAsync();
            }
            catch (Exception ex)
            {
                FormErrorText.Text = ex.Message;
                StatusText.Text = ex.Message;
            }
        }

        private void BeginEdit(Guid id)
        {
            var row = _snapshot?.Cycles.FirstOrDefault(item => item.Id == id);
            if (row == null)
                return;
            if (_snapshot?.CanManage != true)
                return;

            _editingId = row.Id;
            _editingStatus = row.Status;
            var closed = EvaluationCycleStatuses.IsClosed(row.Status);
            FormTitle.Text = closed ? "چرخه بسته‌شده" : "ویرایش چرخه";
            FormHint.Text = closed
                ? EvaluationCycleService.ClosedCycleMessage
                : "شناسه پس از ثبت هم قابل اصلاح است؛ یکتایی دوباره بررسی می‌شود.";
            FormStatusHint.Text = closed
                ? "این دوره بسته شده و فقط برای مشاهده در فهرست می‌ماند."
                : "وضعیت را ذخیره کنید یا از فعال‌سازی و بستن برای گذار سریع استفاده کنید.";
            CodeBox.Text = row.Code;
            TitleBox.Text = row.Title;
            StartDatePicker.SelectedDate = row.StartDate;
            EndDatePicker.SelectedDate = row.EndDate;
            if (closed)
            {
                StatusBox.ItemsSource = new[]
                {
                    new EvaluationCycleStatusOption { Value = EvaluationCycleStatuses.Closed, Label = EvaluationCycleUiLabels.ClosedFilter }
                };
                StatusBox.SelectedValue = EvaluationCycleStatuses.Closed;
            }
            else
            {
                StatusBox.SelectedValue = row.Status;
            }

            FormErrorText.Text = string.Empty;
            SaveButton.Content = "ذخیره تغییرات";
            SaveButton.IsEnabled = !closed;
            ActivateButton.Visibility = row.CanActivate ? Visibility.Visible : Visibility.Collapsed;
            CloseButton.Visibility = row.CanClose ? Visibility.Visible : Visibility.Collapsed;
            SetFormEnabled(!closed);
            if (!closed)
                TitleBox.Focus();
        }

        private void SetFormEnabled(bool enabled)
        {
            CodeBox.IsEnabled = enabled;
            TitleBox.IsEnabled = enabled;
            StartDatePicker.IsEnabled = enabled;
            EndDatePicker.IsEnabled = enabled;
            StatusBox.IsEnabled = enabled;
        }

        private EvaluationCycleFormDraft ReadDraft()
            => new()
            {
                Id = _editingId ?? Guid.Empty,
                Code = CodeBox.Text,
                Title = TitleBox.Text,
                StartDate = StartDatePicker.SelectedDate,
                EndDate = EndDatePicker.SelectedDate,
                Status = StatusBox.SelectedValue as string ?? _editingStatus,
                IsActive = true
            };
    }
}
