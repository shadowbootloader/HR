# Windows P0-4 Validation Report (001)

## Target
- HEAD: `9f95f561d4eb0a42b37030a2216e5740d260dea4` — fix(leave): block overlapping leave ranges at the service boundary
- Parent (HEAD^): `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (matches expected)
- Ancestry: `git merge-base --is-ancestor e36eeb9 9f95f56` → exit 0
- Merge-base with origin/master: `a246f36e0b40e6f2ba54ddb741b2808ed51f9045`
- Clean detached worktree; `git status --short` empty; `git fsck --no-dangling` exit 0
- Changed files: HR.Core/Services/Data/LeaveService.cs, HR.Tests/HR.Tests.csproj, HR.Tests/LeaveOverlapTests.cs (new), HR/Pages/LeaveWindow.xaml.cs, IMPLEMENTATION-REPORT.md. Only new test class: LeaveOverlapTests.

## Environment
- Machine: DESKTOP-C119185, Microsoft Windows NT 10.0.26300.0 (26H2)
- dotnet --version: 11.0.101; SDKs: 8.0.428, 11.0.101
- Runtimes: NETCore.App 8.0.27/8.0.34/9.0.23/10.0.16/11.0.1; WindowsDesktop.App same set; tests ran on net10.0
- HR_TEST_SQL_OPT_IN, HR_TEST_SQL, HR_DI_LIFETIME_SQL_OPT_IN removed from process environment

## Results
| Step | Result |
|---|---|
| dotnet restore HR.slnx | exit 0 |
| dotnet build -c Release --no-restore -p:TreatWarningsAsErrors=true | exit 0, 0 warnings, 0 errors, ~6.1 s |
| Full offline tests | exit 0 — Passed 162, Failed 0, Skipped 16, Total 178 |
| Focused `FullyQualifiedName~LeaveOverlap\|FullyQualifiedName~LeaveInterval` | exit 0 — Passed 16, Failed 0, Skipped 0, Total 16 |

## Skipped tests (16), single reason
Reason: `متغیر HR_TEST_SQL تنظیم نشده؛ آزمون پایگاه رد می‌شود.` (HR_TEST_SQL not set; database test skipped)
AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate; EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete; DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees; LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister; DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople; DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed; EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition; AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists; AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted; AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected; PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves; EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows; LookupSeedTests.ClosedLookups_AreSeededWithStableIds; InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack; DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment; EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate.
No new SQL tests added or skipped by this commit (LeaveOverlapTests ran fully offline).

## Interactive WPF
NOT TESTED (non-interactive remote shell; app not launched).

## Restrictions compliance
No SQL Server/LocalDB connection, no sqlcmd, no DB creation, no CREATE/VERIFY scripts, HRSmoke and Personnel untouched, no source/test modifications, no PR/merge. Worktree removed after validation.

## Verdict
**PASS**
