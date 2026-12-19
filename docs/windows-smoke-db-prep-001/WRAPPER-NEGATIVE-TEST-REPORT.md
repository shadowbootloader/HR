# PowerShell Wrapper Negative Test Report — `TASK-WINDOWS-SMOKE-DB-PREP-004`

## 1. Metadata and Environment

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `docs/windows-smoke-db-prep-001` |
| Exact parent commit | `9d5cf7b3c6912ea6b481cc92cb11c15021bc2ac8` |
| Wrapper under test | `docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1` |
| Wrapper SHA-256 | `5081eee71172433cb9d78147fe25c6be9fc57e92fac9ce844ed3590bc3efd0ee` |
| Windows version | Microsoft Windows 11 Enterprise, Version `10.0.26300`, Build `26300` (`Microsoft Windows NT 10.0.26300.0`) |
| PowerShell version | Windows PowerShell `5.1.26100.10248` (`Desktop` edition) |
| Real `sqlcmd.exe` executed | **NO (NEVER USED)** |
| SQL Server / LocalDB operations | **NONE** |
| SQL scripts executed | **NONE** |
| Temporary artifacts cleaned up | **YES (verified absent)** |

## 2. Summary of Test Counts

| Category | Cases | PASS | FAIL | NOT TESTED |
|---|---:|---:|---:|---:|
| PowerShell parser validation (`P01`) | 1 | 1 | 0 | 0 |
| Invalid-input rejection — isolated `&` harness (`N01`–`N37`) | 37 | 37 | 0 | 0 |
| Invalid-input rejection — documented `-File` mode (`F01`–`F04`) | 4 | 4 | 0 | 0 |
| Mock `sqlcmd.exe` execution and exit-code propagation (`M01`–`M16`) | 16 | 16 | 0 | 0 |
| **Total executed tests** | **58** | **58** | **0** | **0** |

## 3. PowerShell Parser Validation (`P01`)

`Invoke-SmokeDatabases.ps1` (extracted from parent commit `9d5cf7b3c6912ea6b481cc92cb11c15021bc2ac8`) was parsed with `[System.Management.Automation.Language.Parser]::ParseFile(...)` on Windows PowerShell `5.1.26100.10248`.

| Check | Result |
|---|---|
| Outcome | **PASS** |
| Syntax / parse errors | `0` |
| Token count | `633` |
| End line | `175` |
| Declared parameters | `SmokeDate, Action, UnexpectedArguments` |

## 4. Mock `sqlcmd.exe` Isolation and Proof Real `sqlcmd.exe` Was Never Used

A temporary C# console executable (`MockSqlcmd.cs`) was compiled with `.NET Framework v4.0.30319 csc.exe` into an isolated directory as `C:\Users\MasterDeveloper\AppData\Local\Temp\wrapper-neg004\mock\sqlcmd.exe`.

| Binary | Path | SHA-256 |
|---|---|---|
| Temporary mock `sqlcmd.exe` | `C:\Users\MasterDeveloper\AppData\Local\Temp\wrapper-neg004\mock\sqlcmd.exe` | `E44BB3EBCA347A4B9E09C6A2DDA36EC3D6D438E1890C27C44237D8EB98E59ABF` |
| System `SQLCMD.EXE` (never invoked) | `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE` | `C27054BA2AB7AFF537FCAA31D0C12FC6E0912D1104BD501A9D96220D6C85C442` |

Isolation controls:
- Every test child process overwrote `$env:PATH` to contain **only** the isolated mock directory (`C:\Users\MasterDeveloper\AppData\Local\Temp\wrapper-neg004\mock`).
- Before calling the wrapper, each harness child process logged `Get-Command -Name 'sqlcmd.exe' -CommandType Application`; in every case it resolved exclusively to the isolated mock `sqlcmd.exe`.
- On entry, the mock executable unconditionally appends an `INVOCATION` block (invocation number, executable path, argument count, and base64-encoded UTF-8 arguments) to `MOCK_SQLCMD_LOG`, then exits with the configured exit code from `MOCK_SQLCMD_CODES`.
- Across all 37 invalid-input harness cases (`N01`–`N37`) and all 4 `-File`-mode cases (`F01`–`F04`), the mock log recorded **`0` invocations** (log file never created), proving that invalid inputs never launched `sqlcmd.exe`.

