# DI-004 — فهرست سرویس‌ها

مبنای خواندن: `4d205ae0a9734343a61dcb4d5f9d3fcd1901f99f`. رفتار زمان اجرا جز آنچه از کد برمی‌آید بررسی نشد.

## HR.Core

| سرویس | مسیر | مسئولیت | ساخت زمینه | Dispose |
| --- | --- | --- | --- | --- |
| `AuthService` | `HR.Core/Services/Auth/AuthService.cs` | ورود، کاربر، نقش | خط ۱۹ اگر `db` تهی باشد؛ یا factory خط ۲۸ | خط ۳۱۷ فقط اگر `_ownsContext` |
| `EmployeeService` | `HR.Core/Services/Data/EmployeeService.cs` | پرونده کارمند | خط ۳۲ سازنده بی‌آرگومان | خط ۸۸۱، فقط مالک |
| `DepartmentService` | `HR.Core/Services/Data/DepartmentService.cs` | دپارتمان | خط ۳۳ | خط ۳۶۱، فقط مالک |
| `DashboardService` | `HR.Core/Services/Data/DashboardService.cs` | نمای کلی | خط ۱۵ | خط ۱۱۹، فقط مالک |
| `LeaveService` | `HR.Core/Services/Data/LeaveService.cs` | مرخصی | خط ۱۹ | خط ۹۱، فقط مالک |
| `GeoService` | `HR.Core/Services/Data/GeoService.cs` | جغرافیا | خط ۳۲ | خط ۱۶۶، فقط مالک |
| `InterviewService` | `HR.Core/Services/Files/InterviewService.cs` | مصاحبه و فایل | خط ۲۸ | خط ۷۸، فقط مالک |
| `AssessmentService` | `HR.Core/Services/Assessments/AssessmentService.cs` | آزمون و تلاش | خط ۱۸ | خط ۵۰۳، فقط مالک |
| `ProfileCompletenessReader` | `HR.Core/Services/Data/ProfileCompleteness.cs` | خواندن کامل‌بودن | خط ۱۱۶ | خط ۱۵۷، فقط `_owns` |
| `LookupCache` | `HR.Core/Services/Data/LookupCache.cs` | کش فهرست و درج Ability/Software | خط ۱۱۳، فیلد ایستا | خط ۲۳۷ `_db.Dispose` فقط در `ReloadAsync` یا dispose نمونه |
| `LookupResolver` | `HR.Core/Services/Data/LookupResolver.cs` | عنوان به کلید | زمینه ورودی؛ خط ۲۴ `new GeoService(db)` | خط ۱۰۰ زمینه ورودی را می‌بندد |
| `DocumentLinkService` | `HR.Core/Services/Files/DocumentLinkService.cs` | انتقال فایل و ردیف Document | زمینه را پارامتر می‌گیرد، خط ۲۷ | Dispose ندارد |
| `FileStorageService` | `HR.Core/Services/Files/FileStorageService.cs` | دیسک | ندارد. `Load` خطوط ۶۸–۷۸ نمونه می‌سازد | Dispose ندارد |

سرویس داخل سرویس: `EmployeeService` خطوط ۲۲۰، ۲۲۸، ۳۶۶، ۳۷۳، ۵۳۵؛ `DepartmentService` خطوط ۱۳۱، ۲۳۱، ۲۹۲؛ `DashboardService` خط ۸۲.

کلاس‌های ایستای بدون زمینه، سرویس DI نیستند: `PasswordHasher`، `LoginPolicy`، `AuthSession`، `AccessGuard`، `AssessmentAttemptScorer`، `SelfAssessmentCatalog`، `DashboardAggregator`، `ProfileCompleteness.Score`، `EmployeeValidator`، `NationalCode`.

## HR

| سرویس | مسیر | وضعیت |
| --- | --- | --- |
| `LookupService` | `HR/Services/Data/LookupService.cs` خط ۲۴ | سازنده بی‌آرگومان `new PersonnelDbContext()`. در صفحات `new LookupService` دیده نشد. پر کردن کمبو از `LookupBinder` است |
| `NotificationService` | `HR/Services/NotificationService.cs` خط ۱۰ | ایستا، فقط UI. `MainWindow` خط ۳۳ `Initialize` |
| `LookupBinder` | `HR/Services/LookupBinder.cs` | ایستا. `LookupCache.GetAsync` را صدا می‌زند. زمینه خودش را نمی‌سازد |

`new PersonnelDbContext()` در کد تولید، ۱۶ نقطه است. فهرست خط‌ها در گزارش عمر زمینه است. آزمون‌ها جدا هستند و اینجا شمرده نشده‌اند.
