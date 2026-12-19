# SQLCMD Input Hardening Report — `TASK-WINDOWS-SMOKE-DB-PREP-003`

## 1. Metadata

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Source baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Parent commit | `94186d5b84defb8a20815ef678f90c6fdbd84bc5` |
| Branch | `docs/windows-smoke-db-prep-001` |
| SQL execution status | **NOT EXECUTED** |
| LocalDB operations | **NONE** |
| Wrapper execution status | **MOCK-TESTED ON WINDOWS POWERSHELL 5.1** (negative input and mock-`sqlcmd` tests only; real `sqlcmd` remains **NOT EXECUTED**) |
| Interactive WPF runtime status | **NOT TESTED** |

No SQL or real `sqlcmd` was executed during this task or its subsequent remediation. No SQL Server connection was opened. No LocalDB instance was created, started, stopped, or deleted. No database was created, altered, or deleted. Application source code, migrations, and Recovery were not changed. Wrapper behavior was verified on Windows PowerShell 5.1 using negative input and mock-`sqlcmd` tests only (see [WRAPPER-NEGATIVE-TEST-REPORT.md](WRAPPER-NEGATIVE-TEST-REPORT.md) and [SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md](../windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md)).

## 2. Files Changed

| File | Change |
|---|---|
| `docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1` | New PowerShell wrapper. |
| `docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql` | Header usage text now points to the wrapper and notes that sqlcmd substitution happens before the T-SQL date check. No SQL statement was changed. |
| `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` | Same header change. No SQL statement was changed. |
| `docs/windows-smoke-db-prep-001/DISPOSABLE-DB-PREPARATION.md` | Operator runbook now recommends the wrapper instead of direct sqlcmd execution, and documents exit codes and instance guard limits. |
| `docs/windows-smoke-db-prep-001/SQLCMD-INPUT-HARDENING-REPORT.md` | This report. |

## 3. Audit of SQLCMD Variable Substitution Points

The two SQL scripts use two sqlcmd scripting variables: `$(SMOKE_DATE)` and `$(SQLCMDSERVER)`.

| File | `$(SMOKE_DATE)` | `$(SQLCMDSERVER)` |
|---|---:|---:|
| `CREATE-SMOKE-DATABASES.sql` | 23 | 4 |
| `VERIFY-SMOKE-DATABASES.sql` | 15 | 5 |
| Total | 38 | 9 |

At parent commit `94186d5b84defb8a20815ef678f90c6fdbd84bc5`, the counts for `$(SMOKE_DATE)` were 22 and 14. This change added one occurrence in a header comment of each script. That occurrence describes the substitution behavior.

Context of the `$(SMOKE_DATE)` occurrences after this change:

| File | String literal | Bracketed identifier | Comment |
|---|---:|---:|---:|
| `CREATE-SMOKE-DATABASES.sql` | 12 | 4 | 7 |
| `VERIFY-SMOKE-DATABASES.sql` | 9 | 2 | 4 |

All 9 occurrences of `$(SQLCMDSERVER)` are inside string literals.

Neither script contains `:setvar`, `:r`, `:connect`, or `!!`.

### Every occurrence

