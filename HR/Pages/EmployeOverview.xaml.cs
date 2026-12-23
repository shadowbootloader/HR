using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HR.Data;
using HR.Services.Assessments;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Projects;
using MaterialDesignThemes.Wpf;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class EmployeOverview : Page
    {
        public event Action<Page>? NavigationRequested;

        /// <summary>کارمندی که این صفحه نمایش می‌دهد (ممکن است null باشد).</summary>
        public EmployeeModel? Employee { get; }
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;
        private string? _interviewAudio;

        public EmployeOverview(IDbContextFactory<PersonnelDbContext> dbContextFactory)
            : this(dbContextFactory, null)
        {
        }

        public EmployeOverview(IDbContextFactory<PersonnelDbContext> dbContextFactory, EmployeeModel? employee)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            Employee = employee;
            Loaded += async (_, _) => await BindEmployeeAsync();
        }

        private async System.Threading.Tasks.Task BindEmployeeAsync()
        {
            if (Employee == null)
            {
                Header.Bind("کارمندی انتخاب نشده", null, null, null);
                Header.BindIdentity(null, null, null, null, null, null);
                Header.BindPerformance(null, null, 0);
                CompletenessCard.Show(null);
                Insights.ShowFacts(("پرونده", "از فهرست کارکنان یک نفر را باز کنید."));
                ShowAttempts(Array.Empty<AttemptSummary>());
                ShowProjectsState("از فهرست کارکنان یک نفر را باز کنید.");
                return;
            }

            Header.Bind(Employee.FullName, Employee.Position, Employee.Department, Employee.Email);
            Header.BindStatus(Employee.Status);
            Header.BindPhoto(Employee.PhotoPath);

            try
            {
                using var people = new EmployeeService(_dbContextFactory);
                using var assessments = new AssessmentService(_dbContextFactory);
                var entity = await people.GetByIdAsync(
                    Employee.Id,
                    includeDeleted: Employee.IsDeleted && EmployeeReadAccess.CanReadFullEmployeeFile);
                var history = await assessments.HistoryAsync(Employee.Id);

                // ---------- اطلاعات هویتی از پایگاه داده ----------
                if (entity != null)
                {
                    var phone = entity.PhoneNumbers
                        .Where(item => item.EndDate == null)
                        .Select(item => item.Number)
                        .FirstOrDefault()
                        ?? entity.PhoneNumbers.Select(item => item.Number).FirstOrDefault();

                    string? managerName = null;
                    var direct = entity.Supplement?.DirectManager;
                    if (direct != null && direct.EmployeeId != entity.EmployeeId)
                        managerName = $"{direct.FirstName} {direct.LastName}".Trim();
                    var managerId = managerName == null ? entity.Supplement?.Department?.ManagerEmployeeId : null;
                    if (managerId != null && managerId != entity.EmployeeId)
                    {
                        var manager = await people.GetByIdAsync(managerId.Value, includeDetails: false);
                        if (manager != null) managerName = $"{manager.FirstName} {manager.LastName}".Trim();
                    }

                    Header.BindPhoto(EmployeePhotos.PortraitPath(entity.PersonFiles) ?? Employee.PhotoPath);

                    Header.BindIdentity(
                        entity.Supplement?.PersonnelCode,
                        ToPersianDate(entity.BirthDate),
                        entity.MaritalStatus?.Title,
                        phone,
                        ToPersianDate(entity.Supplement?.StartDate),
                        managerName);
                }

                // ---------- عملکرد کلی: میانگین نمرهٔ آزمون‌های ثبت‌شده ----------
                var scored = history.Where(item => item.TotalScore != null).ToList();
                Header.BindPerformance(
                    scored.Count == 0 ? null : scored.Average(item => item.TotalScore!.Value),
                    scored.OrderByDescending(item => item.SubmittedAt).Select(item => item.LevelLabel).FirstOrDefault(),
                    scored.Count);

                var scores = entity?.SelfAssessment == null ? null : new SelfAssessmentScores
                {
                    Discipline = entity.SelfAssessment.Discipline,
                    Speed = entity.SelfAssessment.Speed,
                    Effort = entity.SelfAssessment.Effort,
                    Negotiation = entity.SelfAssessment.Negotiation,
                    Patience = entity.SelfAssessment.Patience,
                    Creativity = entity.SelfAssessment.Creativity,
                    Punctuality = entity.SelfAssessment.Punctuality,
                    Teamwork = entity.SelfAssessment.Teamwork,
                    Accuracy = entity.SelfAssessment.Accuracy,
                    Planning = entity.SelfAssessment.Planning
                };
                var snapshot = ProfileInsights.Build(
                    scores,
                    history,
                    entity?.Softwares.Select(item => new SkillBar { Title = item.Software?.Title ?? "", LevelTitle = item.SkillLevel?.Title }) ?? Array.Empty<SkillBar>(),
                    entity?.Courses.Select(item => new CourseCertificate { Title = item.Title, Institution = item.InstitutionName, HasCertificate = item.CertificateFileId != null }) ?? Array.Empty<CourseCertificate>(),
                    DateTime.Today);
                ShowProfile(snapshot);
                ShowAttempts(history);
                Insights.ShowFacts(OverviewFacts.Build(entity, history, DateTime.Today));
                CompletenessCard.Show(entity == null ? null : await ReadCompletenessAsync(entity.EmployeeId));
                await BindProjectsAsync(Employee.Id);

                using (var interviews = new HR.Services.Files.InterviewService(_dbContextFactory))
                {
                    var found = entity == null
                        ? Array.Empty<HR.Data.Entities.InterviewRecord>()
                        : await interviews.ListAsync(entity.EmployeeId);
                    _interviewAudio = found.Select(item => item.AudioPath).FirstOrDefault(path => !string.IsNullOrWhiteSpace(path));
                    InterviewList.Text = found.Count == 0
                        ? "مصاحبه‌ای ثبت نشده است."
                        : string.Join("\n", found.Select(item => $"{item.HeldOn:yyyy/MM/dd} — {item.Interviewer}" + (string.IsNullOrWhiteSpace(item.Notes) ? "" : " — " + item.Notes) + (string.IsNullOrWhiteSpace(item.TranscriptPath) ? "" : " — متن دارد") + (string.IsNullOrWhiteSpace(item.AudioPath) ? "" : " — صدا دارد")));
                }
                IReadOnlyList<AttemptSummary> pending;
                using (var assigned = new AssessmentService(_dbContextFactory))
                    pending = entity == null ? Array.Empty<AttemptSummary>() : await assigned.PendingAsync(entity.EmployeeId);
                InterviewList.Text += pending.Count == 0
                    ? "\nآزمون در انتظاری نیست."
                    : "\nآزمون‌های در انتظار:\n" + string.Join("\n", pending.Select(item => item.Title + " — موعد " + item.LevelLabel + (item.Status == "Overdue" ? " (عقب‌افتاده)" : "")));
                if (!string.IsNullOrWhiteSpace(_interviewAudio))
                {
                    var full = HR.Services.Files.FileStorageService.Load().FullPath(_interviewAudio);
                    if (System.IO.File.Exists(full))
                        InterviewAudio.Source = new Uri(full);
                }
            }
            catch (Exception ex)
            {
                Evaluations.ClearItems();
                Evaluations.AddItem("آزمون‌ها", ex.Message, PackIconKind.Alert, Brushes.Transparent, "");
                ShowProjectsState(ex.Message);
            }
        }

        private async System.Threading.Tasks.Task BindProjectsAsync(Guid employeeId)
        {
            try
            {
                var snapshot = await new EmployeeProjectsService(_dbContextFactory).LoadAsync(employeeId);
                if (snapshot.Projects.Count == 0)
                {
                    ShowProjectsState("این کارمند هنوز در پروژه‌ای عضو نبوده و مدیر پروژه‌ای هم نیست.");
                    return;
                }

                ProjectsStateText.Visibility = Visibility.Collapsed;
                ProjectsList.ItemsSource = snapshot.Projects.Select(EmployeeProjectCard.From).ToList();
            }
            catch (UnauthorizedAccessException ex)
            {
                ShowProjectsState(ex.Message);
            }
            catch (Exception ex)
            {
                ShowProjectsState(ex.Message);
            }
        }

        private void ShowProjectsState(string message)
        {
            ProjectsList.ItemsSource = null;
            ProjectsStateText.Text = message;
            ProjectsStateText.Visibility = Visibility.Visible;
        }

        private void ProjectRow_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is int projectId
                && PermissionRuntime.Has(PermissionKeys.ProjectsRead))
            {
                NavigationRequested?.Invoke(new ProjectDetailPage(_dbContextFactory, projectId));
            }
        }

        private async System.Threading.Tasks.Task<ProfileReport?> ReadCompletenessAsync(Guid employeeId)
        {
            await using var db = _dbContextFactory.CreateDbContext();
            using var reader = new ProfileCompletenessReader(db);
            var reports = await reader.ReadAllAsync();
            return reports.TryGetValue(employeeId, out var report) ? report : null;
        }

        private void PlayInterview_Click(object sender, RoutedEventArgs e)
        {
            if (InterviewAudio.Source == null) return;
            InterviewAudio.Play();
        }

        private void PauseInterview_Click(object sender, RoutedEventArgs e) => InterviewAudio.Pause();

        private static string? ToPersianDate(DateTime? date)
        {
            if (date == null || date.Value == default || date.Value.Year < 1700) return null;
            var calendar = new PersianCalendar();
            var value = date.Value;
            return $"{calendar.GetYear(value):0000}/{calendar.GetMonth(value):00}/{calendar.GetDayOfMonth(value):00}";
        }

        private void ShowProfile(ProfileSnapshot snapshot)
        {
            Competencies.SetData(
                snapshot.Competencies.Select(item => item.Name).ToArray(),
                snapshot.Competencies.Select(item => (double)item.Count).ToArray());
            Performance.SetData(
                snapshot.Performance.Select(item => item.Label).ToArray(),
                snapshot.Performance.Select(item => (double)item.Count).ToArray());

            Strengths.ClearAll();
            if (snapshot.Strengths.Count == 0 && snapshot.Improvements.Count == 0)
                Strengths.AddStrength(snapshot.HasSelfAssessment ? "موردی در آستانهٔ قوت یا بهبود نیست." : "خودارزیابی ثبت نشده است.");
            foreach (var item in snapshot.Strengths) Strengths.AddStrength(item);
            foreach (var item in snapshot.Improvements) Strengths.AddArea(item);

            Achievements.ClearItems();
            if (snapshot.Achievements.Count == 0)
                Achievements.AddItem("—", "دستاوردی ثبت نشده", "نتیجهٔ آزمونی برای این کارمند نیست.", "•", Colors.Transparent);
            foreach (var item in snapshot.Achievements)
                Achievements.AddItem(item.SubmittedAt?.ToString("yyyy/MM/dd") ?? "—", item.Title, $"{item.TotalScore:0.#} · {item.LevelLabel}", "•", Colors.Transparent);

            SkillsCard.ShowSkills(snapshot.Skills.Select(item => (item.Name, item.Count)).ToList());
            Certificates.ShowCertificates(snapshot.Certificates.Select(item => (item.Title, item.Institution ?? "—")).ToList());
        }

        private void ShowAttempts(IReadOnlyList<AttemptSummary> history)
        {
            Evaluations.ClearItems();
            if (history.Count == 0)
            {
                Evaluations.AddItem("آزمونی ثبت نشده", "برای این کارمند نتیجه‌ای نیست.", PackIconKind.ClipboardText, Brushes.Transparent, "");
            }
            else
            {
                foreach (var attempt in history)
                {
                    var score = attempt.TotalScore?.ToString("0.#") ?? "—";
                    Evaluations.AddItem(
                        attempt.Title,
                        attempt.SubmittedAt?.ToString("yyyy/MM/dd") ?? "",
                        PackIconKind.ClipboardCheck,
                        Brushes.Transparent,
                        score + " · " + (attempt.LevelLabel ?? ""));
                }
            }
        }
    }

    internal sealed class EmployeeProjectCard
    {
        public int ProjectId { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string StatusLabel { get; init; } = string.Empty;
        public Brush StatusBrush { get; init; } = Brushes.SlateGray;
        public string MembershipLabel { get; init; } = string.Empty;
        public string RoleTitle { get; init; } = string.Empty;
        public string AllocationLabel { get; init; } = string.Empty;
        public int ProgressPercent { get; init; }
        public string ProgressLabel { get; init; } = string.Empty;
        public string StartDateLabel { get; init; } = string.Empty;
        public string PlannedEndLabel { get; init; } = string.Empty;
        public string JoinedLabel { get; init; } = string.Empty;
        public string LeftLabel { get; init; } = string.Empty;

        public static EmployeeProjectCard From(EmployeeProjectRow row)
            => new()
            {
                ProjectId = row.ProjectId,
                Code = row.Code,
                Title = row.Title,
                StatusLabel = row.StatusLabel,
                StatusBrush = StatusBrushFor(row.Status),
                MembershipLabel = row.MembershipLabel,
                RoleTitle = row.RoleTitle,
                AllocationLabel = row.AllocationLabel,
                ProgressPercent = row.ProgressPercent,
                ProgressLabel = row.ProgressLabel,
                StartDateLabel = row.StartDateLabel,
                PlannedEndLabel = row.PlannedEndLabel,
                JoinedLabel = row.JoinedLabel,
                LeftLabel = row.LeftLabel
            };

        private static Brush StatusBrushFor(string? status) => status switch
        {
            "Active" => Freeze(0x05, 0x96, 0x69),
            "Planned" => Freeze(0x25, 0x63, 0xEB),
            "OnHold" => Freeze(0xD9, 0x77, 0x06),
            "Completed" => Freeze(0x0E, 0x74, 0x90),
            "Cancelled" => Freeze(0xBE, 0x12, 0x3C),
            _ => Freeze(0x47, 0x55, 0x69)
        };

        private static Brush Freeze(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}