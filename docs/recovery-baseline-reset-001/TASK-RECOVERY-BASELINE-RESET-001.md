# گزارش بررسی فقط‌خواندنی: TASK-RECOVERY-BASELINE-RESET-001 و ممیزی یکپارچگی فایل‌ها (TASK-FILE-INTEGRITY-AUDIT-001)

- **مخزن هدف:** `https://github.com/shadowbootloader/HR`
- **تاریخ بررسی:** ۱۸ دسامبر ۲۰۲۶ (UTC-8)
- **ماهیت عملیات:** بررسی کاملاً فقط‌خواندنی (Read-Only) — بدون تغییر کد منبع، بدون ساخت شاخه/commit در مخزن، بدون Push/PR/Merge، بدون اتصال SQL یا اجرای migration، بدون عملیات فیزیکی روی فایل‌های برنامه و بدون فعال‌سازی `FeatureEnabled`.
- **وضعیت تست و بیلد:** بیلد و تست آفلاین در این مرحله اجرا نشد (**NOT TESTED**). متغیرهای `HR_TEST_SQL` و `HR_TEST_SQL_RECOVERY` تنظیم نشدند.
- **نکته دربارهٔ سند `TASK-FILE-INTEGRITY-AUDIT-001`:** متن اصلی و جداگانهٔ `TASK-FILE-INTEGRITY-AUDIT-001` در هیچ‌یک از ۸۵ شاخهٔ قابل دسترس مخزن و تاریخچهٔ این گفت‌وگو یافت نشد (جست‌وجوی `FILE-INTEGRITY`، `file integrity` و `TASK-FILE` در تمام شاخه‌ها بدون نتیجه بود). بنابراین ممیزی یکپارچگی فایل‌ها به‌طور کامل مطابق دامنهٔ تعریف‌شده در **Phase 3** (کل چرخهٔ حیات فایل‌ها، ماتریس انطباق W30 و نقشهٔ راه یکپارچه‌سازی) انجام شده است.

---

## بخش A — خط پایهٔ قابل دسترس Git و SHA دقیق commit

در بازرسی کامل آینهٔ فقط‌خواندنی `shadowbootloader/HR` (کل **۱۰۲ ref**: **۸۵ شاخه** زیر `refs/heads/` و **۱۷ ref** مربوط به PR زیر `refs/pull/`، شامل **۲۲۴ commit** یکتای قابل دسترس):

1. **هیچ commit قابل دسترسی در GitHub حاوی کد منبع پیاده‌سازی‌شدهٔ Recovery زیر مسیرهای پروژه (`HR/`، `HR.Core/`، `HR.Tests/`) نیست.**
2. **تمامی شاخه‌های `recovery-*`** (از `recovery-p1/review-package` تا `recovery-p2-3-2-review-001/audit-report`) و شاخه‌های `di-007-8-4-*` هر کدام یک commit تک‌والدی بر پایهٔ `19d34c005fe3c76df2b0d0dd775ecd356c87a449` هستند که صرفاً اسناد، گزارش‌های ممیزی یا کپی‌های بستهٔ بازبینی را زیر `docs/` (و در `recovery-p1/review-package` زیر `review-package/recovery-p1/`) اضافه کرده‌اند.
3. **دو گزینهٔ قابل راستی‌آزمایی برای خط پایهٔ کد منبع وجود دارد** که باید تصمیم نهایی میان آن‌ها توسط معمار ارشد (Chief Architect) گرفته شود:

| گزینه | نوع دسترسی | شاخه / منبع | Commit SHA دقیق | تاریخ Commit | محتوای Recovery در کد منبع |
| --- | --- | --- | --- | --- | --- |
| **گزینه ۱ (مستقیماً قابل دسترس روی GitHub)** | ref مستقیم `refs/heads/` | `di-006-2/orgchart-factory-lifetime` | `19d34c005fe3c76df2b0d0dd775ecd356c87a449` | 2026-12-11 16:56:40 +0000 | **صفر** (هیچ فایل Recovery یا Migration ندارد) |
| **گزینه ۲ (Bundle معتبرِ موجود در شاخهٔ قابل دسترس GitHub)** | فایل `transfer/ui-audit-002/HR-b1f83b3.bundle` در شاخهٔ `ui-audit-002/bundle-package` (`0d735160fd31e503b6a5d3960bdf9d019b249199`) | `refs/heads/baseline-b1f83b3` (داخل bundle با SHA-256: `c54fc55d4b13e857103fe00b648254c1ecd999beb92260fe4919b1b5b3984a81`) | `b1f83b36cd8ac456728066505955cfd3c11d612d` | ۱۰ commit جلوتر از `19d34c00` | **صفر** (هیچ فایل Recovery یا Migration ندارد) |

### رابطهٔ تبارشناسی شاخه‌های کد منبع قابل دسترس
- `master` / `AliFat` (`a246f36e0b40e6f2ba54ddb741b2808ed51f9045`): جد مستقیم `19d34c005fe3c76df2b0d0dd775ecd356c87a449` (۱۷ commit عقب‌تر).
- `be-002/self-assessment-level-persistence` (`f1e1464b00883f6640aa763265fb25504ac8e56c`): جد مستقیم `19d34c00` (در خط پایه موجود است).
- `ui-h/display-honesty` (`3727763b8f68e087241f0c731c383b87ea035f9f`): شاخهٔ موازی UI از `a246f36e` (جد `19d34c00` نیست؛ فقط اصلاحات نمایشی XAML/UI دارد و تغییری در `HR.Core` یا چرخهٔ فایل ندارد).
- `b1f83b36cd8ac456728066505955cfd3c11d612d` (در `HR-b1f83b3.bundle`): دقیقاً **۱۰ commit جلوتر از `19d34c005fe3c76df2b0d0dd775ecd356c87a449`** است (شامل اصلاحات `DI-007.2` تا `DI-007.8` برای `IDbContextFactory` در `EmployeeService`، `DashboardService`، `GeoService`، کنترل‌های UI و یکپارچه‌سازی xUnit Collection در تست‌های Auth) و **همان commit والدی بوده است که P1 تاریخی (`c52f762d92001acab8b5b13c70ef4dc79c32ef9a`) بر اساس آن گزارش شده بود**.

---

## بخش B — فهرست وضعیت پیاده‌سازی Recovery (Inventory)

تفکیک دقیق چهار دسته در خط پایهٔ کد منبع قابل دسترس (`19d34c005fe3c76df2b0d0dd775ecd356c87a449` و نیز `b1f83b36cd8ac456728066505955cfd3c11d612d`):

### ۱. پیاده‌سازی تأییدشده در کد منبع (Verified Source Implementation)
- **۰ مؤلفه از معماری Recovery.** در درخت کد منبع `19d34c00` (۲۰۹ فایل `.cs`) و `b1f83b3` هیچ موجودیت ژورنال، هیچ migration (پوشهٔ `HR.Core/Data/Migrations/` اصلاً وجود ندارد)، هیچ gate/state machine، هیچ `DocumentJournalProcessor`، هیچ `EfDocumentJournalStore` و هیچ تست Recovery وجود ندارد.
- صرفاً زیرساخت قدیمی ذخیرهٔ فایل (`FileStorageService`، `DocumentLinkService`، `InterviewService`، موجودیت `Document`) و زیرساخت `IDbContextFactory<PersonnelDbContext>` (از کارهای DI-001 تا DI-006/DI-007) در کد منبع تأیید شده‌اند.

