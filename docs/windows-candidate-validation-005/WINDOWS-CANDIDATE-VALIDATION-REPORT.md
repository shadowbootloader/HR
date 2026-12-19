# Windows Candidate Validation Report (`TASK-MARTIN-WINDOWS-CANDIDATE-VALIDATION-005`)

## 1. Metadata & Environment

| Field | Value |
| --- | --- |
| Task ID | `TASK-MARTIN-WINDOWS-CANDIDATE-VALIDATION-005` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Docs Branch | `docs/windows-candidate-validation-005` (branched from `origin/master` `a246f36e0b40e6f2ba54ddb741b2808ed51f9045`) |
| Validation Host | `DESKTOP-C119185` — Microsoft Windows 11 Enterprise `10.0.26300` (Build `26300`), `win-x64` |
| .NET SDKs Installed | `11.0.101` (active; MSBuild `18.12.4`), `8.0.428` |
| .NET Runtimes Installed | `Microsoft.NETCore.App` & `Microsoft.WindowsDesktop.App` `8.0.27`, `8.0.34`, `9.0.23`, `10.0.16`, `11.0.1` (`HR.Tests` targets `net10.0`; `HR` targets `net10.0-windows`) |
| Validation Mode | Independent detached worktrees per commit — offline build & unit tests only (no branch combination or cherry-picking) |
| Interactive WPF Testing | **NOT EXECUTED / NOT REQUIRED** (build-verified only; never claimed as interactively tested) |

### Restrictions Compliance

- Zero SQL Server or LocalDB connections.
- `HRSmoke` was never started, stopped, modified, or deleted.
- Zero `sqlcmd` executions and zero `CREATE`/`VERIFY` smoke script executions.
- Zero access to `Personnel`.
- Zero source or test modifications; zero PR or merge created.

---

## 2. Candidate Summary Matrix

| Candidate | Exact Tested `HEAD` | Exact Parent | `git status` / `git fsck` | Restore | Release Build (`TreatWarningsAsErrors=true`) | Full Offline Tests | Focused Tests | Verdict |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| **P0-2** (`fix(auth): enforce employee-read authorization and Viewer redaction`) | `1b4343de89d9b2d334a12177cd6f7a5dd2dbc427` | `1a38235b29738fa121c8c8b7429a92c6f9d932ca` | Clean / `fsck` exit `0` | Exit `0` | **PASS** (`0` warnings, `0` errors, `25.75s`) | **319 passed, 0 failed, 35 skipped** (`354` total, `34s`) | **64 passed, 0 failed, 0 skipped** (`13s`) | **PASS** |
| **P0-6** (`fix(auth): keep at least one active Admin under concurrent role changes`) | `eb42c4641a7a4ca4f36fddbb59dffb6153057599` | `51fa53915960ad35662b3e3fcabe7ed0da919d87` | Clean / `fsck` exit `0` | Exit `0` | **PASS** (`0` warnings, `0` errors, `19.03s`) | **292 passed, 0 failed, 35 skipped** (`327` total, `35s`) | **12 passed, 0 failed, 0 skipped** (`2s`) | **PASS** |
| **SQL Safety Scanner** (`test(sql): replace fixture batch checks with a shared lexical scanner`) | `b6a51be444aedccbdf81100ca7182e5bb50ea446` | `1dd90c9a1a8f585ab58f9578b6d6589e360f6497` | Clean / `fsck` exit `0` | Exit `0` | **PASS** (`0` warnings, `0` errors, `7.38s`) | **449 passed, 0 failed, 26 skipped** (`475` total, `29s`) | **203 passed, 0 failed, 0 skipped** (`401 ms`) | **PASS** |

---

## 3. Detailed Candidate Results

### 3.1 Candidate 1 — P0-2 (`1b4343de89d9b2d334a12177cd6f7a5dd2dbc427`)

- **Parent SHA**: `1a38235b29738fa121c8c8b7429a92c6f9d932ca`
- **Git integrity**: Clean detached worktree (`git status --short` empty); `git fsck --no-dangling` exit code `0`.
- **Restore**: `dotnet restore HR.slnx` → exit code `0` (`HR.Core`, `HR`, `HR.Tests`).
- **Release build**: `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true` → **Build succeeded** (`0 Warning(s)`, `0 Error(s)`, `25.75s`, exit code `0`).
- **Full offline test run**: `dotnet test HR.slnx -c Release --no-build` → **Passed: 319, Failed: 0, Skipped: 35, Total: 354** (`34s`, exit code `0`).
- **Focused test run** (`EmployeeReadAuthorizationTests`, `DashboardTests`, `DashboardServiceFactoryLifetimeTests`, `EmployeeServiceFactoryLifetimeTests`, `DiFinalizationFactoryLifetimeTests`, `UiCreationSiteAuditTests`): **Passed: 64, Failed: 0, Skipped: 0, Total: 64** (`13s`, exit code `0`).
- **Skipped tests (`35`) & exact reasons**:
  - **16 tests** — `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
  - **19 tests** (`DiLifetimeSqlServerTests`) — `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- **Verdict**: **PASS**

### 3.2 Candidate 2 — P0-6 (`eb42c4641a7a4ca4f36fddbb59dffb6153057599`)

- **Parent SHA**: `51fa53915960ad35662b3e3fcabe7ed0da919d87`
- **Git integrity**: Clean detached worktree (`git status --short` empty); `git fsck --no-dangling` exit code `0`.
- **Restore**: `dotnet restore HR.slnx` → exit code `0` (`HR.Core`, `HR.Tests`, `HR`).
- **Release build**: `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true` → **Build succeeded** (`0 Warning(s)`, `0 Error(s)`, `19.03s`, exit code `0`).
- **Full offline test run**: `dotnet test HR.slnx -c Release --no-build` → **Passed: 292, Failed: 0, Skipped: 35, Total: 327** (`35s`, exit code `0`).
- **Focused test run** (`LastAdminInvariantTests`, `LastAdminInvariantSourceTests`): **Passed: 12, Failed: 0, Skipped: 0, Total: 12** (`2s`, exit code `0`).
- **Skipped tests (`35`) & exact reasons**:
  - **16 tests** — `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
  - **19 tests** (`DiLifetimeSqlServerTests`) — `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- **Verdict**: **PASS**

### 3.3 Candidate 3 — SQL Safety Scanner (`b6a51be444aedccbdf81100ca7182e5bb50ea446`)

- **Parent SHA**: `1dd90c9a1a8f585ab58f9578b6d6589e360f6497`
- **Git integrity**: Clean detached worktree (`git status --short` empty); `git fsck --no-dangling` exit code `0`.
- **Restore**: `dotnet restore HR.slnx` → exit code `0` (`HR.Core`, `HR.Tests`, `HR`).
- **Release build**: `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true` → **Build succeeded** (`0 Warning(s)`, `0 Error(s)`, `7.38s`, exit code `0`).
- **Full offline test run**: `dotnet test HR.slnx -c Release --no-build` → **Passed: 449, Failed: 0, Skipped: 26, Total: 475** (`29s`, exit code `0`).
- **Focused test run** (`SqlSafetyScannerTests`, `SqlFixtureSafetyTests`, `SqlFixtureHardeningTests`, `DiLifetimeSqlFixtureSafetyTests`): **Passed: 203, Failed: 0, Skipped: 0, Total: 203** (`401 ms`, exit code `0`).
- **Skipped tests (`26`) & exact reasons**:
  - **16 tests** — `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
  - **10 tests** (`DiLifetimeSqlServerTests`) — `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- **Verdict**: **PASS**