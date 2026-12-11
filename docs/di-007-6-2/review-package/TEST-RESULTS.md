# نتیجه اجرا

`HR_TEST_SQL` تنظیم نبود. دستورها با `dotnet test HR.slnx -p:EnableWindowsTargeting=true --nologo --no-build` بعد از ساخت `-warnaserror` بودند.

| سطح | تعداد اجرا | شکست | نتیجه هر اجرا |
| --- | --- | --- | --- |
| فقط `SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows` | ۸ | ۰ | Passed 1، Skipped 0، Total 1 |
| فقط کلاس `AuthServiceFactoryLifetimeTests` | ۵ | ۰ | Passed 3، Skipped 0، Total 3 |
| کلاس auth به‌اضافه `LeaveServiceFactoryLifetimeTests` | ۴۰ | ۰ | Passed 9، Skipped 0، Total 9 |
| کل `HR.slnx` | ۸ | ۰ | Passed 131، Skipped 16، Total 147 |

فیلتر تک‌آزمون: `FullyQualifiedName=HR.Tests.AuthServiceFactoryLifetimeTests.SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows`.

فیلتر کلاس: `FullyQualifiedName~HR.Tests.AuthServiceFactoryLifetimeTests`.

فیلتر جفت: `FullyQualifiedName~HR.Tests.AuthServiceFactoryLifetimeTests|FullyQualifiedName~HR.Tests.LeaveServiceFactoryLifetimeTests`.

فهرست `--list-tests` والد و این شاخه، بعد از محدود کردن به نام آزمون، ۱۴۷ خط و diff خالی بود. شمار skip همان ۱۶ آزمون SQL است. skip تازه‌ای اضافه نشد.
