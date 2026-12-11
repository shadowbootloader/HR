# TASK-DI-004.3 — نتیجه آزمون

`HR_TEST_SQL` ست نبود. `SqlServerFixture` اجرا نشد. اتصال SQL ساخته نشد.

دستور ساخت: `dotnet build HR.slnx -p:EnableWindowsTargeting=true -warnaserror`. نتیجه: موفق، ۰ هشدار، ۰ خطا. پروژه‌های `HR.Core`، `HR.Tests`، و `HR` (WPF با `net10.0-windows`) ساخته شدند.

دستور آزمون: `dotnet test HR.slnx -p:EnableWindowsTargeting=true` بدون `HR_TEST_SQL` و با `--no-build`. فقط `HR.Tests` آزمون دارد. پروژه WPF آزمون ندارد و اجرا نشد.

شمارش: Failed 0، Passed 122، Skipped 16، Total 138. پایه قبلی ۹۹ پاس و ۱۶ ردشده بود. ۲۳ آزمون تازه اضافه شد و هر ۲۳ تا پاس شدند. همان ۱۶ آزمون SQL رد شدند و پاس نشدند.

| آزمون | نتیجه |
| --- | --- |
| `R1_ConcurrentGetAsync_LoadsOnce_AndDisposesTheSession` | پاس |
| `R2_ReloadWaitsForBlockedInsert_AndDoesNotLoad` | پاس |
| `R3_ConcurrentResolve_InsertsTheSameTitleOnce` | پاس |
| `E1_ExpiredInstance_RejectsResolve_AndStillReadsPreviousRows` | پاس |
| `E2_GetAsyncAfterReload_LoadsANewInstance` | پاس |
| `D1_SuccessfulLoad_DisposesTheSessionOnce` | پاس |
| `D2_LoadFailure_DisposesTheSession_AndLeavesTheCacheUnpublished` | پاس |
| `D3_InsertFailure_DisposesTheWrite_AndDoesNotAppend` | پاس |
| `D4_SuccessfulInsert_DisposesTheWrite_AndAppends` | پاس |
| `F1_MissingFactory_Throws_AndDoesNotOpenALoad` | پاس |
| `F2_NullFactory_ThrowsArgumentNull` | پاس |
| `C1_NonCatalog_DoesNotInsert` | پاس |
| `C2_EmptyAndDash_DoNotInsert` | پاس |
| `C3_CaseDifference_MatchesWithoutASecondInsert` | پاس |
| `S1_TwoSnapshots_AreIndependent` | پاس |
| `S2_EnumeratingAnEarlierSnapshot_DuringInsert_DoesNotChangeIt` | پاس |
| `S3_SnapshotTakenAfterInsert_ContainsTheNewItem` | پاس |
| `S4_MutatingASnapshot_DoesNotChangeTheCache` | پاس |
| `S5_SnapshotRaceWithReload_KeepsTheEarlierRows` | پاس |
| `S6_SnapshotDuringResolveOrCreate_DoesNotSeeTheUncommittedRow` | پاس |
| `S7_SnapshotCompletesWhileInsertHoldsTheGate` | پاس |
| `UnknownKey_ReturnsAnEmptySnapshot` | پاس |
| `Dispose_CanBeCalledTwice` | پاس |

E1 دیگر برابری مرجع لیست را نمی‌خواهد. معمار هویت `List` را برای این نسخه کنار گذاشت. آزمون محتوا را می‌سنجد و دو رونوشت را `NotSame` می‌خواهد. ردیف‌کردن با `TaskCompletionSource` است. `Thread.Sleep` نیست.
