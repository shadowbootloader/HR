# TASK-UI-VALIDATION-006-MARTIN — Windows Validation Result

## Overall Status

**PASS** *(Automated Phase A & Phase B Windows validation: **PASS** for both UI-007 and UI-005; Manual Runtime Smoke Checklist Phase C E/F/G: **NOT TESTED** except automated E7 **PASS**, because interactive desktop GUI / SSMS / Extended Events are unavailable in headless remote shell execution.)*

---

## 1. Execution Environment (Actual Windows PC)

| Item | Verified Value |
|---|---|
| Operating System | Microsoft Windows 11 Enterprise, Version `10.0.26300`, Build `26300`, 64-bit |
| Preinstalled Shell | Windows PowerShell `5.1.26100.10248` (`pwsh` was not preinstalled on `PATH`) |
| PowerShell 7 Used | Official portable PowerShell `7.4.6` (`PowerShell-7.4.6-win-x64.zip`) extracted to an isolated temporary directory (no system-wide installation, no registry/PATH changes) |
| .NET SDKs Installed | `8.0.428`, `11.0.101` |
| .NET SDK Used by Build | `11.0.101` (`global.json` absent; satisfies `>= 10`) |
| .NET Desktop Runtimes | `Microsoft.WindowsDesktop.App` `8.0.27`, `8.0.34`, `9.0.23`, `10.0.16`, `11.0.1` |
| .NET Core Runtimes | `Microsoft.NETCore.App` `8.0.27`, `8.0.34`, `9.0.23`, `10.0.16`, `11.0.1` |
| Git | `git version 2.56.1.windows.1` |
| SQL Tooling Present | `SqlLocalDB.exe` (SQL Server 170; automatic instance `MSSQLLocalDB` not created), `SQLCMD.EXE`, `SQLWriter` service running |
| Execution Timestamp | `2026-12-18 04:29–04:30 PST (UTC-8)` |

---

## 2. Repository, Artifacts & Integrity Verification (Phase A)

| Artifact / Reference | Expected | Verified | Status |
|---|---|---|---|
| Repository | `https://github.com/shadowbootloader/HR` | Reachable (HTTP 200; `git ls-remote` exit 0) | **PASS** |
| Reference readiness commit | `7a1daa706f2d0684b46069620221a7fc57bdcc32` | Verified on `docs/ui-validation-003-hardening` | **PASS** |
| Validation bundle SHA-256 (`HR-ui-validation.bundle`) | `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` | `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` | **PASS** |
| Bundle integrity (`git bundle verify`) | Complete history, exit 0 | `okay, complete history` (`evidence/bundle-verify.log`) | **PASS** |
| `docs/ui-validation-001/validate-ui.ps1` Git blob | `9951d348253389a872f5a60d1c87d8a135068307` | `9951d348253389a872f5a60d1c87d8a135068307` | **PASS** |
| `docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md` (`1e2f816c`) Git blob | `f601a224d628879ada660101a9b5b95b7cb31df3` | `f601a224d628879ada660101a9b5b95b7cb31df3` | **PASS** |

### Bundle Heads Verified (All 6 Match)

| Branch | Verified Commit SHA | Status |
|---|---|---|
| `baseline-b1f83b3` | `b1f83b36cd8ac456728066505955cfd3c11d612d` | **VERIFIED** |
| `ui-004/department-static-event-lifetime` | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | **VERIFIED** |
| `ui-005/loginwindow-constructor-injection` | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | **VERIFIED & BUILT/TESTED** |
| `ui-006/department-staff-refresh` | `a2e8015d79de7ba62886c282655422eca81835ff` | **VERIFIED** |
| `ui-006/department-staff-refresh-review-fixes` | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | **VERIFIED** |
| `ui-007/department-kpi-refresh` | `44f48dd7fbce96a3ca49103231f1f0858f84767b` | **VERIFIED & BUILT/TESTED** |

---

## 3. Automated Validation Results (Phase B — `validate-ui.ps1`)

- **Command executed:** `pwsh.exe -NoProfile -File <STAGING_DIR>\validate-ui.ps1 -Bundle <STAGING_DIR>\HR-ui-validation.bundle -Work <WORK_DIR>`
- **Script Exit Code:** `0`
- **Script Overall Verdict:** `OVERALL: PASS` (see `evidence/SUMMARY.txt`)
- **Execution Note:** An initial execution encountered a transient DNS resolution failure (`NU1301: No such host is known. (api.nuget.org:443)`) during `UI-007` `dotnet restore`, while `UI-005` restored, built, and passed 131/131 tests and populated the local NuGet cache. Re-running the exact unmodified `validate-ui.ps1` in a fresh, empty work directory succeeded end-to-end with exit code `0` for both `UI-007` and `UI-005`. All evidence under `evidence/` is from that clean, complete exit-code-0 run.

