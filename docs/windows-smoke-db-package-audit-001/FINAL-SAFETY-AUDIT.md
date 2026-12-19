# FINAL SAFETY AUDIT — Smoke DB Package

| Field | Value |
|---|---|
| Task | TASK-MARTIN-SMOKE-DB-FINAL-INDEPENDENT-SELF-AUDIT-001 |
| Repository | https://github.com/shadowbootloader/HR |
| Branch | `docs/windows-smoke-db-prep-001` |
| Audited target commit | `f01ce8b64d716a06324d40f2cdcbc87271af656a` |
| Target commit parent (verified with `git log --format=%P`) | `b1b7223e5c05b32f96a54f3a3944d11a04321025` |
| Method | Static line-by-line review + automated regex/count checks over the files at the target commit |
| Restrictions compliance | No SQL Server / LocalDB connection, no real `sqlcmd` execution, no SQL executed, no database created/modified/deleted, `Personnel` never accessed, no application source change, no file under `docs/windows-smoke-db-prep-001/` modified, no PR or merge. This report is the only file added. |

## Verdict

**APPROVE WITH CONDITIONS**

| Severity | Count |
|---|---|
| Blocker | **0** |
| Important | **1** |
| Deferred | **6** |

The package is **safe for a separately authorized first isolated LocalDB execution** against `(localdb)\HRSmoke` **provided the pre-run conditions in the last section are met**. No path was found by which the scripts could create, alter, or delete objects on a non-HRSmoke instance, on `Personnel`, or on any pre-existing database.

## Blocker findings (0)

None.

## Important findings (1)

**F-I1 — Go-based sqlcmd rejection is heuristic (path / VersionInfo strings only).**
`Invoke-SmokeDatabases.ps1` lines 160–167 reject Go sqlcmd only if the resolved path contains `go-sqlcmd` or ProductName/FileDescription contains `go-sqlcmd` / `sqlcmd (go)`. A winget/choco/MSI install of go-sqlcmd (e.g. `C:\Program Files\SqlCmd\sqlcmd.exe`) whose VersionInfo lacks those strings would not be detected and would be launched. Impact is behavioural (flag semantics such as `-f`, `-X`, `:on error exit` handling may differ), not an unintended-target risk: the server is the hard-coded constant `(localdb)\HRSmoke` and every T-SQL identity guard still runs server-side. Same applies to any arbitrary `sqlcmd.exe` earlier on PATH (`Get-Command ... | Select-Object -First 1`, line 140). **Condition C-1** below mitigates it operationally.

## Deferred findings (6)

- **F-D1 (= D-2, accepted)** — The wrapper does not verify SHA-256 hashes of the `.sql` files before running them. Accurately documented in `DISPOSABLE-DB-PREPARATION.md` line 308. Mitigated by C-2.
- **F-D2 (= D-3, accepted)** — LocalDB lifecycle (`SqlLocalDB create/start/stop/delete`) and cleanup are manual. Documented at lines 175–181 and 297 as operator steps with a required re-check of instance identity and exact database name before any drop; no automated destructive instruction exists. Acceptable.
- **F-D3 — Part 2 verification is shallow.** `VERIFY-SMOKE-DATABASES.sql` Part 2 (lines 296–308) checks identity, table count 81 and row counts (Role 3, AppUser/UserRole/Department/Employee 0) but does **not** check FK (110), UQ (43), CHECK (12) or non-constraint index (13) counts that Part 1 checks (lines 176–180). CREATE Part 2C is statically confirmed to contain the same 13 indexes / 110 FKs, so this is a coverage gap, not a safety issue.
- **F-D4 — Remediation report wording for I-3.** `SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md` line 39 says the wrapper invokes `& $sqlcmdPath @sqlcmdArguments 2>&1`; the actual line 212 is `& $sqlcmdPath @sqlcmdArguments` (no `2>&1` inside the wrapper; `2>&1` appears only in the comment on line 210 and in caller-side tests E05/E06). Behaviour is correct (`$ErrorActionPreference='Continue'` is scoped in try/finally, `$global:LASTEXITCODE = $null` is reset before each launch at line 205, null exit code → 3); documentation is imprecise.
- **F-D5 — Guards use `SET NOEXEC ON` without `RETURN`.** The audit brief expected `RETURN`; none is present. Not a bypass: `SET NOEXEC ON` is a session setting that persists across `GO` batches until `SET NOEXEC OFF` (no `NOEXEC OFF` exists in either script), and independently `:on error exit` (CREATE line 41, VERIFY line 33) plus wrapper `-b` makes sqlcmd terminate on the severity-16 `RAISERROR`. Triple fail-closed. `RETURN` would add nothing across batches.
- **F-D6 — No explicit database collation; ODBC 18 detection fallback.** `CREATE DATABASE` (lines 163, 3741) uses the instance default collation (guard comparisons use explicit `Latin1_General_BIN2`, so the guards are unaffected). If an ODBC 18 binary is not recognised as ODBC 18, `-C` is not added and the connection fails (mandatory encryption) — fail-closed.

## 10-area verification evidence

