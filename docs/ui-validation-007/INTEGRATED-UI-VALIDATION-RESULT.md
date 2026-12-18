# TASK-UI-VALIDATION-007 — Integrated Baseline & Interactive Runtime Validation Result

## Final Status

**PARTIALLY VALIDATED**

- **Automated Baseline Validation (Phase A)**: **AUTOMATED PASS**
- **Interactive Windows Runtime (Phase B)**: **BLOCKED / NOT TESTED** (interactive desktop / WPF GUI control unavailable over remote shell)
- **Full Runtime Closure**: **NOT ACHIEVED** (interactive scenarios `G0`, `G1`, `E1`–`E6`, `E8`–`E10`, and `F1`–`F18` remain `NOT TESTED`; full `PASS` is not claimed)

---

## 1. Integrated Baseline & Artifact Provenance

| Item | Verified Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Integrated Baseline Commit SHA | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Expected Tree SHA | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| Verified Tree SHA | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` (**EXACT MATCH**) |
| Previous Windows Validation Report Commit | `6eb752af147765fcf004bd5f91faf5e594a23aee` (`docs/ui-validation-006-windows-results`) |
| Shallow Repository Check | `false` (`evidence/shallow.log`) |
| Git Integrity (`git fsck --full`) | Exit `0` (`evidence/git-fsck.log`) |
| Working Tree Cleanliness | Clean before and after build/test (`evidence/status.log`) |
| Corrected Smoke Checklist Path | `docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md` *(note: `docs/ui-validation-003-hardening/RUNTIME-SMOKE-CHECKLIST.md` returns 404)* |
| Corrected Smoke Checklist Commit / Ref | `1e2f816c8df494fd405e89ac9bd6eda88ab816be` (also identical on `docs/ui-validation-003-hardening` at `7a1daa706f2d0684b46069620221a7fc57bdcc32`) |
| Corrected Smoke Checklist Blob SHA | `f601a224d628879ada660101a9b5b95b7cb31df3` (contains `SMOKE-A = 5`, `SMOKE-DELETE`, and `E5R` restoration) |

---

## 2. Actual Windows Execution Environment

| Item | Verified Value |
|---|---|
| Operating System | Microsoft Windows 11 Enterprise, Version `10.0.26300`, Build `26300`, 64-bit |
| PowerShell 7 Used | Portable PowerShell `7.4.6` (isolated temporary directory; `pwsh` not on system `PATH`) |
| .NET SDKs Installed | `8.0.428`, `11.0.101` (`evidence/dotnet-sdks.log`) |
| .NET SDK Used | `11.0.101`, MSBuild `18.12.4-1.26569.104+d203efbcc` (`evidence/sdk-version.log`, `evidence/dotnet-info.log`) |
| Git | `git version 2.56.1.windows.1` (`evidence/git-version.log`) |
| Execution Timestamp | `2026-12-18 04:43–04:50 PST (UTC-8)` |

---

## 3. Phase A — Integrated Baseline Automated Validation (AUTOMATED PASS)

All steps were executed directly against a fresh detached checkout of `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` in an isolated temporary directory. No separate UI-005 or UI-007 branch results were substituted.

### 3.1 Restore & Release Build

| Step | Command | Exit Code | Result | Evidence |
|---|---|---|---|---|
| Restore | `dotnet restore HR.slnx --verbosity normal` | `0` | **PASS** | `evidence/restore.log` |
| Build | `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true --verbosity normal` | `0` | **PASS** (`0 Warning(s)`, `0 Error(s)`, `00:00:05.43`) | `evidence/build.log` |

### 3.2 Test Discovery, SQL Exclusion & Offline Execution

Static source analysis of `HR.Tests` (`evidence/sql-dependent-scan.log`) identified `[CollectionDefinition("AuthSession")]` bound to `ICollectionFixture<SqlServerFixture>` and **18 SQL-dependent test classes** (plus 4 helper/nested classes within those files). All 31 tests belonging to those classes were safely excluded via `--filter` (`evidence/test-filter.log`, `evidence/excluded-tests.log`).

Every `dotnet test` child process ran with fail-closed isolation (`evidence/child-env.log`):
- `PERSONNEL_CONNECTION` set to an unreachable local endpoint pointing to a non-`Personnel` database (`HR_OFFLINE_BLOCKED_NON_PERSONNEL`).
- `HR_TEST_SQL`, `HR_TEST_SQL_RECOVERY`, and `HR_FILE_STORAGE` unset.

| Metric | Count / Value | Evidence |
|---|---|---|
| Total Tests Discovered (`--list-tests`) | **162** | `evidence/list-all.log` |
| SQL-Dependent Tests Excluded | **31** | `evidence/excluded-tests.log`, `evidence/sql-dependent-scan.log` |
| Safe Offline Tests Discovered (filtered) | **131** | `evidence/list-filtered.log` |
| Offline Tests Executed | **131** | `evidence/test.log`, `evidence/testresults/tests.trx` |
| Passed | **131** | `evidence/testresults/tests.trx` |
| Failed | **0** | `evidence/testresults/tests.trx` |
| Skipped / Not Executed | **0** | `evidence/testresults/tests.trx` |
| Test Command Exit Code | `0` | `evidence/test.log` |
| TRX ResultSummary Outcome | `Completed` | `evidence/testresults/tests.trx` |
| Static Check (E7: `App.Services` in `HR/Pages/LoginWindow.xaml.cs`) | **0 matches (PASS)** | `evidence/static-grep-loginwindow.log` |

### 3.3 Excluded SQL-Dependent Test Classes (18 Test Classes / 31 Tests)

`AssignmentTests` (3), `AuthFlowTests` (1), `AuthServiceFactoryLifetimeTests` (3), `DashboardTests` (4), `DashboardFlowTests` (2), `DepartmentRulesTests` (1), `DirectManagerTests` (1), `EmployeeDeleteTests` (1), `EmployeeDepartmentFlowTests` (1), `EmployeeFileFlowTests` (1), `EmployeeFormFieldRules` (1), `EmployeeFormFieldFlowTests` (1), `InterviewTests` (1), `LeaveServiceFactoryLifetimeTests` (6), `LeaveTests` (1), `LeaveFlowTests` (1), `LookupSeedTests` (1), `PhotoSelfAssessmentUpdateTests` (1).

---

## 4. Phase B — Interactive Windows Runtime (BLOCKED / NOT TESTED)

### 4.1 Capability Determination

Interactive desktop access to WPF windows on the Windows PC is **not available** in this execution environment (`evidence/phase-b-capability.log`):
- **Available**: Non-GUI remote PowerShell command execution (`shell`) and file reads (`read`).
- **Unavailable**:
  - Interactive desktop screen viewing and screenshot capture.
  - Mouse, keyboard, and WPF window input automation.
  - Interactive UI inspection and dialog/window interaction (`LoginWindow`, `MainWindow`, modal dialogs, print/export flows, SSMS / Extended Events).

Per `TASK-UI-VALIDATION-007`, because interactive desktop access does not exist:
- The manual runtime phase was **stopped immediately**.
- **No UI interactions were simulated** and **no manual scenarios are claimed as passed**.
- **No disposable SQL database was created**.

### 4.2 Smoke Checklist Scenario Status

| Section | Scenarios | Status | Notes |
|---|---|---|---|
| Section G | `G0`, `G1` | **NOT TESTED** | Interactive desktop / WPF GUI access unavailable |
| Section E (UI-005) | `E1`–`E6`, `E8`–`E10` | **NOT TESTED** | Interactive desktop / WPF GUI access unavailable |
| Section E (UI-005) | `E7` | **PASS (Static)** | `0` matches for `App.Services` in `HR/Pages/LoginWindow.xaml.cs` (`evidence/static-grep-loginwindow.log`) |
| Section F (UI-007) | `F1`–`F18` | **NOT TESTED** | Interactive desktop / WPF GUI access unavailable; `E5R` DB restoration/identity prerequisite not reached |

---

## 5. Phase C — SQL & Environment Safety Verification

- Caller environment verified before execution (`evidence/safety-env.log`):
  - `PERSONNEL_CONNECTION=<UNSET>`
  - `HR_TEST_SQL=<UNSET>`
  - `HR_TEST_SQL_RECOVERY=<UNSET>`
  - `ASPNETCORE_ENVIRONMENT=<UNSET>`
  - `DOTNET_ENVIRONMENT=<UNSET>`
- Zero connections to production or operational `Personnel` SQL databases.
- Zero SQL migrations, DDL statements, or disposable database creations executed.
- `Recovery` was not enabled, `FeatureEnabled` was not modified, and zero physical file operations were performed on application storage.
- Zero application source code, XAML, test, or configuration files were modified.

---

## 6. Findings

### Blocker Findings
- **B-01 (Interactive Runtime Closure Blocked)**: Interactive desktop / WPF GUI interaction capability (screen capture, window focus, mouse/keyboard/UI Automation driving) is unavailable over the remote shell channel. Consequently, manual runtime scenarios `G0`, `G1`, `E1`–`E6`, `E8`–`E10`, and `F1`–`F18` remain `NOT TESTED`, and full `RUNTIME PASS` cannot be granted.

### Important Findings
- **I-01 (SQL-Dependent Test Coverage Excluded Offline)**: `31` of `162` discovered tests in `HR.Tests` depend on `SqlServerFixture` (which drops and recreates database `Personnel` when `HR_TEST_SQL` is configured) and were safely excluded from offline execution. They require an isolated, disposable SQL Server test instance to execute.
- **I-02 (Checklist Path Discrepancy)**: The path `docs/ui-validation-003-hardening/RUNTIME-SMOKE-CHECKLIST.md` does not exist in the repository (404). The actual corrected checklist containing `SMOKE-A = 5`, `SMOKE-DELETE`, and `E5R` is located at `docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md` (commit `1e2f816c8df494fd405e89ac9bd6eda88ab816be`, blob `f601a224d628879ada660101a9b5b95b7cb31df3`, also present at `7a1daa706f2d0684b46069620221a7fc57bdcc32`).
- **I-03 (PowerShell 7 Not on System PATH)**: PowerShell 7 (`pwsh`) is not preinstalled on `PATH` on the Windows PC; validation ran using portable PowerShell `7.4.6` in an isolated temporary directory.

---

## 7. Sanitized Evidence Inventory

All evidence files under `docs/ui-validation-007/evidence/` were sanitized and verified to contain zero usernames, private local paths, hostnames, credentials, tokens, or live connection strings:

- `evidence/SUMMARY.txt`
- `evidence/build.log`
- `evidence/child-env.log`
- `evidence/dotnet-info.log`
- `evidence/dotnet-sdks.log`
- `evidence/excluded-tests.log`
- `evidence/git-checkout.log`
- `evidence/git-clone.log`
- `evidence/git-fetch.log`
- `evidence/git-fsck.log`
- `evidence/git-version.log`
- `evidence/head.log`
- `evidence/list-all.log`
- `evidence/list-filtered.log`
- `evidence/phase-b-capability.log`
- `evidence/restore.log`
- `evidence/safety-env.log`
- `evidence/sdk-version.log`
- `evidence/shallow.log`
- `evidence/sql-dependent-scan.log`
- `evidence/static-grep-loginwindow.log`
- `evidence/status.log`
- `evidence/test-filter.log`
- `evidence/test.log`
- `evidence/testresults/tests.trx`
- `evidence/tree.log`
