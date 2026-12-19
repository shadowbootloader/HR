# Disposable SQL Database Preparation Package — `TASK-WINDOWS-SMOKE-DB-PREP-001`

## 1. Metadata & Execution Status

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Reference Source Baseline Commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Reference Source Baseline Tree | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| Documentation Branch | `docs/windows-smoke-db-prep-001` |
| Package Commit Before Instance Hardening | `080450c8c744f0bd6d126fa30257e3c9e1504ad1` (parent: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`) |
| Instance Safety Correction | `TASK-WINDOWS-SMOKE-DB-PREP-002`; see [INSTANCE-SAFETY-REVIEW.md](INSTANCE-SAFETY-REVIEW.md) |
| sqlcmd Input Hardening | `TASK-WINDOWS-SMOKE-DB-PREP-003`; see [SQLCMD-INPUT-HARDENING-REPORT.md](SQLCMD-INPUT-HARDENING-REPORT.md) |
| Wrapper Negative & Mock Tests | `TASK-WINDOWS-SMOKE-DB-PREP-004`; see [WRAPPER-NEGATIVE-TEST-REPORT.md](WRAPPER-NEGATIVE-TEST-REPORT.md) |
| Independent Package Audit | `TASK-MARTIN-SMOKE-DB-PACKAGE-AUDIT-001`; see [SMOKE-DB-PACKAGE-AUDIT.md](../windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-AUDIT.md) |
| Package Remediation | `TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001`; see [SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md](../windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md) |
| Corrected Runtime Checklist | [`docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md`](https://github.com/shadowbootloader/HR/blob/1e2f816c8df494fd405e89ac9bd6eda88ab816be/docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md) |
| Schema Completeness | **COMPLETE** (100% reconstructed verbatim from `HR/DB/DbScript.sql` at baseline; zero invented tables or columns) |
| Wrapper Verification Status | **MOCK-TESTED ON WINDOWS POWERSHELL 5.1** (negative input tests and mock `sqlcmd` tests executed; real `sqlcmd` execution remains **NOT EXECUTED**) |
| SQL Execution Status | **NOT EXECUTED** (static inspection and script preparation only; no real `sqlcmd` or SQL was executed, and no SQL Server or LocalDB instance was created, started, stopped, deleted, or connected to) |
| Interactive WPF Runtime Status | **NOT TESTED** (G0, G1, E1–E6, E5R, E8–E10, F1–F18 remain open pending human interactive execution) |

### Deliverables in This Package
1. `docs/windows-smoke-db-prep-001/DISPOSABLE-DB-PREPARATION.md` — this schema audit, dependency analysis, and operator runbook.
2. `docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql` — dedicated SQL script to create and initialize `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` on `(localdb)\HRSmoke`, subject to the instance identity guard in section 6.
3. `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` — verification script that reads database identity, instance identity, schema counts, users, roles, departments, and employee counts. It contains no DDL or DML statement.
4. `docs/windows-smoke-db-prep-001/INSTANCE-SAFETY-REVIEW.md` — review of the instance identity guard and of the safety claims in this package.
5. `docs/windows-smoke-db-prep-001/Invoke-SmokeDatabases.ps1` — PowerShell wrapper that validates the date suffix before starting sqlcmd and always targets `(localdb)\HRSmoke`.
6. `docs/windows-smoke-db-prep-001/SQLCMD-INPUT-HARDENING-REPORT.md` — audit of the sqlcmd variable substitution points and description of the wrapper.
7. `docs/windows-smoke-db-prep-001/WRAPPER-NEGATIVE-TEST-REPORT.md` — Windows PowerShell 5.1 negative input and mock-`sqlcmd` verification report (`TASK-WINDOWS-SMOKE-DB-PREP-004`).
8. `docs/windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-AUDIT.md` — independent read-only package audit (`TASK-MARTIN-SMOKE-DB-PACKAGE-AUDIT-001`).
9. `docs/windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md` — remediation and verification report (`TASK-MARTIN-SMOKE-DB-PACKAGE-REMEDIATION-001`).

---

## 2. Complete Baseline Schema Audit & EF Core Reconciliation

The repository uses a **database-first / SQL-script-managed schema**. No EF Core Migrations exist anywhere in the baseline tree (also noted in `docs/be-003/MIGRATION-ROADMAP.md`).

### 2.1 Canonical Schema Source (`HR/DB/DbScript.sql`)
At commit `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`, `HR/DB/DbScript.sql` (522,718 bytes, UTF-16 LE with BOM, 3,717 lines) defines:

| Object Type | Count | Notes |
|---|---:|---|
| Additional Schemas | 1 | `[world]` |
| Tables (`CREATE TABLE`) | 81 | All 81 tables have inline clustered primary keys |
| Foreign Keys (`FK_*`) | 110 | Enforced with `WITH CHECK` |
| Unique Constraints (`UQ_*`) | 43 | Includes `UQ_AppUser_Username`, `UQ_Department_Title_Parent`, `UQ_EmployeeSupplement_EmployeeId`, `UQ_EmployeeSupplement_PersonnelCode` |
| Unique Nonclustered Indexes (`UX_*` / `UQ_Employee_NationalCode`) | 7 | Includes `UQ_Employee_NationalCode` on `dbo.Employee(NationalCode)` |
| Non-Unique Nonclustered Indexes (`IX_*`) | 6 | `Document` (3), `EmployeeSupplement` (1), `InterviewRecord` (1), `LeaveRecord` (1) |
| Check Constraints (`CK_*`) | 12 | Includes `CK_Assessment_LevelComparisonBasis`, `CK_Employee_Military`, `CK_EmployeeSupplement_Date` |
| Default Constraints (`DF_*`) | 34 | 31 via `ALTER TABLE` + 3 inline on `Assessment` / `AssessmentLevel` |
| Extended Properties (`MS_Description`) | 154 | Non-functional column documentation; omitted from `CREATE-SMOKE-DATABASES.sql` |

### 2.2 Reconciliation with `HR.Core/Data/PersonnelDbContext.cs`
All **76 `DbSet<T>` entities** in `PersonnelDbContext` map cleanly to tables in `HR/DB/DbScript.sql` with **zero missing tables and zero missing columns**:

- **`HR/DB/Alter-AssessmentLevelSemantics.sql` already integrated**: Commit `f1e1464` added `Assessment.LevelComparisonBasis`, `CK_Assessment_LevelComparisonBasis`, `AssessmentLevel.MinInclusive`, and `AssessmentLevel.MaxInclusive` directly into `HR/DB/DbScript.sql`. No separate `ALTER` pass is needed on a fresh database built from `CREATE-SMOKE-DATABASES.sql`.
- **Computed & `hierarchyid` columns**:
  - `Geo.Level` is `AS ([Node].[GetLevel]()) PERSISTED`, matching `HasComputedColumnSql("[Node].[GetLevel]()", stored: true)`.
  - `Geo.Node`, `Employee.{BirthNode, IssueNode, ResidenceNode}`, `Education.EducationLocationNode`, `RelatedPerson.{BirthCity, IssueCity}`, `ForeignTravel.{GeoDestination, GeoOrigin}`, and `ForeignRelative.GeoLocation` use SQL `hierarchyid` (supported by `sqlOptions.UseHierarchyId()` in `PersonnelDbContext`).
- **Explicit column-name mappings**:
  - `Address.AddressText` maps to `dbo.Address.[Address]`.
  - `SacrificeRecord.RelatedPersonId` maps to `dbo.SacrificeRecord.[RelatedPersonID]`.
- **Unmapped legacy column & reference tables retained for verbatim parity**:
  - `dbo.Course.[Certificate]` (`uniqueidentifier NULL`) is present alongside EF-mapped `CertificateFileId`.
  - Five unmapped world-geography tables (`dbo.cities`, `dbo.countries`, `dbo.regions`, `dbo.states`, `dbo.subregions`, 0 rows each) exist in `DbScript.sql`; the application uses `dbo.Geo` and `dbo.GeoType` instead.

### 2.3 Key Relationships & Business Rules Governing Seed Data
1. **Authentication (`AppUser` <-> `UserRole` <-> `Role`)**:
   - `Role` lookup rows: `1 = Admin`, `2 = HR`, `3 = Viewer` (`HR.Core/Services/Auth/AppRoles.cs`).
   - `AuthService.HasUsersAsync()` checks `db.AppUsers.AnyAsync()`; `CreateInitialAdminAsync()` requires 0 rows in `AppUser` (tested by checklist scenario E5 on `HR_SMOKE_EMPTY_<date>`).
2. **Departments & Org Chart Root (`Department`)**:
   - `OrgChartLayout.HeadquartersTitle = "ستاد مرکزی"` (`HR.Core/Services/Org/OrgChartLayout.cs`, `DepartmentService.cs`). Seeding `ستاد مرکزی` as root (`ParentDepartmentId = NULL`) with the four smoke departments as children prevents missing-parent warnings on `DepartmentDetailPage` and ensures the Org Chart tab (F3) renders cleanly.
3. **Employee–Department Link & Active Count (`Employee` <-> `EmployeeSupplement`)**:
   - Employees belong to a department via `EmployeeSupplement.DepartmentId`.
   - Active employee KPIs and counts filter on `!Employee.IsDeleted` (`DepartmentService.cs`, `EmployeeService.cs`).
4. **Constraints & Validation Rules**:
   - `CK_Employee_Military`: For `GenderId = 1` (Male), `MilitaryStatusId` must be `NOT NULL`; when `MilitaryStatusId = 2` (`پایان خدمت`), `ExemptionTypeId` and `ExemptionReasonId` must both be `NULL`.
   - `CK_EmployeeSupplement_Date`: `EndDate IS NULL OR EndDate >= StartDate`.
   - `UQ_Employee_NationalCode`: Every employee requires a unique 10-digit `NationalCode`; all seeded values also pass the Iranian national-code checksum in `HR.Core/Services/NationalCode.cs`.
   - `EmployeeValidator.cs`: Enforces valid email format, `BirthDate >= 1900-01-01`, `IssueDate >= BirthDate`, non-empty `PositionTitle`, non-negative `Salary`, and field length bounds.
   - Paging: `DepartmentDetailPage.StaffPageSize = 8` and `EmployeeListPage.PageSize = 10`, so 60 employees in `SMOKE-PAGING` produce 8 pages in `DepartmentDetailPage` and 6+ pages in `EmployeeListPage`.

---

## 3. Why `HR/DB/DbScript.sql` Cannot Be Used Unchanged

`HR/DB/DbScript.sql` is unsafe and unsuitable for direct execution on disposable smoke databases for five verified reasons:

1. **Hardcodes the operational database name `[Personnel]`**:
   - Line 4: `CREATE DATABASE [Personnel]`
   - Lines 12, 16, 19–85, 3716: `ALTER DATABASE [Personnel] ...` and `EXEC [Personnel].[dbo].[sp_fulltext_database]`
   - Line 87: `USE [Personnel]`
2. **Hardcodes machine-specific physical file paths and large file sizes**:
   - Line 7: `FILENAME = N'D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\Personnel.mdf', SIZE = 729088KB` (~712 MB)
   - Line 9: `FILENAME = N'D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\Personnel_log.ldf', SIZE = 335872KB` (~328 MB)
   - These paths fail on machines without that exact `D:\` SQL Server 2025 directory and on LocalDB instances.
3. **Contains server-level/enterprise database options unsuitable for LocalDB**:
   - `COMPATIBILITY_LEVEL = 160`, `sp_fulltext_database`, `sp_db_vardecimal_storage_format`, and `QUERY_STORE = ON` (lines 12–85).
4. **Embeds operational/sample user and employee records** (11 tables):
   - `AppUser` (1), `UserRole` (1), `Department` (2, including a sample `تست` department with a local logo path), `Employee` (2), `EmployeeSupplement` (1), `EmployeeSelfAssessment` (2), `Document` (3), `PersonFile` (2), `AssessmentAttempt` (2), `AssessmentAnswer` (20), and `AssessmentAssignment` (1).
   - Running these inserts would break `HR_SMOKE_EMPTY_<date>` (which must have strictly 0 users for E5) and pollute `HR_SMOKE_<date>` with extra departments/employees and an unknown-password user.
5. **UTF-16 LE encoding**: `DbScript.sql` is stored as UTF-16 LE with BOM, whereas the disposable package scripts are clean UTF-8 (executed with `sqlcmd -f 65001`).

---

## 4. Investigation of Missing `HR/DB/LastPersonnel.sql` Reference

Git history confirms what happened to `HR/DB/LastPersonnel.sql`:
- **Added**: Commit `e9d4c613d57f5bd5d134520b6c57d70b8e6897a0` ("Add last personnel script").
- **Last updated**: Commit `af78784` ("feat(assessments): assign a test and show it until it is submitted", 350,744 bytes).
- **Deleted**: Commit `cb2b8c8` ("- Delete all old DB scripts and add new Full DB Script") removed `HR/DB/LastPersonnel.sql` (along with 5 older SQL files) and introduced `HR/DB/DbScript.sql`.

**Unresolved stale references still present in baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`** (not modified by this docs-only task):
1. `HR.Tests/SqlServerFixture.cs` (lines 116, 121): `FindScript()` searches for `HR/DB/LastPersonnel.sql` and throws `FileNotFoundException("LastPersonnel.sql پیدا نشد.")` if SQL tests are run.
2. `HR/Pages/LoginWindow.xaml.cs` (line 30): User-facing Persian connection error message still mentions `LastPersonnel.sql`.
3. `HR.Core/Services/Files/DocumentLinkService.cs` (line 202): Missing `DocumentType` exception message still mentions `LastPersonnel.sql`.
4. `README.md` (lines 19, 28, 40): Setup documentation still names `HR/DB/LastPersonnel.sql` as the canonical script.

---

## 5. Deterministic Seed Data & Password Hashing Specification

### 5.1 Reference & Catalog Seed Data (Both Databases)
Both `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` receive the exact reference data from `HR/DB/DbScript.sql`:
- **36 closed lookup, Role, and Geo tables**: `AbroadReason`, `AccountTypeBank`, `AmountUnit`, `Bank`, `CenterType`, `CitizenshipReason`, `CooperationType`, `Denomination`, `DocumentType` (8), `EducationDegree`, `EducationStatus`, `EmploymentEndReason`, `ExemptionReason`, `ExemptionType`, `FileType`, `Gender` (2), `Geo` (274), `GeoType` (3), `HiringResult`, `InsuranceType` (3), `InterestLevel`, `Language`, `MaritalStatus` (2), `MilitaryStatus` (4), `PhoneStatus`, `PhoneType`, `RecordType`, `Religion`, `Role` (3), `SacrificeRelationship`, `SacrificeType`, `SectorType`, `SkillLevel`, `Software`, `TransportType`, `TravelReason`.
- **5 Assessment catalog definition tables** (7 definitions, 0 attempts/answers/assignments): `Assessment`, `AssessmentDimension`, `AssessmentLevel`, `AssessmentOption`, `AssessmentQuestion`.
- **Excluded from both databases**: All 11 operational/sample tables from `DbScript.sql`.

### 5.2 Password Hashing Compatibility (`HR.Core/Services/Auth/PasswordHasher.cs`)
`PasswordHasher.Verify` uses standard .NET `Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, hash.Length)` with:
- Algorithm: **PBKDF2-HMAC-SHA256** (UTF-8 password bytes)
- Salt length: **16 bytes** (`SaltSize = 16`)
- Hash length: **32 bytes** (`HashSize = 32`)
- Iterations: **100,000** (`DefaultIterations = 100_000`)

### 5.3 Test-Only Users (`HR_SMOKE_<date>` Only)
> **WARNING — TEST-ONLY CREDENTIALS:** These passwords are for disposable local smoke databases only. Never reuse them in any operational environment.

| Username | Display Name | Role (`RoleId`) | Test-Only Password | Iterations | Salt (16B) / Hash (32B) |
|---|---|---|---|---:|---|
| `smoke_admin` | `مدیر آزمایشی Smoke` | `Admin` (`1`) | `SmokeAdmin#2026!` | 100,000 | Deterministic PBKDF2-HMAC-SHA256 in `CREATE-SMOKE-DATABASES.sql` |
| `smoke_viewer` | `بیننده آزمایشی Smoke` | `Viewer` (`3`) | `SmokeViewer#2026!` | 100,000 | Deterministic PBKDF2-HMAC-SHA256 in `CREATE-SMOKE-DATABASES.sql` |

`HR_SMOKE_EMPTY_<date>` has **0 rows** in `AppUser` and `UserRole` (Gate G0.5 / scenario E5).

### 5.4 Deterministic Departments & Employees (`HR_SMOKE_<date>` Only)

| DepartmentId | Title | ParentId | Active Employees | Deleted | Employee Labels | PersonnelCode Range | Purpose |
|---:|---|---:|---:|---:|---|---|---|
| 1 | `ستاد مرکزی` | `NULL` | 0 | 0 | — | — | Org chart root (`OrgChartLayout.HeadquartersTitle`) |
| 2 | `SMOKE-A` | 1 | 5 | 0 | `A1`..`A5` | `SMK-A-01`..`SMK-A-05` | F2, F3, F4, F5, F7, F9, F11, F14, F15, F16, F18 |
| 3 | `SMOKE-DELETE` | 1 | 2 | 0 | `D1`, `D2` | `SMK-D-01`..`SMK-D-02` | F6 permanent delete |
| 4 | `SMOKE-EMPTY` | 1 | 0 | 0 | — | — | F17 empty state |
| 5 | `SMOKE-PAGING` | 1 | 60 | 0 | `P01`..`P60` | `SMK-P-01`..`SMK-P-60` | F8 (paging + search, e.g. search `P1` = 11 matches > page size 8), F10, F12 |
| **Total** | | | **67** | **0** | | | |

---

## 6. Human Operator Execution Procedure (`sqlcmd`)

Perform these steps **only on the authorized Windows machine** when ready to execute the manual WPF runtime checklist.

### Step 1 — Verify Prerequisites and Ensure Dedicated LocalDB Instance Exists (One-Time)

**Required Windows prerequisites**:
1. **SQL Server LocalDB engine version `>= 15.0` (SQL Server 2019 `15.x`, SQL Server 2022 `16.x`, or SQL Server 2025 `17.x` LocalDB)**: `CREATE-SMOKE-DATABASES.sql` uses `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF` (introduced in SQL Server 2019 / 15.0), and the fail-closed instance guard aborts if `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) < 15`. See Section 8 (Architecture Addendum — 2026-12-19) for SQL Server 2025 LocalDB `17.x` compatibility details.
2. **Supported `sqlcmd.exe` edition on `PATH`**:
   - **Primary**: Microsoft ODBC Driver 17 `SQLCMD.EXE` (typically `...\Client SDK\ODBC\170\Tools\Binn\SQLCMD.EXE`). When targeting SQL Server 2025 LocalDB (`17.x`), confirm `C:\Windows\System32\msodbcsql17.dll` is version **`17.10` or newer** (official Microsoft SQL Server 2025 support begins at ODBC Driver 17.10).
   - **Supported**: Microsoft ODBC Driver 18 `SQLCMD.EXE` (`...\Client SDK\ODBC\180\Tools\Binn\SQLCMD.EXE`) — `Invoke-SmokeDatabases.ps1` detects ODBC 18 from path/file metadata without executing `sqlcmd` and automatically adds `-C` (TrustServerCertificate for the local LocalDB named-pipe connection).
   - **Unsupported**: Go-based `sqlcmd` (`go-sqlcmd`) — rejected by `Invoke-SmokeDatabases.ps1` with exit code `3` before launch.

```powershell
SqlLocalDB versions
Get-Command sqlcmd.exe -CommandType Application | Select-Object -First 1 -Property Source
SqlLocalDB create HRSmoke
SqlLocalDB start HRSmoke
SqlLocalDB info HRSmoke
```
Confirm that `SqlLocalDB versions` includes a `>= 15.0` runtime (`15.x` SQL Server 2019, `16.x` SQL Server 2022, or `17.x` SQL Server 2025) used by `HRSmoke`, that the reported name is `HRSmoke`, and that the instance state is `Running`. These commands are for the human operator at a later execution time. They were not run while this package was prepared.

### Step 1A — Independently Verify the Connected Instance Before Running Either Script
Do this before running `CREATE-SMOKE-DATABASES.sql` or `VERIFY-SMOKE-DATABASES.sql`.

1. Run `SqlLocalDB info HRSmoke`. Confirm that `Name` is `HRSmoke`, that `State` is `Running`, and record `Instance pipe name`. The pipe name has the form `np:\\.\pipe\LOCALDB#<id>\tsql\query`.
2. Run the following read-only identity query with the same server argument that the package scripts will use:

```powershell
# For ODBC 17 sqlcmd.exe (primary). If using ODBC 18 sqlcmd.exe, add -C after -X.
sqlcmd -S "(localdb)\HRSmoke" -d master -E -b -X -W -Q 'SET NOCOUNT ON; SELECT N''$(SQLCMDSERVER)'' AS SqlcmdServer, @@SERVERNAME AS ServerName, CONVERT(nvarchar(128), SERVERPROPERTY(''InstanceName'')) AS InstanceName, TRY_CONVERT(int, SERVERPROPERTY(''ProductMajorVersion'')) AS ProductMajorVersion, (SELECT mf.physical_name FROM sys.master_files AS mf WHERE mf.database_id = 1 AND mf.file_id = 1 AND mf.type = 0) AS MasterDataFile, (SELECT c.net_transport FROM sys.dm_exec_connections AS c WHERE c.session_id = @@SPID) AS NetTransport, DB_NAME() AS CurrentDatabase;'
```

The query is enclosed in PowerShell single quotes so that PowerShell passes `$(SQLCMDSERVER)` to sqlcmd unchanged. `-X` disables `ED`, `!!`, `SQLCMDINI`, and environment scripting variables, and `-d master` pins the initial database, matching `Invoke-SmokeDatabases.ps1`. Connecting to `(localdb)\HRSmoke` starts that LocalDB instance if it is stopped.

3. Continue only if all of the following are true:
   - `SqlcmdServer` is exactly `(localdb)\HRSmoke`, ignoring letter case.
   - `InstanceName` starts with `LOCALDB#`.
   - `ProductMajorVersion` is `>= 15` (SQL Server 2019 / 15.0 or newer).
   - `MasterDataFile` ends with `\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\master.mdf`.
   - `NetTransport` is `Named pipe`.
   - `CurrentDatabase` is `master` (and not `Personnel`).
   - The value after `LOCALDB#` in `InstanceName` matches the value after `LOCALDB#` in the `Instance pipe name` reported by `SqlLocalDB info HRSmoke`.
4. If any value is missing, different, or cannot be read, stop. Do not run either package script.

`@@SERVERNAME` on LocalDB normally has the form `<computer>\LOCALDB#<id>`. It does not contain the name `HRSmoke`, so it is not sufficient by itself to identify the instance.

### Instance Identity Guard in Both Scripts
`CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql` apply the same fail-closed instance check. The check passes only when all five conditions hold:

| Condition | Required value | What it rejects |
|---|---|---|
| sqlcmd scripting variable `$(SQLCMDSERVER)` | `(localdb)\HRSmoke`, compared without regard to letter case | A different `-S` target, including another LocalDB instance, `(localdb)\.\HRSmoke`, a direct pipe name, an ordinary SQL Server instance, or a remote server name. An unsubstituted variable is also rejected. |
| `SERVERPROPERTY('InstanceName')` | Starts with `LOCALDB#` followed by a hexadecimal character | Ordinary SQL Server instances, including the default instance, whose instance name is `NULL`, and named instances whose names do not have this form. |
| Data file of `master` in `sys.master_files` | Ends with `\AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\master.mdf` | Other LocalDB instances, such as `MSSQLLocalDB`, and servers whose system files are stored elsewhere. |
| `net_transport` of the current session in `sys.dm_exec_connections` | `Named pipe` | Connections that use TCP or shared memory, including remote TCP connections. |
| `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion'))` | `>= 15` (SQL Server 2019 / 15.0 or newer) | Unsupported older LocalDB engines (SQL Server 2016/2017, 13.x/14.x) that reject `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF`, and unreadable version metadata. |

If any condition fails, if a value is `NULL`, or if reading the metadata raises an error, the guard reports `ABORTED: Instance identity check failed` with severity 16 and runs `SET NOEXEC ON`. Later statements in the session are then compiled but not executed. Both scripts also begin with `:on error exit`, so sqlcmd stops when an error occurs, including an error that prevents the guard batch from compiling.

The check is repeated at these points:
- `CREATE-SMOKE-DATABASES.sql`: at the start, immediately before `CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)]`, immediately before the smoke seed data, and immediately before `CREATE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]`.
- `VERIFY-SMOKE-DATABASES.sql`: at the start, immediately before `USE [HR_SMOKE_$(SMOKE_DATE)]`, and immediately before `USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]`.

Limits of the guard:
- The guard runs after sqlcmd has opened its connection. It cannot stop the client from connecting to another server. It prevents the remaining statements of the script from executing on that connection.
- The guard identifies the instance from its LocalDB system-file location and its LocalDB instance-name form. It does not protect against a deliberately impersonated server, meaning a server that is deliberately arranged to report metadata matching these values.
- The first condition compares `$(SQLCMDSERVER)`, which sqlcmd substitutes as text. The wrapper fixes the server argument to `(localdb)\HRSmoke`, so the value substituted there is fixed when the wrapper is used.
- The scripts have not been executed, so the guard has been checked only by static review.

### Step 2 — Run the Creation Script Through the PowerShell Wrapper
Use `Invoke-SmokeDatabases.ps1`. Do not run the SQL scripts directly with sqlcmd and an arbitrary `SMOKE_DATE` value. sqlcmd replaces every `$(SMOKE_DATE)` with the supplied text before SQL Server parses the script. A value that contains a quote, a closing bracket, a comment delimiter, or a line break can therefore change the SQL text before the T-SQL date check in the script is evaluated. The audit is in [SQLCMD-INPUT-HARDENING-REPORT.md](SQLCMD-INPUT-HARDENING-REPORT.md).

Run the commands from the repository root:

```powershell
$SmokeDate = Get-Date -Format 'yyyyMMdd'

# Create HR_SMOKE_<date> and HR_SMOKE_EMPTY_<date>
powershell -NoProfile -ExecutionPolicy Bypass -File ".\docs\windows-smoke-db-prep-001\Invoke-SmokeDatabases.ps1" -SmokeDate $SmokeDate -Action Create
$CreateExitCode = $LASTEXITCODE
$CreateExitCode
```

The wrapper behaves as follows:
- If `-SmokeDate` is omitted, it uses today's local date in the form `yyyyMMdd`.
- If `-SmokeDate` is supplied, it must contain exactly eight ASCII digits and must be a valid calendar date. Any other value, including an empty value, is rejected with exit code 2, and sqlcmd is not started.
- It accepts only `-SmokeDate` and `-Action`. `-Action` can be `Create`, `Verify`, or `Both`. It has no parameter for a server, an instance, a database, or a script file. Other arguments are rejected before sqlcmd starts.
- It always starts sqlcmd with `-S "(localdb)\HRSmoke"` and `-d master`.
- It inspects the resolved `sqlcmd.exe` path and file `VersionInfo` metadata without executing `sqlcmd`: ODBC 17 (primary) uses the standard flags; ODBC 18 automatically adds `-C` (TrustServerCertificate for local LocalDB); Go-based `sqlcmd` (`go-sqlcmd`) is rejected with exit code 3.
- It passes `-E`, `-f 65001`, `-b`, and `-X` (plus `-C` for ODBC 18). `-X` disables the sqlcmd commands `ED` and `!!`, the startup script named by `SQLCMDINI`, and scripting variables supplied through environment variables.
- During native `sqlcmd.exe` invocation, it temporarily sets `$ErrorActionPreference = 'Continue'` (restored in `finally`) so stderr output under `2>&1` redirection in Windows PowerShell 5.1 preserves `$LASTEXITCODE` instead of masking it as exit code 3.
- It runs only `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql` from its own folder.

Exit codes of the wrapper:

| Exit code | Meaning |
|---:|---|
| 0 | Every requested sqlcmd run ended with exit code 0. |
| 2 | The wrapper rejected the input. sqlcmd was not started. |
| 3 | `sqlcmd.exe` or a required script file was not found, an unsupported Go `sqlcmd` binary was detected, or sqlcmd could not be started. |
| Any other nonzero value | The exit code returned by sqlcmd, passed through unchanged. |

PowerShell rejects an unknown parameter name, such as `-Server`, and an `-Action` value outside `Create`, `Verify`, and `Both` before the wrapper body runs. That rejection also ends with a nonzero exit code, and sqlcmd is not started.

Continue to verification only if `$CreateExitCode` is 0.

Neither SQL script contains a `DROP DATABASE` statement or a `USE [Personnel]` statement. If the current database at the start is `Personnel`, each script reports an error and sets `SET NOEXEC ON`. Creation stops if either target database already exists. The database-name checks identify the current database only. The instance identity guard above is the check inside the scripts that restricts execution to `(localdb)\HRSmoke`.

### Step 3 — Run the Verification Script Through the PowerShell Wrapper
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ".\docs\windows-smoke-db-prep-001\Invoke-SmokeDatabases.ps1" -SmokeDate $SmokeDate -Action Verify
$VerifyExitCode = $LASTEXITCODE
$VerifyExitCode
```
Use the same `$SmokeDate` value that was used for creation. Treat the verification as successful only if `$VerifyExitCode` is 0 and the output matches the expected values below.
Verify from the output:
- Primary DB identity: `CurrentDatabase = HR_SMOKE_<YYYYMMDD>`, `DatabaseNameIsNotPersonnel = OK`. This column checks only that the current database name is not `Personnel`.
- Instance identity in both identity sections: `SqlcmdServer_ExpectedLocalDbHRSmoke = (localdb)\HRSmoke`, `InstanceName_ExpectedLocalDbHash` starts with `LOCALDB#`, `ProductMajorVersion_ExpectedGte15 >= 15`, `MasterDataFile` ends with `\Instances\HRSmoke\master.mdf`, and `NetTransport_ExpectedNamedPipe = Named pipe`.
- Schema counts: `TableCount = 81`, `ForeignKeyCount = 110`, `CheckConstraintCount = 12`, `UniqueConstraintCount = 43`, `NonConstraintIndexCount = 13`.
- Users: `TotalUsers = 2` (`smoke_admin` = `Admin`, `smoke_viewer` = `Viewer`, `Iterations = 100000`, `SaltBytes = 16`, `HashBytes = 32`).
- Employees: `SMOKE-A = 5`, `SMOKE-DELETE = 2`, `SMOKE-EMPTY = 0`, `SMOKE-PAGING = 60`, `TotalActive = 67`, `TotalDeleted = 0`.
- Empty DB identity: `CurrentDatabase = HR_SMOKE_EMPTY_<YYYYMMDD>`, `DatabaseNameIsNotPersonnel = OK`, `TableCount = 81`, `RoleCount = 3`, `AppUserCount = 0`, `EmployeeCount = 0`, `DepartmentCount = 0`.

### Step 4 — Bind Application Connection Environment Variable (Checklist G0.2 / E5 / E5R / G1)
```powershell
# Primary smoke database (G0.2, E1-E4, E5R, E6, E8-E10, G1, F1-F18):
$env:PERSONNEL_CONNECTION = "Server=(localdb)\HRSmoke;Database=HR_SMOKE_$SmokeDate;Integrated Security=True;TrustServerCertificate=True"
echo $env:PERSONNEL_CONNECTION

# Empty-user smoke database (E5 ONLY — always close HR.exe and restore via E5R afterward):
$env:PERSONNEL_CONNECTION = "Server=(localdb)\HRSmoke;Database=HR_SMOKE_EMPTY_$SmokeDate;Integrated Security=True;TrustServerCertificate=True"
```
Ensure `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` are **not** set.

### Step 5 — Post-Validation Disposal (Operator-Initiated Only)
After saving all screenshots, logs, and checklist results, the operator may manually remove the disposable LocalDB instance (`SqlLocalDB stop HRSmoke` and `SqlLocalDB delete HRSmoke`) or drop the two `HR_SMOKE_*_<YYYYMMDD>` databases. Before dropping a database, repeat the instance check in Step 1A, confirm that the connection is to `(localdb)\HRSmoke`, and confirm that the database name is exactly `HR_SMOKE_<YYYYMMDD>` or `HR_SMOKE_EMPTY_<YYYYMMDD>`. Checking only that `DB_NAME()` is not `Personnel` does not identify the instance or the database to be dropped.

---

## 7. Unresolved Dependencies & Known Limitations

1. **No blocking schema dependencies**: The full schema and seed requirements are completely reconstructed from the exact integrated baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
2. **Stale `LastPersonnel.sql` references (non-blocking for manual WPF runtime)**: `HR.Tests/SqlServerFixture.cs`, `HR/Pages/LoginWindow.xaml.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`, and `README.md` still reference the deleted `HR/DB/LastPersonnel.sql`. Fixing those requires a separate source-change task.
3. **Static preparation only**: `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql`, including the instance identity guard, were statically audited only and have **not** been executed against SQL Server / LocalDB.
4. **Interactive WPF runtime still NOT TESTED (B-01)**: Manual execution of G0, G1, E1–E6, E5R, E8–E10, and F1–F18 requires a human operator at the interactive Windows desktop session.
5. **Instance guard limits**: The guard acts only after the connection is open, and it relies on LocalDB metadata and the LocalDB system-file location. It does not protect against a deliberately impersonated server. See section 6 and [INSTANCE-SAFETY-REVIEW.md](INSTANCE-SAFETY-REVIEW.md).
6. **Direct sqlcmd bypass, file integrity, and line endings (D-2)**: The T-SQL date check cannot stop a `SMOKE_DATE` value that changes the script text during direct `sqlcmd` substitution. The recommended procedure is `Invoke-SmokeDatabases.ps1`, which has been verified on Windows PowerShell 5.1 with negative and mock-`sqlcmd` tests only (real `sqlcmd`, SQL Server, and LocalDB execution remain **NOT EXECUTED**). The wrapper does not verify SHA-256 hashes of the `.sql` files before running them, and package files use LF-only UTF-8 (no BOM, compatible with `sqlcmd -f 65001`). See [SQLCMD-INPUT-HARDENING-REPORT.md](SQLCMD-INPUT-HARDENING-REPORT.md), [WRAPPER-NEGATIVE-TEST-REPORT.md](WRAPPER-NEGATIVE-TEST-REPORT.md), and [SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md](../windows-smoke-db-package-audit-001/SMOKE-DB-PACKAGE-REMEDIATION-REPORT.md).

---

## 8. Architecture Addendum — LocalDB `17.x` (SQL Server 2025) Version Decision (2026-12-19)

- **Date**: `2026-12-19`
- **Reference review**: [LOCALDB-17-COMPATIBILITY-REVIEW.md](../windows-smoke-db-live-execution-001/LOCALDB-17-COMPATIBILITY-REVIEW.md)
- **Trigger**: During `TASK-MARTIN-SMOKE-DB-FIRST-LIVE-EXECUTION-001` on `DESKTOP-C119185`, precondition checking stopped cleanly (`STOP AND REVIEW`) because only **Microsoft SQL Server 2025 LocalDB (`17.0.4025.3`)** was installed, whereas Final Safety Audit Condition `C-3` (`866540c2514a9305a464db67c88d4b37658f301a`) and Step 1 of this runbook explicitly named only `15.x`/`16.x`.

### Why the Discrepancy Occurred
- Remediation item `I-1` (`f01ce8b64d716a06324d40f2cdcbc87271af656a`) intentionally implemented `TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) >= 15` in all seven fail-closed SQL guards because the minimum required engine feature is `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF` (SQL Server 2019 / `15.0`).
- The runbook and Condition `C-3` prose listed `15.x` and `16.x` as concrete examples of `>= 15.0`, inadvertently excluding SQL Server 2025 (`17.x`).

### Compatibility Decision
- **SQL Server 2025 LocalDB (`17.x`) is technically compatible** with `CREATE-SMOKE-DATABASES.sql`, `VERIFY-SMOKE-DATABASES.sql`, and `Invoke-SmokeDatabases.ps1` without modifying any SQL script or wrapper code:
  - All 81 tables, 10 `hierarchyid` columns, persisted `[Level]` computed column, 13 non-constraint indexes (including 5 filtered indexes and `OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF`), 110 FKs, 43 UQs, 12 CHECKs, 34 DEFAULTs, and all 7 system catalog views/DMVs are supported on SQL Server 2025.
  - None of the documented SQL Server 2025 Database Engine breaking changes (linked servers, replication, remote log shipping monitoring, legacy Full-Text Search v1 indexes) apply to this package.
  - New databases on LocalDB `17.x` default to compatibility level `170`, which introduces no DDL or catalog-count differences for `VERIFY-SMOKE-DATABASES.sql`.
- **ODBC 17 `sqlcmd.exe` requirement on `17.x`**: Microsoft's official ODBC Driver compatibility matrix lists SQL Server 2025 support starting at **ODBC Driver `17.10`** (`17.10`–`17.12`) and across all **ODBC Driver `18.x`** releases. When running against LocalDB `17.x` with ODBC 17 `sqlcmd.exe`, operators must verify `C:\Windows\System32\msodbcsql17.dll` is `>= 17.10` (or use ODBC 18 `sqlcmd.exe`, for which `Invoke-SmokeDatabases.ps1` automatically appends `-C`).

### Proposed Replacement for Final Safety Audit Condition `C-3` (Pending Architect Sign-Off)
> **C-3 (Revised 2026-12-19)**: Step 1 and Step 1A of the runbook are completed on an authorized Windows host:
> 1. `SqlLocalDB versions` shows an installed LocalDB runtime with major version **`>= 15`** (`15.x` SQL Server 2019, `16.x` SQL Server 2022, or `17.x` SQL Server 2025), and `(localdb)\HRSmoke` has been created and started under that runtime (`SqlLocalDB info HRSmoke` reports `Name: HRSmoke` and `State: Running`).
> 2. When `(localdb)\HRSmoke` runs on SQL Server 2025 LocalDB (`17.x`) and `sqlcmd.exe` is Microsoft ODBC 17, confirm `C:\Windows\System32\msodbcsql17.dll` is version **`17.10` or newer** (or use Microsoft ODBC 18 `sqlcmd.exe`).
> 3. Step 1A read-only identity verification succeeds against `(localdb)\HRSmoke` (confirming `ProductMajorVersion >= 15`, `InstanceName` matching `SqlLocalDB info HRSmoke` pipe ID, `master.mdf` under `...\Instances\HRSmoke\`, `NetTransport = Named pipe`, `CurrentDatabase = master`, and `DB_ID(N'Personnel') IS NULL`).