### ۲. پیاده‌سازی گزارش‌شده ولی غیرقابل راستی‌آزمایی به‌عنوان شیء Git (Reported but Unverifiable Implementation)
کپی‌های فایل و فایل‌های `.patch` داخل شاخه‌های `review-package` **شواهد تاریخی** هستند و اثبات نمی‌کنند که commitهای اصلی وجود داشته یا روی یک شاخهٔ قابل دسترس اعمال شده‌اند:
- **P1 (`c52f762d92001acab8b5b13c70ef4dc79c32ef9a`, والد ادعایی `b1f83b3`)**: کپی‌های فایل و `GIT-DIFF.patch` زیر `review-package/recovery-p1/` در شاخهٔ `recovery-p1/review-package` (`6d3f3fc0643d`) — شامل `DocumentRecovery.cs`، migration `20261216222427_JournalSchema`، تغییرات `PersonnelDbContext.cs`، `PersonnelDesignTimeDbContextFactory.cs` و ۳ فایل تست.
- **P1.1.3 (`ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`, والد ادعایی `f55814a47e7b69062436f22b6aa5939716eb766d`)**: کپی ۴ فایل تست (`RecoveryJournalModelTests.cs`، `RecoveryJournalSqlMigrationTests.cs`، `RecoverySqlGuard.cs`، `RecoverySqlGuardTests.cs`) و `DIFF-f55814a-to-ecbbe6d.patch` زیر `docs/recovery-p1-1-3-review-package/` در شاخهٔ `recovery-p1-1-3/review-package` (`e6d647c685`).
- **P2.1 (`2be762a8f0626c5a5afd0f41e307b7aba4c270b6`) و P2.1.1 (`c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`)**: کپی `DocumentOperationTransitions.cs`، `DocumentRecoveryGate.cs`، `DocumentOperationTransitionTests.cs` و patchها زیر `docs/recovery-p2-1-review-package/` و `docs/recovery-p2-1-1-review-package/`.
- **P2.2 (`a7b55f7aee28ddd27f53ca70b31c07cd81728937`)، P2.2.1 (`f5d514e62de3ca150b553e0dea7fa8475c4deff6`) و P2.2.2 (`32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`)**: کپی `DocumentJournalProcessor.cs`، `DocumentJournalStore.cs`، `EfDocumentJournalStore.cs`، `JournalPath.cs`، `JournalUniqueConflict.cs`، `RecoveryFileBoundary.cs` و تست‌ها (`DocumentJournalProcessorTests.cs`، `MemoryDocumentJournalStore.cs`، `SqlExceptionFactory.cs`) زیر `docs/recovery-p2-2*-review-package/`.
- **P2.3.1 (`a286b831462a824cf4e4f643990d6fad83202903`) و P2.3.2 (`69bf62780b17c6095ca311e35f3323e0dd644620`)**: صرفاً `DIFF.patch` و `SUMMARY.md` (بدون کپی فایل جداگانه) زیر `docs/recovery-p2-3-1/` و `docs/recovery-p2-3-2/` برای `RecoveryJournalSqlIntegrationTests.cs`، `RecoverySqlLab.cs` و `RecoverySqlLabCleanupTests.cs`.

### ۳. پیاده‌سازی مفقود (Missing Implementation — حتی در بسته‌های تاریخی هم ساخته نشده بود)
- **پروتکل انتشار امن W30** (فایل موقت `.{LeaseVersion}.partial`، `Flush(flushToDisk: true)`، خواندن مجدد و SHA-256، rename بدون overwrite، مدیریت sidecar بعد از انتشار، `sp_getapplock` روی مسیر canonical).
- **اتصال ژورنال به سرویس‌های واقعی کسب‌وکار**: `EmployeeService`، `DepartmentService`، `DocumentLinkService`، `InterviewService` و `App.xaml.cs` (Startup reconciliation).
- **اندیس یکتای فیلترشده روی `Document.StoredRelativePath`** (برای `IsDeleted = 0` — فاز ۴ معماری).
- **واسط مدیریتی/ادمین برای `DocumentOperationAlert` و اقدامات اپراتور** (`RetryPromotion`، `ConfirmPromoted`، `RetryPhysicalDelete`).
- **گیت و اسکریپت cutover مربوط به W31** (تغییر نام `Document`، `InterviewRecord` و `Department.LogoPath` و probe پیش از فعال‌سازی `FeatureEnabled`).
- **رفع ۲ یافتهٔ Important باقی‌مانده از ممیزی P2.3.2 (دامنهٔ P2.3.3)**: بازگردانی زمان‌دار/محدود `dbo.Document` در تست C9 و ایزولاسیون مشترک xUnit `[Collection]` برای همهٔ کلاس‌های تست SQL Recovery.

### ۴. الزامات طراحی مصوب (Design Requirements Already Approved)
در شاخهٔ `di-007-8-4-6/review-package` (`025d3e904967aeeb8038207f64762001f26727ad`) — ۱۰ سند کامل معماری زیر `docs/di-007-8-4/` شامل:
- معماری ۵ جدول ژورنال (`DocumentStorageControl`، `DocumentOperationGroup`، `DocumentOperationItem`، `DocumentOperationAlert`، `DocumentOperationAudit`) بدون FK به جداول کسب‌وکار.
- ماشین حالت ۶ وضعیتی (`AwaitingPromotion`، `Promoted`، `ReferenceSwitched`، `DeletionCommitted`، `Completed`، `NeedsManualAttention`) و فقط ۳ اقدام اپراتور مجاز (`RetryPromotion`، `ConfirmPromoted`، `RetryPhysicalDelete`).
- `FeatureEnabled = 0` و `SchemaVersion = 1` به‌صورت پیش‌فرض؛ ممنوعیت عملیات فیزیکی تا پیش از تکمیل W30 و W31.
- حفظ `Same-hash reuse`، تراکنش واحد ذخیرهٔ کارمند با Self-Assessment، و عدم حذف خودکار فایل‌های `_staging/` یا unreferenced در startup.

---

## بخش C — دفتر شواهد تاریخی و عدم‌قطعیت‌ها (Historical Evidence & Uncertainty Register)