### Per-Reference Summary

| Metric | UI-007 (`ui-007/department-kpi-refresh`) | UI-005 (`ui-005/loginwindow-constructor-injection`) |
|---|---|---|
| Checked-out HEAD SHA | `44f48dd7fbce96a3ca49103231f1f0858f84767b` | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| Non-shallow / `git fsck --full` / Clean tree | PASS (`shallow=false`, exit 0, clean) | PASS (`shallow=false`, exit 0, clean) |
| Fail-closed `SqlServerFixture` scan | PASS (20 classes, all in allowlist) | PASS (20 classes, all in allowlist) |
| Static check (`App.Services` in `LoginWindow.xaml.cs`) | N/A | **PASS** (`git grep` exit 1 = no match) |
| `dotnet restore HR.slnx` Exit Code | `0` | `0` |
| `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true` Exit Code | `0` | `0` |
| Build Warnings / Errors | `0 Warning(s)` / `0 Error(s)` | `0 Warning(s)` / `0 Error(s)` |
| Produced Binary | `<WORK_DIR>\wt-ui-007\HR\bin\Release\net10.0-windows\HR.exe` | `<WORK_DIR>\wt-ui-005\HR\bin\Release\net10.0-windows\HR.exe` |
| Test Discovery & Filter Proof | `all=162`, `selected=131`, `excluded-in-all=31`, `excluded-in-selected=0` | `all=162`, `selected=131`, `excluded-in-all=31`, `excluded-in-selected=0` |
| `dotnet test` Exit Code | `0` | `0` |
| Tests: Total / Executed / Passed / Failed / Skipped | `131` / `131` / `131` / `0` / `0` | `131` / `131` / `131` / `0` / `0` |
| Errors / Timeouts / Aborted | `0` | `0` |
| Build Log | `evidence/ui-007-build.log` | `evidence/ui-005-build.log` |
| Test Log | `evidence/ui-007-test.log` | `evidence/ui-005-test.log` |
| TRX File | `evidence/ui-007-testresults/tests.trx` | `evidence/ui-005-testresults/tests.trx` |

---

## 4. SQL Database Identity & Safety Verification (Phase C)

| Safety Control | Status | Verification Evidence |
|---|---|---|
| Caller env `HR_TEST_SQL` | **UNSET** | Verified before and inside `validate-ui.ps1` (`evidence/SUMMARY.txt`) |
| Caller env `HR_TEST_SQL_RECOVERY` | **UNSET** | Verified before and inside `validate-ui.ps1` (`evidence/SUMMARY.txt`) |
| Caller env `PERSONNEL_CONNECTION` | **UNSET** | Verified before and inside `validate-ui.ps1` (`evidence/SUMMARY.txt`) |
| Child test process isolation | **ENFORCED** | Harness injected unreachable `Server=tcp:127.0.0.1,1;Database=HR_VALIDATION_UNREACHABLE;...` and removed `HR_TEST_SQL*` on every `dotnet test` child process (logged as `CHILD ENV VERIFIED` in `ui-007-test.log` and `ui-005-test.log`) |
| SQL-fixture-bound test exclusion | **ENFORCED** | 18 allowlisted fixture classes (31 test methods) excluded; 0 leaked into selected tests |
| Production / real `Personnel` DB touched | **NONE** | No SQL Server connection was opened; no migrations, DDL, or `FeatureEnabled` changes were performed |
| Disposable smoke DB (`HR_SMOKE_<date>` / `HR_SMOKE_EMPTY_<date>`) | **NOT CREATED / NOT CONNECTED** | Interactive WPF GUI execution and SSMS verification could not be performed in this headless remote shell session, so no smoke database was provisioned or exercised |

---

## 5. Manual Runtime Smoke Checklist Results (Sections G / E / F)

Checklist baseline: `docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md` at commit `1e2f816c8df494fd405e89ac9bd6eda88ab816be` (Git blob `f601a224d628879ada660101a9b5b95b7cb31df3`).

### Gate G0 & Gate G1

| Gate / Rows | Result | Reason |
|---|---|---|
| **G0** (G0.1–G0.5 — disposable `HR_SMOKE_<date>` & `HR_SMOKE_EMPTY_<date>` setup, seed data `SMOKE-A` = 5, `SMOKE-DELETE` = 2, `SMOKE-EMPTY` = 0, `SMOKE-PAGING` >= 60, SSMS session proof) | **NOT TESTED** | Interactive desktop GUI and SSMS session verification are unavailable in headless remote PowerShell execution. |
| **G1** (G1.1–G1.4 — verify `HR_SMOKE_<date>` connection before section F, never `Personnel` or `HR_SMOKE_EMPTY`) | **NOT TESTED** | Depends on G0 and E5R. |

