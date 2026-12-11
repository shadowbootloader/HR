# UI-NAVIGATION-MAP — نقشهٔ ناوبری

Baseline: `a246f36`. روش: بازرسی ایستا. هیچ کدی تغییر نکرده.

## ۱. مکانیزم
- `MainWindow.DataPanel` (Frame، `NavigationUIVisibility=Hidden`) میزبان همهٔ صفحات.
- صفحات سطح اول: `GetPage(factory,key)` (cache در `_pages`: dashboard، assessment، employees، departments، users، orgchart) → **با بازگشت به منو همان نمونه (state قبلی) نمایش داده می‌شود**.
- صفحات فرزند: رویداد `NavigationRequested(Page)` ← `MainWindow.WireNavigation` (switch روی نوع) ← `OnChildNavigation` (switch عنوان) ← `Navigate(page,title)` که `PageName.Text` را ست و `DataPanel.Navigate` می‌زند.
- دکمهٔ بازگشت هدر: `BackBtn_Click` → `DataPanel.GoBack()` یا `ShowDashboard()`.
- عنوان هدر فقط در `Navigate()`/`ShowDashboard()` ست می‌شود.

## ۲. نمودار

```mermaid
flowchart TD
  Login[LoginWindow] -->|SignIn| Main[MainWindow]
  Main --> Dash[DashboardPage]
  Main --> AC[EmployeeAssessmentCenterPage]
  Main --> EL[EmployeeListPage]
  Main --> Dep[DepartmentsPage]
  Main --> Org[OrgChartPage]
  Main --> Users[UsersPage - Admin]
  Main -.->|پیام به‌زودی| Soon[Recommended / Career / Reports / Settings]
  Main -.->|Toast| Prof[ProfileMenu]
  Dash -->|OpenIssue: EmployeeId| EO[EmployeOverview]
  Dash -->|OpenIssue: DepartmentId| DD[DepartmentDetailPage]
  EL -->|BtnAddEmployee| AE[AddEmployeePage]
  EL -->|EmployeeRowControl: مشاهده| EO
  EL -->|EmployeeRowControl: ویرایش| AE
  EL -->|EmployeeRowControl: مرخصی| LW[LeaveWindow modal]
  AE -->|ذخیره| EL2[EmployeeListPage جدید]
  Dep -->|کارت| DD
  Dep -->|افزودن| AD[AddDepartmentPage]
  Dep -->|چارت| Org
  DD -->|ویرایش| AD
  DD -->|حذف موفق| Dep2[DepartmentsPage جدید]
  DD -->|ردیف پرسنل| EO
  DD -->|ردیف پرسنل ویرایش| AE
  AD -->|ذخیره| Dep3[DepartmentsPage جدید]
  Org -->|Back_Click| Dep4[DepartmentsPage جدید]
  AC -->|شروع/اختصاص آزمون| Shell[AssessmentTestShellPage]
  AC -->|BtnNewTest| Ed[AssessmentEditorPage]
  Shell -->|پایان| GoBack1[GoBack]
  Ed -->|Save| GoBack2[GoBack]
```

## ۳. جدول مسیرها (مرجع کد)
| از | به | محرک | مرجع |
|---|---|---|---|
| منو | ۶ صفحهٔ اصلی | `SideMenu_Click` | MainWindow.xaml.cs:166-217 |
| Dashboard | EmployeOverview / DepartmentDetailPage | `OpenIssue` | DashboardPage.xaml.cs:184-194 |
| Dashboard (wiring) | `Navigate(page,"جزئیات")` | lambda در `ShowDashboard` (عنوان ثابت «جزئیات») | MainWindow.xaml.cs:112-117 |
| EmployeeList | AddEmployeePage | `BtnAddEmployee_Click` | EmployeeListPage.xaml.cs:338 |
| EmployeeRowControl | EmployeOverview / AddEmployeePage(id) / LeaveWindow | رویداد **static** | EmployeeRowControl.xaml.cs:27,98,104,112 |
| AddEmployee | EmployeeListPage (نمونهٔ جدید) | ذخیره | AddEmployeePage.xaml.cs:268 |
| Departments | Detail / Add / OrgChart | کارت/دکمه | DepartmentsPage.xaml.cs:107,111,114 |
| DepartmentDetail | AddDepartment(id) / Departments / EmployeOverview | ویرایش/حذف/ردیف | DepartmentDetailPage.xaml.cs:214,239,299 |
| AddDepartment | DepartmentsPage جدید | ذخیره | AddDepartmentPage.xaml.cs:280 |
| OrgChart | DepartmentsPage جدید | `Back_Click` | OrgChartPage.xaml.cs:72 |
| AssessmentCenter | Shell | `NavigationService.Navigate(shell)` | EmployeeAssessmentCenterPage.xaml.cs:396 |
| AssessmentCenter | Editor | `BtnNewTest_Click` | …:589 |
| Shell / Editor | بازگشت | `NavigationService.GoBack()` | Shell:129؛ Editor:106 |

## ۴. مشاهدات ناوبری (برای رجیستر)
1. **ناوبری دو نقطهٔ ویرایش:** افزودن صفحه نیازمند تغییر `WireNavigation` و `OnChildNavigation` است؛ `AssessmentTestShellPage`, `AssessmentEditorPage`, `UsersPage`, `LeaveWindow` در هیچ‌کدام نیستند.
2. **عنوان هدر نادرست/ثابت:** Dashboard همیشه «جزئیات» ست می‌کند؛ Shell/Editor عنوان نمی‌گیرند؛ با GoBack عنوان هدر بازگردانده نمی‌شود (`BackBtn_Click` عنوان را ست نمی‌کند).
3. **منوی فعال ناهماهنگ:** `_activeSideMenu` فقط در `SideMenu_Click` تغییر می‌کند؛ ناوبری فرزند یا Back آیتم فعال سایدبار را به‌روز نمی‌کند. (نیاز به تأیید دستی)
4. **ایجاد نمونهٔ جدید به‌جای بازگشت:** پس از ذخیره/حذف/Back چارت، `new EmployeeListPage()/DepartmentsPage()` ساخته می‌شود؛ بنابراین back-stack رشد می‌کند و نمونهٔ cache شده با نمونهٔ جدید یکی نیست (خطر داده کهنه یا دوگانگی state).
5. **Cache صفحات:** `GetPage` نمونه‌ها را نگه می‌دارد؛ تا وقتی `RefreshAsync` (فقط EmployeeListPage) صدا زده نشود داده کهنه می‌ماند. (نیاز به تأیید دستی)
6. **رویداد static:** `EmployeeRowControl.NavigationRequested` static است؛ صفحاتی که در `Loaded` -=/+= می‌کنند (EmployeeListPage:82-90، DepartmentDetailPage:294-295) باید برای جلوگیری از اتصال دوگانه/نشت مراقب باشند.
7. **Back در Page بدون NavigationService:** `DepartmentDetailPage.Back_Click` در نبود `CanGoBack` هیچ کاری نمی‌کند.
8. **بن‌بست‌ها (dead-ends) فعلی:** آیتم‌های «به‌زودی»؛ `ProfileMenu`؛ `SettingsMenu` (Toast صادقانه، حفظ).
9. **LeaveWindow مودال** و بدون Owner صریح در این بازرسی بررسی نشد (نیاز به تأیید).
10. **Login → Main:** با `LogoutRequested` در App.xaml.cs چرخه (خارج از دامنهٔ صفحات).