| شناسه | منبع تاریخی (شاخه GitHub) | Commit ادعایی (غیرقابل دسترس) | وضعیت ممیزی تاریخی | شواهد موجود در مخزن | عدم‌قطعیت / شکاف اثبات |
| --- | --- | --- | --- | --- | --- |
| **H-01** | `recovery-p1/review-package` (`6d3f3fc064`) | `c52f762d9200...` (والد `b1f83b3`) | تحویل داده شد | Patch کامل + کپی ۱۰ فایل + `MIGRATION-UP-DOWN.sql` | **شکاف زنجیرهٔ P1.1.1 / P1.1.2:** هیچ بستهٔ بازبینی برای تبدیل `c52f762` به `f55814a` وجود ندارد؛ مشخص نیست آیا تغییری در `HR.Core` میان P1 و P1.1.3 رخ داده یا فقط تست‌ها تغییر کرده‌اند. |
| **H-02** | `recovery-p1-1-3/review-package` (`e6d647c685`) | `ecbbe6d63fe0...` (والد `f55814a`) | گزارش بازبینی | Patch و کپی ۴ فایل تست | وابسته به وضعیت نامشخص `f55814a`. تست SQL زنده اجرا نشده بود. |
| **H-03** | `recovery-p2-1/review-package` و `recovery-p2-1-1/review-package` | `2be762a8...` -> `c053827c...` | P2.1: `APPROVE WITH NON-BLOCKING` (0B/2I/3D)؛ P2.1.1: آمادهٔ بازبینی مجدد | کپی کامل ۳ فایل + patchها | بدون گزارش audit نهایی جداگانه برای P2.1.1 روی GitHub. |
| **H-04** | `recovery-p2-2/*`، `p2-2-1/*`، `p2-2-2/*` | `a7b55f7a...` -> `f5d514e6...` -> `32d4fe05...` | P2.2: `REJECT` (1B/6I/3D)؛ P2.2.1: `APPROVE WITH CONDITIONS` (0B/1I/3D)؛ P2.2.2: `APPROVE` (0B/0I/0D) | کپی کامل فایل‌های `HR.Core/Services/Files/*` و تست‌های حافظه‌ای + patchها | رفتار همزمانی واقعی روی SQL Server (از جمله رقابت `IX_DocumentOperationGroup_IdempotencyKey` و `Detach`) در P2.2.2 هنوز روی SQL زنده راستی‌آزمایی نشده بود. |
| **H-05** | `recovery-p2-3-1/*` و `recovery-p2-3-2/*` | `a286b831...` -> `69bf6278...` | هر دو `APPROVE WITH CONDITIONS` (در P2.3.2: 0 Blocker، 2 Important، 3 Deferred) | فقط `DIFF.patch` و `SUMMARY.md` + گزارش‌های ممیزی | شیء Git موجود نیست؛ ۲ یافتهٔ Important (بازگردانی محدود `dbo.Document` در C9 و xUnit `[Collection]` مشترک) حل‌نشده باقی ماندند؛ اجرای زندهٔ ۲۳ تست `Sql_*` هرگز روی SQL Server تأیید نشد (همگی در محیط آفلاین skip شده بودند). |

### تفکیک تغییرات P2.3.1 / P2.3.2: قابل راستی‌آزمایی مستقل در برابر نیازمند بازپیاده‌سازی
- **قابل راستی‌آزمایی مستقل از روی اسناد تاریخی (به‌عنوان مرجع طراحی، نه کد اعمال‌شده):**
  - طرح سناریوهای ۲۳ تست SQL یکپارچگی (گروه‌های A، B، C از `SQL-INTEGRATION-VALIDATION-READINESS.md` و `DIFF.patch`های P2.3.1/P2.3.2)، ساختار `RecoverySqlLab`، تست‌های آفلاین پاک‌سازی `RecoverySqlLabCleanupTests`، و ۲ اصلاح باقی‌ماندهٔ P2.3.3.
- **نیازمند بازپیاده‌سازی تمیز از صفر روی خط پایهٔ مصوب:**
  - **تمام لایه‌های P1 تا P2.3.2** باید به‌صورت commitهای جدید، تمیز و قابل راستی‌آزمایی روی خط پایهٔ جدید ساخته شوند؛ زیرا هیچ‌یک از اشیای Git اصلی وجود ندارد، شکاف بین `c52f762` و `f55814a` غیرقابل اثبات است، و اعمال کورکورانهٔ patchهای تاریخی بدون بازبینی و ساخت commitهای جدیدِ شفاف ممنوع است.

---

## بخش D — تحلیل شکاف خط پایه در برابر معماری مصوب Recovery (Gap Analysis)

مقایسهٔ دقیق وضعیت فعلی کد منبع خط پایه (`19d34c005fe3c76df2b0d0dd775ecd356c87a449` / `b1f83b36cd8ac456728066505955cfd3c11d612d`) با معماری مصوب در `di-007-8-4-6/review-package`:

