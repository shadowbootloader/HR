# گزارش ممیزی یکپارچگی فایل و انطباق با پروتکل W30 — TASK-FILE-INTEGRITY-AUDIT-001

**مالک ممیزی:** Grok Main — File Integrity & W30 Audit  
**نقش:** Senior Backend Engineer / File Integrity Auditor  
**سطح دسترسی:** Read-only audit (بدون تغییر کد، بدون کامیت، بدون اتصال به SQL، بدون عملیات فیزیکی روی فایل‌های برنامه)  
**تاریخ ممیزی:** 2026-12-18 (America/Los_Angeles, UTC-8)

---

## شناسنامه مخزن، شاخه ممیزی‌شده و وضعیت شواهد

| مورد | مقدار تاییدشده |
| --- | --- |
| مخزن هدف | `https://github.com/shadowbootloader/HR` |
| شاخه پیش‌فرض ممیزی‌شده (منبع حقیقت کد جاری) | `master` |
| Commit SHA ممیزی‌شده (`master`) | `a246f36e0b40e6f2ba54ddb741b2808ed51f9045` (2026-11-19T08:55:34Z — Merge pull request #17) |
| تعداد کل شاخه‌های مخزن | 85 شاخه |
| منبع مشخصات مصوب پروتکل W30 | شاخه `di-007-8-4-6/review-package` (`025d3e904967aeeb8038207f64762001f26727ad`): فایل‌های `docs/di-007-8-4/W30-SAFE-PUBLICATION-PROTOCOL.md` و `docs/di-007-8-4/W30-W31-FINAL-CLOSURE-ADDENDUM.md` |
| وضعیت شاخه‌های `recovery-p2-*` | بسته‌های بازبینی ادغام‌نشده در `master` (از جمله `recovery-p2-2/review-package` با SHA `a15b2804a5ccd4cb03b84164e38052a77a8bf3ec` و `recovery-p2-3-2/review-package` با SHA `2a9471a9c090508efb9689180f13649324431de6`). حتی در این بسته‌های ادغام‌نشده نیز `RecoveryFileBoundary.Publish` و `Delete` با `NotSupportedException` پیاده‌سازی نشده‌اند. |

### تفکیک صریح حقایق تاییدشده، فرضیات و شواهد در دسترس‌نبوده

- **حقایق تاییدشده (Verified Facts):**
  - کد جاری در شاخه `master` (`a246f36e0b40e6f2ba54ddb741b2808ed51f9045`) به طور مستقیم از طریق GitHub API خوانده و خط‌به‌خط بررسی شده است (313 فایل).
  - متن کامل پروتکل مصوب W30 از شاخه `di-007-8-4-6/review-package` در همین مخزن استخراج و مبنای تطبیق قرار گرفته است.
  - در شاخه `master` هیچ‌گونه جدول ژورنال بازیابی (`DocumentOperationGroup`، `DocumentOperationItem`، `DocumentStorageControl`)، قفل `sp_getapplock`، فایل موقت `.partial`، یا سرویس بازیابی وجود ندارد.
  - حتی در بسته‌های بازبینی ادغام‌نشده `recovery-p2-*` و شواهد کمکی محلی (`/workspace/recovery-check`)، لایه فیزیکی W30 پیاده‌سازی نشده است (`RecoveryFileBoundary.NotInThisBuild`) و `FeatureEnabled` به‌طور پیش‌فرض `false` (`0`) است.
- **شواهد در دسترس‌نبوده (Unavailable Evidence):**
  - شاخه‌های کدی که در گزارش‌های `recovery-p2-*` به آن‌ها اشاره شده (مانند `recovery-p2-2/sql-journal-processor` با کامیت `a7b55f7a` یا `recovery-p2-3-2/sql-test-safety-fixes` با کامیت `69bf6278`) به GitHub پوش نشده‌اند و صرفاً بسته‌های بازبینی (`docs/recovery-*`) روی شاخه‌های `review-package` موجودند.
  - وضعیت دیتابیس عملیاتی SQL Server (وجود مسیرهای legacy واقعی، Collation دیتابیس، ایندکس‌های بالفعل، و داده‌های موجود) بدون اتصال به SQL قابل بررسی نیست و مفروض گرفته نشده است.
  - رفتار واقعی فایل‌سیستم NTFS و SMB و آزمون‌های پذیرش W30 روی محیط هدف هنوز اجرا نشده‌اند (این موضوع در بخش `Not tested` سند `W30-SAFE-PUBLICATION-PROTOCOL.md` نیز صراحتاً ذکر شده است).

---

## A. File Lifecycle Inventory

فهرست کامل اجزای درگیر در چرخه حیات فایل و اسناد در شاخه `master` (`a246f36e0b40e6f2ba54ddb741b2808ed51f9045`):

### 1. سرویس‌های هسته فایل و ذخیره‌سازی (`HR.Core/Services/Files/`)

| فایل / کلاس | مسئولیت و عملیات کلیدی |
| --- | --- |
| `HR.Core/Services/Files/FileStorageService.cs` (`FileStorageService`, `StoredFile`, `FileKind`) | مدیریت فیزیکی فایل‌ها زیر ریشه قابل تنظیم (`HR_FILE_STORAGE` → `appsettings.json:FileStorage:RootPath` → `CommonApplicationData\HRSuite\files`). متدها: `Stage` (کپی به `_staging/{Guid}{ext}` و ساخت `.meta.json`)، `Promote` (انتقال از `_staging` یا کپی از مسیر خارجی به `{owner}/{Guid}{ext}` + `MoveMeta`)، `FullPath` (حل مسیر نسبی و fallback به `%AppData%\HRSuite\Media\{filename}`)، `TryDelete` (حذف مستقیم فایل و `.meta.json`)، `DeleteUnreferenced` (اسکن کل پوشه Root و حذف هر فایلی که در مجموعه ورودی نباشد — در حال حاضر بدون caller تولیدی)، `ComputeHash` (SHA-256)، `MatchingPath` (جستجوی اولین ردیف غیرحذف‌شده با هش یکسان). |
| `HR.Core/Services/Files/DocumentLinkService.cs` (`DocumentLinkService`) | همگام‌سازی پیوند فایل‌های کارمند (`SyncEmployeeAsync`) و لوگوی دپارتمان (`SyncDepartmentLogoAsync`) با جدول `Document`. شامل `LinkAsync` (محاسبه SHA-256، حذف فوری فایل مرحله‌ای در حالت تکراری، فراخوانی `_storage.Promote` و درج ردیف `Document`)، `RetireMissing` (تنظیم `IsDeleted = true` و حذف فیزیکی فوری فایل از دیسک)، و `RemoveEmployeeAsync` / `RemoveDepartmentAsync` (حذف ردیف‌های `Document` و حذف فیزیکی فوری فایل‌ها). |
| `HR.Core/Services/Files/InterviewService.cs` (`InterviewService`, `InterviewDraft`) | فهرست‌کردن (`ListAsync`) و جایگزینی کامل (`ReplaceAsync`) رکوردهای مصاحبه کارمند. مسیرهای `TranscriptPath` و `AudioPath` را مستقیماً از طریق `FileStorageService.Promote` به `employees/{employeeId:N}/interviews` منتقل می‌کند و `DocumentLinkService` را کاملاً دور می‌زند. |

### 2. سرویس‌های دامنه و داده (`HR.Core/Services/Data/`)

| فایل / کلاس | مسئولیت مرتبط با فایل |
| --- | --- |
| `HR.Core/Services/Data/EmployeeService.cs` (`EmployeeService`) | فراخوانی `new DocumentLinkService().SyncEmployeeAsync(_db, employee)` در `CreateAsync` (:220) و `UpdateAsync` (:366) **پیش از** آغاز تراکنش SQL؛ فراخوانی `RemoveEmployeeAsync` در `HardDeleteAsync` (:535) **پیش از** `SaveChangesAsync` (:569). `SoftDeleteAsync` (:473) و `RestoreAsync` (:573) فقط پرچم `Employee.IsDeleted` را تغییر می‌دهند و به فایل‌ها دست نمی‌زنند. |
| `HR.Core/Services/Data/DepartmentService.cs` (`DepartmentService`) | فراخوانی `SyncDepartmentLogoAsync` در `CreateAsync` (:131 — **میان دو `SaveChangesAsync` بدون تراکنش**) و `UpdateAsync` (:231 — **پیش از `SaveChangesAsync` بدون تراکنش**). در `DeleteAsync` (:292) فراخوانی `RemoveDepartmentAsync` پیش از `SaveChangesAsync`. |
| `HR.Core/Services/Data/EmployeePhotos.cs` (`EmployeePhotos`) | استخراج مسیر عکس پرسنلی از مجموعه `PersonFile` با جستجوی عنوان شامل `«عکس»` در `FileType.Title`. |

### 3. موجودیت‌ها، DbContext و جداول SQL (`HR.Core/Data/` و `HR/DB/`)

| موجودیت / کلاس | جدول SQL و ستون‌های مرتبط با فایل | رفتار کلید خارجی و نکات کلیدی |
| --- | --- | --- |
| `Document` (`HR.Core/Data/Entities/Document.cs`) | `dbo.Document`: `StoredRelativePath` (`nvarchar(500)`), `OriginalFileName` (`nvarchar(260)`), `ContentType` (`nvarchar(127)`), `SizeBytes` (`bigint`), `Sha256` (`char(64)`), `IsDeleted` (`bit`) | FK به `Employee`, `Department`, `DocumentType` با `DeleteBehavior.NoAction` (`PersonnelDbContext.cs:615-617`). هیچ ایندکس یکتا روی `StoredRelativePath` یا `(EmployeeId, Sha256)` وجود ندارد. |
| `DocumentType` (`HR.Core/Data/Entities/Document.cs`) | `dbo.DocumentType`: `DocumentTypeId`, `Title` (`nvarchar(50)`, Unique) | نوع سند را بر اساس عنوان تطبیق می‌دهد (`RequireTypeIdAsync`). |
| `PersonFile` (`HR.Core/Data/Entities/ChildEntities.cs:272`) | `dbo.PersonFile`: `PersonFileId`, `EmployeeId`, `RelatedPersonId`, `FileTypeId`, `FileAddress` (`nvarchar(500)`), `FileSize` (`bigint`) | همچنین توسط `Education.CertificateFileId`, `Course.CertificateFileId`, `EmployeeLanguage.CertificateFileId`, `EmployeeSoftware.CertificateFileId` ارجاع داده می‌شود. |
| `Department` (`HR.Core/Data/Entities/Department.cs:16`) | `dbo.Department`: `LogoPath` (`nvarchar(500)`, nullable) | در `PersonnelDbContext.cs:258` نگاشت شده است. |
| `InterviewRecord` (`HR.Core/Data/Entities/InterviewRecord.cs`) | `dbo.InterviewRecord`: `TranscriptPath` (`nvarchar(500)`), `AudioPath` (`nvarchar(500)`) | FK به `Employee` با `DeleteBehavior.Cascade` (`PersonnelDbContext.cs:741`). هیچ پیوندی به `dbo.Document` ندارد. |
| `PersonnelDbContext` (`HR.Core/Data/PersonnelDbContext.cs`) | `DbSet<Document>`, `DbSet<DocumentType>`, `DbSet<PersonFile>`, `DbSet<FileType>`, `DbSet<Department>`, `DbSet<InterviewRecord>` | هیچ DbSet یا جدولی برای ژورنال بازیابی W30 در `master` وجود ندارد. |
| `HR/DB/DbScript.sql` | اسکریپت کامل ساخت جداول SQL Server | تعاریف `[dbo].[Document]` (:624), `[dbo].[DocumentType]` (:648), `[dbo].[PersonFile]` (:1235), `[dbo].[InterviewRecord]` (:1120), `[dbo].[Department]` (:580). |

### 4. لایه نگاشت و نقاط ورود رابط کاربری (UI Entry Points — `HR/`)

| فایل / کلاس | نقش در چرخه فایل |
| --- | --- |
| `HR/Services/ImagePicker.cs` (`ImagePicker`) | نقطه ورود انتخاب فایل برای عکس (`Pick`) و مدرک (`PickDocument`) از طریق `OpenFileDialog`؛ بلافاصله `FileStorageService.Load().Stage(dialog.FileName, kind)` را صدا می‌زند و `RelativePath` (`_staging/...`) برمی‌گرداند. همچنین `Load` و `Preview` برای خواندن تصویر از دیسک. |
| `HR/Services/Data/Mapping/PersonFileChildMapper.cs` | تبدیل 7 مسیر فایل روی `EmployeeProfile` (عکس پرسنلی، کارت ملی، شناسنامه، پایان خدمت، رزومه، مدرک تحصیلی، مدرک دوره) به موجودیت‌های `PersonFile`. |
| `HR/Services/Data/EmployeeMapper.cs` | بازنگاشت معکوس `PersonFile` به مسیرهای `EmployeeProfile` (:418-428, :554-557). |
| `HR/Controls/AddEmployees/BasicInfo.xaml.cs` | آپلود عکس پرسنلی (`ImagePicker.Pick`) و کارت ملی / شناسنامه / پایان خدمت (`ImagePicker.PickDocument`). |
| `HR/Controls/AddEmployees/Supplementary.xaml.cs` | آپلود رزومه (`ImagePicker.PickDocument`). |
| `HR/Controls/AddEmployees/EducationInfo.xaml.cs` | آپلود مدرک تحصیلی (`ImagePicker.PickDocument`). |
| `HR/Controls/AddEmployees/TrainingCourse.xaml.cs` | آپلود مدرک دوره آموزشی (`ImagePicker.PickDocument`). |
| `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` | انتخاب مستقیم فایل متن و صوت مصاحبه با `OpenFileDialog` و فراخوانی مستقیم `FileStorageService.Load().Stage(...)` (:51, :58) و ذخیره‌سازی پس از ذخیره کارمند از طریق `PersistAsync` (:29-45). |
| `HR/Pages/AddEmployeePage.xaml.cs` | هماهنگ‌کننده ذخیره کارمند (`CreateAsync` / `UpdateAsync`) و سپس فراخوانی جداگانه `InterviewInfo.PersistAsync` (:221-232) خارج از تراکنش کارمند. |
| `HR/Pages/AddDepartmentPage.xaml.cs` | انتخاب لوگوی دپارتمان با `ImagePicker.Pick` (:272) و ارسال به `DepartmentService.CreateAsync` / `UpdateAsync`. |
| `HR/Controls/EmployeeRowControl.xaml.cs` | نقاط ورود حذف نرم (`SoftDeleteAsync` :130)، بازیابی (`RestoreAsync` :154) و حذف فیزیکی کارمند (`HardDeleteAsync` :186). |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | نقطه ورود حذف دپارتمان (`DepartmentService.DeleteAsync` :231) و نمایش لوگو. |
| `HR/Pages/EmployeOverview.xaml.cs`، `ProfileHeaderControl.xaml.cs`، `DepartmentCardControl.xaml.cs`، `EmployeeListPage.xaml.cs` | خواندن و نمایش عکس پرسنلی، لوگوی دپارتمان و پخش صوت مصاحبه (`FileStorageService.Load().FullPath`). |

### 5. تنظیمات و تست‌های موجود روی `master`

- `HR/appsettings.json`: `FileStorage.RootPath` مقدار خالی `""` دارد؛ بنابراین به‌طور پیش‌فرض از `%ProgramData%\HRSuite\files` استفاده می‌شود مگر اینکه متغیر محیطی `HR_FILE_STORAGE` تنظیم شده باشد.
- `HR.Tests/FileStorageTests.cs`: پوشش محدود روی `Stage`، رد پسوند/حجم غیرمجاز، `Promote` + `DeleteUnreferenced` و `MatchingPath`.
- `HR.Tests/EmployeeFileFlowTests.cs`: تست یکپارچه پایه روی ذخیره رزومه/کارت ملی و عدم تکرار در جایگزینی و حذف. هیچ تست همزمانی، کرش، قفل، یا W30 وجود ندارد.

---

## B. Lifecycle Map

نقشه گام‌به‌گام تعاملات UI، فایل‌سیستم (FS) و پایگاه داده (DB) در هر عملیات:

### 1. انتخاب و مرحله‌سازی فایل (Upload / Selection & Staging)
1. **UI:** کاربر در یکی از کنترل‌های `BasicInfo`، `Supplementary`، `EducationInfo`، `TrainingCourse`، `AddDepartmentPage` (از طریق `ImagePicker`) یا `InterviewInfo` (مستقیماً با `OpenFileDialog`) فایلی را انتخاب می‌کند.
2. **FS (`FileStorageService.Stage` → `CopyInto`, خطوط 81-85 و 206-228):**
   - بررسی وجود فایل منبع، مجاز بودن پسوند (توجه: `IsAllowed` در خط 285 پسوندهای تصویر را برای همه انواع `FileKind` از جمله `Audio` و `Document` مجاز می‌داند)، و اندازه (`1..10MB` برای تصویر، `1..20MB` برای سند/صوت).
   - تولید مسیر `_staging/{Guid:N}{ext}` زیر `Root`.
   - اجرای `File.Copy(sourcePath, destination, overwrite: false)` بدون `Flush(flushToDisk: true)`.
   - محاسبه SHA-256 از فایل کپی‌شده (`Describe` → `ComputeHash`) و نوشتن فایل جانبی `.meta.json` با `File.WriteAllText` (غیر اتمیک و بدون حفاظت بازنویسی).
3. **DB:** هیچ رکوردی در دیتابیس ثبت نمی‌شود. اگر کاربر فرم را ببندد یا منصرف شود یا چند بار فایل انتخاب کند، تمام فایل‌های قبلی در `_staging/` برای همیشه به‌صورت **Orphan** باقی می‌مانند.

### 2. ایجاد یا ویرایش کارمند (Employee Create / Update — Promotion & Retirement)
1. **UI (`AddEmployeePage.SaveBtn_Click`):** فرم به `EmployeeProfile` جمع‌آوری، توسط `EmployeeMapper` + `PersonFileChildMapper` به `Employee` تبدیل و به `EmployeeService.CreateAsync` یا `UpdateAsync` ارسال می‌شود.
2. **در `UpdateAsync` (:314):** `ReplaceChildren` تمام `PersonFile`های قدیمی کارمند را در EF به حالت `Deleted` می‌برد و رکوردهای جدید (با `PersonFileId` جدید و `FileAddress` فعلی یا `_staging/...`) را `Added` می‌کند.
3. **FS + EF Tracked State (`DocumentLinkService.SyncEmployeeAsync`, پیش از تراکنش DB — `EmployeeService.cs:220, 366`):**
   - خواندن تمام ردیف‌های `Document` مربوط به `EmployeeId` (بدون قفل SQL).
   - برای هر `PersonFile`:
     - اگر فایل روی دیسک نباشد (:39-43): مسیر خام (حتی اگر وجود نداشته باشد یا `_staging` باشد) به `live` اضافه می‌شود و رد می‌شود!
     - در غیر این صورت `LinkAsync` اجرا می‌شود:
       - محاسبه SHA-256 از فایل روی دیسک.
       - مقایسه با `documents` همان کارمند از طریق `MatchingPath` (فقط در محدوده همان کارمند).
       - **شاخه تکراری (Same-hash reuse، خطوط 122-128):** اگر هش مشابه در `documents` پیدا شود و مسیرها متفاوت باشند، **بلافاصله `_storage.TryDelete(storedPath)`** اجرا می‌شود (پیش از `SaveChangesAsync`) و ردیف `Document` موجود برگردانده می‌شود؛ بدون بررسی وجود فیزیکی یا تطابق هش فایل مقصدِ `duplicatePath`!
       - **شاخه جدید (Promotion، خطوط 130-149):** فراخوانی `_storage.Promote(storedPath, "employees/{id:N}")`:
         - اگر فایل زیر `Root` باشد: `File.Move(full, destination)` (دوآرگومانی؛ بین درایو/junction متفاوت می‌تواند به خطا بخورد و فایل موقت در پوشه مقصد ندارد).
         - اگر فایل بیرون `Root` باشد (مسیر مطلق یا legacy در `%AppData%`): `File.Copy(full, destination, overwrite: false)` (غیر اتمیک!).
         - اجرای `MoveMeta`: اگر `.meta.json` در مقصد باشد **ابتدا حذف** و سپس move می‌شود (:333-334).
         - افزودن ردیف جدید `Document` به `db.Documents`.
     - به‌روزرسانی `file.FileAddress` و `file.FileSize`.
   - **بازنشستگی و حذف فیزیکی (`RetireMissing`, خطوط 152-165):** برای هر `Document` غیرحذف‌شده که مسیرش در `live` نیست، `IsDeleted = true` تنظیم می‌شود و اگر ردیف غیرحذف‌شده دیگری در همان لیست محلی کارمند با آن مسیر نباشد، **بلافاصله `_storage.TryDelete` روی دیسک اجرا می‌شود — پیش از `BeginTransactionAsync` و `SaveChangesAsync`!**
4. **DB Transaction (`EmployeeService.cs:224-230, 370-375`):**
   - شروع تراکنش SQL، اجرای `SaveChangesAsync`، ثبت `SelfAssessment` و `tx.CommitAsync()`.
   - **نقص بحرانی:** اگر `SaveChangesAsync` یا `RecordSelfAssessmentAsync` شکست بخورد و تراکنش rollback شود، فایل‌های قدیمی کارمند قبلاً از دیسک پاک شده‌اند و فایل‌های promote شده جدید به عنوان Orphan روی دیسک می‌مانند.

### 3. ایجاد یا ویرایش دپارتمان (Department Create / Update — Logo Sync)
- **`CreateAsync` (`DepartmentService.cs:129-133`):**
  1. `_db.Departments.Add(department)` و **`SaveChangesAsync()` اول** (بدون تراکنش صریح!) — در این لحظه `Department.LogoPath` با مقدار `_staging/...` در SQL commit می‌شود تا `DepartmentId` (ستون `IDENTITY`) تولید شود!
  2. فراخوانی `SyncDepartmentLogoAsync` (انتقال فایل به `departments/{DepartmentId}/...` و حذف فوری لوگوی قبلی در صورت وجود).
  3. **`SaveChangesAsync()` دوم** برای ثبت مسیر جدید و ردیف `Document`.
  - کرش یا خطا بین گام 1 و 3 باعث ماندگاری مسیر `_staging/...` در ستون committed `Department.LogoPath` می‌شود.
- **`UpdateAsync` (`DepartmentService.cs:231-232`):**
  1. فراخوانی `SyncDepartmentLogoAsync` (تغییر فایل‌سیستم و حذف فوری لوگوی قدیمی) **پیش از** `SaveChangesAsync()` و **بدون تراکنش صریح**.
  2. اجرای `SaveChangesAsync()`. در صورت شکست DB، لوگوی قدیمی از دست رفته است.

### 4. ثبت مصاحبه‌ها (Interview Transcript / Audio)
1. **UI (`AddEmployeePage.cs:222-232` → `InterviewInfo.PersistAsync`):** پس از اتمام تراکنش کارمند، در یک `DbContext` و عملیات کاملاً جداگانه اجرا می‌شود.
2. **DB + FS (`InterviewService.ReplaceAsync`, خطوط 44-66):**
   - خواندن و حذف همه `InterviewRecord`های قبلی کارمند در EF (`RemoveRange`).
   - برای هر draft، فراخوانی `Promote(path, "employees/{employeeId:N}/interviews")`:
     - اگر فایل روی دیسک نباشد (:72)، مسیر خام را عیناً در DB ذخیره می‌کند (ایجاد ارجاع شکسته).
     - اگر موجود باشد، مستقیماً `_storage.Promote` را صدا می‌زند (بدون ایجاد ردیف `Document`، بدون ثبت SHA-256، بدون deduplication).
   - اجرای `SaveChangesAsync()` بدون تراکنش صریح.
   - فایل‌های مصاحبه‌های حذف‌شده یا جایگزین‌شده **هرگز** از دیسک پاک نمی‌شوند.

### 5. حذف کارمند و دپارتمان (SoftDelete, Restore, HardDelete, Department Delete)
- **`EmployeeService.SoftDeleteAsync` (:473) و `RestoreAsync` (:573):** فقط `Employee.IsDeleted` را تغییر می‌دهند؛ فایل‌ها و `Document`ها دست‌نخورده می‌مانند.
- **`EmployeeService.HardDeleteAsync` (:484-571):**
  1. فراخوانی `DocumentLinkService.RemoveEmployeeAsync` (:535) → `db.Documents.RemoveRange(documents)` و **حذف فیزیکی فوری** تمامی فایل‌های `StoredRelativePath` روی دیسک (:175-177) **بدون بررسی Live-Reference در سایر جداول و پیش از `SaveChangesAsync`**.
  2. حذف سایر childها و `Employee` و اجرای `SaveChangesAsync()` (:569) بدون تراکنش صریح.
  3. جدول `InterviewRecord` از طریق `ON DELETE CASCADE` در SQL حذف می‌شود، اما فایل‌های `TranscriptPath` و `AudioPath` آن هرگز پاک نمی‌شوند (Orphan دائمی).
- **`DepartmentService.DeleteAsync` (:269-296):**
  1. فراخوانی `RemoveDepartmentAsync` (:292) → حذف فیزیکی فوری لوگوی دپارتمان **پیش از** `SaveChangesAsync()` (:294) و بدون بررسی Live-Reference.
  2. اگر `SaveChangesAsync()` شکست بخورد (مثلاً خطای FK همزمان)، فایل لوگو قبلاً از دیسک پاک شده است.

### 6. پاکسازی فایل‌های بی‌مرجع، خواندن/پیش‌نمایش و بازیابی
- **`FileStorageService.DeleteUnreferenced` (:161-186):** هیچ فراخوانی در کد تولیدی ندارد (فقط در `FileStorageTests`). در صورت فراخوانی، کل `Root` (شامل `_staging/` و فایل‌های در حال آپلود کاربران دیگر!) را بدون قفل و بدون بررسی کل جداول پاک می‌کند.
- **خواندن و پیش‌نمایش (`ImagePicker.Load`, `FullPath`):** مسیر نسبی را زیر `Root` بررسی می‌کند و در صورت نبود، به `%AppData%\HRSuite\Media\{filename}` رجوع می‌کند (:130-135). اگر مسیر مطلق باشد (:124-125) عیناً برمی‌گرداند (بدون اعتبارسنجی محدوده `Root`).
- **Retry / Idempotency / Recovery:** در شاخه `master` هیچ کلید idempotency، جدول ژورنال، lease، یا مکانیزم retry/recovery وجود ندارد.

---

## C. W30 Compliance Matrix

مقایسه پیاده‌سازی جاری در شاخه `master` (`a246f36e0b40e6f2ba54ddb741b2808ed51f9045`) با تک‌تک الزامات پروتکل مصوب W30 (برگرفته از `W30-SAFE-PUBLICATION-PROTOCOL.md`، `W30-W31-FINAL-CLOSURE-ADDENDUM.md` و قیدهای معماری ابلاغ‌شده):

| # | الزام پروتکل W30 | پیاده‌سازی جاری (`master`) | شواهد (File / Class / Method / Line) | وضعیت | کار باقیمانده (Missing Work) |
| --- | --- | --- | --- | --- | --- |
| W30-01 | **Same-directory staging / Attempt file:** نوشتن فایل موقت با نام `{ItemId:N}.{LeaseVersion}.partial` در همان پوشه و حجم مقصد (نه `_staging/`) با `FileMode.CreateNew` | فایل در پوشه جداگانه `_staging/{Guid:N}{ext}` کپی می‌شود و سپس مستقیماً به پوشه مالک منتقل/کپی می‌گردد. هیچ فایل `.partial` با `ItemId` و `LeaseVersion` وجود ندارد. | `FileStorageService.cs`: `Stage` (:81-85), `CopyInto` (:220-223), `Promote` (:107-115) | **FAIL** | ایجاد لایه انتشار W30 که بایت‌های مرحله‌ای را در پوشه مقصد با الگوی `{ItemId:N}.{LeaseVersion}.partial` و `FileMode.CreateNew` بنویسد و در retry همان lease از فایل معتبر موجود استفاده مجدد کند. |
| W30-02 | **Flush و تایید SHA-256 پیش از انتشار:** `Flush(flushToDisk: true)`، بستن handle، بازخوانی فایل موقت و تطبیق SHA-256 با `ContentHash` | `File.Copy` بدون `Flush(flushToDisk: true)` است. در `Describe` اگر `.meta.json` هش داشته باشد، فایل دوباره هش نمی‌شود (:237). هیچ تطبیقی با `ContentHash` ژورنال وجود ندارد. | `FileStorageService.cs`: `CopyInto` (:223-226), `Describe` (:237), `ComputeHash` (:188-193) | **FAIL** | استفاده از `FileStream` با `Flush(flushToDisk: true)`، بستن stream، محاسبه مجدد SHA-256 از دیسک و مقایسه با `ContentHash`؛ در صورت عدم تطابق، حذف اختصاصی همان `.partial` با open انحصاری. |
| W30-03 | **انتشار اتمیک `File.Move(..., overwrite: false)` بدون fallback کپی:** استفاده صریح از `File.Move(attemptPath, finalPath, overwrite: false)` و ممنوعیت `File.Copy` روی نام نهایی | `Promote` از `File.Move(full, destination)` دوآرگومانی برای فایل‌های زیر `Root` و از `File.Copy(..., overwrite: false)` (غیر اتمیک!) برای فایل‌های خارج از `Root` استفاده می‌کند (:111-114). | `FileStorageService.cs`: `Promote` (:111-115) | **FAIL** | جایگزینی مسیر انتشار ژورنال با `File.Move(attemptPath, finalPath, overwrite: false)`؛ مدیریت `ERROR_ALREADY_EXISTS` (هش فایل موجود)، `ERROR_NOT_SAME_DEVICE` (خطا بدون کپی) و `ERROR_SHARING_VIOLATION` (retry). |
| W30-04 | **حفاظت فایل جانبی `.meta.json` بدون بازنویسی:** عدم اجرای `MoveMeta`، نوشتن بدون overwrite، و ارجاع تعارض به `NeedsManualAttention` | `MoveMeta` در خط 333 فایل `.meta.json` موجود در مقصد را **حذف** و سپس جایگزین می‌کند. `WriteMeta` با `File.WriteAllText` بدون محافظت بازنویسی می‌نویسد. | `FileStorageService.cs`: `MoveMeta` (:328-335), `WriteMeta` (:303-312) | **FAIL** | حذف استفاده از `MoveMeta` در انتشار W30؛ پیاده‌سازی ایجاد `.meta.json` با `CreateNew` و بررسی تطابق فیلدها در صورت وجود و escalation تعارض به `NeedsManualAttention`. |
| W30-05 | **نرمال‌سازی و اعتبارسنجی مسیر متعارف v1 (Canonical Path):** نسبی، فقط `/`، کاراکترهای `[a-z0-9/_.-]` با ASCII lower-fold، بدون `.` / `..` / نام دستگاه‌های ویندوز (`con`, `nul`, `com1..9`, `lpt1..9`)، طول 1..500 | `CombineSafe` فقط `..` و خروج از `Root` را چک می‌کند (:268-278). `FullPath` مسیرهای مطلق (`Path.IsPathRooted`) را بدون چک برمی‌گرداند (:124-125). `Normalize` در `DocumentLinkService` فقط `\` را به `/` تبدیل و `/` ابتدا را حذف می‌کند (:207). هیچ بررسی ASCII، نام دستگاه ویندوز یا طول وجود ندارد. | `FileStorageService.cs`: `CombineSafe` (:266-281), `FullPath` (:120-136); `DocumentLinkService.cs`: `Normalize` (:207) | **PARTIAL** | پیاده‌سازی اعتبارسنج مسیر متعارف v1 (`JournalPath` / canonicalizer) مطابق مشخصات دقیق W30 و تفکیک مسیرهای متعارف از مسیرهای legacy. |
| W30-06 | **قفل انحصاری مسیر برای تغییر ارجاع و حذف (`sp_getapplock`):** کلید `hr-file:<canonical>` یا `hr-file#<sha256>` برای طول >255، مرتب‌سازی ordinal، تایم‌اوت 10000ms، `Transaction` برای commit ارجاع و `Session` برای حذف | هیچ‌گونه قفل پایگاه داده (`sp_getapplock`)، قفل بین‌پروسسی یا همگام‌سازی روی مسیر فایل در کل کدبیس وجود ندارد. | `DocumentLinkService.cs`, `FileStorageService.cs`, `EmployeeService.cs`, `DepartmentService.cs`, `InterviewService.cs` | **FAIL** | پیاده‌سازی سرویس قفل متعارف `sp_getapplock` (حالت‌های `Transaction` و `Session`، مرتب‌سازی ordinal، هش SHA-256 برای کلیدهای بلندتر از 255 کاراکتر) و الزام همه نویسندگان و حذف‌کنندگان به استفاده از آن. |
| W30-07 | **تایید وجود و SHA-256 زیر قفل تراکنش پیش از ثبت هر ارجاع فعال:** اعمال روی تمام 5 ستون (`PersonFile.FileAddress`, `Document.StoredRelativePath`, `Department.LogoPath`, `InterviewRecord.TranscriptPath`, `InterviewRecord.AudioPath`) | هیچ‌یک از 5 نویسنده زیر قفل تراکنش، وجود فایل و تطابق SHA-256 را بررسی نمی‌کنند. `SyncEmployeeAsync` (:39-43) و `InterviewService.Promote` (:72) در صورت نبود فایل، مسیر نامعتبر را حفظ می‌کنند! | `DocumentLinkService.cs:39-43, 122-128`; `InterviewService.cs:68-74`; `EmployeeService.cs:220, 366`; `DepartmentService.cs:131, 231` | **FAIL** | افزودن مرحله تایید فایل و SHA-256 پس از اخذ قفل تراکنش و پیش از به‌روزرسانی ستون ارجاع در هر 5 مسیر نوشتن؛ در صورت خطا، rollback تراکنش ارجاع و حفظ ارجاع قبلی. |
| W30-08 | **بررسی Live-Reference پیش از حذف فیزیکی همراه با قفل و Handle انحصاری:** اخذ `sp_getapplock` (Session) + بازکردن با `FileShare.None` + کوئری همزمان هر 5 ستون committed + unlink از طریق `FileDispositionInfo` و سپس `sp_releaseapplock` | `RetireMissing` فقط لیست `documents` همان کارمند/دپارتمان را در حافظه چک می‌کند (:157-160). `RemoveRows` (:167-178) و `LinkAsync` (:125) **هیچ** بررسی Live-Reference انجام نمی‌دهند و مستقیم `File.Delete` می‌زنند. هیچ `FileShare.None` یا handle unlink وجود ندارد. | `DocumentLinkService.cs`: `RetireMissing` (:152-165), `RemoveRows` (:167-178), `LinkAsync` (:125); `FileStorageService.cs`: `TryDelete` (:138-159) | **FAIL** | پیاده‌سازی پروتکل 6-گامی حذف W30: session applock → open با `FileShare.None` → بررسی SQL روی هر 5 ستون committed → تنظیم delete disposition روی همان handle → بستن handle → `sp_releaseapplock`. |
| W30-09 | **ایمنی استفاده مجدد با هش یکسان (Same-hash reuse):** دو-فازی از طریق ژورنال (`AwaitingPromotion -> ReferenceSwitched`) زیر applock، بدون `TryDelete` پیش از commit و با تایید فایل/هش کاندیدا | در `LinkAsync` (:122-128)، فایل مرحله‌ای بلافاصله پیش از `SaveChangesAsync` حذف می‌شود (:125)، وجود فیزیکی یا هش فایل کاندیدا چک نمی‌شود، و همه چیز پیش از تراکنش انجام می‌گیرد. | `DocumentLinkService.cs`: `LinkAsync` (:117-128) | **FAIL** | انتقال منطق same-hash reuse به پردازشگر ژورنال در تراکنش دوم زیر applock روی مسیر کاندیدا، تایید وجود/SHA-256، ثبت `PendingDeletePath` برای فایل مرحله‌ای، و fallback خودکار به انتشار مسیر اصلی در صورت miss. |
| W30-10 | **ممنوعیت جایگزینی خاموش ارجاع معتبر با محتوای مفقود یا نامتطابق:** عدم حذف/جایگزینی در صورت نبود فایل یا عدم تطابق هش و escalation به `NeedsManualAttention` | در `SyncEmployeeAsync` (:39-43) و `InterviewService` (:72) فایل مفقود بدون خطا پذیرفته می‌شود. در `SyncDepartmentLogoAsync` (:81-86) اگر `LinkAsync` برای لوگوی جدید `null` برگرداند (فایل مفقود)، `live` خالی می‌ماند و `RetireMissing` لوگوی معتبر قبلی را `IsDeleted=true` و **حذف فیزیکی** می‌کند! | `DocumentLinkService.cs`: `SyncEmployeeAsync` (:39-43), `SyncDepartmentLogoAsync` (:70-89); `InterviewService.cs`: `Promote` (:71-72) | **FAIL** | ممنوع‌کردن بازنشستگی یا تغییر ارجاع معتبر هنگام مفقود یا نامتطابق بودن فایل جدید؛ انتقال آیتم ژورنال به `NeedsManualAttention` و حفظ کامل فایل و ارجاع قبلی. |
| W30-11 | **حفظ مسیرهای Legacy پشتیبانی‌نشده و ارجاع به `NeedsManualAttention`:** عدم بازنویسی، عدم حذف، عدم same-hash reuse و ثبت در اسکن با وضعیت `NeedsManualAttention` | `FullPath` به `%AppData%\HRSuite\Media` fallback دارد (:130-135) و `Promote` آن‌ها را کپی و مسیرشان را بازنویسی می‌کند (:114). هیچ شناسایی legacy path یا وضعیت `NeedsManualAttention` وجود ندارد. | `FileStorageService.cs`: `FullPath` (:120-136), `Promote` (:111-115); `DocumentLinkService.cs` | **FAIL** | افزودن تشخیص مسیرهای خارج از مجموعه متعارف v1، جلوگیری از حذف/بازنویسی/reuse آن‌ها توسط پردازشگر، و گزارش‌دهی آن‌ها به `NeedsManualAttention` در startup/cutover scan. |
| W30-12 | **مرز تراکنش دیتابیس و ممنوعیت ذخیره `_staging/` در ستون‌های committed:** تراکنش اولیه فقط داده کسب‌وکار + آیتم ژورنال را ثبت کند و هیچ ستون فعالی `_staging/` نگیرد | `EmployeeService` عملیات فایل را پیش از تراکنش انجام می‌دهد. `DepartmentService.CreateAsync` در `SaveChangesAsync` اول مقدار `_staging/...` را در `Department.LogoPath` commit می‌کند (:130). `InterviewService` در تراکنش جداگانه بدون ژورنال می‌نویسد. | `EmployeeService.cs:220-230, 366-375`; `DepartmentService.cs:129-133, 231-232`; `InterviewService.cs:44-66` | **FAIL** | جداسازی کامل عملیات فیزیکی از تراکنش کسب‌وکار: ثبت آیتم `Promote` در ژورنال همراه با تراکنش اصلی و حذف دو-مرحله‌ای بودن ذخیره `LogoPath` با `_staging/`. |
| W30-13 | **Retry، Idempotency و Lease Fencing:** کلید idempotency، `LeaseVersion`، استفاده مجدد از `.partial` در همان lease، ایمنی در برابر فرآیند منقضی‌شده (stale) | هیچ مکانیزم ژورنال، idempotency key، lease یا fencing وجود ندارد. تکرار ذخیره یا خطای موقت منجر به تولید GUIDهای جدید، فایل‌های Orphan یا از دست رفتن فایل قبلی می‌شود. | کل سرویس‌های `HR.Core/Services/Files/` و `HR.Core/Services/Data/` | **FAIL** | ادغام جدول‌های ژورنال و ماشین حالت مصوب (فاز 1 و 2)، مدیریت `LeaseVersion` و idempotency key، و اتصال پردازشگر به لایه انتشار/حذف W30. |
| W30-14 | **ایمنی پاکسازی فایل‌های مرحله‌ای و `.partial`:** حذف فقط بر اساس مسیر دقیق آیتم (بدون directory sweep) و عدم استفاده از `DeleteUnreferenced` | `DeleteUnreferenced` کل `Root` را sweep می‌کند (:172-183)؛ اگرچه در کد تولیدی صدا زده نشده، وجود عمومی آن روی `FileStorageService` خطرناک است. حذف فایل مرحله‌ای در `LinkAsync` بدون تایید وجود/هش فایل نهایی انجام می‌شود. | `FileStorageService.cs`: `DeleteUnreferenced` (:161-186); `DocumentLinkService.cs:125` | **PARTIAL** | غیرفعال/منسوخ‌کردن `DeleteUnreferenced`، حذف `StagedRelativePath` صرفاً پس از تایید وجود و هش `FinalRelativePath`، و پاکسازی `.partial` صرفاً برای `version < LeaseVersion` با مدیریت `ERROR_SHARING_VIOLATION`. |
| W30-15 | **اعتبارسنجی اجرایی روی NTFS / SMB و دیتابیس آزمایشی ایزوله (`HR_TEST_SQL_RECOVERY`):** تست‌های crash window (W30a–W30k)، قفل، sharing violation و W31 cutover | هیچ تست W30 یا تست فایل‌سیستم/SMB/SQL ایزوله در `master` وجود ندارد و روی محیط واقعی اجرا نشده است. | `HR.Tests/FileStorageTests.cs`, `HR.Tests/EmployeeFileFlowTests.cs`, `W30-SAFE-PUBLICATION-PROTOCOL.md` (بخش Not tested) | **NOT VERIFIED** | پیاده‌سازی و اجرای کامل مجموعه تست‌های پذیرش `RECOVERY-FAILURE-TEST-PLAN.md` روی NTFS محلی، SMB ویندوزی (در صورت استفاده از UNC) و دیتابیس ایزوله `HR_TEST_SQL_RECOVERY`. |

**خلاصه وضعیت انطباق (15 الزام):**
- **PASS:** 0
- **PARTIAL:** 2 (W30-05, W30-14)
- **FAIL:** 12 (W30-01, W30-02, W30-03, W30-04, W30-06, W30-07, W30-08, W30-09, W30-10, W30-11, W30-12, W30-13)
- **NOT VERIFIED:** 1 (W30-15)

---

## D. Risk Register

### Blocker (مسدودکننده — نیازمند رفع الزامی پیش از هرگونه فعال‌سازی یا بهره‌برداری امن)

1. **[B-01] حذف فیزیکی فایل‌های معتبر پیش از Commit تراکنش دیتابیس (Data Loss):**
   - **شواهد:** `EmployeeService.cs:220, 366` و `DepartmentService.cs:231` متدهای `SyncEmployeeAsync` / `SyncDepartmentLogoAsync` را پیش از `SaveChangesAsync` / `tx.CommitAsync` اجرا می‌کنند و `RetireMissing` (:163) و `RemoveRows` (:177) بلافاصله `File.Delete` می‌زنند.
   - **اثر:** هر خطای DB (محدودیت یکتایی، timeout، خطای شبکه یا خطا در `RecordSelfAssessmentAsync`) باعث rollback دیتابیس می‌شود در حالی که فایل‌های قبلی کارمند/دپارتمان به‌طور دائمی از دیسک پاک شده‌اند.
2. **[B-02] حذف فیزیکی لوگوی معتبر دپارتمان هنگام نامعتبر یا مفقود بودن مسیر جدید:**
   - **شواهد:** در `DocumentLinkService.SyncDepartmentLogoAsync` (:70-89)، اگر `department.LogoPath` به فایلی اشاره کند که روی دیسک نیست، `LinkAsync` مقدار `null` برمی‌گرداند، `live` خالی می‌ماند و `RetireMissing` لوگوی معتبر قبلی را `IsDeleted = true` و از دیسک حذف می‌کند.
   - **اثر:** نقض مستقیم اصل W30 («Missing or mismatched content must never silently replace an existing valid reference») و از دست رفتن لوگوی معتبر.
3. **[B-03] فقدان کامل قفل انحصاری مسیر (`sp_getapplock`) و بررسی سراسری Live-Reference پیش از حذف:**
   - **شواهد:** `DocumentLinkService.RetireMissing` (:157-163) فقط ردیف‌های همان مالک در حافظه را چک می‌کند؛ `RemoveRows` (:167-178) و `LinkAsync` (:125) هیچ بررسی انجام نمی‌دهند و هیچ `sp_getapplock` یا `FileShare.None` وجود ندارد.
   - **اثر:** در عملیات همزمان آپلود/استفاده مجدد/حذف (Race Condition)، یک فرآیند می‌تواند فایلی را حذف کند که همزمان توسط تراکنش دیگر به آن ارجاع داده شده است.
4. **[B-04] انتشار غیر اتمیک و بدون تایید Flush + SHA-256:**
   - **شواهد:** `FileStorageService.Promote` (:111-114) از `File.Move` دوآرگومانی روی فایل `_staging` و از `File.Copy` برای مسیرهای خارج از `Root` استفاده می‌کند؛ هیچ `Flush(flushToDisk: true)`، فایل `.partial` هم‌دایرکتوری، یا بازخوانی SHA-256 وجود ندارد. `MoveMeta` (:333) سایدکار موجود را حذف و بازنویسی می‌کند.
   - **اثر:** کرش حین کپی یا قطع شبکه روی SMB می‌تواند فایل ناقص/خراب را در مسیر نهایی منتشر کند یا سایدکار معتبر را تخریب نماید.
5. **[B-05] ذخیره مسیر `_staging/` در ستون committed `Department.LogoPath`:**
   - **شواهد:** `DepartmentService.CreateAsync` (:129-133) بدون تراکنش، ابتدا `SaveChangesAsync` را با `LogoPath = "_staging/..."` اجرا می‌کند و سپس `SyncDepartmentLogoAsync` و `SaveChangesAsync` دوم را می‌زند.
   - **اثر:** کرش یا خطا بین دو ذخیره باعث ماندگاری دائمی مسیر `_staging/` در دیتابیس می‌شود.
6. **[B-06] دور زدن کامل چرخه اسناد و تراکنش توسط `InterviewService` + Orphan شدن فایل‌ها در `HardDeleteAsync`:**
   - **شواهد:** `InterviewService.ReplaceAsync` (:44-74) خارج از تراکنش `EmployeeService` اجرا می‌شود، ردیف `Document` یا SHA-256 نمی‌سازد، فایل مفقود را خام ذخیره می‌کند (:72)، و فایل‌های قبلی را هرگز حذف نمی‌کند. همچنین `InterviewRecord` در `PersonnelDbContext.cs:741` دارای `DeleteBehavior.Cascade` است و `EmployeeService.HardDeleteAsync` فایل‌های صوتی/متنی مصاحبه را پاک نمی‌کند.
   - **اثر:** ناتوانی در ردیابی و بررسی Live-Reference برای `TranscriptPath` و `AudioPath` و انباشت دائمی فایل‌های Orphan.
7. **[B-07] حذف فوری فایل مرحله‌ای در Same-Hash Reuse پیش از Commit و بدون تایید فایل مقصد:**
   - **شواهد:** `DocumentLinkService.LinkAsync` (:122-128) بدون بررسی وجود فیزیکی یا هش `duplicatePath`، فایل مرحله‌ای را فوراً حذف می‌کند (:125).
   - **اثر:** اگر فایل مقصد قبلاً پاک یا خراب شده باشد یا تراکنش اصلی rollback شود، هم منبع مرحله‌ای از بین رفته و هم ارجاع به فایل مفقود/خراب ثبت می‌شود.

### Important (مهم — نیازمند رفع در مسیر ادغام W30)

1. **[I-01] نبود اعتبارسنجی مسیر متعارف v1 و مدیریت مسیرهای Legacy:**
   - **شواهد:** `FileStorageService.FullPath` (:124-135) مسیرهای مطلق را بدون اعتبارسنجی می‌پذیرد و به `%AppData%\HRSuite\Media` fallback می‌کند؛ `CombineSafe` (:266-281) کاراکترهای غیرASCII، نام دستگاه‌های ویندوز و محدودیت 500 کاراکتر را بررسی نمی‌کند.
   - **اثر:** ریسک تعارض نام در NTFS/SQL (case/Unicode folding) و احتمال دستکاری یا حذف مسیرهای legacy به جای حفظ و ارجاع به `NeedsManualAttention`.
2. **[I-02] انباشت فایل‌های Orphan در `_staging/` هنگام انصراف کاربر در UI:**
   - **شواهد:** `ImagePicker.Choose` (:60) و `InterviewInfo` (:51, :58) بلافاصله پس از انتخاب فایل در دیالوگ، آن را در `_staging/` کپی می‌کنند بدون آنکه در صورت لغو فرم پاکسازی شوند.
   - **اثر:** رشد بی‌رویه پوشه `_staging/` در طول زمان.
3. **[I-03] خطای منطقی در اعتبارسنجی پسوند فایل در `FileStorageService.IsAllowed`:**
   - **شواهد:** `FileStorageService.cs:283-288` — خط 285 (`if (ImageExtensions.Contains(extension)) return true;`) باعث می‌شود فایل‌های تصویری حتی برای `FileKind.Audio` نیز پذیرفته شوند. همچنین `ContentTypeFor` (:290-299) برای `.txt`, `.docx`, `.mp3`, `.wav`, `.m4a` مقدار `application/octet-stream` برمی‌گرداند.
4. **[I-04] وجود متد عمومی پرخطر `DeleteUnreferenced`:**
   - **شواهد:** `FileStorageService.cs:161-186` — کل پوشه `Root` (شامل `_staging/`) را بدون قفل و بدون بررسی `InterviewRecord` یا سایر جداول حذف می‌کند. در صورت فراخوانی سهوی، فایل‌های در حال آپلود کاربران دیگر را نابود می‌کند.
5. **[I-05] اتکا به `.meta.json` به جای محاسبه مجدد هش در `Describe`:**
   - **شواهد:** `FileStorageService.cs:237` — اگر `.meta.json` دارای `Sha256` باشد، فایل فیزیکی دوباره هش نمی‌شود؛ در صورت تغییر یا خرابی فایل روی دیسک، هش نادرست وارد `Document.Sha256` می‌شود.
6. **[I-06] نبود ایندکس پایگاه داده روی ستون‌های مسیر و هش:**
   - **شواهد:** `PersonnelDbContext.cs:604-618` و `DbScript.sql:624-642` — هیچ ایندکسی روی `Document.StoredRelativePath`، `Document(EmployeeId, Sha256)`، `PersonFile.FileAddress`، `Department.LogoPath` یا `InterviewRecord` وجود ندارد.
   - **اثر:** کندی شدید کوئری‌های Live-Reference زیر قفل `sp_getapplock` و احتمال تایم‌اوت قفل در مقیاس بالا.

### Deferred (موکول‌شده — خارج از محدوده v1 مطابق تصمیمات مصوب)

1. **[D-01] سرویس متمرکز فایل (Central File Service):** طبق جدول تصمیمات در `W30-W31-FINAL-CLOSURE-ADDENDUM.md` (بخش Part C)، معماری Modular Monolith حفظ شده و سرویس متمرکز فایل به فازهای بعدی موکول شده است.
2. **[D-02] پشتیبانی از فایل‌سرورهای غیر ویندوزی (Non-Windows SMB / POSIX):** صراحتاً در `W30-SAFE-PUBLICATION-PROTOCOL.md` خارج از محدوده پشتیبانی v1 تعریف شده است.
3. **[D-03] مکانیزم Heartbeat یا بررسی نسخه Assembly کلاینت‌ها برای اثبات خروج کلاینت‌های قدیمی:** طبق Part C سند `W30-W31-FINAL-CLOSURE-ADDENDUM.md` موکول شده و جایگزین آن پروتکل W31 (توقف نگهداری + تغییر نام اشیا SQL) است.
4. **[D-04] پاکسازی خودکار رکوردهای ژورنال (Automatic Journal Purge):** طبق تصمیمات مصوب، پاکسازی خودکار ژورنال در v1 انجام نمی‌شود.

---

## E. W30 Integration Roadmap

برنامه پیاده‌سازی حداقلی و مرتب‌شده، منطبق با معماری مصوب Modular Monolith + ژورنال فاز 1/2 + پروتکل W30/W31 (بدون بازطراحی تصمیمات مصوب):

### مرحله 1: تثبیت خط پایه ژورنال و قفل (Prerequisite Baseline)
1. تکمیل و ادغام خط پایه مصوب Recovery Phase 1 و Phase 2 (جداول ژورنال `DocumentStorageControl`، `DocumentOperationGroup`، `DocumentOperationItem`، `DocumentOperationAlert`، `DocumentOperationAudit`، `DocumentRecoveryGate`، `DocumentOperationTransitions`، `JournalPath` و `DocumentJournalProcessor`) در شاخه یکپارچه‌سازی، با حفظ `FeatureEnabled = 0` به‌صورت پیش‌فرض و رفع شروط I1/I2 گزارش `TASK-RECOVERY-P2.3.2-REVIEW-001`.
2. افزودن ایندکس‌های حمایتی برای کوئری‌های Live-Reference روی 5 ستون مسیر (در اسکریپت ارتقای کنترل‌شده و خارج از اجرای خودکار روی دیتابیس عملیاتی).

### مرحله 2: پیاده‌سازی لایه فیزیکی W30 (جایگزینی `RecoveryFileBoundary`)
1. **پیاده‌سازی `W30CanonicalPath` و `SqlPathAppLock`:**
   - اعتبارسنجی مسیر متعارف v1 (`[a-z0-9/_.-]`، نام دستگاه‌های ویندوز، 1..500 کاراکتر) و تولید کلید قفل `hr-file:<canonical>` یا `hr-file#<sha256>` با مرتب‌سازی ordinal و تایم‌اوت 10000ms.
   - جداسازی مسیرهای legacy بدون بازنویسی و ارجاع به `NeedsManualAttention`.
2. **پیاده‌سازی `W30Publisher` (جایگزین `RecoveryFileBoundary.Publish`):**
   - بررسی وجود `FinalRelativePath` و تطابق SHA-256 (موفقیت idempotent یا `NeedsManualAttention` در عدم تطابق).
   - نوشتن فایل موقت `{ItemId:N}.{LeaseVersion}.partial` در همان پوشه مقصد با `FileMode.CreateNew` (و منطق استفاده مجدد در همان lease)، `Flush(flushToDisk: true)`، بستن handle و بازخوانی SHA-256.
   - انتشار اتمیک با `File.Move(attemptPath, finalPath, overwrite: false)` بدون fallback کپی و مدیریت `ERROR_ALREADY_EXISTS`، `ERROR_NOT_SAME_DEVICE` و `ERROR_SHARING_VIOLATION`.
   - مدیریت سایدکار `.meta.json` بدون بازنویسی (`CreateNew` و escalation تعارض به `NeedsManualAttention`).
3. **پیاده‌سازی `W30Deleter` (جایگزین `RecoveryFileBoundary.Delete`):**
   - پروتکل 6-گامی حذف: `sp_getapplock` (Session) → بازکردن با `FileShare.None` → بررسی SQL Live-Reference روی هر 5 ستون committed → تنظیم delete disposition روی همان handle → بستن handle → `sp_releaseapplock`.
   - پاکسازی `.partial` صرفاً برای `version < LeaseVersion` با تحمل `ERROR_SHARING_VIOLATION`.
   - حذف یا غیرفعال‌کردن دسترسی عمومی به `FileStorageService.DeleteUnreferenced`.

### مرحله 3: یکپارچه‌سازی نویسندگان ارجاع و حذف‌کنندگان با ژورنال و W30
1. **`EmployeeService` (`CreateAsync`, `UpdateAsync`, `HardDeleteAsync`):** حذف فراخوانی مستقیم عملیات فیزیکی پیش از تراکنش؛ ثبت آیتم‌های `Promote` / `Delete` در ژورنال داخل تراکنش اصلی؛ اجرای انتشار، same-hash reuse (`AwaitingPromotion -> ReferenceSwitched`) و حذف از طریق پردازشگر ژورنال با تایید SHA-256 زیر قفل تراکنش.
2. **`DepartmentService` (`CreateAsync`, `UpdateAsync`, `DeleteAsync`):** حذف الگوی دو `SaveChangesAsync` با `_staging/` در `LogoPath`؛ ثبت دپارتمان و آیتم ژورنال در یک تراکنش واحد (پس از دریافت کلید، بدون نوشتن `_staging/` در ستون فعال) و هدایت انتشار/حذف لوگو به W30.
3. **`InterviewService` (`ReplaceAsync`) و `EmployeeService.HardDeleteAsync`:** وارد کردن `TranscriptPath` و `AudioPath` در همان مسیر ژورنال و W30، حذف رفتار پذیرش خاموش فایل مفقود (:72)، و ثبت آیتم‌های حذف برای فایل‌های مصاحبه هنگام جایگزینی یا حذف فیزیکی کارمند.
4. **اصلاحات جانبی ایمنی:** اصلاح `FileStorageService.IsAllowed` برای عدم پذیرش تصویر در `FileKind.Audio` و حذف اتکا به هش کش‌شده در `.meta.json` هنگام تایید یکپارچگی.

### مرحله 4: اعتبارسنجی پذیرش (NTFS / SMB / SQL ایزوله) و آماده‌سازی Cutover W31
1. اجرای کامل تست‌های `RECOVERY-FAILURE-TEST-PLAN.md` شامل سناریوهای W30a تا W30k روی NTFS محلی، SMB ویندوزی (در صورت نیاز به UNC)، و دیتابیس ایزوله `HR_TEST_SQL_RECOVERY`.
2. اجرای اسکن فقط-گزارشی (report-only) استارتاپ برای شناسایی مسیرهای legacy و ارجاع آن‌ها به `NeedsManualAttention`.
3. پس از تایید معمار ارشد، برنامه‌ریزی پنجره نگهداری W31 (توقف کلاینت‌های قدیمی، تغییر نام‌های کنترل‌شده SQL، probe و سپس فعال‌سازی کنترل‌شده `FeatureEnabled`).

---

READY FOR CHIEF ARCHITECT REVIEW
