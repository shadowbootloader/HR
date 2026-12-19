# Instance Safety Review — `TASK-WINDOWS-SMOKE-DB-PREP-002`

## 1. Metadata

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Source baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Package commit reviewed | `080450c8c744f0bd6d126fa30257e3c9e1504ad1` |
| Branch | `docs/windows-smoke-db-prep-001` |
| SQL execution status | **NOT EXECUTED** |
| Interactive WPF runtime status | **NOT TESTED** |

No SQL was executed during this review. No SQL Server or LocalDB instance was created, started, stopped, deleted, or connected to. No database was created or modified. Application source code, migrations, and the Recovery Journal were not changed. The source baseline was not modified.

## 2. Files Changed

| File | Change |
|---|---|
| `docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql` | Added the fail-closed instance identity guard and corrected the safety description in the header. |
| `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` | Added the same instance identity guard, added instance identity columns to the output, renamed `NonOperationalGuard`, and corrected the safety description in the header. |
| `docs/windows-smoke-db-prep-001/DISPOSABLE-DB-PREPARATION.md` | Added the operator procedure for checking the connected instance, documented the guard and its limits, and corrected safety claims. |
| `docs/windows-smoke-db-prep-001/INSTANCE-SAFETY-REVIEW.md` | This review. |

## 3. Gap in the Previous Package

At commit `080450c8c744f0bd6d126fa30257e3c9e1504ad1`, both scripts checked the date suffix and the current database name. They stopped if the current database was `Personnel`, and they checked the names of the `HR_SMOKE_<date>` databases. Neither script checked which SQL Server instance it was connected to.

The operator instructions named `-S "(localdb)\HRSmoke"`, but the scripts did not enforce that target. If either script had been run against an ordinary SQL Server instance, a remote server, or another LocalDB instance, the database-name checks would not have stopped it. `CREATE-SMOKE-DATABASES.sql` would then have created `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` on that instance.

## 4. Instance Identity Guard

Both scripts now contain the same guard (expanded to five conditions in `TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001`). It allows execution to continue only when all five of these conditions are true:

1. The sqlcmd scripting variable `$(SQLCMDSERVER)` equals `(localdb)\HRSmoke`. The comparison ignores letter case and requires the whole value to match.
2. `SERVERPROPERTY('InstanceName')` starts with `LOCALDB#` followed by a hexadecimal character.
3. The data file of the `master` database, read from `sys.master_files` where `database_id = 1`, `file_id = 1`, and `type = 0`, ends with `\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\master.mdf`.
4. `net_transport` for the current session in `sys.dm_exec_connections` is `Named pipe`.
5. `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` (SQL Server 2019 / 15.0 or newer, required because `CREATE-SMOKE-DATABASES.sql` uses `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF`). Operators should also confirm `SqlLocalDB versions` reports a `15.x` or `16.x` runtime.

The metadata reads are inside `BEGIN TRY ... BEGIN CATCH`. If a read fails, the guard treats the identity as rejected. A `NULL` value also fails the comparison. If the guard rejects the identity, it raises `ABORTED: Instance identity check failed` with severity 16 and runs `SET NOEXEC ON`, so later statements are not executed.

Both scripts start with the sqlcmd command `:on error exit`. If an error occurs, including a compilation error in the guard, sqlcmd stops processing the script.

### Where the guard runs

| Script | Locations |
|---|---|
| `CREATE-SMOKE-DATABASES.sql` | At the start; immediately before `CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)]`; immediately before the smoke seed data; immediately before `CREATE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]`. There are 4 copies. |
| `VERIFY-SMOKE-DATABASES.sql` | At the start; immediately before `USE [HR_SMOKE_$(SMOKE_DATE)]`; immediately before `USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]`. There are 3 copies. |

### Targets the guard is intended to reject

| Target | Condition that rejects it |
|---|---|
| Ordinary SQL Server default instance | `$(SQLCMDSERVER)` differs, and `SERVERPROPERTY('InstanceName')` is `NULL`. |
| Ordinary SQL Server named instance | `$(SQLCMDSERVER)` differs, and the instance name does not have the `LOCALDB#` form unless it was deliberately named that way. The master file location also differs. |
| Remote server | `$(SQLCMDSERVER)` differs, and a remote connection normally uses TCP rather than `Named pipe`. |
| Another LocalDB instance, such as `(localdb)\MSSQLLocalDB` | `$(SQLCMDSERVER)` differs, and the master file is under `Instances\MSSQLLocalDB`. |
| Shared LocalDB connection `(localdb)\.\HRSmoke` | `$(SQLCMDSERVER)` differs. |
| Direct LocalDB pipe name `np:\\.\pipe\LOCALDB#...` | `$(SQLCMDSERVER)` differs. |
| Client that does not substitute sqlcmd variables | The literal text `$(SQLCMDSERVER)` does not equal `(localdb)\HRSmoke`. |
| Unsupported older LocalDB engine (SQL Server 2016/2017, 13.x/14.x) | `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` fails before any DDL executes. |
| Unknown or unreadable identity | Missing values or a metadata error cause rejection. |

## 5. Independent Check by the Operator

Before running either package script, the operator can check the instance without relying on the guard inside the scripts. Section 6, Step 1A of [DISPOSABLE-DB-PREPARATION.md](DISPOSABLE-DB-PREPARATION.md) gives the procedure.