| حوزهٔ معماری | الزام مصوب (`docs/di-007-8-4/`) | وضعیت واقعی در خط پایهٔ کد منبع | شکاف (Gap) |
| --- | --- | --- | --- |
| **۱. اسکیما و Migration ژورنال** | ۵ جدول (`DocumentStorageControl`، `DocumentOperationGroup`، `DocumentOperationItem`، `DocumentOperationAlert`، `DocumentOperationAudit`)، بدون FK به جداول کسب‌وکار، اندیس یکتای فیلترشدهٔ `(OwnerKind, OwnerId) WHERE Open = 1`، `IdempotencyKey` یکتا، `RowVersion`، `LeaseVersion`، ردیف کنترل `(1, SchemaVersion=1, FeatureEnabled=0)`. | **موجود نیست.** پوشهٔ `HR.Core/Data/Migrations/` اصلاً در مخزن وجود ندارد و `PersonnelDbContext` هیچ `DbSet` ژورنالی ندارد. | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی فاز P1 با migration تمیز و `DesignTimeDbContextFactory`. |
| **۲. گیت Recovery و ماشین حالت** | `DocumentRecoveryGate` (کنترل `SchemaVersion` و `FeatureEnabled` و وجود گروه باز در startup)؛ `DocumentOperationTransitions` با ۶ حالت مجاز، گذارهای دقیق و تنها ۳ اقدام اپراتور (`RetryPromotion`، `ConfirmPromoted`، `RetryPhysicalDelete`). | **موجود نیست.** هیچ گیت نسخه یا پرچمی در `App.xaml.cs` یا سرویس‌های فایل وجود ندارد. | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی فاز P2.1 (با لحاظ اصلاحات P2.1.1). |
| **۳. `DocumentJournalProcessor`** | شروع گروه با `IdempotencyKey`، مالکیت انحصاری (aggregate lock)، claim/renew با `LeaseOwner`/`LeaseUntil`/`LeaseVersion`، ثبت `NeedsManualAttention` + Alert، و صدور مجوز `RetryPhysicalDelete` فقط پس از بررسی live-reference. | **موجود نیست.** | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی فاز P2.2 (با لحاظ تمام اصلاحات P2.2.1 و P2.2.2). |
| **۴. `DocumentJournalStore` و پیاده‌سازی EF** | رابط `IDocumentJournalStore` و `EfDocumentJournalStore` با کنترل رقابت اندیس یکتا (SQL Error 2601/2627)، `Detach` موجودیت شکست‌خورده، بازخوانی گروه برنده، کنترل همزمانی `RowVersion` و احترام به تراکنش مالک (`CurrentTransaction`). | **موجود نیست.** | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی فاز P2.2. |
| **۵. Idempotency و ایزولاسیون مالکیت** | `IdempotencyKey` یکتا؛ بازگشت گروه موجود فقط در صورت تطابق دقیق `(OwnerKind, OwnerId)` و رد با `IdempotencyConflict` برای مالک دیگر (حتی در مسیر رقابت unique index)؛ قفل aggregate از طریق اندیس فیلترشدهٔ `Open = 1`. | **موجود نیست.** کلیک‌های تکراری UI هر بار `Stage` و `Promote` جدید با GUID تصادفی می‌سازند. | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی P2.2 + تولید `IdempotencyKey` در UI در فازهای یکپارچه‌سازی. |
| **۶. بررسی ارجاعات زنده (Live-Reference Verification)** | بررسی ارجاع مسیر در `Document` (`IsDeleted = 0`)، `Department.LogoPath`، `InterviewRecord.TranscriptPath` و `AudioPath` (با نرمال‌سازی canonical) پیش از هر حذف فیزیکی یا `RetryPhysicalDelete`. | **ناقص و ناامن.** `DocumentLinkService.RetireMissing` فقط لیست `Document` همان مالک در حافظه را چک می‌کند و هیچ بررسی روی `Department.LogoPath`، `InterviewRecord` یا سایر مالک‌ها ندارد. | **شکاف بحرانی** — نیازمند کوئری سراسری در `EfDocumentJournalStore` و در فاز W30 همراه با `sp_getapplock`. |
| **۷. ایمنی `RetryPhysicalDelete`** | فقط وقتی `LiveReferenceCheckExecuted == true` و `LiveReferenceStoresPath == false` باشد مجاز است؛ ثبت ردیف Audit؛ عدم تغییر `Open` یا `FinalRelativePath`. خطای کوئری SQL هرگز نباید «مسیر آزاد» تلقی شود. | **موجود نیست.** | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی P2.1.1 + P2.2.1 + تست C9 در P2.3. |
| **۸. تست‌های یکپارچگی SQL** | دیتابیس ایزوله با `RecoverySqlGuard` (جدا از `SqlServerFixture`)، ۲۳ تست یکپارچگی (`A1..C10`)، پاک‌سازی محدود/ایمن، بازگردانی زمان‌دار `dbo.Document` در C9 و `[Collection]` مشترک xUnit. | **موجود نیست.** فقط `SqlServerFixture` عمومی پروژه وجود دارد. | **۱۰۰٪ مفقود** — نیازمند بازپیاده‌سازی یکجا P2.3 (شامل اصلاحات P2.3.2 و P2.3.3). |
| **۹. آمادگی W30 (انتشار امن فایل)** | مسیر قطعی `{owner}/{ItemId:N}{ext}` پیش از کپی، فایل موقت `{ItemId:N}.{LeaseVersion}.partial` در پوشهٔ مقصد، `Flush(flushToDisk: true)`، خواندن مجدد و SHA-256، rename بدون overwrite، sidecar فقط بعد از انتشار، الفبای مسیر v1 `[a-z0-9/_.-]`، `sp_getapplock` برای حذف/reuse. | **کاملاً ناسازگار.** `FileStorageService.Promote` نام GUID تصادفی می‌سازد، مستقیم از `_staging` منتقل می‌کند، `Flush(true)` ندارد، sidecar مقصد را با `File.Delete` پاک می‌کند (`:333`) و `TryDelete` پیش از commit SQL اجرا می‌شود. | **۱۰۰٪ مفقود** — پیش‌نیاز اجباری برای هرگونه عملیات فیزیکی یا فعال‌سازی `FeatureEnabled`. |

---

## بخش E — خط پایهٔ پیشنهادی جدید و توالی پیاده‌سازی (Proposed Baseline & Sequence)

### تصمیم خط پایه پیشنهادی برای معمار ارشد
- **پیشنهاد اول (ارجح):** استخراج و ثبت commit **`b1f83b36cd8ac456728066505955cfd3c11d612d`** از bundle تأییدشدهٔ داخل مخزن (`ui-audit-002/bundle-package:transfer/ui-audit-002/HR-b1f83b3.bundle`) به‌عنوان شاخهٔ خط پایهٔ رسمی (مثلاً `recovery/baseline-b1f83b3`)، زیرا:
  1. به‌صورت رمزنگاری‌شده در مخزن GitHub قابل راستی‌آزمایی است (`git bundle verify` موفق؛ تبار مستقیم از `19d34c00`).
  2. ۱۰ commit مهم اصلاحات `DI-007` (`EmployeeService`، `DashboardService`، `GeoService` و ایزولاسیون تست‌ها) را حفظ می‌کند و از تعارض ادغام بعدی جلوگیری می‌کند.
  3. دقیقاً همان والد اصلی P1 تاریخی است.
- **پیشنهاد جایگزین (در صورت اصرار بر صرفاً refهای فعلی GitHub بدون import از bundle):** شروع مستقیم از **`19d34c005fe3c76df2b0d0dd775ecd356c87a449`** (`di-006-2/orgchart-factory-lifetime`) با ثبت این نکته که ۱۰ commit مربوط به `DI-007` بعداً باید ادغام شوند.

### توالی پیشنهادی پیاده‌سازی پس از تأیید معمار ارشد (همگی با `FeatureEnabled = 0` تا مرحلهٔ پایانی)
1. **مرحله R1 — اسکیما، Migration و گارد SQL ایزوله (بازپیاده‌سازی یکپارچهٔ P1 + P1.1.3):**
   - افزودن ۵ موجودیت ژورنال، Fluent API، Migration اولیهٔ ژورنال (`SchemaVersion = 1`، `FeatureEnabled = 0`)، `PersonnelDesignTimeDbContextFactory`، `RecoverySqlGuard` و تست‌های آفلاین مدل و گارد.
   - **دروازهٔ خروج:** بیلد بدون اخطار، عبور کامل تست‌های آفلاین، و push مستقیم شاخهٔ کد به GitHub (نه فقط review-package).
2. **مرحله R2 — گیت Recovery، ماشین حالت، Store و Processor (بازپیاده‌سازی یکپارچهٔ P2.1 + P2.1.1 + P2.2 + P2.2.1 + P2.2.2):**
   - پیاده‌سازی تمیز `DocumentRecoveryGate`، `DocumentOperationTransitions`، `IDocumentJournalStore`، `EfDocumentJournalStore`، `DocumentJournalProcessor`، `JournalPath`، `JournalUniqueConflict` و `RecoveryFileBoundary` به همراه تمام اصلاحات ممیزی‌شدهٔ P2.2.1 و P2.2.2 (از جمله کنترل مالکیت در رقابت `IdempotencyExists` و `Detach` پس از خطای unique index).
   - **دروازهٔ خروج:** عبور کامل تست‌های واحد و بازبینی معماری.
