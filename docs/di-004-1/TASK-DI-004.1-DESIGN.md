# TASK-DI-004.1 — قرارداد اجرای LookupCache

طراحی فقط. جهت «اولین برش DI = `LookupCache`» تأیید شده است. پیاده‌سازی مجاز نیست. کد خوانده‌شده همان baseline `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` است؛ commitهای `78c092f` و `3dd244c` فقط سند هستند.

تصمیم‌های قطعی معمار در `TASK-DI-004.2-DESIGN-ADDENDUM.md` است. بندهایی که پایین «جایگزین شد» دارند دیگر باز نیستند. تنها مورد باز همان تعارض لیست در افزوده است و اینجا انتخاب نشده است.

## API که باید بماند

| عضو | خط | قاعده |
| --- | --- | --- |
| `GetAsync()` | `LookupCache.cs` ۷۹ | ایستا، بدون آرگومان، همان `Task<LookupCache>` |
| `this[string]` | ۱۸۷–۱۹۰ | کلید نام نوع، `OrdinalIgnoreCase` (خط ۷۴). نبودن کلید: آرایه خالی، نه خطا |
| `Get<TEntity>()` | ۱۸۴–۱۸۵ | همان لیست، یا آرایه خالی |
| `ResolveAsync` | ۲۰۲ | امضا و متن خطاهای ۲۰۸ و ۲۱۴–۲۱۵ و ۲۲۳ |
| `ResolveOrCreateAsync` | ۱۹۴–۱۹۵ | `createIfMissing` فقط از `IsUserCatalog` |
| `ReloadAsync` | ۹۷ | بماند، حتی بدون فراخوان در تولید |
| `Dispose` | ۲۳۳–۲۳۸ | دوبار صدا زدن بی‌اثر بماند (`_disposed`) |
| `LookupItem` | ۱۳ | `Id` از نوع `short` بماند. `AbilityId` در `Employee.cs` ۷۲ از نوع `int` است و خط ۱۶۳ و ۱۷۸ `Convert.ToInt16` می‌کنند. نوع برنگردد |

`LookupBinder`، سازنده کنترل‌ها، و امضای mapperها در این قرارداد عوض نمی‌شوند.

## داده حافظه که باید بماند

کشف جدول: `Title` از نوع `string` و کلید `{نام}Id` از نوع `byte`/`short`/`int` (۱۳۳–۱۵۲). بار: `AsNoTracking` (۱۵۹)، حذف عنوان خالی (۱۶۵)، مرتب‌سازی با `Id` (۱۶۶). درج موفق به همان `List` اضافه می‌شود و دوباره مرتب نمی‌شود (۲۲۵–۲۲۶). ایندکسر همان نمونه لیست را برمی‌گرداند، نه کپی (۱۸۷–۱۸۹).

درج خودکار فقط `Ability` و `Software` (۲۳۰–۲۳۱)، و فقط اگر `createIfMissing` هم درست باشد (۲۱۳). دپارتمان و بقیه فهرست‌ها ساخته نمی‌شوند (توضیح ۱۹۹–۲۰۱). عنوان خالی یا `—` خطا می‌دهد (۲۰۷–۲۰۸). مقایسه عنوان: `OrdinalIgnoreCase` (۲۱۰).

## فراخوان‌ها

`LookupCache.ReloadAsync` در تولید صدا زده نمی‌شود. `ReloadAsync` در `UsersPage` و `OrgChartPage` متد دیگری است.

| فایل | خط | استفاده |
| --- | --- | --- |
| `HR/Services/LookupBinder.cs` | ۶۷، ۱۰۱، ۱۳۵، ۱۶۳ | `GetAsync` و ایندکسر |
| `HR/Controls/AddEmployees/Supplementary.xaml.cs` | ۴۴ | `GetAsync` |
| `HR/Controls/AddEmployees/Sacrifice.xaml.cs` | ۳۱ | `GetAsync` |
| `HR/Controls/AddEmployees/BankAccounts.xaml.cs` | ۳۹ | `GetAsync` |
| `HR/Controls/AddEmployees/Criminal.xaml.cs` | ۳۰ | `GetAsync` |
| `HR/Controls/AddEmployees/ForeignCooperation.xaml.cs` | ۴۶ | `GetAsync` |
| `HR/Controls/AddEmployees/JobHistory.xaml.cs` | ۳۶ | `GetAsync` با `nameof(EmploymentEndReason)` |
| `HR/Controls/AddEmployees/Languages.xaml.cs` | ۳۹ | `GetAsync` |
| `HR/Controls/AddEmployees/OrganCollaboration.xaml.cs` | ۳۰ | `GetAsync` |
| `HR/Controls/AddEmployees/Recruitment.xaml.cs` | ۳۳ | `GetAsync` |
| `HR/Services/Data/LookupService.cs` | ۱۴۷ | `GetCachedAsync` → `GetAsync`. فراخوان دیگری برای `GetCachedAsync` نیست |
| `HR.Core/Services/Data/LookupResolver.cs` | ۱۶، ۳۰ | نمونه را نگه می‌دارد |
| `LookupResolver.cs` | ۳۶، ۴۸ | `ResolveOrCreateAsync` |
| `LookupResolver.cs` | ۴۵ | `ResolveAsync(..., createIfMissing: false)` |
| `HR/Services/Data/Mapping/AbilityChildMapper.cs` | ۲۲ | `IdFromUserCatalogAsync<Ability>` |
| `HR/Services/Data/SoftwareChildMapper.cs` | ۲۰ | `IdFromUserCatalogAsync<Software>` |
| `LookupResolver.Dispose` | ۹۶–۱۰۱ | کش را نمی‌بندد؛ فقط `_geo` و `_db` خودش |

