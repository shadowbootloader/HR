# UI-CURRENT-STATE-AUDIT — ارزیابی جامع وضعیت فعلی UI

- **تسک:** TASK-UI-AUDIT-001 (فقط مستندات؛ هیچ کد/XAML تغییر نکرده)
- **Baseline کد:** `a246f36e0b40e6f2ba54ddb741b2808ed51f9045` (master روی GitHub)
- **روش:** بازرسی ایستا (static) فایل‌های XAML و code-behind. در محیط اجرا `dotnet` نبود؛ **Build/اجرا/اسکرین‌شات انجام نشده** و هر ادعای رفتاری «بر اساس خواندن کد» است.
- **چارچوب:** اصل DEC-12 (حفظ قابلیت‌ها و تکمیل تدریجی): هیچ پیشنهادی از نوع حذف/مخفی/غیرفعال‌سازی در این سند وجود ندارد.
- **یادداشت baseline:** شاخهٔ `ui-h/display-honesty` (۱۱ commit، Merge نشده) و کدهای DI-001/002/003 روی master نیستند و در این ارزیابی لحاظ نشده‌اند.

## ۱. اندازهٔ سامانه
- ۸۳ فایل XAML (۱۵ Page/Window، ۶۵ Control، ۲ فایل Theme، App.xaml)؛ ۸۱ فایل code-behind در `HR/`.
- معماری UI: XAML + code-behind بدون ViewModel؛ `MainWindow` یک `Frame DataPanel` (`NavigationUIVisibility=Hidden`) دارد.

| صفحه | XAML | code-behind | نکتهٔ کلیدی |
|---|---|---|---|
| EmployeeAssessmentCenterPage | 653 | 606 | بزرگ‌ترین صفحه؛ ۹ `MessageBox`؛ هدایت به Shell/Editor |
| EmployeeListPage | 492 | 367 | صفحه‌بندی سمت کلاینت (PageSize=10)، فیلتر وضعیت |
| DepartmentDetailPage | 479 | 349 | تب‌ها، کارت‌ها، لیست پرسنل با قبلی/بعدی |
| MainWindow | 260 | 229 | Shell، سایدبار، `GetPage`/`WireNavigation` |
| AddDepartmentPage | 235 | 374 | فرم + ناوبری |
| UsersPage | 327 | 271 | فقط Admin؛ ۶ `ex.Message` |
| DepartmentsPage | 148 | 134 | کارت‌ها + چارت سازمانی |
| DashboardPage | 132 | 294 | داده واقعی + استایل Empty |
| EmployeOverview | 70 | 204 | پرونده فقط‌خواندنی + پخش‌کنندهٔ مصاحبه |
| AddEmployeePage | 89 | 275 | میزبان ۲۳ بخش lazy (`IEmployeeSection`) |
| AssessmentTestShellPage / EditorPage | 65 / 38 | 350 / 115 | اجرای آزمون / ساخت آزمون |
| OrgChartPage | 19 | 74 | WebView2 (`Controls/Chart`) |
| LeaveWindow / LoginWindow | 27 / 36 | 74 / 82 | مودال |

## ۲. الگوی لایه‌بندی و وابستگی
- هر Page سرویس‌های HR.Core را مستقیم `new` می‌کند (مثلاً `EmployeeListPage`, `DepartmentDetailPage` ×۴, `AddEmployeePage` ×۴, `UsersPage` ×۶ `AuthService`). `OrgChartPage` مستقیم `new PersonnelDbContext()` دارد (۲ مورد). این بحث DI است و در این تسک تغییر داده نمی‌شود، فقط ثبت شده.
- ۱۴ فایل UI شامل `new …Service()/new PersonnelDbContext` هستند (شمارش grep).

## ۳. وضعیت هر ناحیه (واقعاً کار می‌کند / ناقص)
**سایدبار (`MainWindow.xaml:111-185`, `SideMenu_Click`)**
- فعال: Dashboard، آزمون‌ها، کارکنان، دپارتمان‌ها، چارت سازمانی، کاربران (فقط Admin: `UsersBtn.Visibility` در ctor).
- ناقص: `RecommendedBtn`, `CareerBtn`, `ReportsBtn` و `SettingsMenu_Click` فقط `NotificationService.Info("به‌زودی"…)` نشان می‌دهند. (طبق DEC-12 حفظ می‌شوند؛ پیام فعلی «هنوز پیاده‌سازی نشده» قابل‌قبول و صادقانه است.)
- ناقص: `ProfileMenu_Click` فقط نام/نقش را در Toast نشان می‌دهد؛ صفحهٔ پروفایل وجود ندارد.
- نوار جستجو در هدر `Visibility="Collapsed"` است (`MainWindow.xaml:87`) و زنگ اعلان کامنت شده (خط ۹۳) — قابلیت‌های نیمه‌تمام قدیمی که باید در Backlog ثبت شوند.
- کارت پایین سایدبار «Keep growing. Keep learning.» انگلیسی است (خط ۲۴۳) در UI فارسی/RTL.

