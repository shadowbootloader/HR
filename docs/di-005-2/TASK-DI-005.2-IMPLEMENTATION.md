# TASK-DI-005.2 — پیاده‌سازی

والد: `4a27a3d0bdf3bfeff505a83e88c8572d455cc4e1`. قبل از شروع، شاخه کاری `di-005-1/leavewindow-audit` روی `097cce4` بود و درخت پاک بود. این شاخه از `4a27a3d` ساخته شد، نه از شاخه ممیزی. هش همین commit داخل فایل نیست.

## مسیر factory

`App.OnStartup` بعد از `AppComposition.Build` در `ShowLogin` factory را می‌گیرد و به `MainWindow` می‌دهد. `App.Services` داخل صفحه یا ردیف خوانده نمی‌شود. `AppComposition.Build` عوض نشده است.

از `MainWindow` به ردیف‌هایی که پنل عملیات دارند:

| گام | چرا عوض شد |
| --- | --- |
| `DashboardPage` | جزئیات دپارتمان را از روی مسئله داشبورد می‌سازد |
| `EmployeeListPage` | ردیف‌های قالب لیست را می‌سازد. ویژگی عمومی برای Binding |
| `EmployeeListPage.xaml` | `RelativeSource` به `EmployeeListPage.DbContextFactory`. چیدمان عوض نشده |
| `DepartmentsPage` | جزئیات دپارتمان، افزودن دپارتمان، و چارت را می‌سازد |
| `DepartmentDetailPage` | ردیف کارکنان را با `DbContextFactory` می‌سازد و به فهرست دپارتمان برمی‌گردد |
| `AddDepartmentPage` | انصراف، `DepartmentsPage` تازه می‌سازد |
| `OrgChartPage` | بازگشت، `DepartmentsPage` می‌سازد. ساخت زمینه چارت همان `new PersonnelDbContext` قبلی است و جزو این وظیفه نبود |
| `AddEmployeePage` | انصراف، `EmployeeListPage` می‌سازد. ویرایش از ردیف همین factory را می‌گیرد |
| `EmployeeRowControl` | ویژگی وابسته را به `LeaveWindow` و به ویرایش کارمند می‌دهد |
| `LeaveWindow` | factory را نگه می‌دارد و برای بار، ثبت، و پایان `LeaveService` می‌سازد |

`EmployeeAssessmentCenterPage` و ردیف‌های `SelectionOnly` عوض نشده‌اند.

دکمه مرخصی در `EmployeeRowControl.xaml` خط ۹۵ هنوز کامنت است.

## LeaveService

سازنده factory زمینه نمی‌سازد و factory را نمی‌بندد. `Dispose` فقط وقتی `_ownsContext` باشد زمینه را می‌بندد. سازنده `LeaveService(PersonnelDbContext)` مانده است: زمینه تزریقی را نمی‌بندد. `new LeaveService(null)` در راه‌حل نبود.

`RegisterAsync`: دسترسی، نوع، تاریخ، بعد یک زمینه. بررسی مرخصی باز، `Add`، و یک `SaveChangesAsync` روی همان زمینه. `OpenAsync` خواندن جدا با `AsNoTracking`. `EndAsync`: دسترسی، بعد یک زمینه، یک ذخیره. متن خطاها همان است.

## پنجره

فیلد `LeaveService` که زمینه را تا `Closed` نگه می‌داشت حذف شد. `Closed` دیگر زمینه عملیاتی را نمی‌بندد. `Owner`، `ShowDialog`، `DialogResult`، `ListRefreshRequested`، و متن‌های UI مانده‌اند.

## انحراف

بستن زمینه بعد از کوئری موفق یا خطای کوئری، بدون SQL و بدون درگاه تازه، آزمون‌پذیر نیست. درگاه ساخته نشد. آزمون L5 فقط می‌رساند که `CreateDbContext` بعد از اعتبارسنجی صدا می‌شود و استثنا همان استثنای factory است. ادعای `Dispose` روی زمینه واقعی ثبت یا پایان نشده است.

`LeaveServiceFactoryLifetimeTests.L6` یک `PersonnelDbContext` با گزینه‌های `UseSqlServer` به آدرس بی‌استفاده می‌سازد تا `OnConfiguring` اتصال واقعی نسازد. کوئری نمی‌زند. این برای اثبات نبسته‌شدن زمینه تزریقی است، نه آزمون SQL.

مورد `PENDING ARCHITECT APPROVAL` باز نمانده است. گزینه ۱ اعمال شد.
