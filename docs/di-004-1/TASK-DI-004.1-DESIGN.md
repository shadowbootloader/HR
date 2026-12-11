# TASK-DI-004.1 — قرارداد اجرای LookupCache

طراحی فقط. جهت «اولین برش DI = `LookupCache`» تأیید شده است. پیاده‌سازی مجاز نیست. کد خوانده‌شده همان baseline `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f` است؛ commitهای `78c092f` و `3dd244c` فقط سند هستند.

اگر حفظ رفتار فعلی با این قرارداد تعارض دارد، پایین با `PENDING ARCHITECT APPROVAL` آمده و اینجا انتخاب نشده است.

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

## عمر پیشنهادی، جایی که با رفتار فعلی نمی‌جنگد

| عمل | قرارداد |
| --- | --- |
| بار | `CreateDbContext`، پر کردن لیست‌ها، `Dispose` در `finally` هم در موفقیت هم در خطا. زمینه روی نمونه ذخیره نشود |
| خواندن | فقط حافظه. زمینه باز نشود |
| درج | زمینه تازه فقط برای همان `CreateRowAsync`. `Dispose` در `finally`. افزودن به لیست فقط بعد از ذخیره موفق، مثل ۲۲۱–۲۲۶ |
| `Reload` | زیر `_gate`، `_current` تهی. خودش کوئری نزند. `GetAsync` بعدی بار تازه بدهد |
| `Dispose` نمونه | اگر زمینه‌ای هنوز نگه داشته شده یک بار بسته شود. بار دوم بی‌اثر |

`CreateRowAsync` از قبل زمینه را پارامتر می‌گیرد (۱۷۰). همان شکل برای زمینه کوتاه کافی است.

## هم‌زمانی

`_gate` همان `SemaphoreSlim(1, 1)` خط ۶۴ بماند. انتشار `_current` و `Reload` زیر همان در بمانند. برای جلوگیری از دو درج یک عنوان در یک فرآیند، بررسی عنوان (۲۱۰) و `SaveChanges` و `rows.Add` (۲۲۵) زیر همان در باشند. `GetAsync` خط ۸۱ امروز این در را برای نمونه حاضر دور می‌زند.

`PENDING ARCHITECT APPROVAL`: خواندن بدون قفل در برابر `List.Add`. ایندکسر همان لیست زنده را می‌دهد (۱۸۷–۱۸۹). قفل کردن هر `GetAsync` این مسیر را عوض می‌کند. کپی گرفتن از لیست، هویت لیستی را که ایندکسر امروز برمی‌گرداند عوض می‌کند. یکی انتخاب نشده است.

`PENDING ARCHITECT APPROVAL`: `LookupResolver` نمونه را نگه می‌دارد (۱۶ و ۳۰) و `Reload` امروز همان نمونه را `Dispose` می‌کند (۱۰۲) بی‌آنکه `_tables` را پاک کند. درج بعدی روی زمینه بسته‌شده می‌افتد. اگر درج زمینه تازه بسازد، همان نمونه قدیمی هنوز می‌تواند در پایگاه بنویسد در حالی که `GetAsync` دیگر آن را برنمی‌گرداند. رفتار نمونه پس از `Reload` انتخاب نشده است.

## تکرار Ability و Software

| واقعیت | خط |
| --- | --- |
| دو `ResolveAsync` هم‌زمان هر دو می‌توانند خط ۲۱۱ را رد کنند و هر دو درج کنند | ۲۰۲–۲۲۶، بدون در |
| `Ability.Title` ایندکس یکتا دارد. Collation در مدل نیست | `PersonnelDbContext.cs` ۱۱۶–۱۲۲ |
| `Software` فقط کلید `SoftwareId` دارد. ایندکس یکتا روی `Title` نیست | `PersonnelDbContext.cs` ۴۴۸ و `Lookups.cs` ۸۲–۸۶ |

قرارداد داخل یک فرآیند: همان در بالا، یک عنوان همزمان دو بار درج نشود. بین دو فرآیند، `Software` با مدل فعلی قابل جلوگیری نیست.

`PENDING ARCHITECT APPROVAL`: ایندکس یکتا روی `Software.Title` تغییر اسکیما است و جزو این برش نیست. مانده است که جلوگیری داخل فرآیند کافی است یا نه. آستانه یا Collation جدیدی تعریف نشد.

