# TASK-DI-005.1 — قرارداد پیاده‌سازی

پیاده‌سازی این سند مجاز نیست تا مورد `PENDING ARCHITECT APPROVAL` پایین بسته شود. تصمیم تازه‌ای اینجا گرفته نشده است.

## رفتار که باید بماند

| مورد | خط امروز |
| --- | --- |
| متن‌های `LeaveService` | ۴۴، ۴۶، ۴۸، ۵۲، ۷۳ |
| متن «تاریخ شروع و پایان لازم است.» | `LeaveWindow.xaml.cs` ۴۷ |
| `Types` و انتخاب اول | سرویس ۱۰، پنجره ۱۷–۱۸ |
| یک `SaveChangesAsync` در ثبت، بعد از بررسی مرخصی باز | ۶۴–۶۵. بررسی باز روی همان زمینه ثبت باشد، نه زمینه دوم |
| یک `SaveChangesAsync` در پایان | ۷۸ |
| `OpenAsync` فقط خواندن `AsNoTracking` | ۸۳–۸۶ |
| `DialogResult = true` فقط بعد از موفقیت | پنجره ۵۲ و ۶۶ |
| `ShowDialog` مودال و `Owner` | `EmployeeRowControl.xaml.cs` ۱۰۴–۱۰۶ |
| دکمه مرخصی کامنت بماند | `EmployeeRowControl.xaml` ۹۵ |
| سازنده `LeaveService(PersonnelDbContext)` | ۱۵–۲۶. `LeaveFlowTests` خط ۹۱ و `EmployeeDeleteTests` خط ۸۸ |
| `new LeaveService(null)` نوشته نشود | با سازنده factory مبهم است. مثل `AuthService` |

زمینه پنجره‌ای مشترک ساخته نشود. `App.Services` خوانده نشود. `AppComposition.Build` دست نخورد. اسکیما دست نخورد.

## پروتکل عمر، وقتی factory به پنجره رسیده باشد

الگو همان `AuthService` خط ۲۸–۳۱ و ۲۵۷–۲۶۴ است.

| قاعده | قرارداد |
| --- | --- |
| سازنده تازه | `LeaveService(IDbContextFactory<PersonnelDbContext> factory)`. آرگومان تهی: `ArgumentNullException`. در سازنده `CreateDbContext` نزند |
| هر متد عمومی | اگر factory باشد: `await using` یک زمینه برای همان متد، در موفقیت و در خطا. اگر زمینه بیرونی باشد: همان زمینه، بدون `Dispose` در سرویس |
| `RegisterAsync` | بررسی دسترسی، نوع، و تاریخ قبل از ساخت زمینه بماند. بعد از ساخت، `AnyAsync` و بررسی باز و `Add` و `SaveChangesAsync` روی همان نمونه باشند |
| `OpenAsync` عمومی | زمینه خودش را فقط برای خواندن بسازد |
| `EndAsync` | زمینه خودش را فقط برای خواندن همان `LeaveId` و یک ذخیره بسازد |
| فیلد `_leaves` پنجره | حذف شود. پنجره factory را نگه دارد و برای هر بار، ثبت، و پایان یک `LeaveService` بسازد، یا یک سرویس factoryدار که زمینه نگه نمی‌دارد |
| `Closed` | زمینه فیلد را نبندد، چون فیلدی نیست. `Dispose` سرویس factoryدار زمینه نسازد و factory را نبندد |
| نبود factory در پنجره | `new LeaveService()` ممنوع. استثنای صریح، بدون ساخت `PersonnelDbContext` |

امضای پنجره، بعد از رسیدن factory:

`LeaveWindow(Guid employeeId, string fullName, IDbContextFactory<PersonnelDbContext> dbContextFactory)`

## `PENDING ARCHITECT APPROVAL` — رساندن factory

پنجره را `MainWindow` نمی‌سازد. تنها فراخوان `LeaveBtn_Click` خط ۱۰۴ است و دکمه خط ۹۵ کامنت است. ردیف لیست داخل `DataTemplate` خط ۳۹۲ ساخته می‌شود و آرگومان سازنده نمی‌گیرد. `DepartmentDetailPage` خط ۳۱۳ و `EmployeeAssessmentCenterPage` خط ۱۵۸ هم `new EmployeeRowControl` می‌زنند.

گزینه‌ها. هیچ‌کدام انتخاب نشده است:

| گزینه | معنی | فایل‌هایی که بعد از تأیید عوض می‌شوند |
| --- | --- | --- |
| ۱. زنجیره سازنده، بدون locator | `App` خط ۶۳–۶۵ به `MainWindow` خط ۲۵. از آنجا به صفحه‌هایی که ردیف یا صفحه لیست می‌سازند. قالب XAML با `RelativeSource` به ویژگی صفحه وصل شود. `App.Services` خوانده نشود | `LeaveService.cs`، `LeaveWindow.xaml.cs`، `EmployeeRowControl.xaml.cs`، `EmployeeListPage.xaml`، `EmployeeListPage.xaml.cs`، `MainWindow.xaml.cs`، `DepartmentDetailPage.xaml.cs`، `DepartmentsPage.xaml.cs`، `DashboardPage.xaml.cs`، `AddEmployeePage.xaml.cs` خط ۲۶۸، `AddDepartmentPage.xaml.cs` خط ۲۸۰، `OrgChartPage.xaml.cs` خط ۷۲، `EmployeeAssessmentCenterPage.xaml.cs` خط ۱۵۸، آزمون تازه زیر |
| ۲. فقط سرویس | factory به پنجره نمی‌رسد. UI همان `new LeaveService()` خط ۹ می‌ماند تا دکمه و زنجیره جدا تأیید شود | فقط `LeaveService.cs` و آزمون. پنجره و XAML دست نمی‌خورند. عمر فیلد پنجره حل نمی‌شود |
| ۳. خواندن factory از `MainWindow` یا `App.Services` | با قاعده «locator تازه نباشد» نمی‌خواند | در قرارداد نیست مگر معمار همین را بنویسد |

تا انتخاب معمار، فهرست فایل مجاز پیاده‌سازی بسته نیست. گزینه ۱ همان شکل DI-003 است و دکمه را از کامنت درنمی‌آورد. گزینه ۲ عمر پنجره را عوض نمی‌کند.

برگرداندن دکمه مرخصی هم `PENDING ARCHITECT APPROVAL` است. این قرارداد آن را انجام نمی‌دهد.

## آزمون

فایل تازه، اگر پیاده‌سازی مجاز شد: `HR.Tests/LeaveServiceFactoryLifetimeTests.cs`. جزئیات در برنامه آزمون. `LeaveFlowTests` سر جایش می‌ماند و بدون `HR_TEST_SQL` رد می‌شود.