## 5. Invalid-Input Rejection Results (`N01`–`N37`)

All 37 invalid-input cases were rejected before launching `sqlcmd.exe` (`Mock invocations = 0`).

Note on `N26` and `N36`: In the `& '$wrapper' ...; exit $LASTEXITCODE` harness, PowerShell rejected `-S` (duplicate prefix of `-SmokeDate`) and `-Action 'Drop'` (`[ValidateSet]` failure) during parameter binding before the wrapper body ran (`Mock invocations = 0`). Because PowerShell parameter-binding errors do not update `$LASTEXITCODE`, `exit $LASTEXITCODE` inside that harness reported `0`. Both cases were re-verified using the documented `powershell -NoProfile -ExecutionPolicy Bypass -File` invocation (`F03` and `F04` below), where PowerShell exited with code `1` and `Mock invocations = 0`.

| ID | Test case | Arguments | Actual exit code | Mock invocations | Outcome | Rejection mechanism |
|---|---|---|---:|---:|---|---|
| `N01` | Empty date | `-SmokeDate ''` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N02` | Null date | `-SmokeDate $null` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N03` | SQL single quote | `-SmokeDate '2026121'''` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N04` | SQL quote breakout | `-SmokeDate '''; SELECT 1; --'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N05` | Double quote character | `-SmokeDate '2026121"'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N06` | Closing bracket | `-SmokeDate '2026121]'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N07` | Opening bracket | `-SmokeDate '[20261218'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N08` | Bracket breakout | `-SmokeDate '20261218]; SELECT 1; --'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N09` | SQL block comment close | `-SmokeDate '20261218*/'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N10` | SQL block comment open | `-SmokeDate '/*20261218'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N11` | SQL line comment | `-SmokeDate '20261218--'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N12` | Newline injection LF | `-SmokeDate '20261218\n'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N13` | Newline injection with command | `-SmokeDate '20261218\n:!! calc'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N14` | Newline CRLF inside | `-SmokeDate '2026\r\n1218'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N15` | Non-ASCII Persian digits | `-SmokeDate '۲۰۲۶۱۲۱۸'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N16` | Non-ASCII Arabic-Indic digits | `-SmokeDate '٢٠٢٦١٢١٨'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N17` | Non-ASCII fullwidth digits | `-SmokeDate '２０２６１２１８'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N18` | Invalid calendar date 20260230 | `-SmokeDate '20260230'` | `2` | `0` | **PASS** | Wrapper `DateTime.TryParseExact` calendar-date check (exit 2) |
| `N19` | Invalid calendar date 20261301 | `-SmokeDate '20261301'` | `2` | `0` | **PASS** | Wrapper `DateTime.TryParseExact` calendar-date check (exit 2) |
| `N20` | Invalid calendar date 20260000 | `-SmokeDate '20260000'` | `2` | `0` | **PASS** | Wrapper `DateTime.TryParseExact` calendar-date check (exit 2) |
| `N21` | Invalid calendar date 20250431 | `-SmokeDate '20250431'` | `2` | `0` | **PASS** | Wrapper `DateTime.TryParseExact` calendar-date check (exit 2) |
| `N22` | Extra positional argument | `-SmokeDate '20261218' -Action 'Verify' 'extra'` | `2` | `0` | **PASS** | Wrapper `$UnexpectedArguments` check (exit 2) |
| `N23` | Extra positional server argument | `'20261218' 'Verify' 'localhost\SQLEXPRESS'` | `2` | `0` | **PASS** | Wrapper `$UnexpectedArguments` check (exit 2) |
| `N24` | Unknown -Server parameter | `-SmokeDate '20261218' -Server 'localhost\SQLEXPRESS'` | `2` | `0` | **PASS** | Wrapper `$UnexpectedArguments` check (exit 2) |
| `N25` | Unknown -Database parameter | `-SmokeDate '20261218' -Database 'Personnel'` | `2` | `0` | **PASS** | Wrapper `$UnexpectedArguments` check (exit 2) |
| `N26` | Unknown -S parameter | `-SmokeDate '20261218' -S 'localhost'` | `0` | `0` | **PASS** | PowerShell parameter binding error (duplicate `-SmokeDate` prefix); see `F03` for `-File` exit code `1` |
| `N27` | Malformed date with dashes | `-SmokeDate '2026-12-18'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N28` | Malformed date with slashes | `-SmokeDate '2026/12/18'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N29` | Malformed date seven digits | `-SmokeDate '2026121'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N30` | Malformed date nine digits | `-SmokeDate '202612180'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N31` | Malformed date letters | `-SmokeDate 'abcdefgh'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N32` | Malformed date leading space | `-SmokeDate ' 20261218'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N33` | Malformed date trailing space | `-SmokeDate '20261218 '` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N34` | Malformed date sign | `-SmokeDate '+0261218'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N35` | Unsubstituted placeholder | `-SmokeDate '$(SMOKE_DATE)'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |
| `N36` | Invalid -Action value | `-SmokeDate '20261218' -Action 'Drop'` | `0` | `0` | **PASS** | PowerShell `[ValidateSet]` binding error; see `F04` for `-File` exit code `1` |
| `N37` | Tab character | `-SmokeDate '20261218\t'` | `2` | `0` | **PASS** | Wrapper `^[0-9]{8}\z` validation check (exit 2) |

### Documented `-File`-Mode Parameter-Binding Verification (`F01`–`F04`)

Executed with `powershell.exe -NoProfile -ExecutionPolicy Bypass -File <wrapper>` and `$env:PATH` set exclusively to the isolated mock directory:

| ID | Test case | Arguments | Actual exit code | Mock invocations | Outcome | Rejection mechanism |
|---|---|---|---:|---:|---|---|
| `F01` | Unknown `-Server` parameter (`-File` mode) | `-SmokeDate 20261218 -Server localhost\SQLEXPRESS` | `2` | `0` | **PASS** | Rejected by wrapper `$UnexpectedArguments` check |
| `F02` | Unknown `-Database` parameter (`-File` mode) | `-SmokeDate 20261218 -Database Personnel` | `2` | `0` | **PASS** | Rejected by wrapper `$UnexpectedArguments` check |
| `F03` | Unknown `-S` parameter (`-File` mode) | `-SmokeDate 20261218 -S localhost` | `1` | `0` | **PASS** | Rejected by PowerShell parameter binding (duplicate `-SmokeDate` prefix) |
| `F04` | Invalid `-Action` value (`-File` mode) | `-SmokeDate 20261218 -Action Drop` | `1` | `0` | **PASS** | Rejected by PowerShell `[ValidateSet]` before wrapper body ran |

## 6. Mock `sqlcmd.exe` Execution and Exit-Code Propagation (`M01`–`M16`)

In every invocation across `M01`–`M16`, the mock executable recorded the exact argument vector:

- Fixed server: `-S (localdb)\HRSmoke`
- Fixed initial database: `-d master`
- Authentication and options: `-E`, `-f 65001`, `-b`, `-X`
- Sanitized date variable: `-v SMOKE_DATE=<yyyyMMdd>` (`20261218` for explicit/default today, `20240229` for leap-day test `M05`)
- Fixed script path: `-i <wrapper folder>\CREATE-SMOKE-DATABASES.sql` and/or `-i <wrapper folder>\VERIFY-SMOKE-DATABASES.sql`

| ID | Test case | Mock exit code(s) | Actual wrapper exit code | Mock invocations | Scripts invoked (in order) | `SMOKE_DATE` passed | Outcome |
|---|---|---|---:|---:|---|---|---|
| `M01` | Valid date, Action Create, mock exit 0 | `0` | `0` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M02` | Valid date, Action Verify, mock exit 0 | `0` | `0` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M03` | Valid date, Action Both, mock exits 0 and 0 | `0,0` | `0` | `2` | `CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M04` | Omitted date, default Action Both, mock exits 0 and 0 | `0,0` | `0` | `2` | `CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M05` | Leap day 20240229, Action Verify | `0` | `0` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20240229` | **PASS** |
| `M06` | Exit-code propagation: Action Create, mock exit 1 | `1` | `1` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M07` | Exit-code propagation: Action Create, mock exit 2 | `2` | `2` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M08` | Exit-code propagation: Action Create, mock exit 3 | `3` | `3` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M09` | Exit-code propagation: Action Verify, mock exit 1 | `1` | `1` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M10` | Exit-code propagation: Action Verify, mock exit 2 | `2` | `2` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M11` | Exit-code propagation: Action Verify, mock exit 3 | `3` | `3` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M12` | Exit-code propagation: Action Verify, mock exit 0 | `0` | `0` | `1` | `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M13` | Action Both, Create fails with mock exit 1 | `1,0` | `1` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M14` | Action Both, Create fails with mock exit 2 | `2,0` | `2` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M15` | Action Both, Create fails with mock exit 3 | `3,0` | `3` | `1` | `CREATE-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |
| `M16` | Action Both, Create succeeds and Verify fails with mock exit 1 | `0,1` | `1` | `2` | `CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql` | `SMOKE_DATE=20261218` | **PASS** |

Key behaviors verified:
- Exit-code propagation for `0`, `1`, `2`, and `3` matched exactly on `Create` (`M01`, `M06`–`M08`) and `Verify` (`M12`, `M09`–`M11`).
- `Action Both` short-circuit (`M13`, `M14`, `M15`): when `CREATE-SMOKE-DATABASES.sql` returned `1`, `2`, or `3`, the wrapper exited immediately with that same code and recorded `Mock invocations = 1` (`VERIFY-SMOKE-DATABASES.sql` was not executed).
- `Action Both` second-stage failure (`M16`): when `Create` returned `0` and `Verify` returned `1`, both scripts ran in order (`Mock invocations = 2`) and exit code `1` was propagated.
- Omitted `-SmokeDate` (`M04`): generated local date `20261218` and defaulted `-Action` to `Both` (`Mock invocations = 2`).

## 7. Cleanup Verification

After test completion, all temporary test directories, mock binaries, logs, harness scripts, JSON results, and archives were removed on Windows and verified absent:

- `Test-Path C:\Users\MasterDeveloper\AppData\Local\Temp\wrapper-neg004` -> `False`
- `Test-Path C:\Users\MasterDeveloper\AppData\Local\Temp\wrapper-neg004-pkg.tgz` -> `False`

## 8. Explicit Distinction: PASS vs. NOT TESTED

| Scope | Status | Basis |
|---|---|---|
| PowerShell syntax parsing of `Invoke-SmokeDatabases.ps1` | **PASS** | `0` parse errors on Windows PowerShell `5.1.26100.10248` (`P01`). |
| Rejection of invalid `-SmokeDate`, extra positional arguments, unknown parameters, and invalid `-Action` before launching `sqlcmd.exe` | **PASS** | `37/37` harness cases (`N01`–`N37`) and `4/4` `-File`-mode cases (`F01`–`F04`) recorded `0` mock invocations. |
| Fixed server, fixed database, auth/flags, fixed script paths, sanitized `SMOKE_DATE`, exit-code propagation (`0`, `1`, `2`, `3`), and `Both` short-circuit | **PASS** | `16/16` mock `sqlcmd.exe` cases (`M01`–`M16`) verified via recorded arguments, counts, and exit codes. |
| Real `sqlcmd.exe` execution | **NOT TESTED** | Explicitly prohibited by task restrictions. |
| SQL Server / LocalDB `(localdb)\HRSmoke` connection and instance identity guard runtime | **NOT TESTED** | Explicitly prohibited by task restrictions. |
| Execution of `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql` against a real database | **NOT TESTED** | Explicitly prohibited by task restrictions. |
| Interactive WPF runtime validation | **NOT TESTED** | Out of scope; unchanged from earlier reports. |

## 9. Safety Confirmation

- Real `sqlcmd.exe` was **never executed**.
- No SQL Server connection was opened.
- No LocalDB instance was created, started, stopped, deleted, or modified.
- No SQL script was executed and no database was created, altered, or deleted.
- Application source code, migrations, Recovery code, automated tests, and `FeatureEnabled` were not modified.
- No PR or merge was created.
