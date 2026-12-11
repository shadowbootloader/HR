# TASK-DI-005.1 — تحلیل عمر LeaveWindow

خوانده شده روی `4a27a3d0bdf3bfeff505a83e88c8572d455cc4e1`. کد عوض نشده است.

## چه چیزی در پنجره است

`LeaveWindow.xaml` فقط کنترل است. سرویس و `PersonnelDbContext` در XAML نیست.

`LeaveWindow.xaml.cs` یک سرویس می‌سازد و تا بسته شدن پنجره نگه می‌دارد:

| چیز | خط | عمر |
| --- | --- | --- |
| `LeaveService _leaves = new()` | ۹ | از ساخته شدن پنجره تا `Closed` |
| `PersonnelDbContext` داخل همان سرویس | `LeaveService.cs` ۱۹ | همان عمر. سازنده بی‌آرگومان زمینه را می‌سازد و `_ownsContext` را درست می‌کند |
| `Dispose` | `LeaveWindow.xaml.cs` ۲۲ و `LeaveService.cs` ۸۹–۹۲ | فقط هنگام `Closed`. اگر عملیات وسط `await` باشد، زمینه هنوز مال همان فیلد است |
| `LeaveService.Types` | `LeaveService.cs` ۱۰ و پنجره ۱۷ | آرایه ایستا. زمینه ندارد |

عملیات‌ها همه روی همان نمونه هستند:

| عمل | خط پنجره | خط سرویس | زمینه |
| --- | --- | --- | --- |
| بار اولیه | ۲۱ و ۲۵–۳۷ | `OpenAsync` ۸۱–۸۶ | همان فیلد. `AsNoTracking` |
| ثبت | ۴۰–۵۷ | `RegisterAsync` ۴۰–۶۶ | همان فیلد. یک `AnyAsync`، یک `OpenAsync`، یک `Add`، یک `SaveChangesAsync` |
| پایان | ۶۰–۷۱ | `EndAsync` ۶۹–۷۸ | همان فیلد. موجودیت را دوباره با `LeaveId` می‌خواند، یک `SaveChangesAsync` |

تراکنش، `BeginTransaction`، یا سرویس دوم در این فایل‌ها نیست. `LookupCache` صدا زده نمی‌شود. نوع مرخصی از پایگاه نمی‌آید. در راه‌حل `UseLazyLoadingProxies` نیست.

## فراخوان پنجره

تنها سازنده در تولید: `EmployeeRowControl.LeaveBtn_Click` خط ۱۰۱–۱۰۶.

| واقعیت | خط |
| --- | --- |
| آرگومان‌ها | `Employee.Id` و `Employee.FullName`. factory نیست |
| مالک | `Owner = Window.GetWindow(this)` |
| نمایش | `ShowDialog()` مودال. `true` یعنی `ListRefreshRequested` |
| دکمه | در `EmployeeRowControl.xaml` خط ۹۵ کامنت است. از UI امروز به این هندلر نمی‌رسد |

ردیف در سه جا ساخته می‌شود و دکمه در همان کنترل است:

| محل | خط | نحوه ساخت |
| --- | --- | --- |
| `EmployeeListPage.xaml` | ۳۹۲ | `DataTemplate`. سازنده بی‌آرگومان |
| `DepartmentDetailPage.xaml.cs` | ۳۱۳ | `new EmployeeRowControl { DataContext = item }` |
| `EmployeeAssessmentCenterPage.xaml.cs` | ۱۵۸ | `new` با `SelectionOnly = true`. پنل عملیات مخفی است (`EmployeeRowControl.xaml.cs` ۶۰–۶۵) |

`MainWindow` خط ۲۵ factory را دارد و خط ۶۵ از `App` می‌گیرد. `EmployeeListPage` خط ۱۹۰، `DepartmentsPage` خط ۱۹۸، `DashboardPage` خط ۱۱۸، و `EmployeeAssessmentCenterPage` خط ۱۸۴ بدون factory ساخته می‌شوند.

## زمینه مشترک لازم است؟

نه، از این نظر که ذخیره کارمند لازم است.

`EmployeeService` یک زمینه را برای یک `SaveChanges` روی گراف کارمند نگه می‌دارد. مرخصی این شکل را ندارد. `OpenAsync` ردیف را ردیابی نمی‌کند (۸۳). پایان، موجودیت تازه‌ای با شناسه می‌خواند (۷۲). ثبت، شیء جدید می‌سازد (۵۴–۶۵). بین بار و پایان فقط `Guid` در `_openId` (پنجره ۱۰ و ۲۸) رد می‌شود، نه موجودیت.

داخل یک `RegisterAsync`، بررسی مرخصی باز و `Add` باید روی همان زمینه بمانند تا تعداد `SaveChanges` و ترتیب همان بماند. این یک عملیات است، نه عمر پنجره.

اگر `SaveChanges` خطا بدهد، زمینه فیلد امروز موجودیت `Added` را نگه می‌دارد. زمینه کوتاه، مثل `AuthService.RunAsync` خط ۲۵۹–۲۶۲، آن را در `finally` می‌بندد. این نتیجه قاعده عمر محدود است، نه ذخیره دوم.

## ریسک

| ریسک | شواهد | اگر زمینه هر عملیات جدا شود |
| --- | --- | --- |
| موجودیت بارگذاری‌شده در زمینه دیگر ذخیره شود | بار `AsNoTracking` است و پایان دوباره می‌خواند | در مسیر موفق پیش نمی‌آید |
| ترتیب ذخیره | ثبت: بررسی، سپس یک `SaveChanges`. پایان: یک `SaveChanges` | باید همان بماند |
| متن خطا و `DialogResult` | پنجره ۴۶–۵۲ و ۶۲–۶۶. سرویس ۴۴، ۴۶، ۴۸، ۵۲، ۷۳ | نباید عوض شود |
| دو کلیک هم‌زمان | هر دو `async void` روی یک زمینه | قفل جدیدی در قرارداد نیست |
| دکمه مخفی | XAML خط ۹۵ | این وظیفه آن را برنمی‌گرداند |
| آزمون SQL | `LeaveFlowTests` خط ۹۱ همان `db` را به `LeaveService`، `EmployeeService` و `DashboardService` می‌دهد | سازنده زمینه‌دار باید بماند |
