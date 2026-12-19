# Smoke Database Preparation Package Audit — `TASK-MARTIN-SMOKE-DB-PACKAGE-AUDIT-001`

## 1. Executive Verdict

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Exact reviewed commit SHA | `530c50c5c6bc37d27b4928401e0b142d3c8f778e` (`origin/docs/windows-smoke-db-prep-001`) |
| Exact reviewed parent SHA | `9d5cf7b3c6912ea6b481cc92cb11c15021bc2ac8` |
| Exact reviewed tree SHA | `7a3322e461ab4f479f4affa67fbc877131a525e6` |
| Baseline source commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (Tree: `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`) |
| Audit mode | Strictly read-only (zero `sqlcmd` execution, zero SQL Server/LocalDB connection, zero DB/instance creation or modification, zero source changes) |
| **Verdict** | **NOT READY** (for immediate operator handoff as-is) |
| **Finding Counts** | **1 Blocker**, **5 Important**, **3 Deferred** |

**Summary**: Target instance isolation and protection of `[Personnel]` and existing databases are **sound**—no safety-bypass blocker was found in the PowerShell wrapper or SQL guards. The verdict is **NOT READY** because of one deterministic Blocker in `VERIFY-SMOKE-DATABASES.sql:173` (`sys.indexes` counted without `is_ms_shipped = 0`), which will cause the mandatory operator verification gate in `DISPOSABLE-DB-PREPARATION.md:254-258` to fail on any real SQL Server/LocalDB instance until patched, alongside five Important operational prerequisites and hardening items.

---

## 2. Exact Git History & Package Inventory

### 2.1 Git History (`origin/docs/windows-smoke-db-prep-001`)

The entire package diff (`e36eeb959af3db81482450ddf21d8c0f1d9a9c55..530c50c5c6bc37d27b4928401e0b142d3c8f778e`) is strictly docs-only: 7 files under `docs/windows-smoke-db-prep-001/` (`+8,277` insertions, `0` source, test, or migration changes).

| # | Commit SHA | Parent SHA | Tree SHA | Timestamp (UTC-8) | Summary |
|---:|---|---|---|---|---|
| 1 | `080450c8c744f0bd6d126fa30257e3c9e1504ad1` | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | `b1666afff0d1b925c998a909811999b6737b1308` | 2026-12-18 05:30:13 PST | `docs(ui-validation): add disposable smoke database preparation package` |
| 2 | `94186d5b84defb8a20815ef678f90c6fdbd84bc5` | `080450c8c744f0bd6d126fa30257e3c9e1504ad1` | `ae447f63a4666284d6bf133d271a9ff031fd34e6` | 2026-12-18 05:56:41 PST | `docs(ui-validation): add fail-closed LocalDB instance identity guard to smoke database package` |
| 3 | `9d5cf7b3c6912ea6b481cc92cb11c15021bc2ac8` | `94186d5b84defb8a20815ef678f90c6fdbd84bc5` | `859c7f29473aefa4634cbbc8028e10c78d96015c` | 2026-12-18 06:05:01 PST | `docs(ui-validation): harden sqlcmd input for smoke database scripts with validated wrapper` |
| 4 | `530c50c5c6bc37d27b4928401e0b142d3c8f778e` | `9d5cf7b3c6912ea6b481cc92cb11c15021bc2ac8` | `7a3322e461ab4f479f4affa67fbc877131a525e6` | 2026-12-19 00:00:08 PST | `docs(ui-validation): add PowerShell wrapper negative and mock sqlcmd test report` |

### 2.2 Complete Package Inventory (`docs/windows-smoke-db-prep-001/`)

| File | Lines | Bytes | Encoding / EOL | Role |
|---|---:|---:|---|---|
| `CREATE-SMOKE-DATABASES.sql` | 7,027 | 519,666 | UTF-8 (no BOM), LF | Creates and seeds `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` on `(localdb)\HRSmoke` |
| `VERIFY-SMOKE-DATABASES.sql` | 301 | 15,273 | UTF-8 (no BOM), LF | Read-only identity, schema-count, user, and employee verification queries |
| `Invoke-SmokeDatabases.ps1` | 174 | 6,610 | UTF-8 (no BOM), LF | Validated PowerShell wrapper around `sqlcmd.exe` (SHA-256: `5081eee71172433cb9d78147fe25c6be9fc57e92fac9ce844ed3590bc3efd0ee`) |
| `DISPOSABLE-DB-PREPARATION.md` | 286 | 26,923 | UTF-8 (no BOM), LF | Schema audit, `DbScript.sql` reconciliation, seed spec, and operator runbook |
| `INSTANCE-SAFETY-REVIEW.md` | 103 | 10,970 | UTF-8 (no BOM), LF | `PREP-002` review of fail-closed LocalDB instance guard |
| `SQLCMD-INPUT-HARDENING-REPORT.md` | 212 | 17,724 | UTF-8 (no BOM), LF | `PREP-003` audit of all 47 `$(...)` occurrences and wrapper design |
| `WRAPPER-NEGATIVE-TEST-REPORT.md` | 174 | 16,660 | UTF-8 (no BOM), LF | `PREP-004` report of 58 Windows PowerShell 5.1 negative and mock-`sqlcmd` tests |