**Dashboard (`DashboardPage`)** — نقطهٔ قوت: داده واقعی، ۹ حالت Empty (`DepartmentEmpty, StatusEmpty, TrendEmpty, GenderEmpty, AgeEmpty, NewEmpty, LeaveEmpty, AttemptEmpty, IssueEmpty`) با استایل مشترک `Empty`. آیتم‌های «ایرادها» قابل‌کلیک‌اند و به `EmployeOverview` / `DepartmentDetailPage` می‌روند (`OpenIssue`, خطوط ۱۸۴-۱۹۴). دکمه‌ها در code-behind ساخته می‌شوند با رنگ hard-code (`#1E293B`).

**فهرست کارکنان (`EmployeeListPage`)** — جستجو (`SearchBox_TextChanged`)، فیلتر وضعیت با **متن فارسی ComboBoxItem** (`StatusFilterCombo_SelectionChanged`: مقایسه با `Content.ToString()` و پیش‌فرض "همه")، صفحه‌بندی ثابت با دکمه‌های `PageButton_Click` (۴ دکمهٔ ثابت + قبلی/بعدی). هندلر خالی `SummaryCardControl_Loaded` (خط ۳۳۶). ستون «بهره‌وری» در baseline هنوز با همین نام است (اصلاح در UI-H ، Merge نشده).

**پرونده کارمند (`EmployeOverview`)** — فقط خواندنی؛ **هیچ `AuthSession`/نقش** در کد نیست. پخش‌کنندهٔ مصاحبه ابتدایی (`MediaElement` + «پخش/توقف»، خطوط ۴۰-۴۳، بدون نوار پیشرفت/حجم).

**ثبت/ویرایش کارمند (`AddEmployeePage` + `Controls/AddEmployees/*`)** — ۲۳ بخش در یک ستون، ۱۸ بخش lazy. `InterviewInfo.LoadFrom/SaveTo` بدنهٔ خالی دارند (`InterviewInfo.xaml.cs:19,21`) → بخش مصاحبه در فرم ذخیره/بازیابی نمی‌کند (ناقص، حفظ شود). هندلرهای `SizeChanged` خالی در `TrainingCourse`, `EducationInfo`, `JobHistory`. ۱۷ فایل بخش‌ها هر کدام یک `MessageBox.Show`.

**دپارتمان‌ها** — `DepartmentsPage`، `DepartmentDetailPage` (تب‌ها: `DeptTabs_SelectionChanged`)، `AddDepartmentPage` (ساخت/ویرایش با `AddDepartmentPage(id)`)، حذف با تأیید. `Department.Performance` ثابت ۰ (`DepartmentsPage.xaml.cs:67`)؛ در baseline هنوز عدد نمایش داده می‌شود. ستون «بهره‌وری» در تب پرسنل (`DepartmentDetailPage.xaml:371`).

**مرکز ارزیابی (`EmployeeAssessmentCenterPage`)** — کامل‌ترین صفحه ولی با کم‌ترین یکدستی: ۹ `MessageBox`، `ProfileHeroControl_NextMedalClick` خالی (خط ۵۹۲)، `OutlierCount/LockedCount` ثابت ۰ (خطوط ۳۳۹-۳۴۰)، `RecTitle/RecDesc` هرگز مقدار نمی‌گیرند، ComboBoxهای `SourceComboBox`/`TimeRangeCombo` بدون handler.

**کاربران (`UsersPage`)** — فقط Admin در منو؛ تک‌نقشی؛ ایجاد کاربر بدون اتصال به کارمند (`CreateUserAsync(...,null)`).

## ۴. ناوبری
جزئیات کامل در `UI-NAVIGATION-MAP.md`. نکات کلیدی: ناوبری دو نقطهٔ ویرایش دارد (`OnChildNavigation` برای عنوان و `WireNavigation` برای اتصال رویداد)؛ `EmployeeRowControl.NavigationRequested` یک رویداد **static** است؛ Shell آزمون و Editor مستقیم از `NavigationService.Navigate` استفاده می‌کنند و عنوان هدر را تغییر نمی‌دهند.

