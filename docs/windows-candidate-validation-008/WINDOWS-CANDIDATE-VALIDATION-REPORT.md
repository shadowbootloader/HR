# Windows Candidate Validation 008

Environment: DESKTOP-C119185, Microsoft Windows 11 Enterprise (NT 10.0.26300.0), .NET SDK 11.0.101, runtimes Microsoft.NETCore.App 8.0.27/8.0.34/9.0.23/10.0.16/11.0.1; tests executed on net10.0.
Process env: HR_TEST_SQL_OPT_IN, HR_TEST_SQL, HR_DI_LIFETIME_SQL_OPT_IN explicitly removed before every run.
Each candidate validated in its own clean detached worktree under %TEMP%\hr-cand-val-008. No branches combined, no cherry-picks.

## Summary

| Candidate | HEAD | Actual parent | Expected parent | Build | Full tests | Focused | Verdict |
|---|---|---|---|---|---|---|---|
| A — Sami P0-4 | 50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014 | 9f95f561d4eb0a42b37030a2216e5740d260dea4 | 9f95f561d4eb0a42b37030a2216e5740d260dea4 (match) | 0 warn / 0 err | 179 P / 0 F / 16 S / 195 | 12/12 | **PASS** |
| B — Morgan P0-7 | c7d4362d214dd34d0b04911383b5a8bd44823349 | d2b05e2024b568e0468fb89be6972304e7572c3f | 21cc9c5e33644150648715cb498057b9af03ea13 (**MISMATCH**; is grandparent) | 0 warn / 0 err | 299 P / 0 F / 35 S / 334 | 19/19 | **BLOCKED** (parent mismatch only; technically green) |

## Candidate A — Sami P0-4

- HEAD: 50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014 — `fix(leave): restore the employee-row leave window entry point`
- HEAD^: 9f95f561d4eb0a42b37030a2216e5740d260dea4 (matches expected); `merge-base --is-ancestor` exit 0; merge-base with origin/master: a246f36e0b40e6f2ba54ddb741b2808ed51f9045
- git status --short: clean; git fsck --no-dangling: exit 0
- dotnet restore HR.slnx: exit 0
- dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true: exit 0, 0 warnings, 0 errors, 14.8 s
- Full offline tests (a-full.trx): exit 0 — Passed 179, Failed 0, Skipped 16, Total 195
- Skips: 16 × `متغیر HR_TEST_SQL تنظیم نشده؛ آزمون پایگاه رد می‌شود.`
- Focused (a-focused.trx): filter `FullyQualifiedName~LeaveUiRestoration|FullyQualifiedName~LeaveOverlap` — exit 0, Passed 12, Failed 0, Skipped 0, Total 12
- Changed files: HR.Tests/LeaveUiRestorationTests.cs (+489), HR/Controls/EmployeeRowControl.xaml, HR/Controls/EmployeeRowControl.xaml.cs, HR/Pages/LeaveWindow.xaml, HR/Pages/LeaveWindow.xaml.cs, implementation report (6 files, +767/−6).
- Regression review: parent baseline 162 P / 0 F / 16 S / 178 → 179 P / 0 F / 16 S / 195 (+17 new passing tests, same 16 SQL skips, 0 failures). Changes are confined to leave UI wiring and tests; no SQL scripts, HRSmoke or Personnel touched. No regression.

## Candidate B — Morgan P0-7

- HEAD: c7d4362d214dd34d0b04911383b5a8bd44823349 — `test(p0): prove DocumentLink and Assessment failures roll back employee SQL`
- HEAD^: **d2b05e2024b568e0468fb89be6972304e7572c3f** (`docs(p0): add employee-interview atomicity implementation report`, docs-only: 1 IMPLEMENTATION-REPORT.md, +188). Expected parent 21cc9c5e33644150648715cb498057b9af03ea13 (`fix(p0): persist employee create/update and interviews in one SQL transaction`) is HEAD~2. `merge-base --is-ancestor 21cc9c5e… HEAD` exit 0. Range 21cc9c5e..HEAD = d2b05e2, c7d4362.
- merge-base with origin/master: a246f36e0b40e6f2ba54ddb741b2808ed51f9045
- git status --short: clean; git fsck --no-dangling: exit 0
- dotnet restore: exit 0
- Release build TreatWarningsAsErrors=true: exit 0, 0 warnings, 0 errors, 13.4 s
- Full offline tests (b-full.trx): exit 0 — Passed 299, Failed 0, Skipped 35, Total 334
- Skips: 19 × `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`; 16 × `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
- Focused (b-focused.trx): filter `FullyQualifiedName~EmployeeInterviewAtomicity` — exit 0, Passed 19, Failed 0, Skipped 0, Total 19
- Changed files (HEAD): HR.Tests/EmployeeInterviewAtomicityTests.cs (+256) only. Intermediate commit d2b05e2 is docs-only.
- Regression review: test-only commit, 0 failures, skips are solely SQL opt-in gated. No SQL scripts, HRSmoke or Personnel touched. No parent test run was performed for 21cc9c5e/d2b05e2 in this task.
- Verdict: **BLOCKED** — build and tests are green, but HEAD^ does not equal the stated expected parent. Unblocks if the expected parent is corrected to d2b05e2024b568e0468fb89be6972304e7572c3f (or the docs commit is accepted as intended).

## Interactive WPF

NOT TESTED (both candidates).

## Restrictions compliance

No SQL Server / LocalDB connection, no sqlcmd, no database created or deleted, HRSmoke and Personnel untouched, no CREATE/VERIFY scripts, no source or test modifications, no PR or merge. Only this report is committed.
