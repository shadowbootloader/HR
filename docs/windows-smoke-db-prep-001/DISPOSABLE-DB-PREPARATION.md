# Disposable SQL Database Preparation Package — `TASK-WINDOWS-SMOKE-DB-PREP-001`

## 1. Metadata & Execution Status

| Field | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Reference Source Baseline Commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Reference Source Baseline Tree | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| Documentation Branch | `docs/windows-smoke-db-prep-001` (parent: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`) |
| Corrected Runtime Checklist | [`docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md`](https://github.com/shadowbootloader/HR/blob/1e2f816c8df494fd405e89ac9bd6eda88ab816be/docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md) |
| Schema Completeness | **COMPLETE** (100% reconstructed verbatim from `HR/DB/DbScript.sql` at baseline; zero invented tables or columns) |
| SQL Execution Status | **NOT EXECUTED** (static inspection and script preparation only; no SQL Server or LocalDB instance was created, started, or connected to) |
| Interactive WPF Runtime Status | **NOT TESTED** (G0, G1, E1–E6, E5R, E8–E10, F1–F18 remain open pending human interactive execution) |

### Deliverables in This Package
1. `docs/windows-smoke-db-prep-001/DISPOSABLE-DB-PREPARATION.md` — this schema audit, dependency analysis, and operator runbook.
2. `docs/windows-smoke-db-prep-001/CREATE-SMOKE-DATABASES.sql` — safe, self-contained SQL script to create and initialize `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>`.
3. `docs/windows-smoke-db-prep-001/VERIFY-SMOKE-DATABASES.sql` — strictly read-only verification script for database identity, schema counts, users, roles, departments, and employee counts.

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

### Step 1 — Ensure Dedicated LocalDB Instance Exists (One-Time)
```powershell
SqlLocalDB create HRSmoke
SqlLocalDB start HRSmoke
SqlLocalDB info HRSmoke
```
Confirm the instance state is `Running`.

### Step 2 — Choose Today's 8-Digit Date Suffix & Run Creation Script
Both SQL scripts require `-v SMOKE_DATE=YYYYMMDD` (an 8-digit date). If omitted or invalid, the top-of-script guard aborts immediately with `RAISERROR` + `SET NOEXEC ON`. Neither script contains any `DROP DATABASE` or `USE [Personnel]` statement, and creation aborts if either target database already exists.

```powershell
$SmokeDate = Get-Date -Format 'yyyyMMdd'

sqlcmd -S "(localdb)\HRSmoke" -E -f 65001 -b -v SMOKE_DATE=$SmokeDate -i "docs\windows-smoke-db-prep-001\CREATE-SMOKE-DATABASES.sql"
```
- `-E`: Windows Integrated Authentication.
- `-f 65001`: UTF-8 codepage (required so Persian `N'...'` literals are preserved).
- `-b`: Abort immediately with non-zero exit code on any SQL error.

### Step 3 — Run Read-Only Verification Script
```powershell
sqlcmd -S "(localdb)\HRSmoke" -E -f 65001 -b -v SMOKE_DATE=$SmokeDate -i "docs\windows-smoke-db-prep-001\VERIFY-SMOKE-DATABASES.sql"
```
Verify from the output:
- Primary DB identity: `CurrentDatabase = HR_SMOKE_<YYYYMMDD>`, `NonOperationalGuard = OK`.
- Schema counts: `TableCount = 81`, `ForeignKeyCount = 110`, `CheckConstraintCount = 12`, `UniqueConstraintCount = 43`, `NonConstraintIndexCount = 13`.
- Users: `TotalUsers = 2` (`smoke_admin` = `Admin`, `smoke_viewer` = `Viewer`, `Iterations = 100000`, `SaltBytes = 16`, `HashBytes = 32`).
- Employees: `SMOKE-A = 5`, `SMOKE-DELETE = 2`, `SMOKE-EMPTY = 0`, `SMOKE-PAGING = 60`, `TotalActive = 67`, `TotalDeleted = 0`.
- Empty DB identity: `CurrentDatabase = HR_SMOKE_EMPTY_<YYYYMMDD>`, `TableCount = 81`, `RoleCount = 3`, `AppUserCount = 0`, `EmployeeCount = 0`, `DepartmentCount = 0`.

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
After saving all screenshots, logs, and checklist results, the operator may manually remove the disposable LocalDB instance (`SqlLocalDB stop HRSmoke` and `SqlLocalDB delete HRSmoke`) or drop the two `HR_SMOKE_*_<YYYYMMDD>` databases after verifying `DB_NAME()` is not `Personnel`.

---

## 7. Unresolved Dependencies & Known Limitations

1. **No blocking schema dependencies**: The full schema and seed requirements are completely reconstructed from the exact integrated baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
2. **Stale `LastPersonnel.sql` references (non-blocking for manual WPF runtime)**: `HR.Tests/SqlServerFixture.cs`, `HR/Pages/LoginWindow.xaml.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`, and `README.md` still reference the deleted `HR/DB/LastPersonnel.sql`. Fixing those requires a separate source-change task.
3. **Static preparation only**: `CREATE-SMOKE-DATABASES.sql` and `VERIFY-SMOKE-DATABASES.sql` were statically audited only and have **not** been executed against SQL Server / LocalDB.
4. **Interactive WPF runtime still NOT TESTED (B-01)**: Manual execution of G0, G1, E1–E6, E5R, E8–E10, and F1–F18 requires a human operator at the interactive Windows desktop session.