---

## 3. Core Safety Assessment

| Audit Question | Result | Evidence |
|---|---|---|
| Does `Invoke-SmokeDatabases.ps1` invoke only the intended LocalDB instance? | **PASS** | Hardcodes `$FixedServer = '(localdb)\HRSmoke'` (`:70`), `$FixedInitialDatabase = 'master'` (`:71`), and script paths under `$PSScriptRoot` (`:72-74`). No parameter exists for server, instance, database, or script path (`:51-64`). |
| Are SQLCMD arguments and date substitution safe? | **PASS (with Important caveats I-2, I-3)** | Uses `[CmdletBinding()]`, `[ValidateSet('Create','Verify','Both')]`, `ValueFromRemainingArguments` rejection (`:62-63,86-88`), strict ASCII regex `^[0-9]{8}\z` (`:92,110` — blocks Unicode digits and trailing newlines), `[datetime]::TryParseExact` (`:97-102`), call operator `& $sqlcmdPath @sqlcmdArguments` (`:157`), and `-X -b -f 65001`. |
| Can `CREATE-SMOKE-DATABASES.sql` affect `Personnel` or another existing database? | **PASS** | Zero `DROP`, `ALTER DATABASE`, `DELETE`, `TRUNCATE`, `UPDATE`, `EXEC`, `xp_*`, `sp_configure`, or `USE [Personnel]`. Enforces `:on error exit` (`:41`), 4 byte-identical 4-condition fail-closed LocalDB identity guards (`:46-83,118-155,3459-3496,3690-3727`), explicit `DB_NAME() = N'Personnel'` abort (`:95-99`), and `DB_ID(...) IS NOT NULL` collision aborts (`:100-109`) with `RAISERROR(..., 16, 1)` + `SET NOEXEC ON`. Schema matches `HR/DB/DbScript.sql` at `e36eeb95` (81 tables, 110 FKs, 12 CKs, 43 UQs, 13 indexes); PBKDF2-HMAC-SHA256 hashes verified for `smoke_admin` and `smoke_viewer`; 67 unique valid Iranian national codes. |
| Are verification queries strictly read-only? | **PASS (but contains Blocker B-1)** | `VERIFY-SMOKE-DATABASES.sql` contains zero DDL/DML/mutations (only `:on error exit`, `SET NOCOUNT ON`, `SET NOEXEC ON`, `RAISERROR`, `USE`, `PRINT`, `SELECT`) and includes 3 identical fail-closed instance guards (`:38-75,106-143,234-271`). However, line `173` fails to filter out system tables on `sys.indexes` (Blocker B-1). |
| Do negative tests cover meaningful injection and failure cases? | **PARTIAL (Important I-5)** | 58 tests (`P01`, `N01`–`N37`, `F01`–`F04`, `M01`–`M16`) meaningfully test injection strings, Unicode digits, invalid dates, unknown/extra args, and mock `sqlcmd` argument vectors. Gaps: exit-code `3` paths (`:124-133,159-166`), PS 5.1 stderr/`2>&1` behavior, and live `sqlcmd`/LocalDB execution remain untested. |
| Can the package be safely handed to a Windows operator today? | **NO (`NOT READY`)** | Blocker B-1 deterministically fails the operator verification gate; Important items I-1 through I-5 must be addressed or explicitly gated first. |

---

## 4. Ranked Findings

### Blocker (1)

