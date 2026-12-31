using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using HR.Controls.AddEmployees;
using HR.Data;
using HR.Models;
using HR.Services;
using HR.Services.Auth;
using HR.Services.Data;
using HR.Services.Files;
using Microsoft.EntityFrameworkCore;

namespace HR.Pages
{
    public partial class AddEmployeePage : Page
    {
        private static readonly string[] LazySections =
        {
            "Bank", "Family", "Lang", "Skills", "Abilities",
            "WorkInterests", "SelfAssessment", "TripAbroad",
            "ForeignCooperation", "Citizenship", "Criminal",
            "ForeignRelatives", "Recruitment", "Organ",
            "Other", "Sacrifice", "Supplementary", "Interview"
        };

        private readonly Dictionary<string, UserControl> _sectionCache = new();
        private bool _lazyLoaded;
        private EmployeeProfile _profile = new();
        private bool _isSaving;
        private Guid? _editingId;
        private readonly IDbContextFactory<PersonnelDbContext> _dbContextFactory;

        public event Action<Page>? NavigationRequested;

        /// <summary>حالت ایجاد کارمند جدید.</summary>
        public AddEmployeePage(IDbContextFactory<PersonnelDbContext> dbContextFactory)
        {
            _dbContextFactory = dbContextFactory ?? throw new ArgumentNullException(nameof(dbContextFactory));
            InitializeComponent();
            PersonalEducationInfo.DbContextFactory = _dbContextFactory;
            PersonalBasicInfo.DbContextFactory = _dbContextFactory;
            Loaded += AddEmployeePage_Loaded;
        }

        /// <summary>حالت ویرایش کارمند موجود.</summary>
        public AddEmployeePage(IDbContextFactory<PersonnelDbContext> dbContextFactory, Guid employeeId) : this(dbContextFactory)
        {
            _editingId = employeeId;
        }

        private async void AddEmployeePage_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= AddEmployeePage_Loaded;
            if (PermissionRuntime.Has(PermissionKeys.EmployeesWrite) != true)
                SaveBtn.IsEnabled = false;

            await LoadRemainingSectionsAsync();

            if (_editingId.HasValue)
            {
                await LoadEmployeeForEditAsync(_editingId.Value);
            }
            else
            {
                LoadProfileIntoForm();
            }
        }

        private async Task LoadEmployeeForEditAsync(Guid employeeId)
        {
            try
            {
                using var employeeService = new EmployeeService(_dbContextFactory);
                var entity = await employeeService.GetByIdAsync(employeeId, includeDetails: true);
                if (entity == null)
                {
                    NotificationService.Warning("خطا", "کارمند یافت نشد.");
                    _editingId = null;
                    LoadProfileIntoForm();
                    return;
                }

                var lookupDb = _dbContextFactory.CreateDbContext();
                LookupResolver lookups;
                try
                {
                    lookups = await LookupResolver.LoadAsync(lookupDb);
                }
                catch (Exception loadException)
                {
                    try
                    {
                        await lookupDb.DisposeAsync();
                    }
                    catch (Exception disposeException)
                    {
                        throw new AggregateException(
                            "LookupResolver loading failed and DbContext disposal also failed.",
                            loadException,
                            disposeException);
                    }

                    throw;
                }

                using (lookups)
                {
                    _profile = await EmployeeMapper.ToProfileAsync(entity, lookups);
                    LoadProfileIntoForm();
                }
            }
            catch (Exception ex)
            {
                NotificationService.Warning("خطا در بارگذاری", ex.Message);
            }
        }

        // ==================== ساخت بخش‌ها ====================

        private async Task LoadRemainingSectionsAsync()
        {
            if (_lazyLoaded) return;
            _lazyLoaded = true;

            foreach (var key in LazySections)
            {
                var section = GetOrCreate(key);

                if (section.Parent == null)
                    DataContainerST.Children.Add(section);

                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            }
        }

        private UserControl GetOrCreate(string key)
        {
            if (_sectionCache.TryGetValue(key, out var existing))
                return existing;

            UserControl section = key switch
            {
                "Abilities" => new Abilities(),
                "Bank" => new BankAccounts(),
                "Citizenship" => new HR.Controls.AddEmployees.Citizenship(_dbContextFactory),
                "Criminal" => new Criminal(),
                "Family" => new Family(),
                "ForeignCooperation" => new HR.Controls.AddEmployees.ForeignCooperation(_dbContextFactory),
                "ForeignRelatives" => new ForeignRelatives(_dbContextFactory),
                "Lang" => new Languages(),
                "Skills" => new Skills(),
                "Organ" => new OrganCollaboration(),
                "WorkInterests" => new WorkInterests(),
                "SelfAssessment" => new SelfAssessment(),
                "Other" => new HR.Controls.AddEmployees.OtherActivity(),
                "Recruitment" => new Recruitment(),
                "Sacrifice" => new Sacrifice(),
                "Supplementary" => new Supplementary(_dbContextFactory),
                "Interview" => new InterviewInfo(_dbContextFactory),
                "TripAbroad" => new TripAbroad(_dbContextFactory),
                _ => throw new ArgumentOutOfRangeException(nameof(key), key, "بخش ناشناخته")
            };

            _sectionCache[key] = section;
            return section;
        }