| File | Line | Variable | Context | Text |
|---|---:|---|---|---|
| `CREATE-SMOKE-DATABASES.sql` | 21 | `$(SMOKE_DATE)` | Comment | `- Aborts immediately if $(SMOKE_DATE) is missing or invalid (must be YYYYMMDD).` |
| `CREATE-SMOKE-DATABASES.sql` | 33 | `$(SMOKE_DATE)` | Comment | `sqlcmd substitutes $(SMOKE_DATE) as text before the T-SQL date check runs.` |
| `CREATE-SMOKE-DATABASES.sql` | 36 | `$(SMOKE_DATE)` | Comment | `TEST-ONLY CREDENTIALS (for HR_SMOKE_$(SMOKE_DATE) ONLY):` |
| `CREATE-SMOKE-DATABASES.sql` | 50 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `CREATE-SMOKE-DATABASES.sql` | 88 | `$(SMOKE_DATE)` | Comment | `/* --- SAFETY GUARD 1: Validate $(SMOKE_DATE) placeholder & refuse operational DB --- */` |
| `CREATE-SMOKE-DATABASES.sql` | 89 | `$(SMOKE_DATE)` | String literal | `DECLARE @SmokeDate nvarchar(32) = N'$(SMOKE_DATE)';` |
| `CREATE-SMOKE-DATABASES.sql` | 103 | `$(SMOKE_DATE)` | String literal | `IF DB_ID(N'HR_SMOKE_$(SMOKE_DATE)') IS NOT NULL` |
| `CREATE-SMOKE-DATABASES.sql` | 105 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database [HR_SMOKE_$(SMOKE_DATE)] already exists. Choose a fresh date suffix or review before removing manually.', 16, 1);` |
| `CREATE-SMOKE-DATABASES.sql` | 108 | `$(SMOKE_DATE)` | String literal | `IF DB_ID(N'HR_SMOKE_EMPTY_$(SMOKE_DATE)') IS NOT NULL` |
| `CREATE-SMOKE-DATABASES.sql` | 110 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database [HR_SMOKE_EMPTY_$(SMOKE_DATE)] already exists. Choose a fresh date suffix or review before removing manually.', 16, 1);` |
| `CREATE-SMOKE-DATABASES.sql` | 116 | `$(SMOKE_DATE)` | Comment | `PART 1: CREATE & INITIALIZE PRIMARY SMOKE DATABASE [HR_SMOKE_$(SMOKE_DATE)]` |
| `CREATE-SMOKE-DATABASES.sql` | 125 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `CREATE-SMOKE-DATABASES.sql` | 163 | `$(SMOKE_DATE)` | Bracketed identifier | `CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)];` |
| `CREATE-SMOKE-DATABASES.sql` | 166 | `$(SMOKE_DATE)` | Bracketed identifier | `USE [HR_SMOKE_$(SMOKE_DATE)];` |
| `CREATE-SMOKE-DATABASES.sql` | 169 | `$(SMOKE_DATE)` | String literal | `IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'` |
| `CREATE-SMOKE-DATABASES.sql` | 171 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Active database identity check failed for [HR_SMOKE_$(SMOKE_DATE)].', 16, 1);` |
| `CREATE-SMOKE-DATABASES.sql` | 3459 | `$(SMOKE_DATE)` | Comment | `PART 1D: DETERMINISTIC SMOKE SEED DATA FOR [HR_SMOKE_$(SMOKE_DATE)]` |
| `CREATE-SMOKE-DATABASES.sql` | 3469 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `CREATE-SMOKE-DATABASES.sql` | 3507 | `$(SMOKE_DATE)` | String literal | `IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'` |
| `CREATE-SMOKE-DATABASES.sql` | 3692 | `$(SMOKE_DATE)` | Comment | `PART 2: CREATE & INITIALIZE EMPTY-USER SMOKE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]` |
| `CREATE-SMOKE-DATABASES.sql` | 3703 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `CREATE-SMOKE-DATABASES.sql` | 3741 | `$(SMOKE_DATE)` | Bracketed identifier | `CREATE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];` |
| `CREATE-SMOKE-DATABASES.sql` | 3744 | `$(SMOKE_DATE)` | Bracketed identifier | `USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];` |
| `CREATE-SMOKE-DATABASES.sql` | 3747 | `$(SMOKE_DATE)` | String literal | `IF DB_NAME() <> N'HR_SMOKE_EMPTY_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'` |
| `CREATE-SMOKE-DATABASES.sql` | 3749 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Active database identity check failed for [HR_SMOKE_EMPTY_$(SMOKE_DATE)].', 16, 1);` |
| `CREATE-SMOKE-DATABASES.sql` | 7038 | `$(SMOKE_DATE)` | String literal | `PRINT N'SUCCESS: Disposable smoke databases [HR_SMOKE_$(SMOKE_DATE)] and [HR_SMOKE_EMPTY_$(SMOKE_DATE)] created and initialized.';` |
| `CREATE-SMOKE-DATABASES.sql` | 7038 | `$(SMOKE_DATE)` | String literal | `PRINT N'SUCCESS: Disposable smoke databases [HR_SMOKE_$(SMOKE_DATE)] and [HR_SMOKE_EMPTY_$(SMOKE_DATE)] created and initialized.';` |
| `VERIFY-SMOKE-DATABASES.sql` | 19 | `$(SMOKE_DATE)` | Comment | `- Aborts immediately if $(SMOKE_DATE) is missing or invalid (must be YYYYMMDD).` |
| `VERIFY-SMOKE-DATABASES.sql` | 29 | `$(SMOKE_DATE)` | Comment | `sqlcmd substitutes $(SMOKE_DATE) as text before the T-SQL date check runs.` |
| `VERIFY-SMOKE-DATABASES.sql` | 42 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `VERIFY-SMOKE-DATABASES.sql` | 80 | `$(SMOKE_DATE)` | String literal | `DECLARE @SmokeDate nvarchar(32) = N'$(SMOKE_DATE)';` |
| `VERIFY-SMOKE-DATABASES.sql` | 94 | `$(SMOKE_DATE)` | String literal | `IF DB_ID(N'HR_SMOKE_$(SMOKE_DATE)') IS NULL` |
| `VERIFY-SMOKE-DATABASES.sql` | 96 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database [HR_SMOKE_$(SMOKE_DATE)] does not exist.', 16, 1);` |
| `VERIFY-SMOKE-DATABASES.sql` | 99 | `$(SMOKE_DATE)` | String literal | `IF DB_ID(N'HR_SMOKE_EMPTY_$(SMOKE_DATE)') IS NULL` |
| `VERIFY-SMOKE-DATABASES.sql` | 101 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database [HR_SMOKE_EMPTY_$(SMOKE_DATE)] does not exist.', 16, 1);` |
| `VERIFY-SMOKE-DATABASES.sql` | 107 | `$(SMOKE_DATE)` | Comment | `SECTION 1: PRIMARY SMOKE DATABASE [HR_SMOKE_$(SMOKE_DATE)]` |
| `VERIFY-SMOKE-DATABASES.sql` | 113 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `VERIFY-SMOKE-DATABASES.sql` | 151 | `$(SMOKE_DATE)` | Bracketed identifier | `USE [HR_SMOKE_$(SMOKE_DATE)];` |
| `VERIFY-SMOKE-DATABASES.sql` | 154 | `$(SMOKE_DATE)` | String literal | `IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'` |
| `VERIFY-SMOKE-DATABASES.sql` | 156 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database identity check failed for [HR_SMOKE_$(SMOKE_DATE)].', 16, 1);` |
| `VERIFY-SMOKE-DATABASES.sql` | 164 | `$(SQLCMDSERVER)` | String literal | `N'$(SQLCMDSERVER)'                                      AS SqlcmdServer_ExpectedLocalDbHRSmoke,` |
| `VERIFY-SMOKE-DATABASES.sql` | 239 | `$(SMOKE_DATE)` | Comment | `SECTION 2: EMPTY-USER SMOKE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]` |
| `VERIFY-SMOKE-DATABASES.sql` | 245 | `$(SQLCMDSERVER)` | String literal | `DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';` |
| `VERIFY-SMOKE-DATABASES.sql` | 283 | `$(SMOKE_DATE)` | Bracketed identifier | `USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];` |
| `VERIFY-SMOKE-DATABASES.sql` | 286 | `$(SMOKE_DATE)` | String literal | `IF DB_NAME() <> N'HR_SMOKE_EMPTY_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'` |
| `VERIFY-SMOKE-DATABASES.sql` | 288 | `$(SMOKE_DATE)` | String literal | `RAISERROR(N'ABORTED: Database identity check failed for [HR_SMOKE_EMPTY_$(SMOKE_DATE)].', 16, 1);` |
| `VERIFY-SMOKE-DATABASES.sql` | 296 | `$(SQLCMDSERVER)` | String literal | `N'$(SQLCMDSERVER)'                                           AS SqlcmdServer_ExpectedLocalDbHRSmoke,` |

