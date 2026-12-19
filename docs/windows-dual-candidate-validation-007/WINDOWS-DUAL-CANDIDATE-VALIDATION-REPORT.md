# Windows Dual-Candidate Validation Report — 007

Independent Windows validation of two candidates in separate clean detached worktrees. Branches were not combined; nothing was cherry-picked. Date: 2026-12-19.

## Environment
- Host: DESKTOP-C119185, Microsoft Windows 11 Enterprise 10.0.26300
- .NET SDK: 11.0.101; runtimes: NETCore.App 8.0.27/8.0.34/9.0.23/10.0.16/11.0.1 (tests ran on net10.0)
- `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL` and `HR_DI_LIFETIME_SQL_OPT_IN` removed from the process environment.
- Worktrees: `%TEMP%\hr-dual-val-007\candidate-a-p0-6`, `%TEMP%\hr-dual-val-007\candidate-b-p0-4` (both removed and pruned afterwards)

## Summary
| Candidate | HEAD | Parent | Build | Full offline | Focused | Verdict |
|---|---|---|---|---|---|---|
| A — P0-6 | 92915033ad5bf699eaaa616f8bfa21f594017a5e | 3c44a1aba4414793f6623710e841646145e1232f | 0 warn / 0 err | 333 passed / 0 failed / 35 skipped / 368 total | 53/53 | **PASS** |
| B — P0-4 | 9f95f561d4eb0a42b37030a2216e5740d260dea4 | e36eeb959af3db81482450ddf21d8c0f1d9a9c55 | 0 warn / 0 err | 162 passed / 0 failed / 16 skipped / 178 total | 16/16 | **PASS** |

## Candidate A — P0-6
- Subject: `fix(auth): isolate borrowed-context pending changes from admin mutations`
- HEAD and HEAD^ match the expected SHAs exactly. `git merge-base --is-ancestor` returned exit 0. Merge-base with origin/master: a246f36e0b40e6f2ba54ddb741b2808ed51f9045
- `git status --short`: clean (before and after tests). `git fsck --no-dangling`: exit 0
- `dotnet restore HR.slnx`: exit 0
- `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`: exit 0, 0 warnings, 0 errors, 19.4 s
- Full offline `dotnet test`: exit 0 — Passed 333, Failed 0, Skipped 35, Total 368 (a-full.trx)
- Skipped by reason:
  - 19 (DiLifetimeSqlServerTests): `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
  - 16 (legacy SQL flow tests: Assignment 3, DashboardFlow 2, and 1 each for Interview, AuthFlow, DepartmentRules, LookupSeed, EmployeeFormFieldFlow, PhotoSelfAssessmentUpdate, EmployeeDepartmentFlow, LeaveFlow, EmployeeFileFlow, DirectManager, EmployeeDelete): `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
- Focused: filter `FullyQualifiedName~LastAdmin` — exit 0, Passed 53, Failed 0, Skipped 0, Total 53
- Changed files (3): HR.Core/Services/Auth/AuthService.cs (+145/-), HR.Tests/LastAdminTrackerIsolationTests.cs (new, 624 lines), the implementation report (351 lines). No SQL fixtures, scripts, HRSmoke or Personnel artifacts, or unrelated files were touched.
- Regression: the parent 3c44a1a was validated in run 006 with 304 passed / 0 failed / 35 skipped / 339 total. This candidate has 333/0/35/368. That is 29 more passing tests, the same 35 skips, and no failures.

## Candidate B — P0-4
- Subject: `fix(leave): block overlapping leave ranges at the service boundary`
- HEAD and HEAD^ match the expected SHAs exactly. The ancestry check returned exit 0. Merge-base with origin/master: a246f36e0b40e6f2ba54ddb741b2808ed51f9045
- `git status --short`: clean (before and after tests). `git fsck --no-dangling`: exit 0
- Restore: exit 0. Release build with TreatWarningsAsErrors=true: exit 0, 0 warnings, 0 errors, 9.4 s
- Full offline: exit 0 — Passed 162, Failed 0, Skipped 16, Total 178 (b-full.trx)
- Skipped by reason: 16 legacy SQL flow tests (same classes as above), reason `متغیر HR_TEST_SQL تنظیم نشده؛ آزمون پایگاه رد می‌شود.`
- Focused: filter `FullyQualifiedName~LeaveOverlap|FullyQualifiedName~LeaveInterval` — exit 0, Passed 16, Failed 0, Skipped 0, Total 16 (all from LeaveOverlapTests; no LeaveInterval class exists at this commit)
- Changed files (5): HR.Core/Services/Data/LeaveService.cs, HR.Tests/HR.Tests.csproj (+1), HR.Tests/LeaveOverlapTests.cs (new, 484 lines), HR/Pages/LeaveWindow.xaml.cs (+7), the implementation report. No SQL fixtures, scripts, HRSmoke or Personnel artifacts were touched.
- Regression: results are identical to the earlier validation p0-4-001 (162/0/16/178). No failures and no new skips.

## Interactive WPF
NOT TESTED for both candidates.

## Restrictions compliance
No SQL Server, LocalDB or sqlcmd was used. HRSmoke was not started, stopped or modified. No database was created or deleted. Personnel was not accessed. No source or test files were modified. No PR or merge was made. Only this report was committed.