3. **مرحله R3 — تست‌های یکپارچگی SQL و اصلاحات P2.3.3 (بازپیاده‌سازی یکپارچهٔ P2.3.1 + P2.3.2 + P2.3.3):**
   - پیاده‌سازی `RecoverySqlLab`، `RecoverySqlLabCleanupTests` و ۲۳ تست `RecoveryJournalSqlIntegrationTests` با **اعمال هم‌زمان دو اصلاح P2.3.3** (بازگردانی زمان‌دار/محدود `dbo.Document` در C9 و `[Collection]` مشترک xUnit برای تمام کلاس‌های تست SQL Recovery).
   - **دروازهٔ خروج:** عبور تست‌های آفلاین + اجرای واقعی روی دیتابیس SQL ایزوله در محیط ویندوز/SQL.
4. **مرحله R4 — پروتکل انتشار امن W30 (پیش‌نیاز هر عملیات فیزیکی):**
   - پیاده‌سازی کامل `W30-SAFE-PUBLICATION-PROTOCOL.md` و `W30-W31-FINAL-CLOSURE-ADDENDUM.md` (فایل `.partial` با `LeaseVersion`، `Flush(flushToDisk: true)`، خواندن مجدد و SHA-256، rename بدون overwrite، الفبای مسیر v1 `[a-z0-9/_.-]`، و `sp_getapplock` برای حذف و same-hash reuse) + تست‌های NTFS (و در صورت استفاده از UNC، تست‌های SMB).
5. **مرحله R5 — یکپارچه‌سازی سرویس‌های کسب‌وکار و UI (فازهای ۲ تا ۷ معماری مصوب):**
   - اتصال تدریجی: (الف) `EmployeeService` Create/Update و اندیس یکتای فیلترشدهٔ `Document.StoredRelativePath`؛ (ب) `DepartmentService` Logo (حذف دو-مرحله‌ای بودن ذخیرهٔ `_staging/` در `CreateAsync`)؛ (ج) `EmployeeService.HardDeleteAsync` و `DepartmentService.DeleteAsync` (حذف `TryDelete` پیش از commit و افزودن مسیرهای `InterviewRecord`)؛ (د) `InterviewService.ReplaceAsync`؛ (هـ) Startup reconciliation در `App.xaml.cs` و لیست ادمین `DocumentOperationAlert`.
6. **مرحله R6 — Cutover و فعال‌سازی W31 (فاز ۸ معماری مصوب):**
   - اجرای اسکریپت نگهداری تغییر نام (`Document`، `InterviewRecord`، `Department.LogoPath`)، عبور probe مربوط به W31، و تنها پس از آن تصمیم معمار ارشد برای فعال‌سازی `FeatureEnabled = 1`.

---

## بخش F — ممیزی کامل یکپارچگی فایل‌ها و نقشهٔ یکپارچه‌سازی W30 (TASK-FILE-INTEGRITY-AUDIT-001)

### ۱. نقشهٔ کامل چرخهٔ حیات فایل در کد منبع خط پایه (`19d34c00`)

تمام عملیات فیزیکی `System.IO` در کد تولیدی در یک کلاس متمرکز است: **`HR.Core/Services/Files/FileStorageService.cs`** (خطوط 112، 114، 147، 154، 179، 181، 223، 311، 333، 334).

