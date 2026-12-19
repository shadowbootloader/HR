# SQL Server 2025 LocalDB 17.x & ODBC 17 `sqlcmd` Compatibility Review

| Field | Value |
|---|---|
| Task | `TASK-MARTIN-LOCALDB-17-COMPATIBILITY-REVIEW-001` |
| Review date | `2026-12-19` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `docs/windows-smoke-db-prep-001` |
| Audited package commit | `f01ce8b64d716a06324d40f2cdcbc87271af656a` |
| Final safety audit commit | `866540c2514a9305a464db67c88d4b37658f301a` |
| Parent commit (first live-execution precondition stop report) | `77baa914f22af4e868afbbba59bdb58719b57077` |
| Observed Windows host | `DESKTOP-C119185` — Windows 11 Enterprise `10.0.26300` (Build `26300`), Windows PowerShell `5.1.26100.10248` |
| Observed LocalDB runtime | `Microsoft SQL Server 2025 (17.0.4025.3)` (`C:\Program Files\Microsoft SQL Server\170\Tools\Binn\SqlLocalDB.exe`); no `15.x` or `16.x` runtime installed |
| Observed `sqlcmd.exe` | `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE` (Microsoft ODBC 17; `FileVersion: 2019.0150.1300.359`, `ProductVersion: 15.0.1300.359`) |
| Restrictions compliance | Static analysis and official documentation review only. Zero SQL Server/LocalDB connections, zero LocalDB instance creation or startup, zero `sqlcmd` or SQL execution, zero database or application source changes, `CREATE-SMOKE-DATABASES.sql` / `VERIFY-SMOKE-DATABASES.sql` / `Invoke-SmokeDatabases.ps1` unchanged, `Personnel` never accessed, no PR or merge. |

---

## 1. Executive Compatibility Conclusion

- **SQL Server 2025 LocalDB (`17.0.4025.3`, `ProductMajorVersion = 17`)**: **COMPATIBLE (CONDITIONALLY APPROVED FOR LIVE VERIFICATION)**. Every T-SQL feature, data type, index option, system catalog view, DMV, and `SERVERPROPERTY` check in `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql` is supported by SQL Server 2025 (17.x) LocalDB, and all seven fail-closed instance-identity guards already enforce `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` (which accepts `17`).
- **Microsoft ODBC 17 `sqlcmd.exe` (`15.0.1300.359`) with LocalDB `17.0`**: **CONDITIONALLY COMPATIBLE — REQUIRES ODBC DRIVER 17.10+ RUNTIME CHECK**. Per Microsoft's official ODBC Driver compatibility matrix, **ODBC Driver `17.10`, `17.11`, and `17.12`** officially support **SQL Server 2025** and **Windows 11**, whereas **ODBC Driver `17.0`–`17.9`** do not list official support for SQL Server 2025 (or SQL Server 2022). Because `SQLCMD.EXE` dynamically loads `msodbcsql17.dll`, the host's installed `msodbcsql17.dll` version (`>= 17.10`) and live LocalDB `(localdb)\HRSmoke` named-pipe connectivity via `sqluserinstance.dll` must be confirmed before/during the separately authorized live execution (or ODBC Driver 18 `sqlcmd.exe` may be used, which `Invoke-SmokeDatabases.ps1` already supports with automatic `-C`).
- **Why the version discrepancy occurred**: Remediation item `I-1` (`f01ce8b64d716a06324d40f2cdcbc87271af656a`) intentionally encoded the lower bound `ProductMajorVersion >= 15` (SQL Server 2019+) in all 7 SQL guards because `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF` was introduced in SQL Server 2019 (15.0). However, `DISPOSABLE-DB-PREPARATION.md` Step 1 and Final Safety Audit Condition `C-3` (`866540c2514a9305a464db67c88d4b37658f301a`) listed only `15.x` / `16.x` (SQL Server 2019 / 2022) as examples of `>= 15.0`, omitting SQL Server 2025 (`17.x`).

---

## 2. Full Static SQL Feature Inventory vs. SQL Server 2025 LocalDB (`17.x`)

Static inspection of `CREATE-SMOKE-DATABASES.sql` (7,040 lines) and `VERIFY-SMOKE-DATABASES.sql` (313 lines) at commit `f01ce8b64d716a06324d40f2cdcbc87271af656a` confirms the following complete feature surface:

| Category | Exact Features Used in Package | SQL Server 2025 (`17.x`) LocalDB Support | Notes |
|---|---|---|---|
| **`sqlcmd` directives & variables** | `:on error exit`, `$(SMOKE_DATE)`, `$(SQLCMDSERVER)` (47 total occurrences across both scripts; no other `$(...)` variables) | Supported | Handled client-side by `sqlcmd.exe` before T-SQL compilation; unaffected by engine major version `17`. |
| **Session `SET` options** | `SET NOCOUNT ON`, `SET NOEXEC ON`, `SET ANSI_NULLS ON`, `SET ANSI_PADDING ON`, `SET QUOTED_IDENTIFIER ON`, `SET IDENTITY_INSERT ... ON/OFF` | Supported | Standard T-SQL session options; `SET NOEXEC ON` continues to persist across `GO` batches. |
| **Database creation** | `CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)]`, `CREATE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]` (2 statements; default LocalDB paths, default instance collation, no explicit `COMPATIBILITY_LEVEL`) | Supported | Creates databases with default compatibility level `170` on SQL Server 2025 (see Section 4). |
| **Tables & filegroups** | 162 `CREATE TABLE [dbo].[...]` statements (81 per DB), `ON [PRIMARY]`, `TEXTIMAGE_ON [PRIMARY]`, `IDENTITY(...)`, `PRIMARY KEY` | Supported | Standard relational DDL; no deprecated `text`/`ntext`/`image` types (occurrences of `Text` are `nvarchar(400)`/`nvarchar(1000)` column names). |
| **Data types** | `bigint`, `bit`, `char`, `date`, `datetime2`, `decimal`, `float`, `hierarchyid` (10 columns per DB / 20 total), `int`, `nchar`, `nvarchar`, `smallint`, `tinyint`, `uniqueidentifier`, `varbinary` | Supported | Built-in `hierarchyid` CLR system UDT and `[Level] AS ([Node].[GetLevel]()) PERSISTED` computed column (1 per DB) remain fully supported in SQL Server 2025 Express LocalDB. |
| **Indexes & index options** | 26 `CREATE [UNIQUE] NONCLUSTERED INDEX` statements (13 per DB), including 5 filtered indexes per DB (`WHERE ([Column] IS NOT NULL)`); `WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF)` | Supported | `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF` (introduced in 15.0) is supported on 15.x, 16.x, and 17.x. `ONLINE = OFF` is compatible with Express / LocalDB. |
| **Constraints & defaults** | 110 `FOREIGN KEY` constraints per DB (220 total), 43 `UNIQUE` constraints per DB (86 total), 12 `CHECK` constraints per DB (24 total), 34 `DEFAULT` constraints per DB (`newsequentialid()`, `sysutcdatetime()`, `getdate()`, literals) | Supported | Standard ANSI/T-SQL constraint DDL. |
| **Seed DML** | 137 `INSERT INTO` statements in Part 1 (UTF-8 Persian `N'...'` literals, PBKDF2-HMAC-SHA256 `0x...` `varbinary` salts/hashes) | Supported | UTF-8 script encoding handled by `sqlcmd -f 65001`. |
| **System catalog views & DMVs** | `sys.master_files`, `sys.dm_exec_connections`, `sys.tables`, `sys.indexes`, `sys.foreign_keys`, `sys.key_constraints`, `sys.check_constraints` | Supported | All 7 catalog views/DMVs are stable across SQL Server 2019, 2022, and 2025. |
| **Server/session functions & collation** | `SERVERPROPERTY('InstanceName')`, `SERVERPROPERTY('ProductMajorVersion')`, `@@SERVERNAME`, `@@SPID`, `DB_ID()`, `DB_NAME()`, `OBJECT_ID()`, `SUSER_SNAME()`, `DATALENGTH()`, `TRY_CONVERT()`, `CONVERT()`, `ISNULL()`, `RAISERROR(..., 16, 1)`, `COLLATE Latin1_General_BIN2` | Supported | All functions and `Latin1_General_BIN2` binary collation are unchanged in SQL Server 2025. |
| **SQL Server 2025 breaking-change areas** | Linked servers, replication, remote log shipping monitoring, Full-Text Search v1 indexes | **Not used** | Zero occurrences of linked servers, replication, log shipping, or Full-Text Search in either script. |

