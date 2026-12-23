# Windows Low-Token Validation Harness (`scripts/windows-validation`)

Unified PowerShell harness for `DESKTOP-C119185` (Windows PowerShell 5.1 & PowerShell 7+ compatible, zero external module dependencies).

- **Low-token stdout**: prints a compact ~15-line `KEY=VALUE` summary (or `-OutputFormat Json`) while storing full MSBuild logs, `.trx` files, and `summary.json` locally under `-LogDir`.
- **Offline by default**: strips every `HR_TEST_SQL*`, `HR_DI_LIFETIME_SQL*` and `HR_TEST_SQL_RECOVERY*` variable (opt-in tokens, connections, server identities) from child `dotnet` processes unless `-EnableSql` is passed.
- **Disposable `(localdb)\HRSmoke` SQL mode (opt-in)**: wires the `SqlFixtureSafety` contract (see below) so `DisposableSqlCatalog` creates and drops its own `HR_TEST_*` / `HR_DI_LIFETIME_*` databases on `(localdb)\HRSmoke`; an optional custom `HRSmoke_Val_*` database is still available.

---

## Absolute Safety Red Lines

1. **`Personnel` is hard-blocked everywhere (case-insensitive)** — in `-SqlInstance`, `-DisposableDbName`, connection strings, file paths, SQL schema scripts, and child environment variables.
2. **Only `(localdb)\HRSmoke` is allowed** (`^(?i)\(localdb\)\\HRSmoke$`). `(localdb)\MSSQLLocalDB`, `.\SQLEXPRESS`, `localhost`, and all other instances are rejected before `sqlcmd` starts.
3. **Only `HRSmoke_Val_*` database names are allowed** (`^HRSmoke_Val_[A-Za-z0-9_]{4,48}$`). System databases (`master`, `model`, `msdb`, `tempdb`) and `Personnel` can never be targeted or dropped.
4. **In-SQL fail-closed instance identity guard**: every lifecycle T-SQL batch verifies `$(SQLCMDSERVER) = (localdb)\hrsmoke`, `SERVERPROPERTY('InstanceName') LIKE 'LOCALDB#%'`, `master.mdf` under `...\Instances\HRSmoke\master.mdf`, and `Named pipe` transport before executing any DDL.
5. **Legacy `SqlServerFixture.cs` pre-flight guard**: if the checked-out commit still contains unhardened `DROP/CREATE DATABASE Personnel` in `HR.Tests/SqlServerFixture.cs`, live `-EnableSql` without a focused `-Filter` fails closed.

---

## SqlFixtureSafety SQL Contract (Phase 4, `integration/v1`)

`-EnableSql` follows `HR.Tests/SqlFixtureSafety.cs` exactly; `DisposableSqlCatalog` itself creates and drops the `HR_TEST_<32 hex>` and `HR_DI_LIFETIME_<32 hex>` databases.

| Variable | Value set by the harness |
| --- | --- |
| `HR_TEST_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_TEST_DATABASE` |
| `HR_DI_LIFETIME_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE` |
| `HR_TEST_SQL`, `HR_DI_LIFETIME_SQL` | `Server=(localdb)\HRSmoke;Database=master;Integrated Security=true;TrustServerCertificate=true;Connection Timeout=15;` |
| `HR_TEST_SQL_SERVER_IDENTITY`, `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` | `SERVERPROPERTY('ServerName')` of `(localdb)\HRSmoke` (e.g. `DESKTOP-C119185\LOCALDB#<hex>`) |