| مرحلهٔ چرخهٔ حیات | محل در کد منبع | رفتار فعلی (تأییدشده در کد) | نقص یکپارچگی / پنجرهٔ خرابی |
| --- | --- | --- | --- |
| **۱. ریشهٔ ذخیره‌سازی و مسیر** | `FileStorageService.Load` (`:64-78`), `FullPath` (`:120-135`) | اولویت: `HR_FILE_STORAGE` -> `appsettings.json` -> `%ProgramData%\HRSuite\files`. پشتیبانی از مسیر محلی و UNC. در `FullPath`: مسیرهای rooted را بدون تغییر برمی‌گرداند و fallback به مسیر قدیمی `%AppData%\HRSuite\Media\<name>` دارد. | عدم اعتبارسنجی الفبای مسیر v1 (`[a-z0-9/_.-]`, طول ۱–۵۰۰)؛ پذیرش مسیرهای rooted دلخواه؛ عدم جداسازی مسیرهای legacy غیرکاننیکال. |
| **۲. آپلود و Stage (UI)** | `ImagePicker.cs:52-60`، `InterviewInfo.xaml.cs:49-58`، `BasicInfo.xaml.cs`، `EducationInfo.xaml.cs`، `Supplementary.xaml.cs`، `TrainingCourse.xaml.cs`، `AddDepartmentPage.xaml.cs` | انتخاب فایل از `OpenFileDialog` و فراخوانی `FileStorageService.Stage` (`:80`) -> `CopyInto(..., "_staging")` با `File.Copy(..., overwrite: false)` و ساخت `.meta.json` با `File.WriteAllText`. | بدون `Flush(flushToDisk: true)`؛ اگر کاربر فرم را ببندد یا ذخیره نکند، فایل در `_staging/` برای همیشه یتیم (orphan) می‌ماند؛ هیچ `IdempotencyKey` برای کلیک ذخیره تولید نمی‌شود. |
| **۳. نگاشت UI به مدل DB** | `PersonFileChildMapper.cs:14-55`، `EmployeeMapper.cs:421-427` | عکس پرسنلی، کارت ملی، شناسنامه، کارت پایان خدمت، رزومه، مدرک تحصیلی و گواهی دوره همگی در `Employee.PersonFiles` (`PersonFile.FileAddress`) نگاشت می‌شوند. | لوگوی دپارتمان در `Department.LogoPath` و فایل‌های مصاحبه در `InterviewRecord.TranscriptPath` / `AudioPath` (بدون ردیف `Document`) ذخیره می‌شوند؛ سه مدل ارجاع ناهمگون. |
| **۴. محاسبهٔ هش و Same-Hash Reuse** | `FileStorageService.ComputeHash` (`:188-192`)، `DocumentLinkService.LinkAsync` (`:114-128`) | محاسبهٔ SHA-256 روی فایل منبع و جست‌وجو در `Document`های غیرحذف‌شدهٔ همان مالک در حافظه. در صورت تطابق، `_storage.TryDelete(storedPath)` را **فوراً و پیش از commit SQL** اجرا می‌کند. | بدون قفل مسیر (`sp_getapplock`)؛ بدون بررسی همزمانی با حذف؛ اگر `SaveChangesAsync` شکست بخورد فایل stage حذف شده است. هیچ اندیس یکتای فیلترشده‌ای روی `Document.StoredRelativePath` نیست. |
| **۵. Promote (انتشار به مسیر نهایی)** | `FileStorageService.Promote` (`:87-118`)، `MoveMeta` (`:333-334`) | ساخت نام تصادفی `{owner}/{Guid.NewGuid():N}{ext}`؛ `File.Move` مستقیم از `_staging/` (یا `File.Copy` برای خارج از ریشه)؛ در `MoveMeta` حذف sidecar مقصد (`File.Delete`) و انتقال. | **ناسازگاری کامل با W30:** نام غیرقطعی (تلاش مجدد فایل تکراری می‌سازد)، بدون فایل `.partial`، بدون `LeaseVersion`، بدون `Flush(true)`، بدون بازخوانی و بررسی SHA-256، حذف مخرب sidecar. |
| **۶. ذخیرهٔ کارمند (Create/Update)** | `EmployeeService.CreateAsync` (`:220`), `UpdateAsync` (`:366`) | `DocumentLinkService.SyncEmployeeAsync` را **پیش از `SaveChangesAsync`** صدا می‌زند. درون آن هم `Promote` و هم `RetireMissing -> TryDelete` اجرا می‌شود. | **خطر از دست رفتن قطعی داده:** در صورت rollback یا شکست `SaveChangesAsync`، فایل قبلی از دیسک پاک شده و فایل جدید یتیم می‌شود. |
| **۷. ذخیرهٔ دپارتمان (Create/Update)** | `DepartmentService.CreateAsync` (`:129-133`), `UpdateAsync` (`:225-226`) | در `CreateAsync`: ابتدا `Department` را با مسیر `_staging/...` در `LogoPath` با `SaveChangesAsync` اول commit می‌کند، سپس `SyncDepartmentLogoAsync` و `SaveChangesAsync` دوم (بدون تراکنش مشترک!). | **نقض مستقیم اصل معماری:** کرش میان دو `SaveChangesAsync` باعث commit دائمی مسیر `_staging/` در ستون فعال `Department.LogoPath` می‌شود. در `UpdateAsync` نیز `TryDelete` پیش از commit رخ می‌دهد. |
| **۸. ذخیرهٔ فایل‌های مصاحبه** | `InterviewService.ReplaceAsync` (`:34-54`) | همهٔ `InterviewRecord`های کارمند را حذف و پیش‌نویس‌ها را اضافه می‌کند؛ `_storage.Promote` را پیش از `SaveChangesAsync` صدا می‌زند؛ هیچ ردیف `Document` یا SHA-256 نمی‌سازد و فایل‌های قبلی را حذف نمی‌کند. | نشت دائمی فایل‌های یتیم (orphan) هنگام جایگزینی/حذف مصاحبه؛ بدون هش و بدون ثبت در `Document`؛ عدم قفل aggregate در برابر `HardDeleteAsync` همزمان. |
| **۹. حذف نرم و بازیابی (Soft Delete / Restore)** | `EmployeeService.SoftDeleteAsync` / `RestoreAsync` (`:591-600`) | صرفاً `IsDeleted` را تغییر می‌دهد؛ به فایل‌ها و ردیف‌های `Document` دست نمی‌زند. | **منطبق با معماری مصوب** (باید حفظ شود). |
| **۱۰. حذف سخت کارمند و حذف دپارتمان** | `EmployeeService.HardDeleteAsync` (`:535-589`), `DepartmentService.DeleteAsync` (`:294-296`) | پیش از `SaveChangesAsync`، متد `RemoveEmployeeAsync` / `RemoveDepartmentAsync` را صدا می‌زند که `_storage.TryDelete` را فوراً روی دیسک اجرا می‌کند. در `HardDeleteAsync`، ردیف‌های `InterviewRecord` با cascade حذف می‌شوند ولی فایل‌های `TranscriptPath` و `AudioPath` هرگز حذف نمی‌شوند. | **دو نقص بحرانی:** (۱) تخریب فایل پیش از commit حذف SQL؛ (۲) یتیم‌شدن قطعی فایل‌های مصاحبه در حذف سخت کارمند. |
| **۱۱. پاک‌سازی فایل‌های یتیم** | `FileStorageService.DeleteUnreferenced` (`:161-186`) | همهٔ فایل‌های زیر `Root` (از جمله `_staging/` و هر فایل موقت دیگر) را که در لیست ورودی نباشند با `File.Delete` پاک می‌کند. فعلاً فقط در `FileStorageTests.cs:49` فراخوانی می‌شود (در تولید متصل نیست). | **بسیار خطرناک در صورت فعال‌سازی:** ناقض اصل معماری («Startup reconciliation نباید فایل‌های unreferenced یا `_staging/` را پاک کند»). باید غیرفعال/ممنوع بماند. |

### ۲. ماتریس انطباق W30 (W30 Compliance Matrix)

| شماره | الزام W30 (مطابق `W30-SAFE-PUBLICATION-PROTOCOL.md` و `W30-W31-FINAL-CLOSURE-ADDENDUM.md`) | وضعیت فعلی در خط پایه | درجهٔ انطباق | اقدام لازم برای یکپارچه‌سازی |
| --- | --- | --- | --- | --- |
| **W30-01** | مسیر نهایی قطعی `{owner}/{ItemId:N}{ext}` ثبت‌شده در تراکنش اولیه پیش از کپی | نام تصادفی `Guid.NewGuid():N` هنگام `Promote` | **ناسازگار (۰٪)** | تولید `FinalRelativePath` در commit اولیهٔ `DocumentOperationItem` |
| **W30-02** | نوشتن فایل تلاش در پوشهٔ مقصد با نام `{ItemId:N}.{LeaseVersion}.partial` (روی همان volume) | بدون فایل `.partial`؛ انتقال مستقیم از `_staging/` | **ناسازگار (۰٪)** | پیاده‌سازی `W30FilePublisher` با `FileMode.CreateNew` و مدیریت retry درون همان `LeaseVersion` |
| **W30-03** | `Flush(flushToDisk: true)` و بستن handle، سپس بازخوانی و بررسی SHA-256 پیش از انتشار | بدون `Flush(true)`؛ بدون بازخوانی و تطابق هش پس از نوشتن | **ناسازگار (۰٪)** | نوشتن با `FileStream.Flush(true)` و راستی‌آزمایی SHA-256 قبل از rename |
| **W30-04** | انتشار فقط با rename بدون overwrite (`Move` بدون جایگزینی مقصد)؛ در صورت وجود مقصد با هش متفاوت -> `NeedsManualAttention` | `File.Move` مستقیم از `_staging` بدون بررسی وجود و هش مقصد | **ناسازگار (۰٪)** | بررسی مقصد پیش از نوشتن + rename بدون overwrite + گذار به `NeedsManualAttention` در تعارض هش |
| **W30-05** | Sidecar (`.meta.json`) فقط پس از انتشار فایل نهایی؛ عدم تخریب فایل/sidecar موجود | `MoveMeta` (`:333`) ابتدا `File.Delete(destinationMeta)` اجرا می‌کند | **ناسازگار (۰٪)** | حذف استفاده از `MoveMeta` در مسیر ژورنال و نوشتن امن sidecar پس از انتشار |
| **W30-06** | هیچ مسیر `_staging/` در ستون فعال DB commit نشود | `DepartmentService.CreateAsync:130` مسیر `_staging/` را commit می‌کند | **ناسازگار (۰٪)** | انتقال ثبت لوگو به الگوی ژورنال با تراکنش واحد |
| **W30-07** | عدم اجرای `File.Delete` پیش از commit شدن حذف/جایگزینی ارجاع در SQL | `LinkAsync:125`، `RetireMissing:170`، `RemoveRows:182` پیش از `SaveChangesAsync` حذف می‌کنند | **ناسازگار (۰٪)** | حذف تمام `TryDelete`های پیش از commit و واگذاری حذف فیزیکی به `DeletionCommitted` در پردازشگر |
| **W30-08** | یک هویت قفل مسیر (`sp_getapplock`) برای همگام‌سازی بررسی live-reference و `unlink` (بستن پنجرهٔ A2/A3) | هیچ `sp_getapplock` یا قفل مسیر وجود ندارد | **ناسازگار (۰٪)** | اعمال `sp_getapplock` بر پایهٔ مسیر canonical پیش از حذف فیزیکی و same-hash reuse |
| **W30-09** | الفبای مسیر v1 (`[a-z0-9/_.-]`، طول ۱–۵۰۰)؛ عدم fold خاموش مسیرهای legacy غیرکاننیکال (-> `NeedsManualAttention`) | فقط `Replace('\\', '/')` و `TrimStart('/')` بدون کنترل الفبا | **ناسازگار (۰٪)** | اعمال `JournalPath` canonical validator و هدایت موارد غیرکاننیکال legacy به `NeedsManualAttention` |
| **W30-10** | یکتایی مسیر زنده در `Document` (حداکثر یک ردیف `IsDeleted = 0` برای هر `StoredRelativePath`) | اندیس یکتا وجود ندارد | **ناسازگار (۰٪)** | افزودن اندیس یکتای فیلترشده در فاز ۴ یکپارچه‌سازی |
| **W30-11** | پوشش کامل فایل‌های مصاحبه (`InterviewRecord`) در جایگزینی و حذف سخت کارمند | `InterviewService` خارج از `Document` است و `HardDeleteAsync` فایل‌های مصاحبه را یتیم رها می‌کند | **ناسازگار (۰٪)** | کپی مسیرهای مصاحبه به `DocumentOperationItem` پیش از حذف cascade کارمند و اتصال `InterviewService` به ژورنال |
| **W30-12** | پشتیبانی و تست روی NTFS محلی و (در صورت استفاده از UNC) SMB ویندوز | فقط تست‌های پایهٔ محلی `FileStorageTests` وجود دارد | **ناسازگار (۰٪)** | اجرای مجموعه تست‌های پذیرش W30 (`RECOVERY-FAILURE-TEST-PLAN.md`) روی NTFS/SMB |