### SQL Server 2025 Breaking Changes Check
Official Microsoft documentation (*Breaking changes to Database Engine features in SQL Server 2025*, `learn.microsoft.com/en-us/sql/database-engine/breaking-changes-to-database-engine-features-in-sql-server-2025?view=sql-server-ver17`) lists breaking changes only for:
1. Linked server encryption defaults after upgrade;
2. Replication components and adding remote replication distributors;
3. Remote log shipping monitoring;
4. Legacy Full-Text Search word breaker / filter binaries (v1 indexes).

None of these features exist anywhere in `CREATE-SMOKE-DATABASES.sql` or `VERIFY-SMOKE-DATABASES.sql`.

---

## 3. ODBC 17 `sqlcmd.exe` Compatibility with SQL Server 2025 LocalDB (`17.0.4025.3`)

### Official Microsoft Support Matrix
Per Microsoft Learn (*System requirements, installation, and driver files — ODBC Driver for SQL Server*, `learn.microsoft.com/en-us/sql/connect/odbc/windows/system-requirements-installation-and-driver-files?view=sql-server-ver17`):

| Driver Version | SQL Server 2019 (15.x) | SQL Server 2022 (16.x) | SQL Server 2025 (17.x) | Windows 11 |
|---|---|---|---|---|
| **ODBC Driver 18.0 – 18.7** | Yes | Yes | Yes | Yes |
| **ODBC Driver 17.10 – 17.12** | Yes | Yes | **Yes** | **Yes** |
| **ODBC Driver 17.0 – 17.9** | Yes (17.3–17.9) | No | **No** | 17.9 only |

### Specific Compatibility Assessment for `DESKTOP-C119185`
1. **`sqlcmd.exe` binary vs. ODBC Driver 17 DLL**:
   - The observed `sqlcmd.exe` is `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE` (`ProductVersion: 15.0.1300.359`), which is Microsoft's ODBC 17 command-line utility and links against `ODBC Driver 17 for SQL Server` (`msodbcsql17.dll`).
   - `Invoke-SmokeDatabases.ps1` passes `-S (localdb)\HRSmoke -d master -E -f 65001 -b -X -v SMOKE_DATE=<YYYYMMDD> -i <script>` (without `-C`, because ODBC Driver 17 defaults to `Encrypt=no` / optional encryption on local named pipes, unlike ODBC Driver 18 which defaults to `Encrypt=yes`).
2. **Required pre-run verification of `msodbcsql17.dll` (unverified so far)**:
   - The precondition check in `SMOKE-DB-FIRST-LIVE-EXECUTION-REPORT.md` recorded `SQLCMD.EXE` metadata (`15.0.1300.359`), but did **not** inspect the file version of `C:\Windows\System32\msodbcsql17.dll`.
   - For official Microsoft support against SQL Server 2025 (`17.x`), `msodbcsql17.dll` must be **`17.10` or newer** (`17.10`, `17.11`, or `17.12`).
   - If `msodbcsql17.dll` is older than `17.10`, either upgrade ODBC Driver 17 to `17.10+` or install Microsoft ODBC Driver 18 + its `sqlcmd.exe` (`...\Client SDK\ODBC\180\Tools\Binn\SQLCMD.EXE`, for which `Invoke-SmokeDatabases.ps1` automatically appends `-C`).
3. **LocalDB `(localdb)\HRSmoke` named-pipe resolution (requires live confirmation in Step 1A)**:
   - ODBC Driver 17 resolves `(localdb)\HRSmoke` by calling the installed LocalDB client API (`sqluserinstance.dll` registered under `HKLM\SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions\17.0`) and opening the instance's local named pipe (`np:\\.\pipe\LOCALDB#<hex>\tsql\query`) over TDS 7.4 with Windows Integrated Authentication (`-E`).
   - Because zero `sqlcmd` or LocalDB calls are permitted in this review, **actual end-to-end `sqlcmd.exe` (ODBC 17) -> `(localdb)\HRSmoke` (17.0.4025.3) named-pipe handshake remains UNVERIFIED until Step 1A of a separately authorized live run**. If ODBC 17 fails to resolve LocalDB 17.0's named pipe or rejects the handshake, Step 1A fails closed before any database creation occurs.

