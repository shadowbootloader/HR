# Smoke DB Package Remediation Report (`TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001`)

## 1. Metadata & Compliance

| Field | Value |
| --- | --- |
| Task ID | `TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001` |
| Baseline Audit | `TASK-MARTIN-SMOKE-DB-PACKAGE-AUDIT-001` (`docs/windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-AUDIT.md`) |
| Repository | `https://github.com/shadowbootloader/HR` |
| Exact Parent SHA | `b1b7223e5c05b32f96a54f3a3944d11a04321025` |
| Target Branch | `docs/windows-smoke-db-prep-001` |
| Verification Host | Windows 11 Enterprise `10.0.26300` (Build `26300`), `DESKTOP-C119185` |
| PowerShell Runtime | Windows PowerShell `5.1.26100.10248` |
| Updated Wrapper SHA-256 | `dd677941b088930d3e506fc8b8742f141ef2db822509bca0d57c4e0746ee4a1e` (`docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1`) |
| Verification Result | **32 / 32 PASS** (`0` failed) — AST parser, static SQL, documentation consistency, negative inputs, and mock `sqlcmd.exe` tests |
| Verdict | **ALL P0 (`B-1`), P1 (`I-1`–`I-5`), AND `D-1` FINDINGS RESOLVED** (`D-2`, `D-3` documented as remaining non-blocking limitations; real `sqlcmd` / LocalDB execution remains `NOT EXECUTED` by policy) |

### Absolute Restrictions Compliance Statement

All mandatory safety boundaries were strictly enforced throughout implementation and verification:

