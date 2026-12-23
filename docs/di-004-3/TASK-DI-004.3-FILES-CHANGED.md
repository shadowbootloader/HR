# TASK-DI-004.3 — فایل‌ها

فقط فایل‌های مجاز این وظیفه. هیچ XAML، mapper، `LookupBinder`، `LookupResolver`، `AppComposition`، `PersonnelDbContext`، یا `HR.Tests.csproj` عوض نشده است.

| فایل | تغییر |
| --- | --- |
| `HR.Core/Services/Data/LookupCache.cs` | رونوشت، دروازه، انقضا، factory، درگاه. زمینه نگهداری نمی‌شود |
| `HR.Core/Services/Data/LookupStore.cs` | تازه. درگاه و پیاده‌سازی EF بار/درج |
| `HR.Core/HR.Core.csproj` | فقط `InternalsVisibleTo` برای `HR` و `HR.Tests` |
| `HR/App.xaml.cs` | `UseFactory` بعد از `Build` و قبل از `ShowLogin` |
| `HR.Tests/LookupCacheLifetimeTests.cs` | تازه. درگاه جعلی، بدون SQL |
| `docs/di-004-3/TASK-DI-004.3-RESULT.md` | نتیجه |
| `docs/di-004-3/TASK-DI-004.3-FILES-CHANGED.md` | همین فهرست |
| `docs/di-004-3/TASK-DI-004.3-TEST-RESULTS.md` | شمارش آزمون |
| `docs/di-004-3/TASK-DI-004.3-DECISIONS.md` | تصمیم‌های اعمال‌شده |
| `docs/di-004-3/TASK-DI-004.3-NEXT-TASK.md` | پیشنهاد بعدی، اجرا نشده |