- **B-1 — Deterministic verification failure in `VERIFY-SMOKE-DATABASES.sql:173` (`sys.indexes` missing `is_ms_shipped = 0` filter)**
  - **Location**: `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql:173`
  - **Evidence**:
    ```sql
    (SELECT COUNT(*) FROM sys.indexes WHERE name IS NOT NULL AND is_primary_key = 0 AND is_unique_constraint = 0) AS NonConstraintIndexCount_Expected13;
    ```
    Unlike line `169` (`FROM sys.tables WHERE is_ms_shipped = 0`), line `173` does not exclude system/internal tables.
  - **Impact**: In SQL Server / LocalDB, `sys.indexes` includes dozens of named non-PK, non-UQ indexes on internal system tables (`sys.sysrscols`, `sys.sysschobjs`, `sys.sysidxstats`, etc.). On any real execution, `NonConstraintIndexCount_Expected13` will return ~60–100+ instead of `13`, deterministically failing the operator acceptance gate in `DISPOSABLE-DB-PREPARATION.md:254-258`.
  - **Remediation**: Join `sys.tables AS t ON t.object_id = i.object_id WHERE t.is_ms_shipped = 0` (or add `AND OBJECTPROPERTY(object_id, 'IsMSShipped') = 0`).

### Important (5)

- **I-1 — Undocumented SQL Server LocalDB `>= 2019 (15.0)` requirement**
  - **Location**: `CREATE-SMOKE-DATABASES.sql:185` (274 occurrences), `DISPOSABLE-DB-PREPARATION.md`
  - **Evidence**: `CREATE-SMOKE-DATABASES.sql` uses `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF` 274 times, which was introduced in SQL Server 2019 (15.0). The runbook contains no LocalDB version prerequisite or check.
  - **Impact**: Execution on LocalDB 2016/2017 (13.x/14.x) fails with a T-SQL syntax error.

- **I-2 — Undocumented `sqlcmd.exe` version/driver requirement and missing `-C` consideration**
  - **Location**: `Invoke-SmokeDatabases.ps1:142-151`, `DISPOSABLE-DB-PREPARATION.md`
  - **Evidence**: Wrapper passes `-S -d -E -f 65001 -b -X -v -i` without `-C`. While `WRAPPER-NEGATIVE-TEST-REPORT.md:48` shows ODBC 17 `SQLCMD.EXE` on the test machine, the runbook does not require ODBC 17.
  - **Impact**: ODBC 18 `sqlcmd` defaults to `Encrypt=Mandatory` (which can fail without `-C`), and Go `sqlcmd` v1.x differs on `-f 65001`/`-X` flags.

- **I-3 — PowerShell 5.1 stderr/`2>&1` exit-code masking and absence of `.sql` integrity checks**
  - **Location**: `Invoke-SmokeDatabases.ps1:67,156-161`, `SQLCMD-INPUT-HARDENING-REPORT.md:211`
  - **Evidence**: `$ErrorActionPreference = 'Stop'` wraps `& $sqlcmdPath @sqlcmdArguments` in a `try/catch` that returns exit code `3` (`FAILED: sqlcmd could not be started`). In Windows PowerShell 5.1, redirecting `2>&1` when `sqlcmd.exe` writes to stderr raises a terminating `NativeCommandError`, masking `sqlcmd`'s real exit code as exit code `3`. Additionally, the wrapper does not check SHA-256 hashes of the two `.sql` scripts before executing them.
  - **Impact**: Operators capturing logs with `2>&1` may receive misleading exit code `3`; local tampering with `.sql` files in `$PSScriptRoot` would not be detected by the wrapper.

- **I-4 — Runbook Step 1A omits `-X` and `-d master`**
  - **Location**: `DISPOSABLE-DB-PREPARATION.md:173`
  - **Evidence**: Step 1A runs `sqlcmd -S "(localdb)\HRSmoke" -E -b -W -Q '...'` without `-X` and without `-d master`.
  - **Impact**: Inconsistent with the hardened flags in `Invoke-SmokeDatabases.ps1:142-151`; `SQLCMDINI` or OS environment variables could affect Step 1A.

- **I-5 — Negative test coverage gaps and zero live SQL/LocalDB dry-run**
  - **Location**: `WRAPPER-NEGATIVE-TEST-REPORT.md`, `Invoke-SmokeDatabases.ps1:124-133,159-166`
  - **Evidence**: Exit-code `3` paths (missing `sqlcmd.exe`, missing `.sql` file, launch failure/null `$LASTEXITCODE`) and PS 5.1 stderr/`2>&1` behavior were not tested. Real `sqlcmd.exe` and LocalDB execution remain `NOT TESTED`.
  - **Impact**: The first operator run will also be the first live execution of the SQL scripts, 4-condition LocalDB guard, and `-X` + `$(SQLCMDSERVER)` behavior.

### Deferred (3)