- **NO** real `sqlcmd` execution (all wrapper execution tests used an isolated compiled C# mock `sqlcmd.exe` on a sandboxed `PATH`).
- **NO** SQL Server or LocalDB connections.
- **NO** LocalDB creation, startup, shutdown, or deletion.
- **NO** SQL execution and **NO** database changes.
- **NO** `Personnel` database access.
- **NO** application source or product test changes (edits restricted strictly to `docs/windows-smoke-db-prep-001/` and this report).
- **NO** pull request or merge created.

---

## 2. Finding-by-Finding Remediation Matrix

| Finding ID | Priority | Audit Summary | Status | Exact Remediation Implemented | Verification IDs |
| --- | --- | --- | --- | --- | --- |
| **B-1** | **P0 (Blocker)** | `VERIFY-SMOKE-DATABASES.sql` counted all `sys.indexes` rows without excluding internal/system objects, risking false count mismatch against expected `13`. | **RESOLVED** | Updated `VERIFY-SMOKE-DATABASES.sql` Section `1.5` to join `sys.indexes AS i INNER JOIN sys.tables AS t ON t.object_id = i.object_id` with `WHERE t.is_ms_shipped = 0 AND i.name IS NOT NULL AND i.is_primary_key = 0 AND i.is_unique_constraint = 0` (`NonConstraintIndexCount_Expected13`). Verified `CREATE-SMOKE-DATABASES.sql` defines exactly `13` non-constraint indexes in Part 1 and `13` in Part 2. Added static SQL validation (`S01`, `S02`). | `S01`, `S02` |
| **I-1** | **P1 (Important)** | `CREATE`/`VERIFY` use SQL Server 2019+ features (`UTF8` collation / `STRING_AGG` / etc.), but LocalDB engine version `>= 15` (SQL Server 2019) was neither documented nor enforced in guards. | **RESOLVED** | Upgraded all **7** fail-closed instance-identity guards (`4` in `CREATE-SMOKE-DATABASES.sql`, `3` in `VERIFY-SMOKE-DATABASES.sql`) to a byte-identical **5-condition** guard enforcing `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15`. Added `ProductMajorVersion_ExpectedGte15` to `VERIFY-SMOKE-DATABASES.sql` identity sections `1.1` and `2.1`. Documented LocalDB `>= 15.0` prerequisite and `SqlLocalDB versions` check in `DISPOSABLE-DB-PREPARATION.md` and `INSTANCE-SAFETY-REVIEW.md`. | `S03`, `D01` |
| **I-2** | **P1 (Important)** | Supported `sqlcmd.exe` edition/driver and ODBC 17 vs ODBC 18 (`-C` TLS trust requirement) / Go-based `sqlcmd` incompatibility were undocumented and unhandled. | **RESOLVED** | Implemented non-executing `sqlcmd.exe` edition inspection in `Invoke-SmokeDatabases.ps1` using executable path and `FileVersionInfo` metadata: ODBC 17 is the primary supported edition (standard hardened flag vector); ODBC 18 (`ODBC\180` path or ODBC 18 version metadata) automatically appends `-C`; Go-based `sqlcmd` (`go-sqlcmd`) is rejected fail-closed with exit code `3` before launch. Mock binaries with empty metadata remain compatible as standard ODBC 17. Documented in `DISPOSABLE-DB-PREPARATION.md` and `SQLCMD-INPUT-HARDENING-REPORT.md`. | `M01`–`M03`, `E07`, `E08` |
| **I-3** | **P1 (Important)** | Under Windows PowerShell 5.1 with `$ErrorActionPreference = 'Stop'`, native stderr redirected via `2>&1` produces `ErrorRecord` objects that trigger `catch` and mask `$LASTEXITCODE` as exit code `3`. | **RESOLVED** | Scoped `$ErrorActionPreference = 'Continue'` strictly around `& $sqlcmdPath @sqlcmdArguments 2>&1` inside a `try { ... } finally { $ErrorActionPreference = $previousErrorAction }` block in `Invoke-SmokeDatabases.ps1`, preserving real native `$LASTEXITCODE` (`0`, `1`, `5`, etc.) when stderr is emitted while still returning exit code `3` on genuine launch failures or `$null -eq $LASTEXITCODE`. | `E04`, `E05`, `E06`, `M04`, `M05` |
| **I-4** | **P1 (Important)** | Runbook Step 1A manual identity probe omitted `-X` and `-d master` (and `ProductMajorVersion`), drifting from wrapper security posture. | **RESOLVED** | Updated `DISPOSABLE-DB-PREPARATION.md` Step 1A and `INSTANCE-SAFETY-REVIEW.md` to include `-d master`, `-X`, `ProductMajorVersion` in the manual probe query, and an explicit ODBC 18 `-C` compatibility note. | `D01` |
| **I-5** | **P1 (Important)** | Negative test coverage did not exercise wrapper exit code `3` paths (missing `sqlcmd.exe`, missing `.sql` scripts, corrupt/unlaunchable `sqlcmd.exe`), PS 5.1 stderr handling, or ODBC 18 / Go `sqlcmd` branching. | **RESOLVED** | Built and executed an expanded 32-test Windows PowerShell 5.1 verification harness covering all 11 input/binding rejections (`N01`–`N11`), 5 mock execution/exit-propagation cases (`M01`–`M05`), and 8 dedicated `I-2`/`I-3`/`I-5` tests (`E01`–`E08`). | `N01`–`N11`, `M01`–`M05`, `E01`–`E08` |
| **D-1** | **P2 (Documentation)** | Deliverable inventory and wrapper execution statements were stale and did not distinguish mock `sqlcmd` verification from real `sqlcmd` execution; `$(...)` line numbers shifted after edits. | **RESOLVED** | Updated `DISPOSABLE-DB-PREPARATION.md` (Section 1 metadata + 9-item deliverable inventory), `Invoke-SmokeDatabases.ps1` header verification status, and `SQLCMD-INPUT-HARDENING-REPORT.md` (recomputed all **47** `$(SMOKE_DATE)` and `$(SQLCMDSERVER)` line numbers with `0` mismatches and clearly separated mock `sqlcmd` tests from unexecuted real `sqlcmd`/LocalDB runs). | `D02`, `D03` |
| **D-2** | **P2 (Deferred)** | Wrapper does not verify SHA-256 hashes of `CREATE-SMOKE-DATABASES.sql` / `VERIFY-SMOKE-DATABASES.sql` before invoking `sqlcmd`. | **DOCUMENTED / REMAINING (NON-BLOCKING)** | Reviewed and documented in `DISPOSABLE-DB-PREPARATION.md` Section 7 as an explicit remaining non-blocking limitation; operator relies on Git commit integrity / file permissions rather than embedded wrapper checksums to avoid brittle hash-update churn during authorized maintenance. | — |
| **D-3** | **P2 (Deferred)** | Manual LocalDB lifecycle (`SqlLocalDB create/start/stop/delete`) and post-smoke database cleanup remain operator-governed outside automated wrapper execution. | **DOCUMENTED / REMAINING (NON-BLOCKING)** | Reviewed and documented in `DISPOSABLE-DB-PREPARATION.md` Section 7 without adding unsafe automated destructive cleanup commands. | — |

---

## 3. Modified and Created Files

Only files under `docs/windows-smoke-db-prep-001/` and `docs/windows-smoke-db-package-audit-001/` were touched (`0` changes to application source code, EF migrations, or automated product test projects):

1. `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` (modified — `B-1`, `I-1`)
2. `docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql` (modified — `I-1`)
3. `docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1` (modified — `I-2`, `I-3`, `D-1`)
4. `docs/windows-smoke-db-prep-001/DISPOSABLE-DB-PREPARATION.md` (modified — `I-1`, `I-2`, `I-4`, `D-1`, `D-2`, `D-3`)
5. `docs/windows-smoke-db-prep-001/INSTANCE-SAFETY-REVIEW.md` (modified — `I-1`, `I-4`)
6. `docs/windows-smoke-db-prep-001/SQLCMD-INPUT-HARDENING-REPORT.md` (modified — `I-2`, `I-3`, `D-1`)
7. `docs/windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md` (created — this report)

---

## 4. Verification Results (Windows PowerShell `5.1.26100.10248` on `DESKTOP-C119185`)

All **32 / 32** checks passed (`0` failures, exit code `0`). All execution tests ran against a temporary C#-compiled mock `sqlcmd.exe` on an isolated `PATH`; zero real `sqlcmd.exe` or LocalDB binaries were invoked.

### 4.1 PowerShell Parser, Static SQL, and Documentation Consistency (`8 / 8 PASS`)

| ID | Category | Check | Result | Detail |
| --- | --- | --- | --- | --- |
| `P01` | Parser | PowerShell 5.1 AST parse of `Invoke-SmokeDatabases.ps1` | **PASS** | `ParseErrors=0, Tokens=879` |
| `S01` | StaticSQL | `B-1`: `sys.indexes` joins `sys.tables` with `t.is_ms_shipped = 0` | **PASS** | `Matches=1` |
| `S02` | StaticSQL | `B-1`: `CREATE-SMOKE-DATABASES.sql` defines 13 non-constraint indexes in Part 1 and 13 in Part 2 | **PASS** | `Part1=13, Part2=13` |
| `S03` | StaticSQL | `I-1`: All 7 instance guards are byte-identical and enforce `ProductMajorVersion >= 15` | **PASS** | `CREATE=4, VERIFY=3, Identical=True, HasVer15=True` |
| `S04` | StaticSQL | Zero destructive statements in `CREATE` and strictly read-only `VERIFY` (zero `USE [Personnel]`) | **PASS** | `CreateForbidden=False, VerifyForbidden=False` |
| `D01` | DocCheck | `I-4`: Runbook Step 1A includes `-X`, `-d master`, and `ProductMajorVersion` | **PASS** | `Step1AAligned=True` |
| `D02` | DocCheck | `D-1`: No stale "wrapper has not been executed" claims remain | **PASS** | `StaleFound=False` |
| `D03` | DocCheck | `D-1`: All 47 `$(SMOKE_DATE)` / `$(SQLCMDSERVER)` line numbers in `SQLCMD-INPUT-HARDENING-REPORT.md` match SQL files | **PASS** | `Actual=47, Documented=47, Mismatches=0` |

### 4.2 Wrapper Negative Input & Parameter Binding Tests (`11 / 11 PASS`)

| ID | Category | Scenario | Result | Detail |
| --- | --- | --- | --- | --- |
| `N01` | Negative | Empty `-SmokeDate ''` rejected by Mandatory parameter binding | **PASS** | `ExitCode=1, MockCalled=False` |
| `N02` | Negative | Short 7-digit `-SmokeDate 2026121` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N03` | Negative | Long 9-digit `-SmokeDate 202612180` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N04` | Negative | Invalid calendar date `20260230` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N05` | Negative | Invalid non-leap date `20250229` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N06` | Negative | Unicode Persian digits `۲۰۲۶۱۲۱۸` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N07` | Negative | SQL injection quote `20261218';DROP DATABASE Personnel;--` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N08` | Negative | Bracket injection `20261218];USE [Personnel];--` | **PASS** | `ExitCode=2, MockCalled=False` |
| `N09` | Negative | Extra positional argument rejected | **PASS** | `ExitCode=2, MockCalled=False` |
| `N10` | Negative | Unknown parameter `-Server PROD-SQL` rejected | **PASS** | `ExitCode=2, MockCalled=False` |
| `N11` | Negative | Invalid `-Action Drop` rejected by `ValidateSet` | **PASS** | `ExitCode=1, MockCalled=False` |

### 4.3 Mock `sqlcmd.exe` Execution, Exit Propagation, and I-2 / I-3 / I-5 Tests (`13 / 13 PASS`)

| ID | Category | Scenario | Result | Detail |
| --- | --- | --- | --- | --- |
| `M01` | MockExec | `-Action Create` passes exact hardened ODBC 17 argument vector (`-S (localdb)\HRSmoke -d master -E -f 65001 -b -X -v SMOKE_DATE=20261219 -i ...`) | **PASS** | `ExitCode=0, Calls=1` |
| `M02` | MockExec | `-Action Verify` passes exact hardened ODBC 17 argument vector | **PASS** | `ExitCode=0, Calls=1` |
| `M03` | MockExec | `-Action Both` runs `Create` then `Verify` when `Create` returns `0` | **PASS** | `ExitCode=0, Calls=2` |
| `M04` | MockExec | `-Action Both` stops on `Create` exit code `1` and does not run `Verify` | **PASS** | `ExitCode=1, Calls=1` |
| `M05` | MockExec | Propagates arbitrary nonzero `sqlcmd` exit code (`5`) unchanged | **PASS** | `ExitCode=5` |
| `E01` | I5-Exit3 | Missing `sqlcmd.exe` on `PATH` returns exit code `3` | **PASS** | `ExitCode=3` |
| `E02` | I5-Exit3 | Missing `CREATE-SMOKE-DATABASES.sql` returns exit code `3` without launching `sqlcmd` | **PASS** | `ExitCode=3, MockCalled=False` |
| `E03` | I5-Exit3 | Missing `VERIFY-SMOKE-DATABASES.sql` returns exit code `3` for `-Action Both` without launching `sqlcmd` | **PASS** | `ExitCode=3, MockCalled=False` |
| `E04` | I5-Exit3 | Corrupt/unlaunchable `sqlcmd.exe` returns exit code `3` | **PASS** | `ExitCode=3` |
| `E05` | I3-Stderr | Native stderr under `2>&1` with `sqlcmd` exit `0` preserves exit code `0` | **PASS** | `ExitCode=0` |
| `E06` | I3-Stderr | Native stderr under `2>&1` with `sqlcmd` exit `1` preserves exit code `1` | **PASS** | `ExitCode=1` |
| `E07` | I2-Edition | ODBC 18 path (`ODBC\180\Tools\Binn\sqlcmd.exe`) automatically appends `-C` | **PASS** | `ExitCode=0` |
| `E08` | I2-Edition | Go-based `sqlcmd` path rejected with exit code `3` without launching | **PASS** | `ExitCode=3, MockCalled=False` |

---

## 5. Remaining Findings & Operational Boundaries

1. **`D-2` (Remaining, P2 Non-Blocking)**: `Invoke-SmokeDatabases.ps1` does not perform embedded SHA-256 verification of the companion `.sql` scripts at runtime. Integrity is governed by Git commit verification and repository/workstation permissions. Documented in `DISPOSABLE-DB-PREPARATION.md` Section 7.
2. **`D-3` (Remaining, P2 Non-Blocking)**: LocalDB instance lifecycle (`SqlLocalDB create/start/stop/delete`) and post-smoke database cleanup remain manual operator responsibilities to avoid introducing destructive automation into the preparation package. Documented in `DISPOSABLE-DB-PREPARATION.md` Section 7.
3. **Unverified Live Execution Boundary (By Policy)**: Real `sqlcmd.exe` execution, LocalDB `>= 15.0` connection/startup, T-SQL execution of `CREATE-SMOKE-DATABASES.sql` / `VERIFY-SMOKE-DATABASES.sql`, and live database verification remain **NOT EXECUTED** under this task's mandatory non-execution restrictions and must be validated only in a separately authorized live smoke-DB execution task.
