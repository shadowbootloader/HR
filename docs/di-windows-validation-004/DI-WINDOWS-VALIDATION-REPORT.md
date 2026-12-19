# DI Hardening Windows Validation Report — `TASK-MARTIN-DI-WINDOWS-VALIDATION-004`

## 1. Scope and Provenance

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Validated source commit | `efce1222099447df2d2efaa723c230e63fc041a8` (`fix(di): route remaining UI consumers through the context factory`) |
| Exact parent of source commit | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` (`fix(di): scope overview, assessment center, and supplementary contexts`) |
| Exact tree SHA of source commit | `be8bc02ad9c2d90ae2fd7b0dedff4d4d58fff1a5` |
| Source remote branch | `origin/di/post-implementation-hardening-001` |
| Documentation branch | `docs/di-windows-validation-004` (docs-only, based directly on `efce1222099447df2d2efaa723c230e63fc041a8`) |
| Windows environment | Microsoft Windows 11 Enterprise, Version `10.0.26300`, Build `26300` (`DESKTOP-C119185`), Windows PowerShell `5.1.26100.10248` |
| .NET SDK & runtimes | SDK `11.0.101`; target frameworks `net10.0` / `net10.0-windows` (`Microsoft.NETCore.App 10.0.16`, `Microsoft.WindowsDesktop.App 10.0.16`) |
| SQL Server / LocalDB / Migrations / `Personnel` | **NONE (NOT EXECUTED / NOT TOUCHED)** |
| RDP configuration changes | **NONE** |
| Source / Test modifications | **NONE** |
| Interactive WPF UI execution | **NOT TESTED** (not launched to avoid SQL/`Personnel` startup connections and because no automated interactive GUI test harness was executed) |
| Final status | **PASS (Windows Release & Warnings-as-Errors Builds, Complete Offline Suite 174/190 with 16 SQL Skips, 74/74 Focused DI Lifetime Tests, 6/6 Creation-Site Audit Tests, and Static Audit) — Interactive WPF & SQL Integration Remain NOT TESTED** |

---

## 2. Git Integrity and Clean Worktree Verification

Clean detached worktree created on Windows at `C:\Users\MasterDeveloper\AppData\Local\Temp\hr-di-val-004\worktree`.

| Check | Result | Preserved log |
|---|---|---|
| `git rev-parse HEAD` | `efce1222099447df2d2efaa723c230e63fc041a8` (exact match) | `04-git-verify.log` |
| `git rev-parse HEAD^` | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` (exact match) | `04-git-verify.log` |
| `git rev-parse HEAD^{tree}` | `be8bc02ad9c2d90ae2fd7b0dedff4d4d58fff1a5` | `04-git-verify.log` |
| `git fsck --full` | **PASS** (exit code `0`) | `03-git-fsck.log` |
| `git status --porcelain=v1` (before & after builds/tests) | **PASS** (clean / empty) | `04-git-verify.log`, `12-summary.log` |

---

## 3. Windows Restore, Release Build, and Warnings-as-Errors Results

| Step | Target | Exit code | Warnings | Errors | Duration | Status | Preserved log |
|---|---|---:|---:|---:|---:|---|---|
| Restore | `HR.Core\HR.Core.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_Core_HR_Core_csproj.log` |
| Restore | `HR\HR.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_HR_csproj.log` |
| Restore | `HR.Tests\HR.Tests.csproj` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_Tests_HR_Tests_csproj.log` |
| Restore | `HR.slnx` | `0` | `0` | `0` | — | **PASS** | `05-restore-HR_slnx.log` |
| Release build (`-c Release --no-restore`) | `HR.Core\HR.Core.csproj` | `0` | `0` | `0` | `2.40s` | **PASS** | `06-build-release-HR_Core_HR_Core_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR\HR.csproj` (`net10.0-windows`) | `0` | `0` | `0` | `15.00s` | **PASS** | `06-build-release-HR_HR_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR.Tests\HR.Tests.csproj` | `0` | `0` | `0` | `2.72s` | **PASS** | `06-build-release-HR_Tests_HR_Tests_csproj.log` |
| Release build (`-c Release --no-restore`) | `HR.slnx` | `0` | `0` | `0` | `2.12s` | **PASS** | `06-build-release-HR_slnx.log` |
| Warnings-as-errors (`-p:TreatWarningsAsErrors=true --no-incremental`) | `HR.Core\HR.Core.csproj` | `0` | `0` | `0` | `4.61s` | **PASS** | `07-build-warnaserror-HR_Core_HR_Core_csproj.log` |
| Warnings-as-errors (`-p:TreatWarningsAsErrors=true --no-incremental`) | `HR\HR.csproj` (`net10.0-windows`) | `0` | `0` | `0` | `16.97s` | **PASS** | `07-build-warnaserror-HR_HR_csproj.log` |
| Warnings-as-errors (`-p:TreatWarningsAsErrors=true --no-incremental`) | `HR.Tests\HR.Tests.csproj` | `0` | `0` | `0` | `5.50s` | **PASS** | `07-build-warnaserror-HR_Tests_HR_Tests_csproj.log` |
| Warnings-as-errors (`-p:TreatWarningsAsErrors=true --no-incremental`) | `HR.slnx` | `0` | `0` | `0` | `15.51s` | **PASS** | `07-build-warnaserror-HR_slnx.log` |

---

## 4. Offline Test Suite & Focused DI Test Results

Both `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were explicitly cleared (`""`) before all test runs.