---

## 4. Version-Specific Behavior Analysis (SQL Server 2025 LocalDB `17.x`)

| Area | Behavior on SQL Server 2025 LocalDB (`17.x`) | Impact on Package & Verification |
|---|---|---|
| **Instance identity guards (all 7)** | Per Microsoft Learn (*SQL Server Express LocalDB*, `view=sql-server-ver17`, and *SERVERPROPERTY*, `view=sql-server-ver17`):<br>- `SERVERPROPERTY('ProductMajorVersion')` returns `'17'` -> `TRY_CONVERT(int, ...) >= 15` evaluates **TRUE**.<br>- `SERVERPROPERTY('InstanceName')` continues to use the `LOCALDB#<hex>` form -> `LIKE N'LOCALDB#[0-9A-Fa-f]%'` evaluates **TRUE**.<br>- System database files remain under `%LOCALAPPDATA%\Microsoft\Microsoft SQL Server Local DB\Instances\<InstanceName>\master.mdf` -> `sys.master_files` path check evaluates **TRUE**.<br>- LocalDB connections remain over local Named Pipes (`np:\\.\pipe\LOCALDB#<id>\tsql\query`) -> `sys.dm_exec_connections.net_transport = N'Named pipe'` evaluates **TRUE**.<br>- Note: LocalDB is now bundled with SQL Server 2025 Express edition (rather than Express with Advanced Services), but the guards do not check `SERVERPROPERTY('Edition')`. | **No script change needed.** All 5 guard predicates remain valid and fail-closed on `17.x`. |
| **Default database compatibility level** | Per Microsoft Learn (*ALTER DATABASE compatibility level*, `view=sql-server-ver17`): new databases created on SQL Server 2025 (`17.x`) default to compatibility level **`170`** (supported levels: `170, 160, 150, 140, 130, 120, 110, 100`). | **Benign for smoke DB creation & verification.** Level `170` differences vs. `160` are optimizer enhancements (e.g., Parameter Sensitive Plan optimization for DML and `tempdb`), not DDL/constraint/catalog breaking changes. Note for downstream WPF runtime testing: the app's smoke databases will run at compat level `170` unless explicitly altered. |
| **Database collation** | `CREATE DATABASE` omits an explicit `COLLATE` clause and inherits the LocalDB instance default collation (deferred finding `F-D6`). | **Unchanged from 15.x/16.x.** Guard comparisons explicitly use `COLLATE Latin1_General_BIN2`. |
| **Indexes & `B-1` verification query** | `VERIFY-SMOKE-DATABASES.sql` line 180 queries `sys.indexes AS i INNER JOIN sys.tables AS t ON t.object_id = i.object_id WHERE t.is_ms_shipped = 0 AND i.name IS NOT NULL AND i.is_primary_key = 0 AND i.is_unique_constraint = 0`. | **Safe and accurate on `17.x`.** Joining to `sys.tables` with `t.is_ms_shipped = 0` excludes any internal/system tables (including any new SQL Server 2025 internal tables). The 13 explicit non-constraint user-table indexes (including 5 filtered indexes) are counted cleanly; expected count remains **`13`**. |
| **Constraints & schema counts** | `sys.tables (is_ms_shipped = 0)` = `81`, `sys.foreign_keys` = `110`, `sys.check_constraints` = `12`, `sys.key_constraints (type = 'UQ')` = `43`. | **Unchanged on `17.x`.** None of the new SQL Server 2025 catalog features add rows to these user-table constraint views for standard relational tables. |
| **`hierarchyid` & persisted computed column** | `CREATE-SMOKE-DATABASES.sql` defines 10 `[hierarchyid]` columns per database and `[Level] AS ([Node].[GetLevel]()) PERSISTED`. | **Supported on `17.x`.** Requires `ANSI_NULLS ON`, `QUOTED_IDENTIFIER ON`, and `ANSI_PADDING ON` — all explicitly set in `CREATE-SMOKE-DATABASES.sql`. |

---

## 5. Proposed Replacement for Final Safety Audit Condition `C-3`