## 4. Can a Malformed or Crafted Value Change SQL Parsing Before the T-SQL Validation?

Yes, if the SQL scripts are run directly through sqlcmd with an arbitrary `SMOKE_DATE` value.

sqlcmd replaces scripting variables with their text before the batch is sent to SQL Server for parsing. The replacement also applies inside string literals, bracketed identifiers, and comments. The T-SQL check in each script is:

```sql
DECLARE @SmokeDate nvarchar(32) = N'$(SMOKE_DATE)';
IF @SmokeDate = N'$' + N'(SMOKE_DATE)'
   OR @SmokeDate LIKE N'%<%>%'
   OR LEN(@SmokeDate) <> 8
   OR @SmokeDate LIKE N'%[^0-9]%'
```

This check examines the value only after substitution. It can reject a value that stays inside the string literal, such as a value with the wrong length or with letters. It cannot reject a value that changes the surrounding SQL text, because that text has already been changed when SQL Server parses it.

| Context | How a crafted value can change parsing |
|---|---|
| String literal, for example `N'$(SMOKE_DATE)'` | A single quote in the value ends the literal. Text after that quote can become additional T-SQL in the same batch, before the `IF` check is evaluated. |
| Bracketed identifier, for example `CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)];` and `USE [HR_SMOKE_$(SMOKE_DATE)];` | A closing bracket `]` in the value ends the identifier. Following text can add statements or change which database name is used. |
| Comment, including the header comments that appear before the date check | `*/` in the value ends a block comment. Text after it is parsed as SQL. These comments occur before the T-SQL date check. |
| Any context | A line break in the value can place text on a new line, where sqlcmd commands that begin with `:` are recognized. |

