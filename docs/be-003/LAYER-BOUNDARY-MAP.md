# مرز لایه‌ها

وضعیت: **Proposed — pending senior-architect approval**.

هدف انتقال تدریجی مسئولیت است، نه تکه‌تکه کردن `HR.Core` در یک تغییر. هیچ فایلی در این ارزیابی جابه‌جا نمی‌شود.

## Domain

مسئولیت هدف: قاعده بدون EF، بدون WPF، بدون فایل و SQL. ورودی و خروجی شیء ساده.

| امروز کجاست | کلاس | وضع |
| --- | --- | --- |
| `HR.Core/Services/Assessments/AssessmentAttemptScorer.cs` | `AssessmentAttemptScorer` | خالص نسبت به WPF. هنوز نوع موجودیت EF را در امضا دارد |
| `HR.Core/Services/Assessments/SelfAssessmentCatalog.cs` | `SelfAssessmentCatalog` | باند و برچسب و DTO. ذخیره نمی‌کند |
| `HR.Core/Services/Data/EmployeeValidator.cs` | `EmployeeValidator` | قاعده طول و ایمیل |
| `HR.Core/Services/NationalCode.cs` | `NationalCode` | رقم ملی |
| `HR.Core/Services/Auth/LoginPolicy.cs` | `LoginPolicy` | قفل ورود |
| `HR.Core/Services/Auth/PasswordHasher.cs` | `PasswordHasher` | هش |
| `HR.Core/Services/Auth/AppRoles.cs` | `AppRoles` | نقش. `AuthSession` و `AccessGuard` در همین فایل حالت فرآیند هستند و دامنه خالص نیستند |
| `HR.Core/Services/Data/DashboardAggregator.cs` | `DashboardAggregator`، `RosterStatus` | تجمیع روی DTO |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompleteness` | بخش ایستا `Score`. `ProfileCompletenessReader` زیرساخت است |
| `HR.Core/Services/Data/ProfileInsights.cs` | `ProfileInsights` | بینش پروفایل |
| `HR.Core/Services/Data/ProfileIssues.cs` | `ProfileIssues` | فهرست نقص |
| `HR.Core/Services/Data/OverviewFacts.cs` | `OverviewFacts` | متن واقعیت |
| `HR.Core/Services/Data/EmployeeFormFields.cs` | `EmployeeFormFields` | تبدیل فیلد فرم به مقدار ذخیره |
| `HR.Core/Services/Data/SecurityLevels.cs` | `SecurityLevels` | فهرست ثابت |
| `HR.Core/Services/Org/OrgChartLayout.cs` | `OrgChartLayout` | چیدمان |
| `HR.Core/Services/Org/OrgChartMapper.cs` | `OrgChartMapper` | گره چارت |
| `HR.Core/Data/Entities/AssessmentEntities.cs` | `LevelComparisonBasisRules` | قاعده کنار موجودیت |

موجودیت‌های EF (`Employee`، `Department`، `Assessment` و بقیه در `HR.Core/Data/Entities/`) امروز مدل ذخیره هستند، نه مدل دامنه جدا. تا وقتی نگاشت جدا تأیید نشده، همین کلاس‌ها در Infrastructure می‌مانند و قاعده خالص به آن‌ها فقط به‌صورت داده ورودی نگاه می‌کند.

هدف: همین کلاس‌های خالص سر جایشان بمانند تا آزمون آفلاین نشکند. پروژه `HR.Domain` فقط وقتی فایل واقعاً هیچ `using` به EF ندارد و معمار انتقال را تأیید کرده است.

کار اجرایی جدا: هیچ انتقال فایلی در `TASK-DI-001` نیست. یک کار بعدی می‌تواند فقط `NationalCode` و `EmployeeValidator` و `LoginPolicy` را بدون تغییر رفتار به پوشه `HR.Core/Domain` منتقل کند، آن هم بعد از DI اولیه، چون انتقال پوشه با گیت و usingها شلوغ است و به DI مربوط نیست.

## Application

مسئولیت هدف: مورد کاربرد، تراکنش، ترتیب صدا زدن ذخیره‌ساز و فایل. EF را در امضای عمومی به UI نشان ندهد.

| امروز | کلاس | درهم‌آمیختگی |
| --- | --- | --- |
| `HR.Core/Services/Data/EmployeeService.cs` | `EmployeeService` ، `IEmployeeService` | مورد کاربرد کارمند، ولی امضای عمومی `Employee` موجودیت است و داخلش سند و آزمون را `new` می‌کند |
| `HR.Core/Services/Data/DepartmentService.cs` | `DepartmentService` ، `IDepartmentService` | همین برای دپارتمان |
| `HR.Core/Services/Assessments/AssessmentService.cs` | `AssessmentService` | مورد کاربرد آزمون. رابط `IAssessmentService` وجود ندارد |
| `HR.Core/Services/Data/LeaveService.cs` | `LeaveService` | مرخصی |
| `HR.Core/Services/Auth/AuthService.cs` | `AuthService` | کاربر و ورود |
| `HR.Core/Services/Data/DashboardService.cs` | `DashboardService` | خواندن نمای کلی و صدا زدن reader |
| `HR.Core/Services/Files/InterviewService.cs` | `InterviewService` | مصاحبه و فایل |
| `HR.Core/Services/Data/GeoService.cs` | `GeoService` | خواندن جغرافیا |
| `HR.Core/Services/Assessments/AssessmentModels.cs` | `AssessmentRecord` ، `AttemptSave` | DTO مورد کاربرد، نه موجودیت |

هدف: رابط برای همان سرویس‌هایی که UI لازم دارد، با همان امضای فعلی تا قرارداد نشکند. پنهان کردن `PersonnelDbContext` از امضای عمومی UI مرحله بعد از factory است. عوض کردن `Employee` در امضای `IEmployeeService` یک شکست قرارداد UI است و در نقشه DI نیست.

کار اجرایی جدا، بعد از DI-001: تعریف `IAuthService` برابر متدهای عمومی فعلی `AuthService`، بدون تغییر بدنه. فقط وقتی `LoginWindow` به آن وصل می‌شود.

## Infrastructure

مسئولیت هدف: EF، SQL، فایل، کش فهرست.

| امروز | کلاس |
| --- | --- |
| `HR.Core/Data/PersonnelDbContext.cs` | `PersonnelDbContext` |
| `HR.Core/Data/PersonnelConnection.cs` | `PersonnelConnection` |
| `HR.Core/Data/Entities/*.cs` | موجودیت‌ها و پیکربندی داخل `OnModelCreating` |
| `HR.Core/Services/Data/LookupCache.cs` | `LookupCache` |
| `HR.Core/Services/Data/LookupResolver.cs` | `LookupResolver` |
| `HR.Core/Services/Files/FileStorageService.cs` | `FileStorageService` |
| `HR.Core/Services/Files/DocumentLinkService.cs` | `DocumentLinkService` |
| `HR.Core/Services/Data/ProfileCompleteness.cs` | `ProfileCompletenessReader` |
| `HR/DB/DbScript.sql` و `HR/DB/Alter-AssessmentLevelSemantics.sql` | طرح. این ارزیابی آن‌ها را بازنویسی نمی‌کند |
| `HR/Services/Data/LookupService.cs` | `LookupService` در پروژه WPF، در حالی که داده است |

هدف: `PersonnelDbContext` و اتصال پشت factory بمانند. UI دیگر `using Microsoft.EntityFrameworkCore` نداشته باشد. این حذف using از code-behind یک کار دیرتر است، چون `BasicInfo` و `DepartmentDetailPage` و `OrgChartPage` امروز پرس‌وجو دارند. تا وقتی متد سرویس جایگزین نشده، حذف using آن صفحه را می‌شکند.

کار اجرایی جدا: استخراج `LoadExemptionMapAsync` از `BasicInfo` به یک متد روی سرویس موجود جغرافیا یا فهرست. خارج از DI-001، چون رفتار فرم را لمس می‌کند.

## Presentation

مسئولیت هدف: صفحه، کنترل، ناوبری، اعلان، نگاشت به کنترل. بدون `new PersonnelDbContext` و بدون بسته EF.

| امروز | نقش |
| --- | --- |
| `HR/App.xaml.cs` ، `HR/Pages/*.xaml.cs` ، `HR/Controls/**/*.xaml.cs` | UI و code-behind |
| `HR/Services/NotificationService.cs` | اعلان بصری |
| `HR/Services/LookupBinder.cs` | پر کردن ComboBox از کش |
| `HR/Services/Data/EmployeeMapper.cs` و `HR/Services/Data/Mapping/*` | نگاشت موجودیت به مدل فرم |
| `HR/Services/AssessmentDefinitionMapper.cs` | رکورد آزمون به مدل پوسته |
| `HR/Models/AssessmentScoringEngine.cs` و `AssessmentTestModels.cs` | موتور نمایش آزمون، جدا از اسکورر بک‌اند |
| `HR/Models/EmployeeProfile.cs` و بقیه مدل‌های پوشه `HR/Models` | مدل صفحه |

`EmployeeMapper` در WPF است ولی موجودیت EF را می‌فهمد. تا مرز Application DTO عمومی نشود، mapper باید همین‌جا بماند. انتقال زودهنگام یا UI را به Domain گره می‌زند یا دامنه را به کنترل WPF.

کار اجرایی جدا: هیچ فایل XAML در `TASK-DI-001` نیست. اولین لمس Presentation بعد از تأیید، فقط `App.xaml.cs` برای ساخت provider است، بدون تغییر پنجره و صفحه.
