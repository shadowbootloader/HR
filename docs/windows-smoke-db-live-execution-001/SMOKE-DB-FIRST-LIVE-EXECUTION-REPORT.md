# Smoke DB First Live Execution Report (`TASK-MARTIN-SMOKE-DB-FIRST-LIVE-EXECUTION-001`)

## 1. Status & Executive Summary

| Field | Value |
| --- | --- |
| Task ID | `TASK-MARTIN-SMOKE-DB-FIRST-LIVE-EXECUTION-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `docs/windows-smoke-db-prep-001` |
| Exact Package Commit | `f01ce8b64d716a06324d40f2cdcbc87271af656a` |
| Safety Audit Commit / Pre-Execution `HEAD` | `866540c2514a9305a464db67c88d4b37658f301a` |
| Windows Machine | `DESKTOP-C119185` — Microsoft Windows 11 Enterprise `10.0.26300` (Build `26300`), Windows PowerShell `5.1.26100.10248` |
| Installed LocalDB Version | `Microsoft SQL Server 2025 (17.0.4025.3)` (`17.x` ONLY — no `15.x` or `16.x` installed) |
| `sqlcmd.exe` Path / Edition / Version | `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE` — Microsoft ODBC 17 (`FileVersion: 2019.0150.1300.359`, `ProductVersion: 15.0.1300.359`) |
| Execution Outcome | **STOP AND REVIEW — BLOCKED AT MANDATORY PRECONDITION 3 (NO LIVE EXECUTION PERFORMED)** |
| `CREATE` Exit Code | **NOT EXECUTED** |
| `VERIFY` Exit Code | **NOT EXECUTED** |
| Disposable Databases Created | **NONE** (`HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` were not created) |
| `Personnel` Database Status | **NOT REACHABLE / NEVER ACCESSED** (`(localdb)\HRSmoke` does not exist; no other instance was connected to) |

> **Important honesty note**: Zero live SQL statements and zero real `sqlcmd.exe` invocations were executed in this run. Prior mock `sqlcmd` tests are **not** counted or reported as live SQL tests.

---

## 2. Mandatory Preconditions Check

Authorization for `TASK-MARTIN-SMOKE-DB-FIRST-LIVE-EXECUTION-001` required all four conditions from `FINAL-SAFETY-AUDIT.md` (`866540c2514a9305a464db67c88d4b37658f301a`) to be satisfied **before** invoking `Invoke-SmokeDatabases.ps1`:

| # | Precondition | Status | Observed Evidence on `DESKTOP-C119185` |
| --- | --- | --- | --- |
| **1** | `sqlcmd.exe` resolves to Microsoft ODBC 17 or ODBC 18 (verified via path and `FileVersionInfo` metadata without executing `sqlcmd`). | **PASS** | `Source`: `C:\Program Files\Microsoft SQL Server\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE`<br>`ProductName`: `Microsoft SQL Server`<br>`FileDescription`: `T-SQL execution command line utility`<br>`FileVersion`: `2019.0150.1300.359 ((SQLServer).190216-0730)`<br>`ProductVersion`: `15.0.1300.359`<br>`CompanyName`: `Microsoft Corporation`<br>`OriginalFilename`: `SQLCMD.exe` |
| **2** | Clean Git checkout and recorded exact `HEAD` matching package commit `f01ce8b64d716a06324d40f2cdcbc87271af656a`. | **PASS** | Branch `docs/windows-smoke-db-prep-001`, clean working tree (`git status --short` empty), `HEAD = 866540c2514a9305a464db67c88d4b37658f301a`. `git diff f01ce8b64d716a06324d40f2cdcbc87271af656a..866540c2514a9305a464db67c88d4b37658f301a -- docs/windows-smoke-db-prep-001/` is empty (package files are byte-identical to `f01ce8b6`). |
| **3** | `(localdb)\HRSmoke` is running **and** its SQL Server version is `15.x` or `16.x`. | **FAIL (BLOCKER)** | **Two independent failures:**<br>1. `SqlLocalDB.exe` (`C:\Program Files\Microsoft SQL Server\170\Tools\Binn\SqlLocalDB.exe`) `versions` reports **only** `Microsoft SQL Server 2025 (17.0.4025.3)` (major version **`17.x`**). `C:\Program Files\Microsoft SQL Server` contains only `170`, `80`, `90`, and `Client SDK` — neither SQL Server 2019 (`15.x`) nor SQL Server 2022 (`16.x`) LocalDB is installed.<br>2. `SqlLocalDB info` lists only `MSSQLLocalDB`. `SqlLocalDB info HRSmoke` fails with: `LocalDB instance "HRSmoke" doesn't exist!`. Directory `C:\Users\MasterDeveloper\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke` does not exist. |
| **4** | Confirm `Personnel` does not exist on `(localdb)\HRSmoke`. | **BLOCKED (NOT REACHABLE)** | `(localdb)\HRSmoke` does not exist and is not running. In accordance with task restrictions, `MSSQLLocalDB` was not queried or touched, and `HRSmoke` was not created without architect approval. |