The same substitution behavior applies to `$(SQLCMDSERVER)` in the instance identity guard. All of its occurrences are inside string literals. If sqlcmd were started directly with a server argument containing a single quote, the substituted text could change that literal. The wrapper always passes the fixed server argument `(localdb)\HRSmoke`.

The scripts were not executed with crafted values. This conclusion comes from how sqlcmd substitution works and from the placement of the substitution points in the script text.

## 5. PowerShell Wrapper

File: `docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1`

### Input

- `-SmokeDate` is optional. If it is omitted, the wrapper generates today's local date with the format `yyyyMMdd`.
- If `-SmokeDate` is supplied, the wrapper requires a match for `^[0-9]{8}\z`. The pattern uses `[0-9]`, so digits from other scripts are not accepted. `\z` requires the match to end at the end of the string, so a trailing line break is rejected.
- The value must also parse as a valid calendar date with `DateTime.TryParseExact` and the format `yyyyMMdd`.
- An explicitly supplied empty or null value is rejected.
- `-Action` accepts only `Create`, `Verify`, or `Both`. The default is `Both`.
- Any other argument is captured as an unexpected argument and rejected with exit code 2.
- An unknown parameter name, such as `-Server` or `-Database`, is rejected by PowerShell parameter binding before the wrapper body runs.

All input checks run before the wrapper looks for `sqlcmd.exe` and before it starts sqlcmd.

### Fixed targets

- Server: `-S "(localdb)\HRSmoke"`, stored as the constant `$FixedServer`.
- Initial database: `-d master`, stored as the constant `$FixedInitialDatabase`.
- Script files: only `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql`, located in the wrapper's own folder.
- The wrapper has no parameter for a server, instance, database, or script path.
- The wrapper does not use `Invoke-Expression`. Arguments are passed to sqlcmd as separate array elements.

### sqlcmd options

| Option | Purpose |
|---|---|
| `-S "(localdb)\HRSmoke"` | Fixed LocalDB target. |
| `-d master` | Fixed initial database. |
| `-E` | Windows integrated authentication. |
| `-f 65001` | Read the UTF-8 script files correctly, including Persian text. |
| `-b` | Return a nonzero exit code when a SQL error occurs. |
| `-X` | Disable the sqlcmd commands `ED` and `!!`, prevent the startup script named by `SQLCMDINI` from running, and prevent environment variables from being passed to sqlcmd as scripting variables. |
| `-C` *(ODBC 18 only)* | Automatically added when `sqlcmd.exe` path or `VersionInfo` indicates Microsoft ODBC Driver 18 `sqlcmd.exe` (TrustServerCertificate for local LocalDB named-pipe connection). Not added for ODBC 17 (primary). Go-based `sqlcmd` (`go-sqlcmd`) is rejected with exit code 3 before launch. |
| `-v SMOKE_DATE=<validated date>` | Pass only the validated date suffix. |
| `-i <fixed script>` | Run the fixed script file. |