| # | Area | Result | Evidence |
|---|---|---|---|
| 1 | 7 identity guards | **PASS** | Regex extraction of `INSTANCE IDENTITY GUARD … SET NOEXEC ON; END GO` blocks: CREATE 4 (header L46–86, Part 1 L121–161, Part 2 before L3741, end), VERIFY 3 (L~40–78, L~108–149, L~240–281); **1 unique SHA-256 across all 7** (byte-identical). Five conditions AND-ed (`$(SQLCMDSERVER)` = `(localdb)\hrsmoke` BIN2, `InstanceName LIKE 'LOCALDB#[0-9A-Fa-f]%'`, master.mdf under `…\Instances\HRSmoke\`, `net_transport = 'Named pipe'`, version ≥ 15); TRY/CATCH sets 0; `ISNULL(…,0)<>1` → RAISERROR 16 + NOEXEC ON. Only batch before first guard is `SET NOCOUNT ON` (harmless). No `SET NOEXEC OFF` anywhere. See F-D5. |
| 2 | LocalDB ≥ 15 | **PASS** | `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` in all 7 guards (NULL → fails closed); VERIFY output columns `ProductMajorVersion_ExpectedGte15` L166, L298; runbook L181. |
| 3 | Personnel / existing DB protection | **PASS** | No `USE [Personnel]`, no `DROP` statement (all 18+ "DROP" hits are `DROP_EXISTING = OFF` index options or comments), no `ALTER DATABASE`, no `TRUNCATE`, `DELETE` only in `ON DELETE` FK clauses; only `ALTER TABLE` inside the new DBs. "Personnel" hits are refusal checks or the `PersonnelCode` column. CREATE L103–111: `DB_ID(...) IS NOT NULL` → abort for both targets. VERIFY: zero INSERT/UPDATE/DELETE/CREATE/ALTER/DROP/EXEC/MERGE statements (read-only); L94–102 abort if DBs do not exist. No `xp_cmdshell`, `EXEC(`, `sp_executesql`, `SHUTDOWN`. |
| 4 | Index query & counts | **PASS** (F-D3) | VERIFY L180 joins `sys.indexes`→`sys.tables` with `is_ms_shipped=0, name IS NOT NULL, is_primary_key=0, is_unique_constraint=0`. Recount of `CREATE [UNIQUE] [NON]CLUSTERED INDEX`: Part 1 **13**, Part 2 **13**. CREATE TABLE 81/81, FOREIGN KEY 110/110, PRIMARY KEY 81/81 (matching header 81 tables, 110 FKs, 43 UQs, 12 CHECKs). INSERT INTO: Part 1 137, Part 2 0 (lookup seed in Part 2B is via other construct / row-count check Role=3). `__EFMigrationsHistory`: 0 occurrences in both parts (not part of the package). Part 2 verify lacks index/FK checks. |
| 5 | ODBC 17/18 & Go sqlcmd | **PASS WITH FINDING** | ODBC 18: path `\ODBC\180\`, ProductName/FileDescription `ODBC (Driver) 18`, or FileMajorPart ≥ 18 with SQL Server/ODBC product → adds `-C` (L169–174). sqlcmd is never executed for detection. Go detection heuristic → **F-I1**. |
| 6 | PS 5.1 stderr / LASTEXITCODE | **PASS** (F-D4) | L205 resets `$global:LASTEXITCODE = $null` (no stale bleed-through); EAP `Continue` scoped in try, restored in finally; launch exceptions are terminating and caught → 3; null exit → 3; nonzero passed through and Verify not started after Create failure. |
| 7 | Argument construction / injection | **PASS** | Array-splatted args (no string concatenation / no shell): `-S (localdb)\HRSmoke -d master -E -f 65001 -b -X [-C] -v SMOKE_DATE=<d> -i <fixed path>`. `[CmdletBinding()]`, only `SmokeDate`/`Action` (ValidateSet), remaining args → exit 2; no server/db/script parameter. `-cnotmatch '^[0-9]{8}\z'` (ASCII, no trailing newline) + `TryParseExact('yyyyMMdd', Invariant)`. `-X` blocks env-supplied scripting variables. 47 `$(SMOKE_DATE)`/`$(SQLCMDSERVER)` occurrences; no other `$(var)` in either script. |
| 8 | CREATE/VERIFY target DB safety | **PASS** | Exact names `HR_SMOKE_$(SMOKE_DATE)` and `HR_SMOKE_EMPTY_$(SMOKE_DATE)` (not "HR_Smoke_Seeded_…"). Each `USE [HR_SMOKE…]` follows a guard and is followed by `DB_NAME() <> expected OR = 'Personnel'` → abort (CREATE L166–174, Part 2 L3744–3750; VERIFY L151–157, L283–289). Collation: instance default (F-D6). |
| 9 | D-2 / D-3 | **PASS** | Documented accurately (runbook L297, L308); cleanup is manual with mandatory re-identification; no automated destructive step. |
| 10 | Residual destructive / unintended-target risk | **LOW** | Server fixed in wrapper and re-verified server-side by 5-condition guard; direct-sqlcmd bypass of the wrapper is documented and still guarded by `$(SQLCMDSERVER)` + instance checks. Residual: F-I1 (binary identity), F-D1 (file integrity). |

## Safety statement for first isolated LocalDB execution

The package is **safe for a separately authorized first isolated LocalDB execution**, subject to these pre-run conditions:

- **C-1 (F-I1)**: Before running, the operator runs `(Get-Command sqlcmd.exe).Source` and confirms it resolves to a Microsoft ODBC Driver 17 or 18 `sqlcmd.exe` (typically `…\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\` or `…\ODBC\180\…`), not go-sqlcmd or another binary.
- **C-2 (F-D1)**: The working tree is a clean checkout of this branch (`git status` clean; `git rev-parse HEAD` recorded) so the `.sql` files are the audited ones.
- **C-3**: Step 1A of the runbook (`SqlLocalDB versions` shows 15.x/16.x; `SqlLocalDB info HRSmoke` Running) is completed, and the machine is one where `Personnel` is not hosted on the HRSmoke instance.
- **C-4**: Run only via `Invoke-SmokeDatabases.ps1` with an explicit fresh `-SmokeDate`; any nonzero exit is treated as stop-and-review, never retried with edits.