        private IEnumerable<IEmployeeSection> EnumerateSections()
            => DataContainerST.Children.OfType<IEmployeeSection>();

        private void LoadProfileIntoForm()
        {
            foreach (var section in EnumerateSections())
                section.LoadFrom(_profile);
        }

        // ==================== ذخیره ====================

        private async void SaveBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_isSaving) return;

            await LoadRemainingSectionsAsync();
            var sections = EnumerateSections().ToList();

            if (sections.Count == 0)
            {
                NotificationService.Warning("توجه", "هیچ بخشی از فرم بارگذاری نشده است.");
                return;
            }

            foreach (var section in sections)
            {
                if (section.Validate(out var message))
                    continue;

                NotificationService.Warning(section.SectionTitle, message);
                return;
            }

            foreach (var section in sections)
                section.SaveTo(_profile);

            if (string.IsNullOrWhiteSpace(_profile.FirstName))
            {
                NotificationService.Warning("خطا", "نام الزامی است.");
                return;
            }

            if (string.IsNullOrWhiteSpace(_profile.LastName))
            {
                NotificationService.Warning("خطا", "نام خانوادگی الزامی است.");
                return;
            }

            if (string.IsNullOrWhiteSpace(_profile.NationalCode))
            {
                NotificationService.Warning("خطا", "کد ملی الزامی است.");
                return;
            }

            _isSaving = true;
            try
            {
                var lookupDb = _dbContextFactory.CreateDbContext();
                LookupResolver lookups;
                try
                {
                    lookups = await LookupResolver.LoadAsync(lookupDb);
                }
                catch (Exception loadException)
                {
                    try
                    {
                        await lookupDb.DisposeAsync();
                    }
                    catch (Exception disposeException)
                    {
                        throw new AggregateException(
                            "LookupResolver loading failed and DbContext disposal also failed.",
                            loadException,
                            disposeException);
                    }

                    throw;
                }

                using (lookups)
                {
                    var entity = await EmployeeMapper.ToEntityAsync(_profile, lookups, _editingId);

                    // برای هر ذخیره یک DbContext تازه: اگر ذخیره شکست بخورد، گراف ناموفق
                    // در Context ردیابی‌شده نمی‌ماند و تلاش بعدی کاربر خراب نمی‌شود.
                    using var employeeService = new EmployeeService(_dbContextFactory);

                    if (await employeeService.ExistsNationalCodeAsync(entity.NationalCode, _editingId))
                    {
                        NotificationService.Warning("خطا", "کد ملی تکراری است.");
                        return;
                    }

                    if (entity.Supplement != null &&
                        await employeeService.ExistsPersonnelCodeAsync(entity.Supplement.PersonnelCode, _editingId))
                    {
                        NotificationService.Warning("خطا", "کد پرسنلی تکراری است.");
                        return;
                    }

                    var interviewSection = GetOrCreate("Interview") as HR.Controls.AddEmployees.InterviewInfo;
                    IReadOnlyList<InterviewDraft> interviewDrafts = interviewSection?.PendingDrafts
                        ?? Array.Empty<InterviewDraft>();

                    // Employee rows and interview rows share one context and one SQL transaction.
                    using var writes = new EmployeeInterviewAtomicService(_dbContextFactory);

                    if (_editingId.HasValue)
                    {
                        await writes.UpdateAsync(entity, interviewDrafts);
                        interviewSection?.ClearPendingDrafts();
                        NotificationService.Success(
                            "ویرایش موفق",
                            $"کارمند «{entity.FirstName} {entity.LastName}» با موفقیت به‌روز شد.");
                    }
                    else
                    {
                        await writes.CreateAsync(entity, interviewDrafts);
                        interviewSection?.ClearPendingDrafts();
                        NotificationService.Success(
                            "ثبت موفق",
                            $"کارمند «{entity.FirstName} {entity.LastName}» با موفقیت ذخیره شد.");

                        _profile = new EmployeeProfile();
                        LoadProfileIntoForm();
                    }

                    if (!string.IsNullOrWhiteSpace(writes.LastSelfAssessmentAuditWarning))
                    {
                        NotificationService.Warning(
                            "ثبت ارزیابی",
                            writes.LastSelfAssessmentAuditWarning);
                    }
                }
            }
            catch (Exception ex)
            {
                if (EmployeeSaveDeadlock.IsSqlDeadlock(ex))
                {
                    NotificationService.Warning("خطا در ذخیره", EmployeeSaveDeadlock.NothingSavedRetryMessage);
                }
                else
                {
                    var message = ex.Message;
                    if (ex.InnerException != null &&
                        !string.Equals(ex.InnerException.Message, ex.Message, StringComparison.Ordinal))
                    {
                        message += Environment.NewLine + ex.InnerException.Message;
                    }

                    NotificationService.Warning("خطا در ذخیره", message);
                }
            }
            finally
            {
                _isSaving = false;
            }
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            var answer = MessageBox.Show(
                "تغییرات ذخیره‌نشده از بین برود؟",
                "انصراف",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (answer != MessageBoxResult.Yes) return;

            NavigationRequested?.Invoke(new EmployeeListPage(_dbContextFactory));
        }

        private void ScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
        }
    }
}