- The server identity is captured by a read-only `sqlcmd -X` probe behind the same 4-part LocalDB guard (`$(SQLCMDSERVER)`, `LOCALDB#`, `...\Instances\HRSmoke\master.mdf`, `Named pipe`); the probe contains no DDL. The value must match `MACHINE\LOCALDB#<hex>` and never contain `Personnel`.
- `Database=master` is accepted only on `(localdb)\HRSmoke` and only as the login catalog for `DisposableSqlCatalog`; the harness never runs DDL against `master`/`model`/`msdb`/`tempdb`/`Personnel`.
- `-SqlServerIdentityOverride`: in `-DryRunSql` it replaces the `LOCALDB#DRYRUN` placeholder; in live mode the probed value must equal it or the run fails closed.
- A custom `HRSmoke_Val_*` database is created only when `-DisposableDbName`, `-ResetDisposableDb` or `-SqlSchemaScript` is passed (strict `^HRSmoke_Val_[A-Za-z0-9_]{4,48}# Windows Low-Token Validation Harness (`scripts/windows-validation`)

Unified PowerShell harness for `DESKTOP-C119185` (Windows PowerShell 5.1 & PowerShell 7+ compatible, zero external module dependencies).

- **Low-token stdout**: prints a compact ~15-line `KEY=VALUE` summary (or `-OutputFormat Json`) while storing full MSBuild logs, `.trx` files, and `summary.json` locally under `-LogDir`.
- **Offline by default**: strips every `HR_TEST_SQL*`, `HR_DI_LIFETIME_SQL*` and `HR_TEST_SQL_RECOVERY*` variable (opt-in tokens, connections, server identities) from child `dotnet` processes unless `-EnableSql` is passed.
- **Disposable `(localdb)\HRSmoke` SQL mode (opt-in)**: wires the `SqlFixtureSafety` contract (see below) so `DisposableSqlCatalog` creates and drops its own `HR_TEST_*` / `HR_DI_LIFETIME_*` databases on `(localdb)\HRSmoke`; an optional custom `HRSmoke_Val_*` database is still available.

---

## Absolute Safety Red Lines

1. **`Personnel` is hard-blocked everywhere (case-insensitive)** — in `-SqlInstance`, `-DisposableDbName`, connection strings, file paths, SQL schema scripts, and child environment variables.
2. **Only `(localdb)\HRSmoke` is allowed** (`^(?i)\(localdb\)\\HRSmoke$`). `(localdb)\MSSQLLocalDB`, `.\SQLEXPRESS`, `localhost`, and all other instances are rejected before `sqlcmd` starts.
3. **Only `HRSmoke_Val_*` database names are allowed** (`^HRSmoke_Val_[A-Za-z0-9_]{4,48}$`). System databases (`master`, `model`, `msdb`, `tempdb`) and `Personnel` can never be targeted or dropped.
4. **In-SQL fail-closed instance identity guard**: every lifecycle T-SQL batch verifies `$(SQLCMDSERVER) = (localdb)\hrsmoke`, `SERVERPROPERTY('InstanceName') LIKE 'LOCALDB#%'`, `master.mdf` under `...\Instances\HRSmoke\master.mdf`, and `Named pipe` transport before executing any DDL.
5. **Legacy `SqlServerFixture.cs` pre-flight guard**: if the checked-out commit still contains unhardened `DROP/CREATE DATABASE Personnel` in `HR.Tests/SqlServerFixture.cs`, live `-EnableSql` without a focused `-Filter` fails closed.
 guard unchanged).
- With `-EnableSql`, `Build-HrEffectiveTestFilter` adds `FullyQualifiedName!~Recovery_sql_variables_stay_unset` to the full and focused runs (wrapped as `(<Filter>)&FullyQualifiedName!~Recovery_sql_variables_stay_unset`), because that offline test asserts `HR_TEST_SQL` is unset.
- Offline mode strips `HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL_SERVER_IDENTITY`, `HR_DI_LIFETIME_SQL`, `HR_DI_LIFETIME_SQL_OPT_IN`, `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`, `HR_TEST_SQL_RECOVERY`, `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS`, `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES` and any other `HR_TEST_SQL*`/`HR_DI_LIFETIME_SQL*` variable.

### Phase 4 SQL concurrency run (`P0-4`, `P0-6`, `P0-7`, `P0-3`)

```powershell
# 1. Dry-run plan first (no sqlcmd / LocalDB contact)
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 -EnableSql -DryRunSql

# 2. Live run against (localdb)\HRSmoke only
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\windows-validation\Invoke-HrValidationHarness.ps1 `
  -UseDetachedWorktree -TargetRef integration/v1 -EnableSql `
  -Filter "FullyQualifiedName~LeaveConcurrencySql|FullyQualifiedName~DiLifetimeSqlServer|FullyQualifiedName~LastAdmin|FullyQualifiedName~EmployeeInterviewAtomicity|FullyQualifiedName~Assessment"
```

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