---

## 3. Exact Raw Evidence Captured (Read-Only Discovery)

- **Host**:
  - `ComputerName: DESKTOP-C119185`
  - `OS: Microsoft Windows 11 Enterprise 10.0.26300 (Build 26300)`
  - `PowerShell: 5.1.26100.10248`
  - `LocalDate: 2026-12-19 02:45:37 -08:00`
- **`SqlLocalDB versions`**:
  ```text
  Microsoft SQL Server 2025 (17.0.4025.3)
  ```
- **`SqlLocalDB info`**:
  ```text
  MSSQLLocalDB
  ```
- **`SqlLocalDB info HRSmoke`**:
  ```text
  Printing of LocalDB instance "HRSmoke" information failed because of the following error:
  LocalDB instance "HRSmoke" doesn't exist!
  ```
- **`C:\Program Files\Microsoft SQL Server` subdirectories**:
  `170`, `80`, `90`, `Client SDK` (no `150` or `160`).

---

## 4. Execution & Schema Verification Results

- **`Invoke-SmokeDatabases.ps1`**: **NOT EXECUTED** (stopped immediately upon Precondition 3 failure).
- **`CREATE` exit code**: **NOT EXECUTED**.
- **`VERIFY` exit code**: **NOT EXECUTED**.
- **Schema verification results**: **NOT EXECUTED** (no disposable databases exist to verify).
- **State of disposable databases**: Neither `HR_SMOKE_<date>` nor `HR_SMOKE_EMPTY_<date>` was created; no database was created, modified, or deleted on any instance.

---

## 5. Compliance With Absolute Restrictions

- Never connected to a production or shared SQL Server (zero SQL connections made).
- Never accessed or created `Personnel`.
- Never ran application migrations, `HR.Tests` SQL fixture suites, or enabled Recovery `FeatureEnabled`.
- Never ran real `sqlcmd` directly or via wrapper.
- Never created, started, modified, or deleted any LocalDB instance or database.
- Zero application source changes; no PR or merge created.

---

## 6. Required Architect Decisions Before Retry

To unblock a separately authorized live execution on `DESKTOP-C119185`, architect approval is required on two items:

1. **LocalDB engine version (`17.x` vs `15.x`/`16.x`)**: Either (a) explicitly expand Condition C-3 / authorization to permit **Microsoft SQL Server 2025 LocalDB (`17.0.4025.3`, major version `17`)** — noting that all 7 SQL identity guards check `ProductMajorVersion >= 15`, which accepts `17` — **or** (b) install SQL Server 2019 (`15.x`) / 2022 (`16.x`) LocalDB on `DESKTOP-C119185`.
2. **Creating and starting `(localdb)\HRSmoke`**: Either (a) explicitly authorize creating and starting `(localdb)\HRSmoke` (`SqlLocalDB create HRSmoke` and `SqlLocalDB start HRSmoke`) as part of the next task, **or** (b) have the operator create and start `(localdb)\HRSmoke` beforehand.
