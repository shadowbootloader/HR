# مالکیت AuthSession در آزمون

فیلد نوشته‌شده یکی است: `AuthSession.Current` در `AppRoles.cs` خط ۴۲. هیچ آزمونی قفل نمی‌گیرد.

## نویسنده‌های بدون collection — در اجرای آفلاین واقعاً اجرا می‌شوند

| فایل | کلاس | متد | خط | کار |
| --- | --- | --- | --- | --- |
| `HR.Tests/AuthServiceFactoryLifetimeTests.cs` | `AuthServiceFactoryLifetimeTests` | `SetActiveAsync_DisposesTheFactoryContext_WhenSelfDeactivationThrows` | ۱۳ | `SignIn` مدیر با `UserId` آزمون |
| همان | همان | همان | ۳۴ | `SignOut` در `finally` |
| `HR.Tests/LeaveServiceFactoryLifetimeTests.cs` | `LeaveServiceFactoryLifetimeTests` | `L2_AccessChecks_RunBeforeAContextIsCreated` | ۳۲ | `SignOut` بدون `finally` |
| همان | همان | `L3_TypeAndDateChecks_RunBeforeAContextIsCreated` | ۴۸، ۶۶ | `SignInHr` سپس `SignOut` |
| همان | همان | `L4_RepeatedValidation_StillDoesNotCreateAContext` | ۷۴، ۹۳ | همان |
| همان | همان | `L5_ValidRegister_CreatesAContextOnlyAfterValidation_AndTheNextCallWaits` | ۱۰۱، ۱۲۶ | همان |
| همان | همان | `SignInHr` | ۱۴۳ | `SignIn` نقش `HR`، بدون `UserId` (مقدار پیش‌فرض `Guid.Empty`) |

`L1` و `L6` این کلاس جلسه را عوض نمی‌کنند. `DashboardServiceFactoryLifetimeTests` هم عوض نمی‌کند.

## نویسنده‌های collection برابر `sqlserver`

این‌ها با هم موازی نیستند. با دو کلاس بالا موازی‌اند. هر `SignIn` / `SignOut` زیر بعد از `Skip.IfNot` است. بدون `HR_TEST_SQL` آن خط‌ها اجرا نمی‌شوند. با `HR_TEST_SQL` اجرا می‌شوند و همان فیلد را عوض می‌کنند.

| فایل | متد | خط |
| --- | --- | --- |
| `AssignmentTests.cs` | `AssignedTest_StaysPending_UntilItIsSubmitted` | ۲۵ `SignIn`، ۷۵ `SignOut` |
| همان | `DeletedEmployee_DropsOutOfAssessmentLists` | ۸۸ `SignIn`، ۱۴۶ `SignOut` |
| همان | `SecondPendingAssignment_OfTheSameTest_IsRejected` | ۱۵۹ `SignIn`، ۲۰۱ `SignOut` |
| `AuthFlowTests.cs` | `InitialAdmin_Login_Lockout_AndViewerCannotMutate` | ۲۰ `SignOut`، ۴۷ و ۴۹ و ۵۹ `SignIn`، ۶۴ `SignOut` |
| `DashboardTests.cs` | `DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople` | ۱۳۹ `SignIn`، ۱۸۵ `SignOut` |
| `DepartmentRulesTests.cs` | `Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees` | ۱۲۵ `SignOut`؛ کمک‌کننده `SignIn` خط ۱۳۸ |
| `DirectManagerTests.cs` | `DepartmentIsOptional_AndDirectManagerComesFromThatDepartment` | ۲۴ `SignIn`، ۷۸ `SignOut` |
| `EmployeeDeleteTests.cs` | `SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows` | ۱۴۵ `SignOut`؛ کمک‌کننده `SignIn` خط ۱۵۸ |
| `EmployeeDepartmentFlowTests.cs` | `ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete` | ۲۱ `SignIn`، ۱۴۸ `SignOut` |
| `EmployeeFileFlowTests.cs` | `Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate` | ۲۴ `SignIn`، ۹۴ `SignOut` |
| `EmployeeFormFieldTests.cs` | `CreateAndEdit_RoundTripPostalCodeAndPosition` | ۴۲ `SignIn`، ۹۶ `SignOut` |
| `InterviewTests.cs` | `SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack` | ۲۴ `SignIn`، ۸۰ `SignOut` |
| `LeaveTests.cs` | `RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister` | ۴۵ و ۱۰۰ و ۱۰۴ `SignIn`، ۱۱۱ `SignOut` |
| `PhotoSelfAssessmentUpdateTests.cs` | `Update_WithExistingSelfAssessment_AndANewPhoto_Saves` | ۲۴ `SignIn`، ۱۵۵ `SignOut` |

`LookupSeedTests` جلسه را عوض نمی‌کند. `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed` هم نه.

## تولید، نه آزمون

`LoginWindow.xaml.cs` خط ۶۹ و ۸۱ `SignIn`. `MainWindow.xaml.cs` خط ۲۲۷ `SignOut`. این ممیزی UI را اجرا نکرد.
