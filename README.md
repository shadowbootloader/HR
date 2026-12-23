# سامانه منابع انسانی (HR)

برنامه دسکتاپ WPF برای مدیریت کارکنان و دپارتمان‌ها، با عملیات کامل CRUD، چارت سازمانی، مرخصی، ارزیابی‌ها و داشبورد.

| بخش | توضیح |
|---|---|
| `HR/` | رابط کاربری WPF (net10.0-windows) |
| `HR.Core/` | موجودیت‌ها، `PersonnelDbContext` (EF Core + SQL Server) و سرویس‌ها |
| `HR.Tests/` | تست‌های xUnit (بخشی بدون دیتابیس، بخشی نیازمند SQL Server) |
| `HR/DB/` | اسکریپت‌های SQL |


## 📊 Project Status Dashboard / وضعیت پروژه

> **Overall Status:** 🟢 Phase 4 Validated — Ready for Owner Merge to master (`integration/v1` validated at `dfbd1165`, based on `baseline/e36` `e36eeb95`; `master` strictly untouched at `a246f36e`, archived as `archive/master-a246f36`).

**Architecture:** Modular monolith — WPF / .NET 10 / EF Core 10.0.15 / SQL Server (`HierarchyId`). Layers: **WPF UI → Application → Domain → Infrastructure**; `HR.Core` is decoupled from WPF.

**Phase 4 verification** (2026-12-22, Windows `DESKTOP-C119185`)
- Release build: `0 warnings / 0 errors`
- Offline suite: `807/807 PASS (0 fail, 39 skip)`
- Live disposable `(localdb)\HRSmoke` SQL suite: `843/843 PASS (0 fail, 2 intentional HR_TEST_SQL_RECOVERY skips)`
- `0` leftover catalogs; real `Personnel` untouched

### Phase roadmap

| Phase | Scope | Status |
|---|---|---|
| 0 | Baseline & `integration/v1` setup | ✅ Done |
| 1 | Assessment accuracy & P0-2/P0-3 hardening, including Assessment versioning | ✅ Done |
| 2 | Parallel implementation: P0-6 Last Admin concurrency, P0-7 Filesystem/SQL atomicity, Recovery R1/R2.1 | ✅ Done |
| 3 | Sequential PR integration (`DI` → `P0-2` → `P0-3` → `P0-4` → `P0-7` → `P0-6` → `Recovery R1/R2.1`) & branch archiving/cleanup | ✅ Done |
| 4 | Unified Windows Release build, throwaway `HRSmoke` SQL concurrency tests, interactive WPF check — verified on Windows `DESKTOP-C119185`: Release build `0 warnings / 0 errors`; Offline suite `807/807 PASS (0 fail, 39 skip)`; Live disposable `(localdb)\HRSmoke` SQL suite `843/843 PASS (0 fail, 2 intentional HR_TEST_SQL_RECOVERY skips)`; `0` leftover catalogs; real `Personnel` untouched | ✅ Done |

### Module / track status

| Track | Ref | Status |
|---|---|---|
| Live Dashboard (`README.md`) | PR #21 | ✅ Merged & Validated |
| DI Finalization + P0-2 Read/OrgChart Authorization | PR #19, PR #25, PR #28 | ✅ Merged & Validated |
| P0-3 Assessment Hardening & Versioning | PR #18, PR #22 | ✅ Merged & Validated |
| P0-4 Leave Concurrency & Lifecycle | PR #26, PR #31, PR #33 | ✅ Merged & Validated |
| P0-6 Last Active Admin Concurrency | PR #20 | ✅ Merged & Validated |
| P0-7 Filesystem/SQL Atomicity | PR #24, PR #32 | ✅ Merged & Validated |
| Recovery R1 / R2.1 (`FeatureEnabled=false`, `SchemaVersion=1`) | PR #27, PR #30 | ✅ Merged & Validated |
| Local Windows & `HRSmoke` SQL Validation Harness | PR #23, PR #29, PR #34 | ✅ Merged & Validated |

### Archive tags
- `baseline/e36` (`e36eeb95`)
- `archive/master-a246f36` (`a246f36e`)

### Branch & PR rules
- All changes target `integration/v1` via Pull Request; no direct pushes to `master`.
- Final merge to `master` requires owner approval.
- SQL tests run only against throwaway `HRSmoke` catalogs — never `Personnel`.

_Last updated: 2026-12-22_

## پیش‌نیازها

- ویندوز، به‌همراه **.NET 10 SDK**
- **SQL Server** (اسکریپت مرجع با سطح سازگاری ۱۶۰ یعنی SQL Server 2022 ساخته شده؛ از نوع `hierarchyid` استفاده می‌شود)

## راه‌اندازی پایگاه داده

پوشه **`HR/DB/`** دقیقاً دو اسکریپت مرجع دارد:

- **ساخت پایگاه تازه — `HR/DB/DbScript.sql`** (UTF-16 LE با BOM و CRLF): کل ساختار فعلی پایگاه داده (۱۱۲ جدول، کلیدها، ایندکس‌ها،
  lookupها از جمله `Gender`، جدول‌های `GeoType` و `Geo` و چارت مصوب) را از صفر می‌سازد. در ابتدای اجرای بخش طرحواره، اگر پایگاه
  داده از قبل ساختار HR را داشته باشد با پیام شفاف متوقف می‌شود تا نیمه‌کاره خراب نشود. دستور `CREATE DATABASE` داخل فایل مسیر
  فایل‌های داده را روی `D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\...` قرار داده است؛ یا این مسیرها
  را با سرور خودتان هماهنگ کنید یا پایگاه `Personnel` را خودتان بسازید و بقیه‌ی فایل را بدون بلوک‌های `CREATE DATABASE` / `ALTER DATABASE`
  اجرا کنید (فیکسچر تست‌ها هم همین کار را می‌کند).
- **ارتقای پایگاه موجود — `HR/DB/DbUpgrade.sql`** (UTF-8 با BOM و CRLF): پایگاه نسخه قدیمی (مبنای `5a2935d3` / `cb2b8c8` با ۸۱ جدول)
  را با حفظ کامل داده‌های موجود به ساختار دقیق `HR/DB/DbScript.sql` (۱۱۲ جدول) ارتقا می‌دهد. پیش از اجرا حتماً نسخه پشتیبان کامل بگیرید.
  اسکریپت نوع پایگاه داده و سلامت داده‌های موجود را پیش از تغییر بررسی می‌کند، در یک تراکنش یکپارچه (`all-or-nothing`) اجرا می‌شود،
  تکرارپذیر (idempotent) است و مقدار `DocumentStorageControl.FeatureEnabled` را `0` نگه می‌دارد.

## تنظیمات

**رشته اتصال** (به ترتیب اولویت):

1. متغیر محیطی `PERSONNEL_CONNECTION`
2. `ConnectionStrings:Personnel` در `HR/appsettings.json`
3. پیش‌فرض: `Server=.;Database=Personnel;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=True`

`Server=.` همان instance پیش‌فرض محلی (`MSSQLSERVER`) است، نه `SQLEXPRESS` و نه LocalDB. نام پایگاه `Personnel` است. سرویس SQL Server باید در حال اجرا باشد و پایگاه با `HR/DB/DbScript.sql` ساخته شده باشد. فایل `HR/appsettings.json` با ساخت پروژه در خروجی کپی می‌شود. اگر `PERSONNEL_CONNECTION` تنظیم شده باشد، بر appsettings و این پیش‌فرض اولویت دارد.

**لاگ رمزنگاری‌شده:** راهنمای معماری، ساخت کلید مالک و فرمان‌های بازیابی در [`docs/encrypted-logging.md`](docs/encrypted-logging.md) است. برنامه فقط کلید عمومی را نگه می‌دارد.

**مسیر ذخیره فایل‌ها** (عکس پرسنلی، مدارک، لوگوی دپارتمان) به ترتیب اولویت:

1. متغیر محیطی `HR_FILE_STORAGE`
2. `FileStorage:RootPath` در `HR/appsettings.json`
3. پیش‌فرض: `%ProgramData%\HRSuite\files`

## اجرا

```powershell
dotnet run --project HR
```

در اولین اجرا، چون هنوز کاربری وجود ندارد، پنجره ورود از شما می‌خواهد **مدیر اولیه** را بسازید (حداقل ۱۲ نویسه برای رمز).

### نقش‌ها

| نقش | دسترسی |
|---|---|
| مدیر (`Admin`) | همه‌چیز، از جمله مدیریت کاربران |
| منابع انسانی (`HR`) | ثبت، ویرایش، حذف و بازگردانی کارکنان و دپارتمان‌ها، ثبت مرخصی |
| بیننده (`Viewer`) | فقط مشاهده |

## عملیات CRUD

- **کارمند:** ثبت، ویرایش (همه بخش‌های پرونده)، حذف نرم، بازگردانی از «حذف‌شده‌ها»، حذف دائمی.
  کد ملی و کد پرسنلی یکتا هستند و شامل کارکنان حذف‌شده هم می‌شوند.
- **دپارتمان:** ثبت، ویرایش (والد، مدیر/جانشین/تنخواه‌دار، دفاتر، لوگو، بودجه)، حذف.
  حذف دپارتمان فقط وقتی ممکن است که زیرمجموعه و کارمند (حتی حذف‌شده) نداشته باشد.

## تست

```powershell
dotnet test
```

تست‌های بدون دیتابیس (مثل `EmployeeValidatorTests`) همیشه اجرا می‌شوند. تست‌های دیتابیس فقط وقتی اجرا می‌شوند که متغیر
`HR_TEST_SQL` (رشته اتصال به یک سرور SQL) تنظیم باشد، وگرنه رد می‌شوند.

> ⚠️ **هشدار:** فیکسچر تست پایگاه `Personnel` همان سرور را **حذف (DROP) و دوباره می‌سازد**.
> `HR_TEST_SQL` را هرگز به سروری که داده واقعی دارد اشاره ندهید.

چک‌لیست تست دستی (دود) در `HR/docs/smoke-test.md` است.