| Run | Filter | Total | Passed | Failed | Skipped (`NOT TESTED`) | Duration | Exit code | Preserved logs |
|---|---|---:|---:|---:|---:|---:|---:|---|
| Complete offline test suite | *(none)* | **190** | **174** | **0** | **16** | `21.08s` | `0` | `08-dotnet-test-all.log`, `08-all-tests.trx` |
| DI finalization lifetime tests | `FullyQualifiedName~DiFinalizationFactoryLifetimeTests` | **22** | **22** | **0** | **0** | `8.95s` | `0` | `09-dotnet-test-di-finalization.log`, `09-di-finalization-tests.trx` |
| UI creation-site audit tests | `FullyQualifiedName~UiCreationSiteAuditTests` | **6** | **6** | **0** | **0** | `0.65s` | `0` | `10-dotnet-test-ui-audit.log`, `10-ui-audit-tests.trx` |
| Focused DI lifetime suite (Morgan's exact filter) | `FactoryLifetimeTests\|AppCompositionFactoryTests\|LookupCacheLifetimeTests\|DiFinalizationFactoryLifetimeTests` | **74** | **74** | **0** | **0** | `12.92s` | `0` | `13-dotnet-test-morgan-focused-di.log`, `13-morgan-focused-di.trx` |

### 4.1 Comparison with Morgan's Report (`1df6beee7e8ce1e05c3313f4bad6b55dd08b8e30`)

| Metric | Morgan's Report (Linux `-p:EnableWindowsTargeting=true`) | Martin's Windows Validation (`DESKTOP-C119185`, `net10.0-windows`) | Match? |
|---|---|---|---|
| Release & `TreatWarningsAsErrors=true` builds | `0 Warning(s)`, `0 Error(s)` | `0 Warning(s)`, `0 Error(s)` | **Exact match** |
| Complete offline test suite | `190` total, `174` passed, `0` failed, `16` skipped | `190` total, `174` passed, `0` failed, `16` skipped | **Exact match** |
| Focused DI lifetime suite | `74/74` passed | `74/74` passed (including `22/22` in `DiFinalizationFactoryLifetimeTests`) | **Exact match** |
| UI creation-site audit tests | `6/6` passed | `6/6` passed | **Exact match** |

The 16 skipped tests are the SQL Server `SkippableFact` integration tests guarded by `HR_TEST_SQL` and remain **NOT TESTED**.

---

## 5. Static Audit of All 8 Changed WPF Creation Paths & Four-Defect Verification

### 5.1 All 8 Changed WPF Creation Paths (at `efce1222099447df2d2efaa723c230e63fc041a8`)

| File | Factory null-check -> `InitializeComponent()` | Verified Change |
|---|---|---|
| `HR/Pages/DepartmentsPage.xaml.cs` | L29 -> L30 | L42: `using var service = new DepartmentService(_dbContextFactory);` (was `new DepartmentService()`). |
| `HR/Pages/AddDepartmentPage.xaml.cs` | L32 -> L33 | L52 (`InitAsync`), L104 (`LoadForEditAsync`), L172 (`SaveDepartmentBtn_Click`): `using var departmentService = new DepartmentService(_dbContextFactory);`. |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | L38 -> L39 | L175 (`BindDepartmentAsync`), L351 (`DeleteDepartment_Click`): `using var service = new DepartmentService(_dbContextFactory);`. |
| `HR/Pages/AddEmployeePage.xaml.cs` | L41 -> L42 | L162: `"Interview" => new InterviewInfo(_dbContextFactory)`. |
| `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` | L20 -> L21 | Constructor requires `IDbContextFactory<PersonnelDbContext>` stored in `private readonly _dbContextFactory`; L39 (`PersistAsync`) uses `using var interviews = new InterviewService(_dbContextFactory);`. |
| `HR/Pages/AssessmentEditorPage.xaml.cs` | L17 -> L18 | Constructor requires `IDbContextFactory<PersonnelDbContext>` stored in `private readonly _dbContextFactory`; L97 (`Save_Click`) uses `using var assessments = new AssessmentService(_dbContextFactory);`. |
| `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` | L43 -> L44 | L593 (`BtnNewTest_Click`): `NavigationService?.Navigate(new AssessmentEditorPage(_dbContextFactory));`. |
| `HR/Pages/EmployeeListPage.xaml.cs` | L72 -> L73 | `ApplyRosterMetricsAsync`: L145 null-checks `dbContextFactory`; L146–147 creates `await using var completenessDb = dbContextFactory.CreateDbContext(); using (var completeness = new ProfileCompletenessReader(completenessDb))` (was `new ProfileCompletenessReader()`). |

None of the 8 files retains a `PersonnelDbContext` field across UI lifetime; every service or context is method-local with `using` or `await using`.

### 5.2 Confirmation That Morgan's Four Defects Are Absent

| # | Defect Reported by Morgan | Verification at `efce1222099447df2d2efaa723c230e63fc041a8` |
|---|---|---|
| 1 | `DepartmentsPage`, `AddDepartmentPage`, and `DepartmentDetailPage` instantiated `new DepartmentService()` with owned context | **ABSENT** — all 6 call sites pass `_dbContextFactory`. |
| 2 | `AddEmployeePage` instantiated `new InterviewInfo()` and `InterviewInfo.PersistAsync` instantiated `new InterviewService()` | **ABSENT** — `AddEmployeePage.xaml.cs:162` passes `_dbContextFactory` and `InterviewInfo.xaml.cs:39` passes `_dbContextFactory`. |
| 3 | `EmployeeAssessmentCenterPage.BtnNewTest_Click` instantiated `new AssessmentEditorPage()` and `AssessmentEditorPage.Save_Click` instantiated `new AssessmentService()` | **ABSENT** — `EmployeeAssessmentCenterPage.xaml.cs:593` and `AssessmentEditorPage.xaml.cs:97` both pass `_dbContextFactory`. |
| 4 | `EmployeeListPage.ApplyRosterMetricsAsync` instantiated `new ProfileCompletenessReader()` opening its own `new PersonnelDbContext()` | **ABSENT** — `EmployeeListPage.xaml.cs:146–147` creates a short-lived `await using` context from `dbContextFactory` and passes it into `ProfileCompletenessReader(completenessDb)`. |

### 5.3 Confirmation of No Unintentional UI Visual or Behavioral Changes

- **Zero `.xaml` files modified** in `efce1222099447df2d2efaa723c230e63fc041a8` (diff touches only 8 `.xaml.cs` files and 2 test files).
- `InterviewInfo` and `AssessmentEditorPage` appear in XAML only as `x:Class` on their own files (`HR/Controls/AddEmployees/InterviewInfo.xaml:1`, `HR/Pages/AssessmentEditorPage.xaml:1`); no other XAML instantiates them.
- Diff changes are strictly limited to injecting `IDbContextFactory<PersonnelDbContext>`, adding the 2 required `using` directives, and passing the factory/scoped context to service/reader constructors; no layout, styling, bindings, navigation targets, or UI behavior were altered.

---

## 6. Limitations and Remaining Gaps

1. **Interactive WPF UI runtime — `NOT TESTED`**: Although Windows console session `masterdeveloper` exists, `HR.exe` was intentionally not launched so no SQL Server / `Personnel` database connection would be attempted and no RDP/session changes were made.
2. **SQL Server integration tests — `NOT TESTED`**: The 16 `SkippableFact` tests requiring `HR_TEST_SQL` remain skipped.
3. **Offline DI test coverage boundaries**: The offline factory-lifetime tests use a closed SQL Server options context (`TrackingContext`) and validate context creation/disposal counts primarily along exception/early-return paths; normal non-throwing DB query/write completion and `CancellationToken` paths remain outside offline coverage.
4. **Legacy constructors still declared**: Parameterless/optional-`db` constructors still exist in `HR.Core` services and `HR/Services/Data/LookupService.cs:24`, though grep and `UiCreationSiteAuditTests` confirm no UI call site invokes them.

---

## 7. Preserved Windows Logs

All raw logs and `.trx` files are preserved on `DESKTOP-C119185` under `C:\Users\MasterDeveloper\AppData\Local\Temp\hr-di-val-004\logs\`:
- `00-env.log` — OS, PowerShell, .NET SDK, and read-only session check
- `01-git-fetch.log`, `02-git-worktree-add.log`, `03-git-fsck.log`, `04-git-verify.log` — Git integrity and SHA/parent/tree verification
- `05-restore-*.log`, `06-build-release-*.log`, `07-build-warnaserror-*.log` — Restore, Release, and `TreatWarningsAsErrors=true` build logs for `HR.Core`, `HR`, `HR.Tests`, and `HR.slnx`
- `08-dotnet-test-all.log`, `08-all-tests.trx` — Complete offline test suite (`190` total, `174` passed, `0` failed, `16` skipped)
- `09-dotnet-test-di-finalization.log`, `09-di-finalization-tests.trx` — `DiFinalizationFactoryLifetimeTests` (`22/22` PASS)
- `10-dotnet-test-ui-audit.log`, `10-ui-audit-tests.trx` — `UiCreationSiteAuditTests` (`6/6` PASS)
- `11-dotnet-test-all-di-lifetime.log`, `11-all-di-lifetime-tests.trx` — Broad DI/lifetime filter run
- `13-dotnet-test-morgan-focused-di.log`, `13-morgan-focused-di.trx` — Morgan's exact focused DI filter (`74/74` PASS)