### Original Condition `C-3` (`FINAL-SAFETY-AUDIT.md`, commit `866540c2514a9305a464db67c88d4b37658f301a`)
> - **C-3**: Step 1A of the runbook (`SqlLocalDB versions` shows 15.x/16.x; `SqlLocalDB info HRSmoke` Running) is completed, and the machine is one where `Personnel` is not hosted on the HRSmoke instance.

### Proposed Replacement Condition `C-3` (for Architect Sign-Off)
> - **C-3 (Revised 2026-12-19)**: Step 1 and Step 1A of the runbook are completed on an authorized Windows host:
>   1. `SqlLocalDB versions` shows an installed LocalDB runtime with major version **`>= 15`** (`15.x` SQL Server 2019, `16.x` SQL Server 2022, or `17.x` SQL Server 2025), and `(localdb)\HRSmoke` has been created and started under that runtime (`SqlLocalDB info HRSmoke` reports `Name: HRSmoke` and `State: Running`).
>   2. When `(localdb)\HRSmoke` runs on SQL Server 2025 LocalDB (`17.x`) and `sqlcmd.exe` is Microsoft ODBC 17, confirm `C:\Windows\System32\msodbcsql17.dll` is version **`17.10` or newer** (or use Microsoft ODBC 18 `sqlcmd.exe`).
>   3. Step 1A read-only identity verification succeeds against `(localdb)\HRSmoke` (confirming `ProductMajorVersion >= 15`, `InstanceName` matching `SqlLocalDB info HRSmoke` pipe ID, `master.mdf` under `...\Instances\HRSmoke\`, `NetTransport = Named pipe`, `CurrentDatabase = master`, and `DB_ID(N'Personnel') IS NULL`).

---

## 6. Remaining Blockers Before Next Authorized Live Execution

1. **Architect sign-off on revised Condition `C-3`**: Formal approval to replace the `15.x`/`16.x` restriction in Condition `C-3` with `ProductMajorVersion >= 15` (explicitly permitting SQL Server 2025 LocalDB `17.0.4025.3`).
2. **Explicit authorization to create and start `(localdb)\HRSmoke`**: On `DESKTOP-C119185`, `(localdb)\HRSmoke` does **not** exist yet (only `MSSQLLocalDB` exists). Creating and starting `HRSmoke` (`SqlLocalDB create HRSmoke` and `SqlLocalDB start HRSmoke`) requires explicit authorization in the next task or manual operator execution beforehand.
3. **Runtime confirmation of `msodbcsql17.dll >= 17.10` and Step 1A handshake**: Before invoking `Invoke-SmokeDatabases.ps1`, verify `(Get-Item 'C:\Windows\System32\msodbcsql17.dll').VersionInfo.FileVersion` is `>= 17.10` (or switch to ODBC 18 `sqlcmd.exe`), and confirm Step 1A connects cleanly to `(localdb)\HRSmoke` and confirms `Personnel` is absent.
4. **No live SQL execution has occurred yet**: All findings in this review are static and documentation-based. Live schema creation and verification remain **NOT EXECUTED**.

---

## 7. Official Microsoft Documentation References

1. Microsoft Learn — *System requirements, installation, and driver files (ODBC Driver for SQL Server)*: `https://learn.microsoft.com/en-us/sql/connect/odbc/windows/system-requirements-installation-and-driver-files?view=sql-server-ver17`
2. Microsoft Learn — *SQL Server Express LocalDB (SQL Server 2025 / 17.x)*: `https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/sql-server-express-localdb?view=sql-server-ver17`
3. Microsoft Learn — *ALTER DATABASE compatibility level (Transact-SQL, SQL Server 2025 / 17.x)*: `https://learn.microsoft.com/en-us/sql/t-sql/statements/alter-database-transact-sql-compatibility-level?view=sql-server-ver17`
4. Microsoft Learn — *Breaking changes to Database Engine features in SQL Server 2025*: `https://learn.microsoft.com/en-us/sql/database-engine/breaking-changes-to-database-engine-features-in-sql-server-2025?view=sql-server-ver17`
5. Microsoft Learn — *SERVERPROPERTY (Transact-SQL, SQL Server 2025 / 17.x)*: `https://learn.microsoft.com/en-us/sql/t-sql/functions/serverproperty-transact-sql?view=sql-server-ver17`
