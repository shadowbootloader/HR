# `(localdb)\HRSmoke` Instance Readiness Report (`TASK-MARTIN-LOCALDB-17-INSTANCE-READINESS-001`)

## 1. Verdict & Metadata

| Field | Value |
| --- | --- |
| Task ID | `TASK-MARTIN-LOCALDB-17-INSTANCE-READINESS-001` |
| Verdict | **PASS — READY FOR SEPARATELY AUTHORIZED FIRST ISOLATED SMOKE DB EXECUTION** |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `docs/windows-smoke-db-prep-001` |
| Pre-Run `HEAD` / Compatibility Review Commit | `5fff727cf6f5736629f27ba6040edbb83af14452` |
| Approved Package Commit | `f01ce8b64d716a06324d40f2cdcbc87271af656a` |
| Working-Tree Status (Pre-Report) | Clean (`git status --short` empty; zero diff on `Invoke-SmokeDatabases.ps1`, `CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql` vs `f01ce8b6`) |
| Execution Timestamp | `2026-12-19 02:56:31 -08:00` |
| Windows Host | `DESKTOP-C119185` — Microsoft Windows 11 Enterprise `10.0.26300` (Build `26300`), Windows PowerShell `5.1.26100.10248` |
| LocalDB Runtime Version | `Microsoft SQL Server 2025 (17.0.4025.3)` (`ProductMajorVersion = 17`, satisfies revised Condition `C-3`: `>= 15`) |

---

## 2. Phase A — Read-Only Environment Verification (`PASS`)

| Check | Result | Recorded Value / Evidence |
| --- | --- | --- |
| Windows OS & PowerShell | **PASS** | `Microsoft Windows 11 Enterprise 10.0.26300 (Build 26300)`, Windows PowerShell `5.1.26100.10248` |
| Git `HEAD` & Working Tree | **PASS** | Branch `docs/windows-smoke-db-prep-001`, `HEAD = 5fff727cf6f5736629f27ba6040edbb83af14452`, clean working tree |
| Package Script Integrity vs `f01ce8b6` | **PASS** | `git diff f01ce8b64d716a06324d40f2cdcbc87271af656a..HEAD -- docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1 docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` returned empty (exact match; Windows CRLF checkout hashes recorded below) |
| `C:\Windows\System32\msodbcsql17.dll` | **PASS (`>= 17.10`)** | `ProductName: Microsoft ODBC Driver 17.10 for SQL Server`, `ProductVersion: 17.10.6.1`, `FileVersion: 2017.1710.0006.01 ((DS_Main).170626-2112)` |
| `sqlcmd.exe` Path & Edition | **PASS (ODBC 17)** | `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE` (`ProductName: Microsoft SQL Server`, `FileVersion: 2019.0150.1300.359`, `ProductVersion: 15.0.1300.359`) |
| Installed LocalDB Versions | **PASS (`>= 15`)** | `SqlLocalDB.exe` (`C:\Program Files\Microsoft SQL Server\170\Tools\Binn\SqlLocalDB.exe`) reports `Microsoft SQL Server 2025 (17.0.4025.3)` |
| Pre-Phase-B `HRSmoke` Existence | **CONFIRMED ABSENT** | `SqlLocalDB info` listed only `MSSQLLocalDB`; `SqlLocalDB info HRSmoke` reported `LocalDB instance "HRSmoke" doesn't exist!` (`MSSQLLocalDB` was never contacted) |

Windows checkout SHA-256 hashes (CRLF working copy matching Git blob `f01ce8b64d716a06324d40f2cdcbc87271af656a`):
- `Invoke-SmokeDatabases.ps1`: `9f34998e0cd64f11f9283afc6623f8a7dd2f2fe65146c302150c96cc03d91c31`
- `CREATE-SMOKE-DATABASES.sql`: `1f67c481e9616409716c58531f85848376f243185da79035f23d6744e507552a`
- `VERIFY-SMOKE-DATABASES.sql`: `527e0d53b1b05dc32de4c78db13074213cd88d2bd61c44ce7579e1c036ad7a11`

---

## 3. Phase B — Dedicated `(localdb)\HRSmoke` Instance Preparation (`PASS`)

Executed strictly against the new dedicated `HRSmoke` instance (no databases created, no `sqlcmd` or smoke SQL scripts executed, no access to `MSSQLLocalDB` or `Personnel`):

- `SqlLocalDB create HRSmoke 17.0` → `LocalDB instance "HRSmoke" created with version 17.0.4025.3.` (`exit code = 0`)
- `SqlLocalDB start HRSmoke` → `LocalDB instance "HRSmoke" started.` (`exit code = 0`)
- `SqlLocalDB info HRSmoke` (`exit code = 0`):
  - `Name`: `HRSmoke`
  - `Version`: `17.0.4025.3`
  - `Shared name`: *(empty)*
  - `Owner`: `DESKTOP-C119185\MasterDeveloper`
  - `Auto-create`: `No`
  - `State`: `Running`
  - `Last start time`: `12/19/2026 2:56:46 AM`
  - `Instance pipe name`: `np:\\.\pipe\LOCALDB#4ADB192D\tsql\query`
- Instance directory `C:\Users\MasterDeveloper\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke` contains only system database files (`master`, `model`, `msdb`, `tempdb`) and LocalDB diagnostic logs (`0` user database files).

---

## 4. Phase C — Read-Only Identity Handshake (`PASS`)

Executed a single read-only `SELECT` handshake exclusively against `(localdb)\HRSmoke` (`-S "(localdb)\HRSmoke" -d master -E -b -X -W`, `HANDSHAKE_EXIT_CODE = 0`), confirming both end-to-end ODBC 17 `sqlcmd.exe` (`msodbcsql17.dll` `17.10.6.1`) compatibility with SQL Server 2025 LocalDB `17.0.4025.3` and all six required identity properties:

| Property | Expected | Observed Value | Status |
| --- | --- | --- | --- |
| `ProductMajorVersion` | `>= 15` | `17` (`ProductVersion = 17.0.4025.3`) | **PASS** |
| `Edition` | `Express Edition%` | `Express Edition (64-bit)` | **PASS** |
| `ServerName` / `InstanceName` | Matches `HRSmoke` pipe ID (`LOCALDB#4ADB192D`) | `DESKTOP-C119185\LOCALDB#4ADB192D` / `LOCALDB#4ADB192D` | **PASS** |
| `MasterMdfPath` | Under `...\Instances\HRSmoke\` | `C:\Users\MasterDeveloper\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\master.mdf` | **PASS** |
| `NetTransport` | `Named pipe` | `Named pipe` | **PASS** |
| `CurrentDatabase` | `master` | `master` | **PASS** |
| `DB_ID(N'Personnel')` | `NULL` (absent) | `ABSENT (NULL)` | **PASS** |
| `UserDatabaseCount` (`database_id > 4`) | `0` | `0` | **PASS** |

---

## 5. Restrictions Compliance Confirmation

- **Zero** user databases were created, modified, or deleted (`UserDatabaseCount = 0`).
- **Zero** smoke SQL scripts (`CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql`) or `Invoke-SmokeDatabases.ps1` runs were executed.
- **Zero** application migrations were run.
- **Zero** connections were made to `MSSQLLocalDB`, production SQL Server, or `Personnel`.
- **Zero** application source files were modified; **no** PR or merge was created.