1. `SqlLocalDB info HRSmoke` reports the instance name, its state, and its `Instance pipe name`.
2. A separate read-only sqlcmd query, run with `-S "(localdb)\HRSmoke" -d master -E -b -X -W` (plus `-C` if using ODBC 18 `sqlcmd`), reports `$(SQLCMDSERVER)`, `@@SERVERNAME`, `SERVERPROPERTY('InstanceName')`, `ProductMajorVersion`, the master data file, the connection transport, and `DB_NAME()`.
3. The operator continues only if the requested server is `(localdb)\HRSmoke`, the instance name starts with `LOCALDB#`, `ProductMajorVersion` is `>= 15`, the master file is under `Instances\HRSmoke`, the transport is `Named pipe`, the current database is `master` (not `Personnel`), and the `LOCALDB#` identifier matches the pipe name from `SqlLocalDB info HRSmoke`.

The query in that procedure is enclosed in PowerShell single quotes. In a double-quoted PowerShell string, `$(SQLCMDSERVER)` would be evaluated by PowerShell before sqlcmd receives it.

`@@SERVERNAME` on LocalDB normally looks like `<computer>\LOCALDB#<id>` and does not include `HRSmoke`. It should not be used alone to identify the instance.

## 6. Review of Safety and Isolation Claims

| Previous claim | Location at `080450c8` | Review | Correction |
|---|---|---|---|
| "SAFETY GUARANTEES" and "Never targets, creates, alters, drops, or connects to the operational DB." | Header of `CREATE-SMOKE-DATABASES.sql` | The script has no statement that names `[Personnel]` as a target and no `DROP DATABASE` statement. It stops when the current database is `Personnel`. It did not check the instance, and it cannot prevent sqlcmd from opening a connection. "Guarantees" and "never connects" went beyond these checks. | The header now lists the checks that the script implements, including the instance guard, and states that the client opens the connection before the script runs. It also states that the script has not been executed. |
| "Never connects to or queries the operational [Personnel] database." | Header of `VERIFY-SMOKE-DATABASES.sql` | The script contains no `USE [Personnel]` statement and stops if the current database is `Personnel`. The connection is opened by the client. The previous script did not restrict the instance. | The header now describes the statements and checks that are present and includes the instance guard. |
| "Strictly READ-ONLY (SELECT statements only; zero DDL or DML)." | Header of `VERIFY-SMOKE-DATABASES.sql` | The script has no DDL or DML. It also contains `PRINT`, `USE`, `RAISERROR`, and `SET` statements, so "SELECT statements only" was inaccurate. | The header now says that the script reads data and metadata, contains no DDL or DML statement, and that the guard changes only the session setting `SET NOEXEC`. |
| Output column `NonOperationalGuard`, set to `OK` when `DB_NAME() <> N'Personnel'` | `VERIFY-SMOKE-DATABASES.sql`, identity sections 1.1 and 2.1 | The column checks only the current database name. Its name could be read as a check of the server or instance. | Renamed to `DatabaseNameIsNotPersonnel`. The output now also shows the sqlcmd server, the instance name, the master data file, and the transport. |
| "safe, self-contained SQL script" | `DISPOSABLE-DB-PREPARATION.md`, deliverables | "Safe" was broader than the checks that existed, because the instance was not checked. | Changed to describe a dedicated script for `(localdb)\HRSmoke` that is subject to the instance identity guard. |
| Disposal "after verifying `DB_NAME()` is not `Personnel`" | `DISPOSABLE-DB-PREPARATION.md`, Step 5 | Checking that the current database is not `Personnel` does not show which instance is connected or which database would be dropped. | Step 5 now requires repeating the instance check and confirming the exact `HR_SMOKE_<YYYYMMDD>` or `HR_SMOKE_EMPTY_<YYYYMMDD>` name before dropping a database. |
| "Neither script contains any `DROP DATABASE` or `USE [Personnel]` statement" | `DISPOSABLE-DB-PREPARATION.md`, Step 2 | This statement matches the script text. It does not establish instance isolation. | Retained, with a note that the database-name checks identify only the current database and that the instance guard restricts the instance. |

## 7. Static Review Performed

- The guard text is identical in all 4 copies in `CREATE-SMOKE-DATABASES.sql` and all 3 copies in `VERIFY-SMOKE-DATABASES.sql`.
- Each copy is placed before the database creation, seed, or database switch that it protects.
- Compared with `080450c8c744f0bd6d126fa30257e3c9e1504ad1`, the removed lines in the two SQL scripts are limited to the previous header claims and the two `NonOperationalGuard` column names. The schema definitions and seed statements were not changed.
- Neither SQL script contains `DROP DATABASE`, `USE [Personnel]`, or a sqlcmd `:connect` command.
- The changed files are limited to `docs/windows-smoke-db-prep-001/`.

## 8. Limits and Open Items

1. The guard and the scripts have not been executed. Their behavior on SQL Server or LocalDB has not been observed.
2. The guard runs after sqlcmd has opened the connection. It stops later statements in the script, but it cannot prevent the connection itself.
3. The guard relies on the LocalDB instance-name form and the location of the LocalDB system database files. It is not a defense against an administrator who deliberately makes another server report matching metadata.
4. If the LocalDB system files for `HRSmoke` are stored outside the expected `\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\` location, the guard rejects the instance. This is the fail-closed result, and the operator would need to review the location before any change to the guard.
5. Reading `sys.master_files` and `sys.dm_exec_connections` requires the corresponding permissions. If the login cannot read them, the guard rejects execution.
6. Interactive WPF runtime validation remains **NOT TESTED**.
