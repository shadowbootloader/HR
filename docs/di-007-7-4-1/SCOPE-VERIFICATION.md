# تأیید محدوده

بازه: `65ade06cee2b22d3b48887fb4ad311896a7c4d97..5794c0da9198a16f200088dccea559831ede4ac9`.

`git diff --stat` همین بازه برای `HR.Core/Services/Data/LookupResolver.cs`، `GeoService.cs`، و `LookupCache.cs` خروجی خالی داشت. این سه فایل در بازه نیستند.

`git diff --stat` کامل بازه:

| فایل | درج | حذف |
| --- | --- | --- |
| `HR/Controls/AddEmployees/Citizenship.xaml.cs` | ۶ | ۲ |
| `HR/Controls/AddEmployees/EducationInfo.xaml.cs` | ۱۷ | ۲ |
| `HR/Controls/AddEmployees/ForeignCooperation.xaml.cs` | ۶ | ۲ |
| `HR/Controls/AddEmployees/ForeignRelatives.xaml.cs` | ۶ | ۲ |
| `HR/Controls/AddEmployees/TripAbroad.xaml.cs` | ۶ | ۲ |
| `HR/Pages/AddEmployeePage.xaml` | ۱ | ۱ |
| `HR/Pages/AddEmployeePage.xaml.cs` | ۵ | ۴ |
| `docs/di-007-7-4/CODE-DIFF.md` | ۱۳ | ۰ |
| `docs/di-007-7-4/REPORT.md` | ۱۳ | ۰ |
| `docs/di-007-7-4/TEST-RESULTS.md` | ۷ | ۰ |
| `docs/di-007-7-4/VALIDATION.txt` | ۲۲ | ۰ |

جمع بازه: ۱۱ فایل، ۱۰۲ درج، ۱۵ حذف. هفت فایل کد در `FULL-CODE-DIFF.patch` هستند. چهار فایل `docs/di-007-7-4/` در همان بازه‌اند و از patch کنار گذاشته شده‌اند، چون موضوع بازبینی این هفت فایل پیاده‌سازی بود نه متن گزارش قبلی.

`git diff --check` روی کل بازه کد خروج ۰ و خروجی خالی داشت.
