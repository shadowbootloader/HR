# TASK-DI-005.2 — گزارش آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد.

ساخت: `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`. موفق. ۰ هشدار. ۰ خطا. `HR.Core`، `HR.Tests`، و WPF `HR` ساخته شدند.

آزمون: `dotnet test HR.slnx -p:EnableWindowsTargeting=true` بدون `HR_TEST_SQL`. فقط `HR.Tests` اجرا شد. UI اجرا نشد.

شمارش: Failed 0، Passed 128، Skipped 16، Total 144. پایه قبلی ۱۲۲ پاس و ۱۶ ردشده بود. ۶ آزمون تازه پاس شدند. همان ۱۶ آزمون SQL، از جمله `LeaveFlowTests` و `EmployeeDeleteTests`، رد شدند.

| آزمون | نتیجه |
| --- | --- |
| `L1_FactoryConstructor_DoesNotCreateAContext_AndDisposeDoesNotDisposeTheFactory` | پاس |
| `L2_AccessChecks_RunBeforeAContextIsCreated` | پاس |
| `L3_TypeAndDateChecks_RunBeforeAContextIsCreated` | پاس |
| `L4_RepeatedValidation_StillDoesNotCreateAContext` | پاس |
| `L5_ValidRegister_CreatesAContextOnlyAfterValidation_AndTheNextCallWaits` | پاس |
| `L6_OldConstructor_DoesNotDisposeTheInjectedContext` | پاس |

L5 با `TaskCompletionSource` است. `Thread.Sleep` نیست. factory بعد از علامت، استثنا می‌دهد و زمینه‌ای برنمی‌گرداند، پس این آزمون `Dispose` زمینه را ثابت نمی‌کند.

محدودیت: مسیر موفق `SaveChanges` و خطای کوئری را نمی‌توان آفلاین و بدون درگاه تازه ثابت کرد. چنین آزمونی نوشته نشد.
