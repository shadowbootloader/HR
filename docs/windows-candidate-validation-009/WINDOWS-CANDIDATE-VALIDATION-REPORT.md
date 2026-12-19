# Windows Candidate Validation 009 — Leave Lifecycle Hardening

**Verdict: PASS** (offline build/tests + static review). Interactive WPF: **NOT TESTED**.

## Candidate
- HEAD: `f16edc02c21d20a6df8c224842549ca0fb6df92e` — `fix(leave): harden leave lifecycle dates, end idempotency, auth, and submit guards`
- Parent (`HEAD^`): `50c2f3d4ce8a4f1d0e1afee5d54537b9c90d3014` — matches expected
- `git merge-base --is-ancestor 50c2f3d4 f16edc02`: exit 0
- merge-base with `origin/master`: `a246f36e0b40e6f2ba54ddb741b2808ed51f9045`
- Clean detached worktree; `git status --short`: empty; `git fsck --no-dangling`: exit 0

## Environment
- Host DESKTOP-C119185, Microsoft Windows 11 Enterprise, Windows NT 10.0.26300.0
- .NET SDK 11.0.101; tests run on net10.0
- `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL`, `HR_DI_LIFETIME_SQL_OPT_IN` removed from process environment

## Restore / Build
- `dotnet restore HR.slnx`: exit 0
- `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`: exit 0, 0 warnings, 0 errors, ~6.5 s

## Full offline tests (`p0-4-lifecycle-full.trx`)
| Passed | Failed | Skipped | Total | Exit |
|---|---|---|---|---|
| 199 | 0 | 16 | 215 | 0 |

Parent `50c2f3d4`: 179 / 0 / 16 / 195 → **+20 passed, 0 regressions**, skipped unchanged.

### Skipped (16)
All 16: `متغیر HR_TEST_SQL تنظیم نشده؛ آزمون پایگاه رد می‌شود.` (legacy SQL integration tests; SQL opt-in absent by design).

## Focused tests (`LeaveLifecycle|LeaveUiRestoration|LeaveOverlap`)
27 passed / 0 failed / 0 skipped / 27 total, exit 0.
- LeaveLifecycleServiceTests 12, LeaveOverlapServiceTests 12, LeaveLifecycleUiSourceTests 3
- No test class name currently contains `LeaveUiRestoration` (filter matched 0 for that term). Related UI classes ran in full suite: LeaveUiWiringTests 6, LeaveUiAuthorizationAndRefreshTests 8, LeaveUiAffordanceTests 3 — all passed.

## New f16edc0 tests executed in HR.Tests.dll
`HR.Tests/LeaveLifecycleHardeningTests.cs` (new, auto-included by SDK-style HR.Tests.csproj) adds 20 `[Fact]` across 4 classes; all 20 appear exactly once in the full TRX with `outcome="Passed"`:
- LeaveDateHardeningTests (3), LeaveSubmitGuardTests (2), LeaveLifecycleUiSourceTests (3), LeaveLifecycleServiceTests (12)
- e.g. `EndAsync_IsIdempotentForMissingCancelledAlreadyEndedAndRepeatedCalls`, `DowngradeToViewerAfterHrSession_RejectsRegisterEndAndUpdate_WithoutMutation`, `ServiceWrites_RevalidateTheCurrentSession_AfterTheCallerWasAuthorized`, `OpenState_RefreshesAfterSuccessfulRegisterAndEnd_AndStaysUnchangedAfterFailedWrites`, `Guard_RejectsConcurrentRepeatedSubmissions`.

## Changed files
LeaveService.cs, LeaveSubmitGuard.cs (new), LeaveLifecycleHardeningTests.cs (new), EmployeeRowControl.xaml.cs, LeaveWindow.xaml.cs, implementation report. No SQL scripts, HRSmoke or Personnel artifacts touched.

## Static review
- **Authorization:** `AccessGuard.RequirePeopleManagement()` added at service write paths (register/update/end) re-checking the current session right before mutation; UI checks retained. No bypass found.
- **Refresh:** LeaveWindow reloads open-leave state and reapplies write access after failed writes; dialog stays open on failure (no host refresh); host list refreshes only on `DialogResult == true`. EmployeeRowControl prevents opening a second leave dialog.
- **Idempotency:** `EndAsync` returns no-op for missing, cancelled or already-ended leaves; `LeaveSubmitGuard` (Interlocked) blocks double submit of register/end and disables controls while busy.
- **Dates:** default/Min/Max dates rejected in UI and service before context creation; overlap/inclusive semantics unchanged.
- **Regression:** none found.

## Interactive WPF
**NOT TESTED** — no GUI was executed.

## Restrictions compliance
No SQL Server/LocalDB/sqlcmd; no DB created/deleted; HRSmoke and Personnel untouched; no source/test changes; no PR/merge. Temporary worktree removed.