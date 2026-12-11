# TEST-RESULTS

## ۱. Build — **انجام نشد**
`dotnet` در این محیط Linux نیست؛ `net10.0-windows` (WPF) اینجا Build نمی‌شود. هدف «صفر Warning و صفر Error» **تأیید نشده**.
ریسک‌های کامپایل که ایستا بررسی شد: همهٔ `using`های لازم افزوده شد (`HR.Data`، `Microsoft.EntityFrameworkCore`، در App `…DependencyInjection` برای `GetRequiredService`)؛ در `HR.Data` فقط `PersonnelDbContext`/`PersonnelConnection` است (تداخل نامی ندارد)؛ `using` بی‌استفادهٔ جدید یا `InvalidOperationException` بی‌مصرف نیست؛ `Nullable` فعال و پارامتر غیرتهی با `?? throw`؛ هیچ مرجع دیگری به ctorهای بدون‌پارامتر نمانده (grep).

## ۲. تست خودکار — **اجرا نشد**
دلیل مشابه (نبود `dotnet`). `HR_TEST_SQL` تنظیم نشد؛ هیچ تست SQL/Fixture/Migration اجرا نشد. پروژهٔ `HR.Tests` (`net10.0`) فقط به HR.Core ارجاع دارد، بنابراین هیچ تست موجودی LoginWindow/MainWindow/UsersPage را پوشش نمی‌دهد و به این تغییر حساس نیست؛ تست‌های مرتبط با Auth/Composition (`AuthTests`، `AuthServiceFactoryLifetimeTests`، `AppCompositionFactoryTests`) تغییر نکرده‌اند. هیچ تست جدیدی اضافه نشد (نیاز واقعی نبود؛ و بدون Build امکان تأیید تست جدید نبود).

## ۳. بررسی‌های ایستای واقعاً انجام‌شده
| بررسی (طبق Task) | نتیجه |
|---|---|
| تزریق Factory به LoginWindow | `App.ShowLogin` → `new LoginWindow(dbContextFactory)` → `new AuthService(dbContextFactory)` |
| تزریق Factory به MainWindow | `new MainWindow(dbContextFactory)` → فیلد `_dbContextFactory` |
| عدم استفاده از `App.Services`/`GetRequiredService`/`Application.Current` در LoginWindow، MainWindow، UsersPage | grep: ۰ مورد |
| عدم `new AuthService()` بدون Factory در این سه فایل (و کل `HR/`) | grep: ۰ مورد؛ ۷ مورد با Factory (۱ Login + ۶ Users) |
| عدم `new PersonnelDbContext` در App، LoginWindow، MainWindow، UsersPage | grep: ۰ مورد |
| callerهای ctor | فقط `App.xaml.cs:64,72` و `MainWindow.xaml.cs` (UsersPage) |
| `SaveChanges_Click` | بدنه بدون تغییر؛ یک `using var auth`؛ `UpdateDisplayNameAsync` سپس `AssignRolesAsync` |
| Dispose | `AuthService.Dispose()` در Factory mode بی‌اثر است (`_ownsContext=false`)؛ هر `RunAsync` با `await using` Context خودش را آزاد می‌کند؛ Factory فقط در `App.OnExit` Dispose می‌شود |
| Logout/ورود مجدد | `main.Closed` → `ShowLogin()` → همان Factory Singleton؛ `AuthSession` دست‌نخورده |

### تحلیل رفتار SaveChanges_Click در Factory mode (مرجع: `HR.Core/Services/Auth/AuthService.cs`)
- `UpdateDisplayNameAsync` کاربر را خودش می‌خواند و `SaveChangesAsync` می‌زند؛ `AssignRolesAsync` هم کاربر (با `Include(Roles)`) را از نو می‌خواند و ذخیره می‌کند. هیچ‌کدام به Context یا ردیابی عملیات قبلی وابسته نیست، پس توالی و نتیجه در Factory mode معادل است.
- در حالت خطا: اگر عملیات اول موفق و دوم ناموفق باشد، نام ذخیره می‌ماند — همان رفتار قبلی (در حالت قدیمی هم عملیات اول خودش Save می‌کرد؛ تراکنش مشترکی نبود).
- `ListUsersAsync` لیست مادی‌شده با `Include` برمی‌گرداند؛ `UserRow.From` پس از Dispose Context فقط داده‌های بارگذاری‌شده را می‌خواند.

## ۴. تست دستی — **انجام نشد**
سناریوهای لازم روی Windows و **پایگاه داده/محیط آزمون جدا** (نه دادهٔ واقعی): ورود موفق؛ رمز اشتباه؛ حساب غیرفعال؛ قفل؛ ساخت مدیر اولیه روی پایگاه بدون کاربر؛ خروج و ورود مجدد؛ UsersPage: فهرست، جستجو، ایجاد، ویرایش نمایش‌نام و نقش با «ذخیره»، بازنشانی رمز، فعال/غیرفعال، حذف؛ پیام‌های خطا (حذف خود، آخرین مدیر فعال).