- **D-1 — Stale cross-document metadata after commit `530c50c5`**: `DISPOSABLE-DB-PREPARATION.md:19-25` lists 6 deliverables and omits `WRAPPER-NEGATIVE-TEST-REPORT.md` (and Section 1 omits `PREP-004`). `DISPOSABLE-DB-PREPARATION.md:286`, `Invoke-SmokeDatabases.ps1:35`, and `SQLCMD-INPUT-HARDENING-REPORT.md:13,16,209` still claim the wrapper has not been executed rather than distinguishing 58 mock-`sqlcmd` executions from unexecuted real `sqlcmd`/SQL.
- **D-2 — Direct `sqlcmd` bypass & LF-only file endings**: Bypassing `Invoke-SmokeDatabases.ps1` and running `sqlcmd` directly remains vulnerable to pre-parse variable substitution (already documented in `SQLCMD-INPUT-HARDENING-REPORT.md:103-128,210`); all 7 files use LF-only line endings without UTF-8 BOM (compatible with `sqlcmd -f 65001`, minor note for legacy Windows editors).
- **D-3 — Repo-wide stale `LastPersonnel.sql` references**: Out-of-scope references remain in `HR.Tests/SqlServerFixture.cs`, `HR/Pages/LoginWindow.xaml.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`, and `README.md` (already documented in `DISPOSABLE-DB-PREPARATION.md:108-112,282`).

---

## 5. Cross-Document Inconsistencies Summary

| # | Files Involved | Inconsistency |
|---:|---|---|
| 1 | `VERIFY-SMOKE-DATABASES.sql:173` vs. `DISPOSABLE-DB-PREPARATION.md:254-258` | Runbook expects `NonConstraintIndexCount_Expected13 = 13`, but the query omits `is_ms_shipped = 0` and will count internal system indexes (Blocker B-1). |
| 2 | `DISPOSABLE-DB-PREPARATION.md:173` vs. `Invoke-SmokeDatabases.ps1:142-151` | Step 1A omits `-X` and `-d master` that the wrapper and hardening report mandate (Important I-4). |
| 3 | `DISPOSABLE-DB-PREPARATION.md:11-25,286`, `Invoke-SmokeDatabases.ps1:35`, `SQLCMD-INPUT-HARDENING-REPORT.md:13,16,209` vs. `WRAPPER-NEGATIVE-TEST-REPORT.md` | Older files omit `WRAPPER-NEGATIVE-TEST-REPORT.md` (`PREP-004`) and state the wrapper has not been executed, without distinguishing mock-tested (`530c50c5`) from real-`sqlcmd` unexecuted (Deferred D-1). |
| 4 | `SQLCMD-INPUT-HARDENING-REPORT.md` variable inventory vs. `.sql` files | **Consistent** — all 47 `$(SMOKE_DATE)` / `$(SQLCMDSERVER)` occurrences match exact line numbers with `0` discrepancies. |

---

## 6. Exact Prerequisites for Any Future Isolated Execution

1. **Resolve Blocker B-1**: Patch `VERIFY-SMOKE-DATABASES.sql:173` to filter `sys.indexes` to user tables (`is_ms_shipped = 0`) and commit the fix before operator handoff.
2. **Verify LocalDB engine version `>= 15.0` (SQL Server 2019/2022 LocalDB)**: Run `SqlLocalDB versions` and confirm the `HRSmoke` instance uses version `15.x` or `16.x` (required for `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF`).
3. **Verify `sqlcmd.exe` edition on `PATH`**: Confirm `Get-Command sqlcmd.exe` resolves to Microsoft ODBC Driver 17 `SQLCMD.EXE` (`Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE`), or update wrapper flags (`-C`) if ODBC 18 `sqlcmd` is installed.
4. **Align Runbook Step 1A and Documentation**: Add `-X -d master` to `DISPOSABLE-DB-PREPARATION.md:173`, add `WRAPPER-NEGATIVE-TEST-REPORT.md` to Deliverables, and clarify mock-executed vs. real-`sqlcmd` unexecuted status.
5. **Isolate Operator Session Before Running**: Confirm `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` are unset, create/start `HRSmoke` (`SqlLocalDB create HRSmoke`, `SqlLocalDB start HRSmoke`, `SqlLocalDB info HRSmoke`), verify Step 1A identity output (`InstanceName` = `LOCALDB#...` matching `HRSmoke` pipe and `master.mdf` path), and invoke `Invoke-SmokeDatabases.ps1` via `powershell -NoProfile -ExecutionPolicy Bypass -File` (avoiding `2>&1` redirection unless I-3 is patched).
