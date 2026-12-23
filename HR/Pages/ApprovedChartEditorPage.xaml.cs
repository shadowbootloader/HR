using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HR.Data;
using HR.Services;
using HR.Services.Assessments;
using HR.Services.Org;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace HR.Pages
{
    public partial class ApprovedChartEditorPage : Page, ILeaveGuard
    {
        public event Action<Page>? NavigationRequested;

        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private readonly short _departmentId;
        private readonly string _departmentTitle;
        private readonly Page _returnPage;
        private readonly ApprovedChartSession _session = new();
        private readonly List<(Guid Id, string Title)> _profiles = new();
        private IApprovedOrgChartService? _service;
        private bool _loading;
        private bool _allowClose;
        private bool _canApproveThisChart;
        private IReadOnlyDictionary<Guid, string?> _occupantPhotos = new Dictionary<Guid, string?>();

        public ApprovedChartEditorPage(
            IDbContextFactory<PersonnelDbContext> dbContextFactory,
            short departmentId,
            string departmentTitle,
            Page returnPage)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            _departmentId = departmentId;
            _departmentTitle = departmentTitle;
            _returnPage = returnPage ?? throw new ArgumentNullException(nameof(returnPage));
            InitializeComponent();
            TitleText.Text = "چارت مصوب · " + departmentTitle;
            CanvasHost.SeatSelected += OnSeatSelected;
            CanvasHost.SeatDropped += OnSeatDropped;
            Loaded += async (_, _) => await LoadAsync();
            PreviewKeyDown += OnPreviewKeyDown;
        }

        public bool ConfirmLeave()
        {
            if (_allowClose || !_session.IsDirty)
                return true;
            return ApprovedChartDialogs.Confirm(
                Window.GetWindow(this),
                "تغییرات ذخیره‌نشده",
                "تغییرات پیش‌نویس ذخیره نشده است. بدون ذخیره خارج می‌شوید؟");
        }

        private async Task LoadAsync()
        {
            if (_loading) return;
            _loading = true;
            try
            {
                await LoadProfilesAsync();
                _service = ApprovedChartComposition.CreateService(_dbContextFactory);
                OrgChartDocument document;
                var canDraft = ApprovedChartAccess.CanDraft();
                if (canDraft)
                    document = await _service.OpenDraftAsync(_departmentId);
                else if (ApprovedChartAccess.CanApprove())
                {
                    document = await _service.GetDraftAsync(_departmentId)
                        ?? await _service.GetApprovedAsync(_departmentId)
                        ?? throw new InvalidOperationException("پیش‌نویس یا چارت مصوبی برای این واحد ثبت نشده است.");
                }
                else
                    document = await _service.GetApprovedAsync(_departmentId)
                        ?? throw new InvalidOperationException("چارت مصوبی برای این واحد ثبت نشده است.");

                _session.Load(document, readOnly: !canDraft || document.Version.Status != OrgChartVersionStatus.Draft);
                await BindVisualsAsync();
                await BindVersionsAsync();
                await RefreshApproveScopeAsync();
                Render();
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                ApplyPermissions();
            }
            finally
            {
                _loading = false;
            }
        }

        private async Task LoadProfilesAsync()
        {
            _profiles.Clear();
            try
            {
                var rows = await new JobProfileService(_dbContextFactory).ListAsync();
                foreach (var item in rows.Where(row => row.DepartmentId == null || row.DepartmentId == _departmentId))
                    _profiles.Add((item.Id, item.Title));
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }

            var picks = _profiles.Select(item => new ProfilePick(item.Id, item.Title)).ToList();
            picks.Insert(0, new ProfilePick(Guid.Empty, "— بدون شناسنامه شغل —"));
            SeatProfileCB.ItemsSource = picks;
            SeatProfileCB.DisplayMemberPath = nameof(ProfilePick.Title);
            SeatProfileCB.SelectedValuePath = nameof(ProfilePick.Id);
        }

        private async Task BindVersionsAsync()
        {
            if (_service == null) return;
            var versions = await _service.ListVersionsAsync(_departmentId);
            VersionList.ItemsSource = versions.Select(item => new VersionPick(item)).ToList();
            VersionList.DisplayMemberPath = nameof(VersionPick.Label);
        }

        private async Task BindVisualsAsync()
        {
            try
            {
                using var orgChart = new OrgChartService(_dbContextFactory);
                var snapshot = await orgChart.LoadAsync();
                _occupantPhotos = ApprovedChartVisualBinder.PhotosByEmployee(snapshot);
                ImagePicker.Preview(DepartmentLogoImage, ApprovedChartVisualBinder.DepartmentLogo(snapshot, _departmentId));
            }
            catch (Exception)
            {
                _occupantPhotos = new Dictionary<Guid, string?>();
                DepartmentLogoImage.Source = null;
            }
        }

        private void Render()
        {
            ApprovedChartVisualBinder.AttachOccupantPhotos(_session.Tree.Seats, _occupantPhotos);
            CanvasHost.Show(_session.Tree, _session.SelectedSeatId, _session.ReadOnly, _departmentId);
            BindSelectedSeat();
            BindMeta();
            ApplyPermissions();
        }

        private void BindMeta()
        {
            var version = _session.Document?.Version;
            if (version == null)
            {
                MetaText.Text = "";
                return;
            }

            var status = version.Status switch
            {
                OrgChartVersionStatus.Draft => "پیش‌نویس",
                OrgChartVersionStatus.Approved => "مصوب",
                OrgChartVersionStatus.Superseded => "جایگزین‌شده",
                _ => version.Status.ToString()
            };
            var approved = version.ApprovedAtUtc == null
                ? "—"
                : ToPersian(version.ApprovedAtUtc.Value) + (string.IsNullOrWhiteSpace(version.ApprovedBy) ? "" : " · " + version.ApprovedBy);
            MetaText.Text = "نسخه " + version.VersionNumber + " · " + status
                + " · تصویب: " + approved
                + (_session.IsDirty ? " · ذخیره‌نشده" : "")
                + (_session.ReadOnly ? " · فقط خواندنی" : "");
        }

        private void BindSelectedSeat()
        {
            var seat = _session.SelectedSeatId is Guid id ? _session.Tree.Find(id) : null;
            SeatTitleTB.Text = seat?.Title ?? "";
            SeatDescriptionTB.Text = seat?.Description ?? "";
            if (seat?.JobProfileId is Guid profileId)
                SeatProfileCB.SelectedValue = profileId;
            else
                SeatProfileCB.SelectedIndex = 0;
        }

        private void ApplyPermissions()
        {
            var editable = !_session.ReadOnly && ApprovedChartAccess.CanDraft() && _session.Document != null;
            AddRootBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            AddChildBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            DeleteBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            UndoBtn.IsEnabled = _session.CanUndo;
            RedoBtn.IsEnabled = _session.CanRedo;
            UndoBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            RedoBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            SaveBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            DiscardBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            ApplySeatBtn.Visibility = editable ? Visibility.Visible : Visibility.Collapsed;
            SeatTitleTB.IsEnabled = editable;
            SeatProfileCB.IsEnabled = editable;
            SeatDescriptionTB.IsEnabled = editable;
            var draftOpen = _session.Document?.Version.Status == OrgChartVersionStatus.Draft;
            ApproveBtn.Visibility = draftOpen && _canApproveThisChart ? Visibility.Visible : Visibility.Collapsed;
            ExportBtn.Visibility = ApprovedChartAccess.CanExport() && _session.Document != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OnSeatSelected(Guid seatId)
        {
            _session.SelectedSeatId = seatId;
            Render();
        }

        private void OnSeatDropped(Guid seatId, Guid? targetId)
        {
            try
            {
                if (_session.Tree.WouldCreateCycle(seatId, targetId))
                    throw new InvalidOperationException(ApprovedChartTree.CycleMessage);
                _session.Move(seatId, targetId);
                _session.SelectedSeatId = seatId;
                Render();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("جابه‌جایی جایگاه", ex.Message);
            }
        }

        private void AddRoot_Click(object sender, RoutedEventArgs e)
            => AddSeat(parentId: null);

        private void AddChild_Click(object sender, RoutedEventArgs e)
        {
            if (_session.SelectedSeatId is not Guid parent)
            {
                NotificationService.Warning("افزودن جایگاه", "ابتدا جایگاه بالادستی را انتخاب کنید.");
                return;
            }

            AddSeat(parent);
        }

        private void AddSeat(Guid? parentId)
        {
            var draft = ApprovedChartDialogs.AskSeat(Window.GetWindow(this), parentId == null ? "جایگاه ریشه" : "زیرمجموعه", _profiles);
            if (draft == null) return;
            try
            {
                var id = parentId == null
                    ? _session.AddRoot(draft.Value.Title, draft.Value.JobProfileId, draft.Value.JobProfileTitle, draft.Value.Description)
                    : _session.AddChild(parentId.Value, draft.Value.Title, draft.Value.JobProfileId, draft.Value.JobProfileTitle, draft.Value.Description);
                _session.SelectedSeatId = id;
                Render();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("افزودن جایگاه", ex.Message);
            }
        }

        private void ApplySeat_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var pick = SeatProfileCB.SelectedItem as ProfilePick;
                Guid? profileId = pick == null || pick.Id == Guid.Empty ? null : pick.Id;
                _session.EditSelected(SeatTitleTB.Text, profileId, profileId == null ? null : pick!.Title, SeatDescriptionTB.Text);
                Render();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("ویرایش جایگاه", ex.Message);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_session.SelectedSeatId is not Guid seatId)
            {
                NotificationService.Warning("حذف جایگاه", "جایگاهی انتخاب نشده است.");
                return;
            }

            try
            {
                ApprovedChartDeleteMode? mode = null;
                if (_session.Tree.HasChildren(seatId))
                {
                    var seat = _session.Tree.Find(seatId);
                    mode = ApprovedChartDialogs.AskDeleteMode(Window.GetWindow(this), seat?.Title ?? "");
                    if (mode == null) return;
                }
                else if (!ApprovedChartDialogs.Confirm(Window.GetWindow(this), "حذف جایگاه", "این جایگاه حذف شود؟"))
                {
                    return;
                }

                _session.DeleteSelected(mode ?? ApprovedChartDeleteMode.ReparentChildren);
                Render();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("حذف جایگاه", ex.Message);
            }
        }

        private void Undo_Click(object sender, RoutedEventArgs e)
        {
            _session.Undo();
            Render();
        }

        private void Redo_Click(object sender, RoutedEventArgs e)
        {
            _session.Redo();
            Render();
        }

        private void Tidy_Click(object sender, RoutedEventArgs e)
        {
            CanvasHost.ResetView();
            Render();
        }

        private async void Save_Click(object sender, RoutedEventArgs e) => await SaveDraftAsync();

        private async Task<bool> SaveDraftAsync()
        {
            if (_service == null || _session.Document == null) return false;
            try
            {
                var saved = await _service.SaveDraftAsync(
                    _session.Document.Version.VersionId,
                    _session.Document.Version.ConcurrencyToken,
                    _session.SnapshotSeats());
                _session.MarkSaved(saved);
                await BindVersionsAsync();
                await RefreshApproveScopeAsync();
                Render();
                NotificationService.Success("پیش‌نویس", "چارت ذخیره شد.");
                return true;
            }
            catch (Exception ex)
            {
                NotificationService.Warning("ذخیره پیش‌نویس", ex.Message);
                return false;
            }
        }

        private async void Discard_Click(object sender, RoutedEventArgs e)
        {
            if (_service == null || _session.Document == null) return;
            if (!ApprovedChartDialogs.Confirm(Window.GetWindow(this), "دور انداختن پیش‌نویس", "پیش‌نویس دور انداخته شود؟ این کار برگشت‌پذیر نیست."))
                return;
            try
            {
                await _service.DiscardDraftAsync(_session.Document.Version.VersionId, _session.Document.Version.ConcurrencyToken);
                _allowClose = true;
                NotificationService.Success("پیش‌نویس", "پیش‌نویس دور انداخته شد.");
                NavigationRequested?.Invoke(_returnPage);
            }
            catch (Exception ex)
            {
                NotificationService.Warning("دور انداختن پیش‌نویس", ex.Message);
            }
        }

        private async void Approve_Click(object sender, RoutedEventArgs e)
        {
            if (_service == null || _session.Document == null) return;
            if (!ApprovedChartAccess.CanApprove() || !_canApproveThisChart)
            {
                NotificationService.Warning("تصویب", ApprovedChartAccess.ApproveDeniedMessage);
                return;
            }

            if (_session.IsDirty && !await SaveDraftAsync())
                return;
            if (!ApprovedChartDialogs.TryAskApprove(Window.GetWindow(this), out var note))
                return;
            try
            {
                var approved = await _service.ApproveAsync(
                    _session.Document.Version.VersionId,
                    _session.Document.Version.ConcurrencyToken,
                    string.IsNullOrWhiteSpace(note) ? null : note.Trim());
                _session.Load(approved, readOnly: true);
                await BindVersionsAsync();
                await RefreshApproveScopeAsync();
                Render();
                NotificationService.Success("تصویب", "چارت مصوب شد.");
            }
            catch (Exception ex)
            {
                NotificationService.Warning("تصویب", ex.Message);
            }
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            if (_session.Document == null) return;
            try
            {
                var dialog = new SaveFileDialog
                {
                    Filter = "Visio (*.vsdx)|*.vsdx",
                    FileName = "chart-" + _departmentId + "-v" + _session.Document.Version.VersionNumber + ".vsdx"
                };
                if (dialog.ShowDialog() != true) return;
                var exporter = ApprovedChartComposition.CreateExporter();
                using var stream = System.IO.File.Create(dialog.FileName);
                var snapshot = new OrgChartDocument
                {
                    Version = _session.Document.Version,
                    Seats = _session.SnapshotSeats()
                };
                exporter.Write(new[] { snapshot }, stream);
                NotificationService.Success("خروجی Visio", "فایل ذخیره شد.");
            }
            catch (Exception ex)
            {
                NotificationService.Warning("خروجی Visio", ex.Message);
            }
        }

        private async void VersionList_Open(object sender, MouseButtonEventArgs e)
        {
            if (_service == null || VersionList.SelectedItem is not VersionPick pick)
                return;
            if (!ConfirmLeave())
                return;
            try
            {
                var document = await _service.GetVersionAsync(pick.VersionId)
                    ?? throw new InvalidOperationException("نسخه یافت نشد.");
                _session.Load(document, readOnly: true);
                await RefreshApproveScopeAsync();
                Render();
            }
            catch (Exception ex)
            {
                NotificationService.Warning("نسخه", ex.Message);
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmLeave())
                return;
            _allowClose = true;
            NavigationRequested?.Invoke(_returnPage);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Control)
                return;
            if (e.Key == Key.Z)
            {
                _session.Undo();
                Render();
                e.Handled = true;
            }
            else if (e.Key == Key.Y)
            {
                _session.Redo();
                Render();
                e.Handled = true;
            }
        }

        private async Task RefreshApproveScopeAsync()
        {
            _canApproveThisChart = false;
            if (_session.Document?.Version.Status != OrgChartVersionStatus.Draft)
                return;
            if (!ApprovedChartAccess.CanApprove())
                return;
            _canApproveThisChart = await ApprovedChartApprovalScope.CanCurrentUserApproveAsync(_dbContextFactory, _departmentId);
        }

        private static string ToPersian(DateTime utc)
        {
            var local = utc.ToLocalTime();
            var calendar = new PersianCalendar();
            return $"{calendar.GetYear(local):0000}/{calendar.GetMonth(local):00}/{calendar.GetDayOfMonth(local):00}";
        }

        private sealed class ProfilePick
        {
            public ProfilePick(Guid id, string title)
            {
                Id = id;
                Title = title;
            }

            public Guid Id { get; }
            public string Title { get; }
        }

        private sealed class VersionPick
        {
            public VersionPick(OrgChartVersionInfo info)
            {
                VersionId = info.VersionId;
                var status = info.Status switch
                {
                    OrgChartVersionStatus.Draft => "پیش‌نویس",
                    OrgChartVersionStatus.Approved => "مصوب",
                    _ => "جایگزین‌شده"
                };
                Label = "نسخه " + info.VersionNumber + " · " + status;
            }

            public Guid VersionId { get; }
            public string Label { get; }
        }
    }
}