## ورود factory بدون locator و بدون عوض کردن امضای UI

امضاهای UI لازم نیست عوض شوند. `App.OnStartup` بعد از `AppComposition.Build` (‏`App.xaml.cs` ۳۲) و قبل از `ShowLogin` (خط ۴۰) همان `IDbContextFactory<PersonnelDbContext>` را یک بار به فیلد ایستای `LookupCache` بدهد. `LoginWindow` امروز `GetAsync` را صدا نمی‌زند. این خواندن از `App.Services` داخل صفحه یا داخل `LookupBinder` نیست.

این انتساب داخل `AppComposition.Build` نباشد. `AppCompositionFactoryTests.cs` خط ۱۴ و ۳۰ همان `Build` را صدا می‌زنند و نباید وضعیت سراسری کش را عوض کنند.

`InternalsVisibleTo` در راه‌حل نیست. پس یا متد انتساب عمومی است، یا برای `internal` باید attribute به پروژه اضافه شود.

`PENDING ARCHITECT APPROVAL`: متد عمومی (سطح API را زیاد می‌کند) در برابر `internal` به‌علاوه `InternalsVisibleTo`.

`PENDING ARCHITECT APPROVAL`: اگر فیلد ایستا خودش locator شمرده شود، تنها راه باقی‌مانده عوض کردن همه ردیف‌های جدول فراخوان است. آن گزینه انتخاب نشده است. استفاده از `App.Services` داخل `LookupCache` یا `LookupBinder` با قید همین وظیفه نمی‌خواند و گزینه قرارداد نیست.

`PENDING ARCHITECT APPROVAL`: اگر factory ست نشده باشد، `new PersonnelDbContext()` (خط ۱۱۳) زمینه طولانی را زنده نگه می‌دارد. پرتاب خطا به‌جای آن، اجرای فعلی را تا سیم‌کشی `App` می‌شکند. یکی انتخاب نشده است.

## آزمون آفلاین

`AuthServiceFactoryLifetimeTests.cs` ۸۷–۹۶ زمینه را با `UseSqlServer` به یک پورت بسته می‌سازد و کوئری نمی‌زند. `LoadTableAsync` خط ۱۵۹ `ToListAsync` می‌زند و اتصال را باز می‌کند. `HR.Tests.csproj` بسته Sqlite یا InMemory ندارد. مدل `PersonnelDbContext` برای `hierarchyid` پیکربندی شده (‏`OnConfiguring` ۲۱–۲۴). ساخته‌شدن همین مدل روی provider غیر SQL اجرا نشد.

`PENDING ARCHITECT APPROVAL`: درز آزمون یکی از این دو، نه هر دو: (الف) بسته provider فقط در `HR.Tests`، اگر مدل با `hierarchyid` بالا بیاید؛ (ب) درگاه داخلی که ردیف را بدون `DbContext` واقعی برگرداند و درج را بشمارد. تا این انتخاب، آزمون بار و درج واقعاً بدون اتصال نوشته نمی‌شود. آزمون‌های لازم در `TASK-DI-004.1-TEST-PLAN.md` است.

## فایل‌هایی که پیاده‌سازی احتمالاً دست می‌زند

| فایل | نقش | قطعی؟ |
| --- | --- | --- |
| `HR.Core/Services/Data/LookupCache.cs` | عمر زمینه، در، factory | بله، وقتی پیاده‌سازی مجاز شود |
| `HR/App.xaml.cs` | یک انتساب بعد از خط ۳۲ | بله، اگر فیلد ایستا پذیرفته شود |
| `HR.Tests/LookupCacheLifetimeTests.cs` | فایل تازه | بله |
| `HR.Tests/HR.Tests.csproj` | بسته provider | فقط اگر گزینه الف پذیرفته شود |
| attribute ‏`InternalsVisibleTo` | دیده شدن متد internal | فقط اگر متد عمومی رد شود |
| ردیف‌های جدول فراخوان | گذراندن factory | فقط اگر فیلد ایستا رد شود |
| `LookupBinder`، XAML، mapper، `LookupResolver`، `AppComposition.cs` | — | با این قرارداد دست نمی‌خورند |
