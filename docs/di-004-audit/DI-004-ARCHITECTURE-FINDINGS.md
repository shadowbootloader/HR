# DI-004 — یافته‌های معماری

معماری تأییدشده عوض نمی‌شود: مونولیت ماژولار، Clean Architecture، ریشه ترکیب در WPF، `IDbContextFactory`، زمینه کوتاه. شدت از روی مالکیت و عمر است، نه از خود `new`.

| شدت | شاهد | پیامد | پیشنهاد | وابسته به |
| --- | --- | --- | --- | --- |
| Critical | `LookupCache.cs` ۱۱۳–۱۱۴ و ۲۰۲–۲۲۷ | یک زمینه برای فرآیند، و درج همزمان بدون قفل `GetAsync` | بار خواندن و هر درج با زمینه کوتاه جدا. API عمومی `GetAsync` بماند | هیچ UI |
| High | `LeaveWindow.xaml.cs` ۹ و ۲۲، `LeaveService.cs` ۱۹ | زمینه تا بسته شدن گفتگو | هر `Open` / `Register` / `Close` زمینه خودش. پنجره factory را از سازنده بگیرد، نه از `App.Services` | زنجیره `EmployeeRow` |
| High | `EmployeeService` ۲۲۰–۲۲۸ و ۳۶۶–۳۷۳ | یک ذخیره کارمند و خودارزیابی روی یک زمینه. شکستن آن رفتار ثبت را عوض می‌کند | مرز تراکنش را در همان متد صریح کنید. سرویس‌های داخلی را تزریق کنید ولی زمینه را جدا نکنید | بعد از کش فهرست |
| Medium | code-behind با `new PersonnelDbContext` در `BasicInfo` ۶۹، `OrgChartPage` ۲۴، `DepartmentDetailPage` ۳۴۰، `AddEmployeePage` ۸۱ و ۱۹۸ | UI به EF وصل است | متد سرویس موجود، بعداً. حذف بسته EF از WPF زود است | بعد از صفحات خواندنی |
| Medium | `LoginWindow` ۲۳–۲۷ در برابر `UsersPage` که factory را از سازنده می‌گیرد | دو سبک تزریق | یکدست کردن ورود با سازنده، تصمیم معمار. این سند آن را اجرا نمی‌کند | DI-003 تمام شده |
| Low | بیشتر `using new Service()` در صفحات | عمر کوتاه و Dispose معلوم است | صفحه به صفحه مثل کاربران، نه یک حرکت سراسری | هر صفحه جدا |
| Low | `new AuthService(null)` مبهم است | امروز call site ندارد | `db: null` اگر لازم شد | هیچ |

Unit of Work سراسری وجود ندارد. هر `SaveChanges` مرز خودش است. این برای دو ذخیره کاربران عمدی است و نباید در DI-004 یکی شود.

تست‌پذیری: `PasswordHasher`، `LoginPolicy`، `AssessmentAttemptScorer`، و `EmployeeValidator` بدون EF تست می‌شوند. سرویس‌های EF یا factory جعلی می‌خواهند یا SQL. `SqlServerFixture` در این کار اجرا نشد چون می‌تواند پایگاه `Personnel` را drop کند.