### ۳. نقشهٔ راه یکپارچه‌سازی W30 (Integration Roadmap)
1. **گام ۱ (هستهٔ بدون تماس با سرویس‌های کسب‌وکار):** استقرار R1، R2، R3 (ژورنال + گیت + پردازشگر + تست‌های SQL با `FeatureEnabled = 0`).
2. **گام ۲ (لایهٔ انتشار امن W30):** پیاده‌سازی `W30FilePublisher` و `W30PhysicalDeleter` (جایگزین مسیر مستقیم `Promote` / `TryDelete` برای اقلام ژورنال)، پیاده‌سازی `sp_getapplock` و الفبای مسیر v1، و حفظ `DeleteUnreferenced` در حالت غیرمتصل.
3. **گام ۳ (یکپارچه‌سازی Employee و اندیس یکتای `Document`):** تولید `IdempotencyKey` در `AddEmployeePage`، اتصال `EmployeeService.CreateAsync` / `UpdateAsync` (همراه با حفظ تراکنش واحد Self-Assessment)، و افزودن اندیس یکتای فیلترشده روی `Document.StoredRelativePath`.
4. **گام ۴ (یکپارچه‌سازی Department و حذف کرش‌ویندو `_staging/`):** اصلاح `DepartmentService.CreateAsync` / `UpdateAsync` و `AddDepartmentPage` برای حذف commit دو-مرحله‌ای `LogoPath`.
5. **گام ۵ (یکپارچه‌سازی Hard Delete و Interview):** اتصال `EmployeeService.HardDeleteAsync` (با ثبت مسیرهای `InterviewRecord` پیش از cascade)، `DepartmentService.DeleteAsync` و `InterviewService.ReplaceAsync` به ژورنال.
6. **گام ۶ (Startup، ادمین و W31 Cutover):** اتصال `App.xaml.cs` به `DocumentRecoveryGate` و drain گروه‌های باز، صفحهٔ مدیریت `DocumentOperationAlert` (فقط ۳ اقدام مجاز)، اجرای تست‌های پذیرش W30/W31، و در نهایت cutover نگهداری W31 و تصمیم فعال‌سازی `FeatureEnabled`.

---

## بخش G — دفتر ریسک‌ها (Risk Register)

### Blocker (مسدودکنندهٔ شروع پیاده‌سازی یا فعال‌سازی `FeatureEnabled`)
1. **B-01 — فقدان کامل اشیای Git اصلی P1 تا P2.3.2:** هیچ commitی از پیاده‌سازی‌های قبلی در GitHub یا کلون‌های محلی موجود نیست و بین `c52f762` (P1) و `f55814a` (والد P1.1.3) شکاف مستنداتی وجود دارد. **کاهش ریسک:** تصویب رسمی خط پایهٔ جدید (`b1f83b3` یا `19d34c00`) توسط معمار ارشد و بازپیاده‌سازی تمیز با push مستقیم شاخه‌های کد به GitHub.
2. **B-02 — حذف فیزیکی پیش از Commit SQL در سرویس‌های فعلی (`DocumentLinkService`):** `LinkAsync`، `RetireMissing` و `RemoveRows` پیش از `SaveChangesAsync` متد `TryDelete` را اجرا می‌کنند؛ هر rollback موجب از دست رفتن غیرقابل‌بازگشت فایل کاربر می‌شود. **کاهش ریسک:** عدم فعال‌سازی `FeatureEnabled` تا تکمیل W30 و انتقال کامل حذف‌ها به `DeletionCommitted`.
3. **B-03 — Commit مسیر `_staging/` در `DepartmentService.CreateAsync`:** دو `SaveChangesAsync` بدون تراکنش باعث ثبت دائمی مسیر موقت در ستون فعال در صورت کرش می‌شود. **کاهش ریسک:** اولویت بالا در گام ۴ یکپارچه‌سازی.
4. **B-04 — عدم پیاده‌سازی و عدم اجرای تست‌های پذیرش W30 و W31:** هنوز هیچ باینری شامل پروتکل W30 نیست و تست‌های NTFS/SMB و cutover دیتابیس ایزوله اجرا نشده‌اند. **کاهش ریسک:** حفظ `FeatureEnabled = 0` تا عبور کامل تست‌های پذیرش W30/W31.

