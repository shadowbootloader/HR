# Windows Low-Token Validation Harness (`scripts/windows-validation`)

Unified PowerShell harness for `DESKTOP-C119185` (Windows PowerShell 5.1 & PowerShell 7+ compatible, zero external module dependencies).

- **Low-token stdout**: prints a compact ~15-line `KEY=VALUE` summary (or `-OutputFormat Json`) while storing full MSBuild logs, `.trx` files, and `summary.json` locally under `-LogDir`.
- **Offline by default**: explicitly strips `HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, and `HR_DI_LIFETIME_SQL_OPT_IN` from child `dotnet` processes unless `-EnableSql` is passed.
- **Disposable `(localdb)\HRSmoke` SQL mode (opt-in)**: creates/resets and cleans up a dedicated `HRSmoke_Val_*` database inside `(localdb)\HRSmoke` using the audited 4-part LocalDB instance identity guard and `sqlcmd -X`.

---

## Absolute Safety Red Lines

1. **`Personnel` is hard-blocked everywhere (case-insensitive)** — in `-SqlInstance`, `-DisposableDbName`, connection strings, file paths, SQL schema scripts, and child environment variables.
2. **Only `(localdb)\HRSmoke` is allowed** (`^(?i)\(localdb\)\\HRSmoke$`). `(localdb)\MSSQLLocalDB`, `.\SQLEXPRESS`, `localhost`, and all other instances are rejected before `sqlcmd` starts.
3. **Only `HRSmoke_Val_*` database names are allowed** (`^HRSmoke_Val_[A-Za-z0-9_]{4,48}$`). System databases (`master`, `model`, `msdb`, `tempdb`) and `Personnel` can never be targeted or dropped.
4. **In-SQL fail-closed instance identity guard**: every lifecycle T-SQL batch verifies `$(SQLCMDSERVER) = (localdb)\hrsmoke`, `SERVERPROPERTY('InstanceName') LIKE 'LOCALDB#%'`, `master.mdf` under `...\Instances\HRSmoke\master.mdf`, and `Named pipe` transport before executing any DDL.
5. **Legacy `SqlServerFixture.cs` pre-flight guard**: if the checked-out commit still contains unhardened `DROP/CREATE DATABASE Personnel` in `HR.Tests/SqlServerFixture.cs`, live `-EnableSql` without a focused `-Filter` fails closed.

---

## Usage Examples (`DESKTOP-C119185`)

### 1. Fast focused offline check (active implementation loop)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 `
  -SkipFullSuite -SkipRestore -Filter "FullyQualifiedName~LeaveConcurrency|LeaveLifecycle"
```

### 2. Full isolated detached-worktree Release + offline check

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 `
  -UseDetachedWorktree -TargetRef <COMMIT_SHA> -ExpectedParent <PARENT_SHA>
```

### 3. Dry-run SQL plan verification (zero `sqlcmd` / LocalDB contact)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 `
  -EnableSql -ResetDisposableDb -DryRunSql
```

### 4. Phase 4 disposable `(localdb)\HRSmoke` SQL concurrency run (`P0-4`, `P0-6`, `P0-7`, `P0-3`)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 `
  -UseDetachedWorktree -TargetRef integration/v1 `
  -EnableSql -ResetDisposableDb `
  -Filter "FullyQualifiedName~LeaveConcurrencySql|DiLifetimeSqlServer|LastAdmin|EmployeeInterviewAtomicity|Assessment"
```

> By default, the disposable `HRSmoke_Val_<timestamp>_<hex>` database is dropped automatically in `finally`. Pass `-KeepDisposableDb` only if you need to inspect it after a failure.

### 5. Offline safety self-test (zero SQL/LocalDB calls)

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Test-HrValidationHarnessSafety.ps1
```