### Section E — UI-005 (`49283b34f4f8c7d60c43c768eddd8b33b303d89f`)

| Scenario | Result | Evidence / Reason |
|---|---|---|
| E1–E4 | **NOT TESTED** | Interactive WPF GUI unavailable; G0 not executed |
| E5 | **NOT TESTED** | Interactive WPF GUI & `HR_SMOKE_EMPTY_<date>` not executed |
| E5R | **NOT TESTED** | Depends on E5; not executed |
| E6 | **NOT TESTED** | Interactive WPF GUI unavailable; G0/E5R not executed |
| **E7** | **PASS** | Automated static check `git grep -n -F -e App.Services -- HR/Pages/LoginWindow.xaml.cs` exited `1` (no match) — `evidence/ui-005-static-grep.log` |
| E8–E10 | **NOT TESTED** | Interactive WPF GUI unavailable; G0/E5R not executed |

**Section E Totals:** `1 PASS`, `0 FAIL`, `10 NOT TESTED`.

### Section F — UI-007 (`44f48dd7fbce96a3ca49103231f1f0858f84767b`)

| Scenario | Result | Evidence / Reason |
|---|---|---|
| F1–F11, F14–F18 | **NOT TESTED** | Interactive WPF GUI & SSMS unavailable; G1 not executed |
| F12 | **NOT TESTED** | Requires interactive WPF GUI + Extended Events session on disposable SQL DB |
| F13 | **NOT TESTED** | Deferred / NOT TESTED by design per checklist |

**Section F Totals:** `0 PASS`, `0 FAIL`, `18 NOT TESTED`.

---

## 6. Failures, Skipped Tests, Limitations & Untested Scenarios

1. **Automated build & test failures:** None in the clean validation run (`0` build warnings, `0` build errors, `0` test failures, `0` skipped offline tests across both `UI-007` and `UI-005`).
2. **Excluded SQL-fixture tests:** `31` test methods across `18` `SqlServerFixture`-bound classes are intentionally excluded by `validate-ui.ps1`'s fail-closed filter (offline suite covers `131 / 162` discovered tests).
3. **PowerShell 7 portability note:** `pwsh` was not preinstalled on the Windows PC (only Windows PowerShell 5.1 was present). Official portable PowerShell `7.4.6` was extracted into an isolated temporary folder solely to run the unmodified `validate-ui.ps1` without modifying the system.
4. **Transient NuGet DNS dropout on first attempt:** The first run of `validate-ui.ps1` hit `NU1301` DNS errors during `UI-007` restore; once connectivity stabilized and packages were cached, a fresh re-run passed all stages for both refs.
5. **Interactive runtime smoke validation not executed:** Because remote execution on the Windows PC is headless PowerShell without interactive desktop GUI control, SSMS screenshots, or Extended Events capture, manual runtime smoke scenarios (G0, G1, E1–E6, E5R, E8–E10, F1–F18) remain **NOT TESTED** and must be completed interactively by a desktop operator using the built `HR.exe` binaries against a dedicated disposable SQL instance.
6. **Sanitization:** All 32 evidence files under `docs/ui-validation-006/evidence/` were sanitized to remove local Windows usernames, machine hostnames, and private local profile/temp paths (verified `0` remaining occurrences).

---

## 7. Evidence Inventory (`docs/ui-validation-006/evidence/`)

- `SUMMARY.txt` — Full `validate-ui.ps1` execution transcript and final summary
- `bundle-init.log`, `bundle-verify.log`, `bundle-heads.log`, `git-version.log`
- **UI-007:** `ui-007-clone.log`, `ui-007-head.log`, `ui-007-shallow.log`, `ui-007-fsck.log`, `ui-007-status.log`, `ui-007-sdk-version.log`, `ui-007-dotnet-info.log`, `ui-007-restore.log`, `ui-007-build.log`, `ui-007-list-all.log`, `ui-007-list-filtered.log`, `ui-007-test.log`, `ui-007-testresults/tests.trx`
- **UI-005:** `ui-005-clone.log`, `ui-005-head.log`, `ui-005-shallow.log`, `ui-005-fsck.log`, `ui-005-status.log`, `ui-005-sdk-version.log`, `ui-005-dotnet-info.log`, `ui-005-static-grep.log`, `ui-005-restore.log`, `ui-005-build.log`, `ui-005-list-all.log`, `ui-005-list-filtered.log`, `ui-005-test.log`, `ui-005-testresults/tests.trx`