### Important (مهم — باید در چرخهٔ بازپیاده‌سازی برطرف شود)
1. **I-01 — انتخاب میان `b1f83b3` و `19d34c00` برای خط پایه:** شروع از `19d34c00` بدون ادغام ۱۰ commit مربوط به `DI-007` (`HR-b1f83b3.bundle`) باعث عقب‌ماندگی `EmployeeService` و `GeoService` در مدیریت `IDbContextFactory` و تعارض ادغام آتی می‌شود.
2. **I-02 — دو یافتهٔ Important بازمانده از ممیزی P2.3.2 (دامنهٔ P2.3.3):** (الف) بازگردانی `dbo.Document` در تست C9 باید زمان‌دار/محدود باشد؛ (ب) تمام کلاس‌های تست SQL Recovery باید زیر یک xUnit `[Collection]` مشترک ایزوله شوند. باید مستقیماً در مرحلهٔ R3 لحاظ شوند.
3. **I-03 — نشت دائمی فایل‌های یتیم در `InterviewService` و `EmployeeService.HardDeleteAsync`:** فایل‌های مصاحبه بدون ردیف `Document` و بدون حذف فیزیکی رها می‌شوند و هیچ قفل aggregateی در برابر `HardDeleteAsync` همزمان ندارند.
4. **I-04 — اجرای زندهٔ ۲۳ تست SQL یکپارچگی هنوز انجام نشده است:** تمام گزارش‌های تاریخی P2.3.1/P2.3.2 در حالت آفلاین (با skip شدن همهٔ تست‌های `Sql_*`) بودند؛ رفتار واقعی SQL Server برای رقابت اندیس یکتا و `RowVersion` باید روی دیتابیس ایزوله تأیید شود.
5. **I-05 — سیاست عدم Push شاخه‌های کد در اجراهای قبلی:** علت اصلی از دست رفتن کارهای P1 تا P2.3.2 نگهداری شاخه‌های کد به‌صورت محلی و push کردن فقط `review-package` بود. **کاهش ریسک:** الزام به push شاخهٔ کد واقعی (یا bundle رمزنگاری‌شده) در پایان هر فاز پس از تأیید.

### Deferred (معوق‌شده — مطابق تصمیمات مصوب معماری)
1. **D-01 — سرویس متمرکز فایل (Central File Service):** به‌عنوان تنها نویسندهٔ فضای ذخیره در نسخهٔ v1 معوق است؛ دسترسی مستقیم فایل‌سیستم خارج از برنامه همچنان ریسک باقیمانده است.
2. **D-02 — پاک‌سازی خودکار (Purge) فایل‌های یتیم یا `_staging/`:** در نسخهٔ اول مجاز نیست (`DeleteUnreferenced` غیرمتصل می‌ماند).
3. **D-03 — مسیرهای legacy خارج از الفبای v1 (`[a-z0-9/_.-]`):** به‌صورت خودکار fold نمی‌شوند و به `NeedsManualAttention` هدایت می‌شوند.
4. **D-04 — اقدامات اپراتوری فراتر از سه اقدام مصوب (`RetryPromotion`، `ConfirmPromoted`، `RetryPhysicalDelete`):** همچنان `PENDING ARCHITECT APPROVAL` است.
5. **D-05 — یافته‌های Deferred تست‌های P2.3.1/P2.3.2:** از جمله قفل `Lookup id 241`، بررسی هویت دیتابیس قبل از هر دستور بعدی به‌جای زمان باز شدن context، و تست `Sql_open_owner_conflict_reread_after_the_winner_closes`.


---

## پیوست — commitهای کد منبع جدیدتر داخل `HR-ui-validation.bundle`

این پیوست پس از تهیهٔ گزارش اضافه شده است تا گزینه‌های خط پایه کامل باشند. متن اصلی گزارش بالا تغییر نکرده است.

فایل `docs/ui-validation-bundle/HR-ui-validation.bundle` روی شاخهٔ `docs/ui-validation-bundle` با commit `755740276ced3754169a0b25836c04ba40753862` ذخیره شده است. SHA-256 این فایل `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` است. این bundle شامل commitهای کد منبعی است که از `b1f83b36cd8ac456728066505955cfd3c11d612d` جدیدترند و همه از آن منشعب شده‌اند:

| ref داخل bundle | Commit SHA | والد | تاریخ commit | تغییر نسبت به `b1f83b3` |
| --- | --- | --- | --- | --- |
| `refs/heads/ui-004/department-static-event-lifetime` | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | `b1f83b36cd8ac456728066505955cfd3c11d612d` | 2026-12-17 01:22:41 +0330 | UI-004 |
| `refs/heads/ui-006/department-staff-refresh` | `a2e8015d79de7ba62886c282655422eca81835ff` | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | 2026-12-17 11:22:03 +0330 | UI-006 |
| `refs/heads/ui-006/department-staff-refresh-review-fixes` | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | `a2e8015d79de7ba62886c282655422eca81835ff` | 2026-12-17 12:14:03 +0330 | اصلاحات بازبینی UI-006 |
| `refs/heads/ui-007/department-kpi-refresh` | `44f48dd7fbce96a3ca49103231f1f0858f84767b` | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | 2026-12-17 12:36:58 +0330 | ۴ commit جلوتر از `b1f83b3`؛ فقط `HR/Pages/DepartmentDetailPage.xaml.cs` |
| `refs/heads/ui-005/loginwindow-constructor-injection` | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | `b1f83b36cd8ac456728066505955cfd3c11d612d` | 2026-12-17 01:28:21 +0330 | ۱ commit جلوتر از `b1f83b3`؛ `HR/App.xaml.cs`، `HR/Pages/LoginWindow.xaml.cs` و `HR/Pages/MainWindow.xaml.cs` |

- زنجیرهٔ `2fcfed7`، `a2e8015`، `b270762` و `44f48dd` خطی است. `49283b3` فرزند مستقیم `b1f83b3` است و از `44f48dd` مستقل است. بنابراین UI-007 شامل تغییرات UI-005 نیست. این موضوع در `docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md` روی شاخهٔ `docs/ui-validation-003-hardening` هم آمده است.
- گزارش `docs/ui-validation-001/UI-VALIDATION-001-REPORT.md` و سند `docs/ui-validation-005/WINDOWS-EXECUTION-READINESS.md` اجرای Windows را برای این commitها **BLOCKED** گزارش کرده‌اند.
- در هیچ‌کدام از این commitهای UI، پیاده‌سازی Recovery دیده نشد.
- بخش A این گزارش فقط `19d34c005fe3c76df2b0d0dd775ecd356c87a449` و `b1f83b36cd8ac456728066505955cfd3c11d612d` را به‌عنوان گزینه آورده بود. اینکه commitهای UI-005 و UI-007 وارد خط پایهٔ جدید شوند یا نه، برای تصمیم معمار ارشد باقی می‌ماند.

گزارش جداگانهٔ `TASK-FILE-INTEGRITY-AUDIT-001.md` نیز در همین پوشه قرار دارد. آن گزارش کد شاخهٔ `master` با commit `a246f36e0b40e6f2ba54ddb741b2808ed51f9045` را ممیزی کرده است. بخش F این گزارش چرخهٔ فایل را روی `19d34c005fe3c76df2b0d0dd775ecd356c87a449` بررسی کرده است. این دو گزارش مبنای کد یکسانی ندارند.


---

## وضعیت نهایی

**READY FOR CHIEF ARCHITECT BASELINE DECISION**