آزمونی برای `LookupCache` در `HR.Tests` نیست.

## عمر `PersonnelDbContext` امروز

| عمل | خط | عمر |
| --- | --- | --- |
| بار اول | ۱۱۳–۱۱۴، نگهداری در ۷۲، انتشار در ۸۷ | یک زمینه تا `Reload` یا `Dispose` |
| خواندن | ۲۰۴–۲۱۱ | زمینه تازه نیست |
| درج | ۱۷۰–۱۷۶ روی همان `_db` (۲۱۹) | بعد از `SaveChanges` بسته نمی‌شود |
| `Reload` | ۱۰۲–۱۰۳ و ۲۳۷ | همان زمینه بسته و `_current` تهی می‌شود. بار دوباره نمی‌شود |
| خطای بار | ۱۱۳ بدون `finally` | زمینه رها می‌شود. خط ۸۷ اجرا نمی‌شود پس `_current` تهی می‌ماند و درِ ۶۴ در `finally` ۹۱–۹۴ آزاد می‌شود |
| خطای درج | ۱۷۶ | افزودن به لیست بعد از `await` است (۲۲۱–۲۲۶) پس لیست عوض نمی‌شود. زمینه و ردیف ردیابی‌شده می‌مانند |
| خواندن هم‌زمان با `Reload` | ۸۱ بیرون از قفل | می‌تواند نمونه‌ای را بدهد که خط ۱۰۲ در حال `Dispose` آن است |

`ResolveAsync` زیر `_gate` نیست (۲۰۲ در برابر ۸۳–۸۸).

## عمر زمینه — جایگزین شد

جزئیات در افزوده DI-004.2. خلاصه قطعی: بار و درج از درگاه داخلی می‌گذرند و زمینه را نگه نمی‌دارند. `Dispose` جلسه در موفقیت و در خطا اجرا می‌شود. `Reload` نمونه قبلی را منقضی می‌کند. `new PersonnelDbContext()` (خط ۱۱۳) ممنوع است.

## هم‌زمانی — بخشی جایگزین شد

`_gate` همان `SemaphoreSlim(1, 1)` خط ۶۴ است و بار، انتشار، `Reload`، و درج را ردیف می‌کند. جلوگیری از درج تکراری داخل یک فرآیند قطعی است.

`PENDING ARCHITECT APPROVAL` (باز، در افزوده): قفل کردن فقط `GetAsync` خواندن `List` را در `LookupBinder` و `LookupResolver` پوشش نمی‌دهد، و حفظ هویت همان `List` خط ۱۸۷–۱۹۰ با ایمنی هم‌زمانی نمی‌خواند. پیاده‌سازی حق ندارد به‌جای این تصمیم، لیست را کپی کند یا نوعش را عوض کند.

نمونه بعد از `Reload`: جایگزین شد. `Resolve` و درج روی نمونه منقضی خطا می‌دهند. خواندن همان لیست‌ها خطا نیست.

## تکرار Ability و Software

| واقعیت | خط |
| --- | --- |
| دو `ResolveAsync` هم‌زمان هر دو می‌توانند خط ۲۱۱ را رد کنند و هر دو درج کنند | ۲۰۲–۲۲۶، بدون در |
| `Ability.Title` ایندکس یکتا دارد. Collation در مدل نیست | `PersonnelDbContext.cs` ۱۱۶–۱۲۲ |
| `Software` فقط کلید `SoftwareId` دارد. ایندکس یکتا روی `Title` نیست | `PersonnelDbContext.cs` ۴۴۸ و `Lookups.cs` ۸۲–۸۶ |

جایگزین شد: جلوگیری داخل یک فرآیند اجباری است. ایندکس یکتا یا هر تغییر اسکیما برای `Software` ممنوع است. محدودیت چندفرآیندی در افزوده مانده است، نه به‌صورت کار باز.

## ورود factory — جایگزین شد

متد `internal` است. `App.OnStartup` بعد از `AppComposition.Build` (خط ۳۲) و قبل از `ShowLogin` (خط ۴۰) آن را صدا می‌زند. `InternalsVisibleTo` برای اسمبلی `HR` و `HR.Tests` لازم است، چون `App` در اسمبلی `HR` است و متد internal اسمبلی `HR.Core` را نمی‌بیند. نبود factory خطای صریح است. `new PersonnelDbContext()` ممنوع است. گزینه متد عمومی، گزینه locator، و گزینه بسته provider جایگزین شدند.

## آزمون آفلاین — جایگزین شد

درگاه داخلی برای بار و درج. نه `PersonnelDbContext` واقعی، نه SQL. آزمون‌ها در `TASK-DI-004.1-TEST-PLAN.md`.

## فایل‌های پیاده‌سازی — جایگزین شد

فهرست بسته در افزوده DI-004.2 است. `HR.Tests.csproj` و فراخوان‌های UI در آن فهرست نیستند.