The SQL scripts also begin with `:on error exit`.

### Error handling and exit codes

| Exit code | Meaning |
|---:|---|
| 0 | Every requested sqlcmd run ended with exit code 0. |
| 2 | The wrapper rejected the input. sqlcmd was not started. |
| 3 | `sqlcmd.exe` was not found on `PATH`, a required script file was not found, an unsupported Go-based `sqlcmd` binary was detected, sqlcmd could not be started, or sqlcmd returned no exit code. |
| Any other nonzero value | The exit code returned by sqlcmd, returned unchanged by the wrapper. |

When `-Action Both` is used and the creation script returns a nonzero exit code, the wrapper returns that code and does not start the verification script. During native `sqlcmd.exe` execution, the wrapper temporarily sets `$ErrorActionPreference = 'Continue'` (restored in `finally`) so stderr emission under `2>&1` redirection in Windows PowerShell 5.1 does not raise a terminating `NativeCommandError` or mask `$LASTEXITCODE` as exit code 3.

The operator runbook records `$LASTEXITCODE` immediately after each wrapper call.

## 6. Operator Runbook

Section 6 of [DISPOSABLE-DB-PREPARATION.md](DISPOSABLE-DB-PREPARATION.md) now tells the operator to run the scripts through `Invoke-SmokeDatabases.ps1`. The previous commands that called sqlcmd directly with `-v SMOKE_DATE=$SmokeDate` were removed from Steps 2 and 3. The usage text in the headers of both SQL scripts also points to the wrapper and says that direct sqlcmd execution with an arbitrary `SMOKE_DATE` value is not the recommended procedure.

The read-only instance identity query in Step 1A remains a separate sqlcmd command. It does not use `SMOKE_DATE`, and its server argument is written as `(localdb)\HRSmoke`.

## 7. Review of the SQLCMD Instance Identity Guard

The instance identity guard added in `TASK-WINDOWS-SMOKE-DB-PREP-002` was expanded in `TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001` to enforce SQL Server 2019+ (15.0+). It allows the scripts to continue only when all five of these conditions hold:

1. `$(SQLCMDSERVER)` equals `(localdb)\HRSmoke`, ignoring letter case.
2. `SERVERPROPERTY('InstanceName')` starts with `LOCALDB#` followed by a hexadecimal character.
3. The `master` data file is under `\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\`.
4. The current session uses `Named pipe`.
5. `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` (SQL Server 2019 / 15.0 or newer).

Limitations:
- The guard runs after sqlcmd has opened the connection. It can stop later statements, but it cannot prevent the connection from being opened.
- The guard depends on metadata reported by the connected server and on the location of its system files. **It does not protect against a deliberately impersonated server**, meaning a server deliberately arranged to report metadata that matches these conditions.
- The first condition uses `$(SQLCMDSERVER)`, which is substituted as text. When the wrapper is used, the server argument is fixed to `(localdb)\HRSmoke`.
- The guard has not been executed.

[INSTANCE-SAFETY-REVIEW.md](INSTANCE-SAFETY-REVIEW.md) already states that the guard is not a defense against an administrator who deliberately makes another server report matching metadata. The runbook now uses the same limitation in the words "deliberately impersonated server".

## 8. Static Review and Limits

- Every occurrence of `$(SMOKE_DATE)` and `$(SQLCMDSERVER)` in both SQL scripts is listed in section 3.
- The wrapper source was reviewed to confirm that input validation precedes the lookup and launch of sqlcmd, that the server and initial database are constants, and that nonzero sqlcmd exit codes are returned.
- The wrapper was verified on Windows PowerShell 5.1 using negative input and mock-`sqlcmd` tests only (see [WRAPPER-NEGATIVE-TEST-REPORT.md](WRAPPER-NEGATIVE-TEST-REPORT.md) and [SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md](../windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md)). Real `sqlcmd`, SQL Server, and LocalDB execution remain **NOT EXECUTED** / **NOT TESTED**.
- The wrapper controls only executions that go through it. It cannot prevent someone from running sqlcmd directly on the SQL files.
- The wrapper does not verify that the SQL script files are unchanged. If those files are modified, the wrapper runs the modified files.
- Interactive WPF runtime validation remains **NOT TESTED**.