## ۵. سازگاری بصری
- **رنگ:** ~۱۲۵۰ مقدار hard-code `#RRGGBB`. پرتکرارترین: `#1E293B`(79) `#22D3EE`(76) `#94A3B8`(61) `#64748B`(60) `#0F172A`(55) `#00E5D4`(43+24 با alpha). هویت بصری تیره/نئون ثابت و قابل‌شناسایی است (حفظ شود). `Themes/DarkTheme.xaml` (۶۰ خط) در `App.xaml` Merge نشده؛ `EmployeeStyles.xaml` فقط ۱۲ کلید دارد.
- **تایپوگرافی:** FontSize در ۱۵ مقدار مختلف پراکنده (۱۰ تا ۳۵؛ بیشترین: 14×106، 16×91، 18×75، 12×46، 13×44)؛ مقادیر ۱۰/۱۰٫۵/۱۱ برای متن ثانویه روی پس‌زمینهٔ تیره از نظر خوانایی مرزی است. فونت «B Nazanin» (pack Fonts) در بسیاری از المان‌ها دستی تنظیم شده.
- **کنترل‌ها:** دکمه‌های code-behind (Dashboard، صفحه‌بندی لیست پرسنل در DepartmentDetail `Padding="10,4"`) با استایل Material متفاوت‌اند.
- **اسپیسینگ:** Margin/Padding عددی مستقیم؛ `PageTitleTextBlock` تنها استایل مشترک عنوان است (`App.xaml`).

## ۶. حالت‌های Loading / Empty / Error / Success
| حالت | وضعیت |
|---|---|
| Empty | قوی فقط در Dashboard و تا حدی `DepartmentCardControl`, `SkillItem`, `ProfileCompletenessCard`, `OveralPerformance`, `DepartmentDetailPage`. بقیهٔ صفحات (لیست کارکنان، کاربران، مرکز ارزیابی) حالت «بدون نتیجه» مشخص ندارند (grep کلیدواژه‌های Empty/NoData). |
| Loading | تقریباً وجود ندارد: فقط `CircularProgressBar`, `NeonNotification` و موارد معدود؛ صفحات `async` هستند ولی نشانگر بارگذاری ندارند (۱۱ صفحه async). |
| Error | ترکیب ناهمگون: `NotificationService` (Toast) در MainWindow/AddEmployee/AddDepartment/DepartmentDetail؛ `MessageBox` در ۳۸ نقطه؛ `ex.Message` فنی خام در ۱۸ نقطهٔ Pages (UsersPage ۶، AddEmployee ۳، AssessmentCenter ۳ …). |
| Success | `NotificationService` در بخشی از فرم‌ها؛ در بقیه سکوت یا MessageBox. |

## ۷. دسترس‌پذیری و کیبورد
فقط ۷+۱+۱ استفادهٔ `AutomationProperties/KeyBinding/TabIndex/AccessKey/IsTabStop` در کل XAML (`BasicInfo.xaml` ۷، `UsersPage.xaml` ۱، `DepartmentDetailPage.xaml` ۱). Enter/Esc در فرم‌ها و LoginWindow به‌صورت صریح تعریف نشده (نیازمند تست دستی).

## ۸. نقش‌ها و دسترسی در UI
بررسی `AuthSession.Current?.CanManagePeople` در: EmployeeListPage:73، EmployeeAssessmentCenterPage:45/583، AddEmployeePage:52، AddDepartmentPage:33، DepartmentsPage:27، DepartmentDetailPage:40، EmployeeRowControl:71. صفحات فقط‌خواندنی (`EmployeOverview`, `DashboardPage`, `OrgChartPage`) بررسی نقش ندارند؛ تصمیم دسترسی خواندن با معمار است (بیرون از دامنهٔ UI).

## ۹. قابلیت‌هایی که حتماً باید حفظ شوند (DEC-12)
زیرساخت RTL/فارسی؛ Dashboard با Empty؛ `ProfileCompletenessCard/Insights/OverviewFacts`؛ بارگذاری lazy بخش‌های فرم (`IEmployeeSection`)؛ `DeptRisksCard`؛ `NotificationService`؛ خانوادهٔ کارت‌های تیره؛ ۴ آیتم «به‌زودی» سایدبار؛ ComboBoxهای بدون handler؛ کارت‌های Contracts/Evaluations؛ لینک‌های «مشاهده …»؛ نوار جستجو و زنگ (کامنت/Collapsed فعلی)؛ پخش‌کنندهٔ مصاحبه؛ مدال/XP/هندلر خالی NextMedal.

## ۱۰. محدودیت‌های این ارزیابی
Build/اجرا انجام نشد؛ اسکرین‌شات وجود ندارد؛ ادعاهای مربوط به رفتار زمان اجرا (Stale بودن cache صفحه، layout ستون‌های کوتاه‌شده، کیبورد) نیازمند تأیید روی ویندوز است و در رجیستر با «نیاز به تأیید دستی» علامت خورده.
