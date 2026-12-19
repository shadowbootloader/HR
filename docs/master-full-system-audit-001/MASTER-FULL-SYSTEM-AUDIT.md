# MASTER-FULL-SYSTEM-AUDIT-001

Independent Principal Architecture and Product Readiness Assessment

| Field | Value |
|---|---|
| Task | TASK-MASTER-FULL-SYSTEM-AUDIT-001 |
| Repository | shadowbootloader/HR |
| Baseline commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Baseline tree | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| Audit branch | `audit/master-full-system-001` |
| Method | Read-only inspection of source at the baseline commit |
| SQL / migrations executed | No |
| Application source modified | No |
| Windows runtime executed | No (this environment is Linux; WPF runtime is **NOT VERIFIED**) |
| Live SQL Server inspected | No |

This audit does **not** treat prior reports, task completion claims, or architecture documents as proof. Findings below are grounded in the baseline source. Unpublished work on DI finalization, Windows validation, DI lifetime tests, and Recovery R2.1 is out of scope.

---

## 1. Finding register (canonical)

Counts used by all four reports:

| Class | Count |
|---|---|
| BLOCKER | 10 |
| IMPORTANT | 32 |
| DEFERRED | 9 |
| **Total confirmed findings** | **51** |
| UNCONFIRMED | 4 |

Severity: `BLOCKER` = serious security, data-integrity, or core-workflow failure. `IMPORTANT` = significant functional or architectural defect. `DEFERRED` = not a current release blocker.

### BLOCKER

| ID | Title |
|---|---|
| MFSA-001 | SQL test fixture and operator docs require missing `LastPersonnel.sql` |
| MFSA-002 | `DbScript.sql` is a machine-specific dump with seeded admin hash and sample PII |
| MFSA-003 | Employee read APIs have no authorization; Viewer can load full PII |
| MFSA-004 | `AssessmentService.SaveAttemptAsync` has no `AccessGuard` |
| MFSA-005 | Leave UI entry is commented out; leave workflow is unreachable |
| MFSA-006 | Leave overlap is checked only against leave covering today |
| MFSA-007 | Unauthenticated writes: headquarters ensure and assessment seed-on-read |
| MFSA-008 | Last active admin can be demoted through `AssignRolesAsync` |
| MFSA-009 | Hard delete / SQL CASCADE destroys assessment, leave, and interview history |
| MFSA-010 | Employee save and interview persist are separate commits |

### IMPORTANT

| ID | Title |
|---|---|
| MFSA-011 | Composition root registers only `IDbContextFactory`; services are constructed ad hoc |
| MFSA-012 | UI still constructs parameterless services that open their own `PersonnelDbContext` |
| MFSA-013 | No employee change history or audit trail |
| MFSA-014 | `GetByIdAsync` returns soft-deleted employees |
| MFSA-015 | UI national-code pre-check ignores soft-deleted owners |
| MFSA-016 | Service validation does not require `FatherName` |
| MFSA-017 | Employee update deletes and reinserts child rows with new identities |
| MFSA-018 | Document files are promoted before the employee transaction commits |
| MFSA-019 | Login distinguishes inactive accounts from bad credentials |
| MFSA-020 | Session is process-static, never revalidated, and has no timeout |
| MFSA-021 | User administration never links `AppUser.EmployeeId` |
| MFSA-022 | Department manager / deputy / cashier IDs are not validated |
| MFSA-023 | Assessment definitions are mutated on read; no definition versioning |
| MFSA-024 | Two scoring engines exist (Core scorer and WPF engine) |
| MFSA-025 | Assessment submit handler has no try/catch |
| MFSA-026 | `InterviewService.ReplaceAsync` deletes and reinserts interview rows |
| MFSA-027 | Leave has no request/approval workflow |
| MFSA-028 | Soft-deleted employees can retain covering leave |
| MFSA-029 | No optimistic concurrency tokens |
| MFSA-030 | SQL unique index on `BankAccount.CardNumber` is absent from the EF model |
| MFSA-031 | Schema is a dump plus a review-only ALTER script; no EF migrations |
| MFSA-032 | Department detail shows hardcoded zero spend and leadership scores |
| MFSA-033 | SQL fixture drops database `Personnel` on the target server |
| MFSA-034 | No structured application logging |
| MFSA-035 | Unhandled exceptions surface raw `Exception.Message` |
| MFSA-036 | `FileStorageService.FullPath` returns rooted paths without a root check |
| MFSA-037 | `CreateInitialAdminAsync` is racy if two first-run clients start together |
| MFSA-038 | Gender and military rules are hardcoded to lookup IDs 1 and 2 |
| MFSA-039 | Viewer can open and submit assessments for any employee |
| MFSA-040 | `AssessmentEditorPage` has no load-time role gate |
| MFSA-041 | `GetByIdAsync` loads a very large include graph |
| MFSA-042 | Employee create is allowed without a supplement at the service boundary |

### DEFERRED

| ID | Title |
|---|---|
| MFSA-043 | Attendance module is absent |
| MFSA-044 | Candidate / ATS recruitment pipeline is absent |
| MFSA-045 | Position catalog is a hardcoded string list plus free text |
| MFSA-046 | Password policy is minimum length only |
| MFSA-047 | Navigation items Recommended / Career / Reports / Settings are unimplemented |
| MFSA-048 | No automated WPF UI tests |
| MFSA-049 | `LookupCache` is process-wide static state |
| MFSA-050 | Default connection uses local `Trusted_Connection` |
| MFSA-051 | No CI workflow in the repository |

### UNCONFIRMED (4)

| ID | Title |
|---|---|
| MFSA-U01 | Whether the seeded `admin` password is a known default |
| MFSA-U02 | Windows WPF runtime behavior of the baseline UI |
| MFSA-U03 | Live SQL Server schema versus EF model after applying `DbScript.sql` |
| MFSA-U04 | Whether production `PersonFile.FileAddress` values can be rooted paths |

---

## 2. What is genuinely implemented

The baseline is a Windows WPF desktop HR application (`HR`, net10.0-windows) over `HR.Core` (EF Core 10 + SQL Server + hierarchyid) with xUnit tests in `HR.Tests`.

Implemented, with source evidence:

- Login, PBKDF2-SHA256 password hashing, lockout after five failures, first-run admin bootstrap when `AppUser` is empty.
- Roles Admin / HR / Viewer. Write methods on employees, departments, leave, interviews, assessment create/assign, and user administration call `AccessGuard`.
- Employee create, edit, list, search, overview, soft delete, restore, hard delete.
- Multi-section employee file: identity, education, bank, family, languages, skills, documents, criminal/background, foreign travel, recruitment history rows, self-assessment sliders.
- Department CRUD, parent cycle check, headquarters root, org chart.
- Assessment catalogs, assignment, attempt save with server-side rescoring, history.
- Interview records attached to employees, with transcript/audio files.
- Leave register/end service and dashboard “on leave” counts.
- File staging/promote under a configurable root.
- Lookup cache and geo country/province/city reads.

These capabilities are real. They are not production-ready as a whole.

---

## 3. Domain A — Application architecture

**Structure.** Three projects: `HR` (WPF), `HR.Core` (entities, `PersonnelDbContext`, services), `HR.Tests`. There is no separate Domain vs Application vs Infrastructure split. `HR.Core` mixes persistence and application services. `HR` contains mapping, scoring, and UI.

**Dependency direction.** `HR` → `HR.Core`. `HR.Tests` → `HR.Core` and compiles `HR/Composition/AppComposition.cs` as a linked file. `HR.Core` does not reference WPF. That boundary is intact.

**Composition root.** `AppComposition.Build()` registers `AddDbContextFactory<PersonnelDbContext>` and removes the shared scoped context (`HR/Composition/AppComposition.cs` lines 12–21). `App.OnStartup` resolves the factory and injects it into `LookupCache`, `LoginWindow`, and `MainWindow` (`HR/App.xaml.cs` lines 34–38). Application services themselves are **not** registered.

**Actual construction.** Pages still `new` services. Examples: `new DepartmentService()`, `new AssessmentService()`, `new EmployeeService()`, `new InterviewService()` (`HR/Pages/DepartmentsPage.xaml.cs` line 42; `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` line 59; `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` line 32). Parameterless constructors call `new PersonnelDbContext()`, which resolves the connection independently of the factory (`HR.Core/Data/PersonnelDbContext.cs` lines 17–25).

**Interfaces.** `IEmployeeService` and `IDepartmentService` exist. Most other services are concrete classes. UI depends on concrete types.

**Cross-layer.** `EmployeeService` constructs `DocumentLinkService` and `AssessmentService` internally (`HR.Core/Services/Data/EmployeeService.cs` lines 237, 245). `HR.Core` uses `AuthSession` static state.

**Over/under engineering.** Lookup cache internals (`ILookupStore`, sessions) are elaborate relative to a desktop app. Authorization on reads, audit history, and a real composition of services are missing.

See MFSA-011, MFSA-012, MFSA-049.

---

## 4. Domain B — Employee lifecycle

| Workflow | Implementation | Notes |
|---|---|---|
| Create | `EmployeeService.CreateAsync` | Guarded; national code; transaction; self-assessment attempt |
| Edit | `EmployeeService.UpdateAsync` | Guarded; child collections replaced wholesale |
| Retrieve | `GetAllAsync`, `GetByIdAsync`, `SearchAsync` | No read guard; `GetByIdAsync` ignores `IsDeleted` |
| Status | Derived in UI from deleted / end date / leave / start date | No dedicated status field or transition API |
| Department change | `EmployeeSupplement.DepartmentId` on save | Direct manager must be same department |
| Position | Free-text `PositionTitle` | Hardcoded combo in `HR/Models/Lookups.cs` |
| Documents | `PersonFile` + `DocumentLinkService` | Promote before commit |
| History | None | MFSA-013 |

Create path (`CreateAsync` lines 223–247): `AccessGuard.RequirePeopleManagement()`, normalize, validate, **`DocumentLinkService.SyncEmployeeAsync` before the transaction**, then insert and optionally `RecordSelfAssessmentAsync`.

Update path (`UpdateAsync` lines 255–399): loads existing, `SetValues`, replaces every child collection via `ReplaceChildren` (delete all, insert incoming as Added). Interview rows are **not** part of this graph; they persist later from `AddEmployeePage`.

Delete: soft delete flips `IsDeleted`. Hard delete manually removes children, nulls department officer FKs, then relies on CASCADE for attempts, leave, interviews.

Validation: `NationalCode.IsValid`, email, dates, gender/military ID rules, unique national code including deleted, unique personnel code. `EmployeeValidator` does not require non-empty first/last/father name; `ValidateAsync` requires first and last only.

UI save (`AddEmployeePage.SaveBtn_Click`) pre-checks `ExistsNationalCodeAsync`, which filters `!IsDeleted` (`EmployeeService` lines 610–614), while `ValidateAsync` considers deleted owners (lines 781–789). User can pass the UI check and then fail in the service.

See MFSA-010, MFSA-013–018, MFSA-038, MFSA-041, MFSA-042.

---

## 5. Domain C — Authentication and authorization

**Authentication (implemented).** `LoginWindow` → `AuthService.LoginAsync`. Hash verify uses `CryptographicOperations.FixedTimeEquals`. Lockout 5 / 15 minutes (`LoginPolicy`). Inactive users cannot sign in. Bootstrap creates the first admin only when no users exist.

**Session.** `AuthSession.Current` is a static in-process object (`AppRoles.cs` lines 40–47). Logout clears it. There is no timeout and no re-read of `IsActive` or roles after login.

**Authorization.** Writes on people/leave/departments/interviews/assessment create+assign and all user-admin methods call `AccessGuard`. **Reads do not.** `GetAllAsync` / `GetByIdAsync` return national codes, bank accounts, family, background records, salary, documents. The employee list maps national code into `EmployeeModel` (`EmployeeListPage.MapToModel` line 171). Viewer UI hides edit buttons (`EmployeeRowControl.UpdateActionButtons` lines 82–89) but still opens overview and assessment center.

Hiding a button is not authorization. `SaveAttemptAsync` has no guard (MFSA-004, MFSA-039).

User admin is Admin-only. `UsersPage.Create_Click` always passes `employeeId: null` (line 139). README roles table is not matched by read restrictions.

See MFSA-003, MFSA-004, MFSA-007, MFSA-008, MFSA-019–021, MFSA-039, MFSA-040.

---

## 6. Domain D — Organizational structure

Departments have parent, offices, manager/deputy/cashier, capacity, budget, security level text. `DepartmentService` enforces unique title per parent, no self-parent, no descendant-as-parent, delete blocked if children or any employee (including deleted) remain, headquarters undeletable.

Gaps: manager/deputy/cashier IDs are stored without checking the employee exists or belongs to the department (`UpdateAsync` lines 181–183; `ValidateFields` only checks the three IDs are distinct). Org chart load calls `EnsureHeadquartersAsync` with no guard (`OrgChartPage.ReloadAsync` line 31). Position is not a job catalog. Lookup titles come from SQL seed in `DbScript.sql`.

See MFSA-007, MFSA-022, MFSA-045.

---

## 7. Domain E — Assessment and performance

Implemented: catalogs, create definition, assign, take test, server rescoring (`AssessmentAttemptScorer` ignores client totals — covered by `AssessmentScoringIntegrityTests`), history, dashboard recents.

Historical attempts store `TotalScore` and `LevelLabel` on the attempt row. There is no FK from attempt to level, so later level edits do not rewrite stored labels. **Hard delete of the employee CASCADEs attempts** (SQL `FK_AssessmentAttempt_Employee` ON DELETE CASCADE, `DbScript.sql` lines 2847–2849; `EmployeeDeleteTests` asserts attempts are gone).

`SaveAttemptAsync` does not call `AccessGuard`. `ListAsync` / `EnsurePersonalityAsync` / `EnsureSelfAssessmentAsync` write seeds and may rewrite categories and self-assessment levels on a read (`AssessmentService` lines 47–82, 115–124). `SelfAssessmentCatalog.ApplyStoredLevels` updates stored level bands.

No reviewer identity on attempts beyond employee. No approval workflow. No definition version table.

See MFSA-004, MFSA-007, MFSA-009, MFSA-023–025, MFSA-039.

---

## 8. Domain F — Interviews and recruitment

**Present:** `InterviewRecord` on an employee (date, interviewer name, notes, transcript path, audio path). UI section `InterviewInfo`. Overview lists interviews and can play audio.

**Defective existing behavior:** persist happens after employee save (MFSA-010). `ReplaceAsync` removes all existing rows then inserts the supplied list (MFSA-026). `InterviewInfo.PersistAsync` returns immediately when there are no new drafts, so existing rows survive a save with no new interview; adding a draft rewrites the whole set.

**Absent (not invented as defects):** candidate entity, interview pipeline, offer workflow, interviewer as `Employee` FK (interviewer is a free-text string). `HiringRecord` is employment-history-like data on the employee file, not an ATS.

See MFSA-010, MFSA-026, MFSA-044.

---

## 9. Domain G — Leave and attendance

**Leave service exists.** Types: استحقاقی، استعلاجی، بدون حقوق، زایمان. Register requires HR/Admin, valid type, end ≥ start, employee not deleted. End cancels future leave or shortens an open leave to yesterday.

**Overlap:** `RegisterCoreAsync` only rejects if `FindOpenAsync` finds a leave covering **today** (`LeaveService` lines 76–78, 106–111). Two future leaves, or a future leave overlapping a past-but-not-today range, are not rejected.

**UI:** `LeaveWindow` is implemented, but the only launcher `LeaveBtn` is commented out in `HR/Controls/EmployeeRowControl.xaml` line 95, and visibility updates are commented in code-behind lines 88 and 93. Dashboard still shows open leaves. Operators cannot reach the leave window from the employee row.

**Approval:** none. HR registers leave directly. No balance accounting.

**Attendance:** no entity, service, table, or UI. Absent, not defective (MFSA-043).

See MFSA-005, MFSA-006, MFSA-027, MFSA-028.

---

## 10. Domain H — Data integrity and database design

Inspected `PersonnelDbContext.OnModelCreating` and `HR/DB/DbScript.sql` (read-only). No SQL was executed.

Strengths: PK/FK coverage, unique national code, unique personnel code, unique username, unique assessment code, unique assignment per employee+assessment, department title+parent unique, military CHECK constraint.

Risks:

- No rowversion / concurrency token (MFSA-029).
- `UX_BankAccount_CardNumber` exists in SQL (lines 2344–2348) but EF maps `CardNumber` without a unique index (MFSA-030).
- Hard delete of employee CASCADEs `AssessmentAttempt`, `LeaveRecord`, `InterviewRecord`, `AssessmentAssignment`.
- `Document` FKs are NoAction; hard delete removes document rows in `DocumentLinkService.RemoveEmployeeAsync` then deletes files.
- `DbScript.sql` CREATE DATABASE uses `D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\...` (lines 6–9).
- Dump includes `INSERT` of `AppUser` admin with hash/salt (line 1595) and sample employees (lines 1803–1804).
- `Alter-AssessmentLevelSemantics.sql` is marked review-only / do not execute until backup.
- README and fixture name `LastPersonnel.sql`, which is not in the tree (MFSA-001).
- No EF migrations (MFSA-031).

---

## 11. Domain I — UI and user workflows

Inspected pages and code-behind. Runtime click-through was **not** executed (Linux agent; WPF). Classification of runtime behavior is therefore limited to source.

Observed:

- Login, main shell, dashboard, employees, departments, org chart, assessments, users (admin).
- Add/edit employee is a large multi-section form with lazy section load.
- Viewer: add/edit/delete hidden; save disabled on add pages.
- Leave button commented out (MFSA-005).
- Assessment submit: `async` lambda without try/catch (MFSA-025).
- Department finance `Spent = 0`; leadership/satisfaction/growth scores set to 0 (`DepartmentDetailPage` lines 229–245) (MFSA-032).
- Nav Recommended, Career, Reports, Settings show “not implemented” (MFSA-047).
- `AddEmployeePage` disables Save for Viewer but `SaveBtn_Click` does not re-check role; service guard remains the real control.
- Dashboard load failure sets KPI subtitle and writes `Debug.WriteLine` only.
- Unhandled dispatcher exceptions show `e.Exception.Message` (`App.xaml.cs` lines 84–94).

Visual design should be preserved in later fixes.

---

## 12. Domain J — Testing and maintainability

`HR.Tests` contains unit tests that do not need SQL (hash, lockout, validator, scoring, file storage, org layout) and `[SkippableFact]` SQL tests gated on `HR_TEST_SQL`.

`SqlServerFixture.FindScript` searches for `HR/DB/LastPersonnel.sql` (`SqlServerFixture.cs` lines 111–121). That file is not in the baseline tree. When `HR_TEST_SQL` is set, initialization throws `FileNotFoundException` and SQL tests skip or fail availability. Offline tests can still run.

SQL tests, when they ran against a matching script, cover employee/department/leave/auth/interview/assessment assignment and several factory-lifetime cases. They sign in by mutating static `AuthSession`. There are no WPF UI tests. `HR.Tests` does not reference the WPF project.

Raw test method count is not treated as quality proof. The SQL suite cannot currently initialize from the committed schema file.

Logging is `Debug.WriteLine` only. Configuration is `appsettings.json` plus environment variables. No CI YAML is present.

See MFSA-001, MFSA-033, MFSA-034, MFSA-048, MFSA-051.

---

## 13. Detailed findings

Each finding uses the same ID in every report.

### MFSA-001 — BLOCKER — Missing schema script name breaks tests and setup docs

- **Files:** `HR.Tests/SqlServerFixture.cs` `FindScript` lines 111–121; `README.md` lines 19–40; `HR/Pages/LoginWindow.xaml.cs` line 30; `HR.Core/Services/Files/DocumentLinkService.cs` line 202
- **Observed:** Tree contains `HR/DB/DbScript.sql` and `HR/DB/Alter-AssessmentLevelSemantics.sql` only. Fixture, README, login error, and document-type error all name `LastPersonnel.sql`.
- **Why incorrect:** Operators and CI cannot follow the documented setup. SQL tests cannot load schema from the repo.
- **Failure scenario:** Engineer sets `HR_TEST_SQL`, fixture throws `LastPersonnel.sql پیدا نشد.`, integration coverage never runs.
- **Impact:** Deployment and verification of data rules are blocked.
- **Correction:** Point fixture, README, and user messages at the actual committed script, or restore the named file if it is the intended artifact. Keep one canonical schema source.
- **Test:** Fixture initializes using only files present in the repo; `LookupSeedTests` runs when `HR_TEST_SQL` is set.

### MFSA-002 — BLOCKER — Schema script is a non-portable dump with credentials and PII

- **File:** `HR/DB/DbScript.sql` lines 1–11, 1595, 1803–1804
- **Class:** n/a (SQL dump)
- **Observed:** `CREATE DATABASE` hardcodes `D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\`. Script inserts user `admin` with password hash/salt and sample employee rows.
- **Why risky:** Fresh install fails on servers without that path. Shipping a password hash is a credential leak. Sample PII does not belong in a production installer.
- **Failure scenario:** New SQL Server on `C:\` cannot create the database from the script; a copied dump logs in as the seeded admin if the password is known (password itself is MFSA-U01).
- **Impact:** Cannot reliably provision production; credential and privacy exposure.
- **Correction:** Replace with a clean schema+lookup seed script, no user hashes, no employee rows, no machine paths. Force first-run admin creation.
- **Test:** Script applies on a disposable server with default paths; `AppUser` is empty after install; login shows bootstrap.

### MFSA-003 — BLOCKER — No authorization on employee reads

- **Files:** `HR.Core/Services/Data/EmployeeService.cs` `GetAllAsync` / `GetByIdAsync` lines 48–158; `HR/Pages/EmployeeListPage.xaml.cs` `MapToModel` lines 164–186; `HR/Pages/EmployeOverview.xaml.cs` `BindEmployeeAsync`
- **Observed:** Read methods never call `AccessGuard`. List loads `includeDeleted: true` and displays national code. Overview loads full details including phones and manager. Viewer role can open these screens.
- **Why incorrect:** Authorization must be enforced at the service boundary. UI hiding is insufficient. HR files contain bank, family, criminal, salary, and identity data.
- **Failure scenario:** Viewer account lists every employee national code and opens a full file.
- **Impact:** Privacy and insider-threat exposure; fails a basic HR access model.
- **Correction:** Require an authenticated session on reads; restrict Viewer (and later employee-self) to an explicit field set; keep write guards.
- **Test:** Viewer `GetByIdAsync` either throws or returns a redacted DTO without bank/national-code/background; HR still receives the full file.

### MFSA-004 — BLOCKER — Assessment attempts can be saved without people-management authorization

- **File:** `HR.Core/Services/Assessments/AssessmentService.cs` `SaveAttemptAsync` lines 222–280
- **Observed:** Method checks employee exists and scores answers. It does not call `AccessGuard`. `CreateAsync` and `AssignAsync` do.
- **Why incorrect:** Any code path that can call the service can persist an official attempt.
- **Failure scenario:** Viewer opens assessment center, starts a test for a selected employee, submits; attempt is stored and affects averages.
- **Impact:** Integrity of performance records.
- **Correction:** Require people management (or a dedicated assessor role) inside `SaveAttemptAsync`; reject Viewer.
- **Test:** Viewer `SaveAttemptAsync` throws `UnauthorizedAccessException`; HR succeeds.

### MFSA-005 — BLOCKER — Leave workflow is unreachable from the UI

- **Files:** `HR/Controls/EmployeeRowControl.xaml` line 95; `HR/Controls/EmployeeRowControl.xaml.cs` lines 88, 93, 112–118; `HR/Pages/LeaveWindow.xaml.cs`
- **Observed:** Leave button markup is commented out. Code-behind still has `LeaveBtn_Click`. Grep finds no other `new LeaveWindow`.
- **Why incorrect:** README and dashboard present leave as a core HR operation. Service and window exist but the operator path is disabled.
- **Failure scenario:** HR user cannot register or end leave from the employee list; roster “on leave” stays stale unless data is inserted otherwise.
- **Impact:** Core leave workflow failure.
- **Correction:** Restore the leave action with the existing window; keep Viewer hidden; enforce service guard (already present).
- **Test:** Windows UI: HR opens leave from a row, registers, sees status مرخصی; Viewer does not see the button. Service overlap tests in MFSA-006.

### MFSA-006 — BLOCKER — Leave overlap ignores ranges that do not cover today

- **File:** `HR.Core/Services/Data/LeaveService.cs` `RegisterCoreAsync` lines 76–78; `FindOpenAsync` lines 106–111; `Covers` lines 34–35
- **Observed:** Second leave is rejected only when an existing non-cancelled leave covers `DateTime.Today`.
- **Why incorrect:** Overlapping leave is a data-integrity rule for the whole interval, not only the current day.
- **Failure scenario:** On 1 Jan, HR registers 10–20 Jan, then registers 15–25 Jan. Both rows persist. Dashboard/status become ambiguous when those dates arrive.
- **Impact:** Duplicate/overlapping leave; incorrect roster status.
- **Correction:** Reject any non-cancelled leave whose range intersects the new range. Keep the “one open today” rule as a subset.
- **Test:** Register future leave, attempt overlapping future leave, assert failure; adjacent non-overlapping ranges succeed.

### MFSA-007 — BLOCKER — Read paths perform unauthorized writes

- **Files:** `HR.Core/Services/Data/DepartmentService.cs` `EnsureHeadquartersAsync` lines 37–49; `HR/Pages/OrgChartPage.xaml.cs` line 31; `HR.Core/Services/Assessments/AssessmentService.cs` `ListAsync` lines 115–124, `EnsurePersonalityAsync` lines 47–66, `EnsureSelfAssessmentAsync` lines 68–82
- **Observed:** Opening the org chart inserts headquarters if missing, with no `AccessGuard`. Listing assessments seeds catalogs and may rewrite categories/levels, with no guard.
- **Why incorrect:** A Viewer session can cause inserts/updates. Read APIs must not mutate.
- **Failure scenario:** Viewer opens org chart on an empty department table; a headquarters row is inserted.
- **Impact:** Unauthorized data change; surprising production writes.
- **Correction:** Move ensures to startup under an authenticated HR/Admin context, or require people management; make list methods read-only after an explicit seed step.
- **Test:** Viewer org-chart load does not insert; assessment list does not change row counts when catalogs already exist; first-run seed is an explicit Admin/HR action.

### MFSA-008 — BLOCKER — Last admin can be stripped of the Admin role

- **File:** `HR.Core/Services/Auth/AuthService.cs` `AssignRolesAsync` lines 121–136; compare `DeleteUserAsync` lines 105–113
- **Observed:** Delete refuses to remove the last active admin. Role assignment replaces roles with no last-admin check. `UsersPage.SaveChanges_Click` calls `AssignRolesAsync`.
- **Why incorrect:** An admin can set their own (or the last admin’s) role to Viewer/HR and lock the organization out of user administration.
- **Failure scenario:** Sole admin edits own role to بیننده and saves. Users page disappears; no one can create admins.
- **Impact:** Permanent administrative lockout.
- **Correction:** Apply the same last-active-admin rule to role changes and deactivation of the last admin (deactivation of self is already blocked; deactivating the last other admin is not fully analogous — still prevent zero active admins).
- **Test:** With one admin, `AssignRolesAsync(admin, Viewer)` throws; with two admins, demotion of one succeeds.

### MFSA-009 — BLOCKER — Hard delete destroys evaluation and leave history

- **Files:** `HR.Core/Services/Data/EmployeeService.cs` `HardDeleteAsync` lines 557–563; `HR/DB/DbScript.sql` lines 2847–2849, 3244–3254; `HR.Tests/EmployeeDeleteTests.cs` lines 137–139
- **Observed:** Hard delete removes attempts in code; SQL CASCADE also deletes attempts, leave, interviews, assignments. Test asserts attempts and leave are gone.
- **Why incorrect:** Historical evaluation and leave are HR records. Silent or one-click destruction prevents audit and dispute handling. Soft delete already exists for operational hide.
- **Failure scenario:** HR hard-deletes a departed employee; prior assessment scores and leave history disappear.
- **Impact:** Irreversible loss of performance and attendance-related history.
- **Correction:** Disallow hard delete in production, or archive first; at minimum stop cascading assessment/leave/interview rows and keep them with a tombstone employee key. Restrict hard delete to Admin.
- **Test:** After hard delete policy change, attempts remain queryable or hard delete is refused when history exists.

### MFSA-010 — BLOCKER — Employee save and interview persist are not atomic

- **Files:** `HR/Pages/AddEmployeePage.xaml.cs` lines 272–286; `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` `PersistAsync` lines 29–44
- **Observed:** `CreateAsync`/`UpdateAsync` commit, then `PersistAsync` runs. Interview service uses a separate `new InterviewService()` context. Failure after employee save shows a warning, but the success path can also leave interviews unsaved if persist throws after the success notification is not yet shown — the catch shows warning after employee commit.
- **Why incorrect:** User is told the employee save failed or sees a warning while the employee row is already committed; interviews can be missing.
- **Failure scenario:** Create succeeds, interview file promote fails, UI shows save error; employee exists without the interview the user entered. Retry may duplicate or confuse.
- **Impact:** Incomplete personnel file; split-brain between form success and stored interviews.
- **Correction:** Persist interviews in the same unit of work as the employee save, or persist interviews first into a draft owned by the employee id after create inside one application transaction.
- **Test:** Force interview persist failure; employee create rolls back or the UI reports partial save and retry does not duplicate the employee.

---

### MFSA-011 — IMPORTANT — Composition root does not compose application services

- **File:** `HR/Composition/AppComposition.cs` `Build` lines 12–21
- **Observed:** Only the context factory is registered.
- **Why:** Lifetimes, disposal, and authorization wrappers cannot be applied centrally.
- **Failure:** New pages keep constructing services inconsistently (factory vs parameterless).
- **Impact:** Maintainability; DI work on the baseline is incomplete at the service layer.
- **Correction:** Register services after the current DI program lands; do not duplicate that in-flight work here.
- **Test:** Resolve each application service from the provider in a host test.

### MFSA-012 — IMPORTANT — Parameterless service construction bypasses the factory

- **Files:** `HR/Pages/DepartmentsPage.xaml.cs` line 42; `HR/Pages/AddDepartmentPage.xaml.cs` lines 52, 104, 172; `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs` line 59; `HR/Pages/EmployeOverview.xaml.cs` lines 45–46; `HR/Controls/AddEmployees/InterviewInfo.xaml.cs` line 32; `HR.Core/Services/Data/DepartmentService.cs` lines 33–34
- **Observed:** Several UI paths ignore the factory passed into the page.
- **Why:** Connection configuration and lifetime become inconsistent; tests that inject factories do not match production UI.
- **Failure:** A page constructed with a factory still opens a second context via `PersonnelConnection.Resolve()`.
- **Impact:** Harder diagnosis of disposed-context and connection bugs.
- **Correction:** Pass the factory (or composed services) into every UI call site.
- **Test:** UI construction tests or analyzers forbidding `new DepartmentService()` in `HR/Pages`.

### MFSA-013 — IMPORTANT — No employee history

- **Files:** `HR.Core/Data/Entities/Employee.cs`; `EmployeeService.UpdateAsync`
- **Observed:** Updates overwrite current values. No history table or change log.
- **Why:** HR disputes need prior department, salary, and identity values.
- **Failure:** After a department change, previous assignment cannot be reconstructed.
- **Impact:** Auditability.
- **Correction:** Append-only employee change log for employment fields at minimum.
- **Test:** Update department; history row records old and new values and actor.

### MFSA-014 — IMPORTANT — GetById returns deleted employees

- **File:** `EmployeeService.GetByIdAsync` lines 72–158
- **Observed:** Filter is only `EmployeeId`; `IsDeleted` is not applied.
- **Failure:** Edit/overview can open a soft-deleted file by id.
- **Impact:** Deleted records remain fully readable and editable if the UI navigates by id.
- **Correction:** Default exclude deleted; explicit include for restore screens.
- **Test:** Soft-delete then `GetByIdAsync` returns null unless includeDeleted.

### MFSA-015 — IMPORTANT — UI duplicate national-code check ignores deleted rows

- **Files:** `AddEmployeePage.xaml.cs` lines 259–263; `ExistsNationalCodeAsync` lines 607–614
- **Observed:** UI uses the helper that filters deleted; service later rejects deleted collisions with a different message.
- **Failure:** User sees “کد ملی تکراری است” only after a later service error, or is confused by two messages.
- **Impact:** Workflow friction; the unique index still protects data.
- **Correction:** Align the UI helper with `ValidateAsync` (include deleted).
- **Test:** Soft-deleted national code is reported as deleted-owner, not as free.

### MFSA-016 — IMPORTANT — FatherName is not required in service validation

- **Files:** `EmployeeValidator.Validate` lines 26–31; `EmployeeService.ValidateAsync` lines 765–769; `PersonnelDbContext` line 195 (`IsRequired`)
- **Observed:** Empty father name passes application validation and fails at SQL.
- **Failure:** User gets a raw database error instead of a field message.
- **Impact:** Incomplete validation; poorer UX.
- **Correction:** Require non-empty father name in `ValidateAsync`.
- **Test:** Create with blank father name throws the Persian validation error.

### MFSA-017 — IMPORTANT — Update reinserts children with new IDs

- **File:** `EmployeeService.ReplaceChildren` lines 470–489; `UpdateAsync` lines 327–351
- **Observed:** All existing children are removed and incoming rows added; empty GUIDs become new GUIDs.
- **Failure:** External references to child IDs (certificate file ids, bank account ids) churn on every save. BankAccountId is reset from the new first account (lines 377–381).
- **Impact:** Identity instability; harder document linkage.
- **Correction:** Update in place by id; delete only removed rows.
- **Test:** Save employee twice without edits; child primary keys stay the same.

### MFSA-018 — IMPORTANT — Files promoted before the employee transaction

- **File:** `EmployeeService.CreateAsync` lines 237–246; `DocumentLinkService.SyncEmployeeAsync`
- **Observed:** Sync (promote + document rows on the same context) runs before `BeginTransactionAsync`. Promote moves files on disk immediately.
- **Failure:** Transaction rollback leaves files moved and possibly document tracker state inconsistent with disk.
- **Impact:** Orphan or missing files.
- **Correction:** Promote inside the transaction boundary or compensate on rollback.
- **Test:** Force `SaveChanges` failure after sync; files remain in staging or are restored.

### MFSA-019 — IMPORTANT — Login reveals inactive accounts

- **File:** `AuthService.LoginAsync` lines 181–187; `LoginPolicy.Evaluate` lines 32–33
- **Observed:** Inactive users get «این حساب غیرفعال است.» Unknown users get a generic credential error.
- **Failure:** Attacker enumerates disabled accounts.
- **Impact:** Account reconnaissance.
- **Correction:** Return the generic credential message for inactive accounts; keep lockout messaging only after a valid password if required by policy.
- **Test:** Inactive login message equals unknown-user message.

### MFSA-020 — IMPORTANT — Session is static and never revalidated

- **Files:** `AuthSession` lines 40–47; `MainWindow` constructor lines 29–32
- **Observed:** After login, role and active flags are not re-read. No idle timeout.
- **Failure:** Admin deactivates a user who remains signed in on another workstation until logout.
- **Impact:** Authorization drift.
- **Correction:** Revalidate user on sensitive actions; add idle timeout.
- **Test:** Deactivate user; next guarded call fails without process restart.

### MFSA-021 — IMPORTANT — Users are not linked to employees

- **File:** `UsersPage.Create_Click` line 139 (`employeeId: null`)
- **Observed:** Create UI never offers an employee picker. `CurrentUser.EmployeeId` stays null.
- **Failure:** Cannot implement employee self-service or “my file” later without a data repair.
- **Impact:** Role model cannot express employee identity.
- **Correction:** Optional employee link on user create/edit.
- **Test:** Create user linked to employee; `ListUsersAsync` shows the employee name.

### MFSA-022 — IMPORTANT — Department officers are not validated

- **File:** `DepartmentService.UpdateAsync` lines 181–183; `ValidateFields` lines 316–321
- **Observed:** Any GUID can be stored if the FK exists; deleted employees and employees of other departments are not rejected. Create path does not validate officers either.
- **Failure:** Department manager points at a deleted or unrelated employee; org chart shows a stale manager name via `Department.Manager`.
- **Impact:** Org structure inconsistency.
- **Correction:** Require active employees; optionally require membership in the department.
- **Test:** Assign deleted employee as manager; update throws.

### MFSA-023 — IMPORTANT — Assessment definitions mutate on read; no versioning

- **File:** `AssessmentService.EnsurePersonalityAsync` / `EnsureSelfAssessmentAsync`; `SelfAssessmentCatalog.ApplyStoredLevels`
- **Observed:** Reads can update category and level bands. Attempts keep old labels, but the definition used for display/rescoring of new attempts changes without a version id.
- **Failure:** Two attempts of the “same” assessment are scored against different stored definitions with no version stamp.
- **Impact:** Reproducibility of later attempts; audit of which definition applied.
- **Correction:** Version definitions; freeze a version id on each attempt.
- **Test:** Change a level band; old attempt keeps stored score/label; new attempt records definition version.

### MFSA-024 — IMPORTANT — Dual scoring engines

- **Files:** `HR.Core/Services/Assessments/AssessmentAttemptScorer.cs`; `HR/Models/AssessmentScoringEngine.cs`; `EmployeeAssessmentCenterPage` lines 375–376
- **Observed:** UI computes a result, then `SaveAttemptAsync` rescoring on the server. Integrity tests cover the Core scorer.
- **Failure:** UI can display a score that differs from the stored score if engines diverge.
- **Impact:** User-visible inconsistency.
- **Correction:** UI displays only the persisted server score after save.
- **Test:** Submit attempt; UI result equals `AssessmentAttempt.TotalScore`.

### MFSA-025 — IMPORTANT — Assessment submit has no error handling

- **File:** `EmployeeAssessmentCenterPage.NewRow_RowClick` lines 373–395
- **Observed:** `Submitted` handler awaits `SaveAttemptAsync` with no try/catch.
- **Failure:** Scoring or DB error becomes an unhandled dispatcher exception.
- **Impact:** Lost submission; raw error dialog.
- **Correction:** Catch, show a Persian error, keep the session so the user can retry.
- **Test:** Force save failure; user sees error and no partial attempt (transaction already rolls back).

### MFSA-026 — IMPORTANT — Interview replace rewrites stored rows

- **File:** `InterviewService.ReplaceAsync` lines 44–66
- **Observed:** All interviews for the employee are removed, then drafts inserted. IDs may be reused if supplied.
- **Failure:** Concurrent edit or partial draft list drops interviews. History is not append-only.
- **Impact:** Interview record integrity.
- **Correction:** Insert new interviews; update/delete explicitly; do not wipe the set on add.
- **Test:** Two interviews exist; add a third; first two remain with original ids.

### MFSA-027 — IMPORTANT — Leave has no approval workflow

- **File:** `LeaveService.RegisterAsync`; `LeaveWindow`
- **Observed:** HR writes an already-effective leave. No requested/approved/rejected states.
- **Failure:** Cannot represent employee-requested leave or manager approval.
- **Impact:** Incomplete leave product versus typical HR operation. Distinct from MFSA-005 (UI unreachable).
- **Correction:** Add status if the product requires requests; otherwise document HR-direct register as the intended model.
- **Test:** If workflow is added, illegal transitions throw.

### MFSA-028 — IMPORTANT — Soft delete does not close leave

- **Files:** `EmployeeService.SoftDeleteAsync` lines 491–500; `LeaveService.Covers`
- **Observed:** Soft delete only sets `IsDeleted`. Covering leave rows remain.
- **Failure:** Dashboard queries that join leave without filtering deleted employees can still count them depending on the query. `DashboardService` loads all employees including deleted and uses `OnLeave` from leave dates (lines 36–53); aggregator behavior should be confirmed in tests.
- **Impact:** Roster/dashboard inconsistency.
- **Correction:** On soft delete, end or cancel covering leave; dashboard already has `IsDeleted` on the person row — keep leave closed for consistency.
- **Test:** Soft-delete employee on leave; open leave no longer covers today.

### MFSA-029 — IMPORTANT — No concurrency tokens

- **File:** `PersonnelDbContext` entity maps; entities have no `RowVersion`
- **Observed:** Last writer wins on employee and department updates.
- **Failure:** Two HR users edit the same employee; second save replaces children from a stale graph.
- **Impact:** Lost updates.
- **Correction:** Add rowversion on Employee, Department, AppUser.
- **Test:** Two contexts load, both update, second save throws concurrency exception.

### MFSA-030 — IMPORTANT — Card number unique index missing from EF model

- **Files:** `DbScript.sql` lines 2344–2348; `PersonnelDbContext` BankAccount map lines 341–356
- **Observed:** SQL unique filtered index on `CardNumber`; EF unique indexes only account+bank and Sheba.
- **Failure:** Model-driven schema create/compare drifts from the dump. Duplicate cards may be accepted if the database was created from the model rather than the script.
- **Impact:** Duplicate payment identifiers.
- **Correction:** Add the unique index to the EF model; keep one schema source.
- **Test:** Insert two accounts with the same card number; database rejects.

### MFSA-031 — IMPORTANT — No migration pipeline

- **Files:** `HR.Core/HR.Core.csproj` (no migrations folder); `HR/DB/*`
- **Observed:** Schema evolution is a dump plus a review-only ALTER.
- **Failure:** Existing databases cannot be upgraded by a documented, ordered migration set that matches the code.
- **Impact:** Deployment drift.
- **Correction:** Introduce ordered migrations or a single upgrade script that is the tested source of truth.
- **Test:** Upgrade an empty and a previous schema to current; app starts.

### MFSA-032 — IMPORTANT — Department detail shows fabricated zeros

- **File:** `DepartmentDetailPage.BindDepartmentCoreAsync` lines 229–245
- **Observed:** Leadership scores set to 0; `FinanceCard.Spent = 0` while budget comes from the department.
- **Failure:** Users read spend and scores as real zeros.
- **Impact:** Misleading management UI.
- **Correction:** Hide unimplemented metrics or compute them from real data; do not show zero as a measured value.
- **Test:** Department with budget shows spend as unavailable, not 0, until spend exists.

### MFSA-033 — IMPORTANT — Test fixture drops `Personnel`

- **File:** `SqlServerFixture.InitializeAsync` lines 30–36
- **Observed:** If `HR_TEST_SQL` is set, fixture drops and recreates database `Personnel`. README warns about this.
- **Failure:** Pointing the variable at a shared server destroys the real database.
- **Impact:** Data loss in non-production shared environments.
- **Correction:** Use a dedicated database name from the connection string; refuse to drop `Personnel` unless an explicit allow flag is set.
- **Test:** Fixture with a non-allow flag refuses to drop.

### MFSA-034 — IMPORTANT — No structured logging

- **Files:** `App.xaml.cs` lines 86, 100; `DashboardPage.xaml.cs` line 69
- **Observed:** Failures go to `Debug.WriteLine` or UI message boxes.
- **Failure:** Production incidents leave no durable log.
- **Impact:** Operational blindness.
- **Correction:** Add a file logger with correlation of user and operation; do not log secrets.
- **Test:** Failed save writes an error log entry without password material.

### MFSA-035 — IMPORTANT — Raw exception messages shown to users

- **File:** `App.OnDispatcherUnhandledException` lines 84–94
- **Observed:** MessageBox shows `e.Exception.Message`.
- **Failure:** SQL errors, paths, and internals leak to the operator UI.
- **Impact:** Information disclosure; poor UX.
- **Correction:** Show a generic message; log the detail.
- **Test:** Throw a SQL exception; UI text does not contain the SQL message.

### MFSA-036 — IMPORTANT — Rooted file paths skip storage-root checks

- **File:** `FileStorageService.FullPath` lines 120–126
- **Observed:** If `stored` is rooted, the method returns it unchanged.
- **Failure:** A stored absolute path can make the UI open or play a file outside the storage root (`EmployeOverview` audio path lines 129–132).
- **Impact:** Local file disclosure if a rooted path is stored (reachability in real data is MFSA-U04).
- **Correction:** Reject rooted paths unless they resolve under `Root`.
- **Test:** `FullPath(@"C:\Windows\win.ini")` throws or returns empty.

### MFSA-037 — IMPORTANT — Initial admin creation is racy

- **File:** `AuthService.CreateInitialAdminAsync` lines 37–45
- **Observed:** Check `AnyAsync` then insert is not serialized.
- **Failure:** Two first-run clients both see zero users and both insert admins.
- **Impact:** Unexpected extra admin; bootstrap invariant broken.
- **Correction:** Unique filtered strategy or serializable transaction / app lock.
- **Test:** Parallel create initial admin; only one succeeds.

### MFSA-038 — IMPORTANT — Gender/military rules hardcoded to IDs

- **Files:** `EmployeeService.ValidateAsync` lines 798–813; `DbScript.sql` CHECK lines 3378; seed Gender 1=مرد, 2=زن
- **Observed:** Rules assume those IDs forever.
- **Failure:** Reseeding lookups with different IDs silently applies the wrong military rule.
- **Impact:** Invalid or blocked employee records.
- **Correction:** Drive rules from lookup titles or stable codes, not magic numbers.
- **Test:** Documented IDs match seed; changing seed IDs fails a contract test.

### MFSA-039 — IMPORTANT — Viewer can take assessments for any employee

- **File:** `EmployeeAssessmentCenterPage` constructor lines 45–49; `NewRow_RowClick` lines 343–395
- **Observed:** Viewer only loses New Test and Assign panels. Test rows remain clickable. Combined with MFSA-004, submit persists.
- **Failure:** Viewer records official results.
- **Impact:** Same as MFSA-004; UI does not even hide the action.
- **Correction:** Hide take-test for Viewer; enforce MFSA-004.
- **Test:** Viewer cannot navigate to the test shell.

### MFSA-040 — IMPORTANT — Assessment editor page has no load-time role gate

- **File:** `AssessmentEditorPage` constructor lines 12–16; `Save_Click` relies on `CreateAsync` guard
- **Observed:** Page itself does not check role. Navigation is gated in `BtnNewTest_Click`, but the page can be constructed directly.
- **Failure:** Viewer who reaches the page still fails at save, after filling the form.
- **Impact:** Weak defense in depth.
- **Correction:** Disable save and show unauthorized on load if not people-manager.
- **Test:** Viewer-constructed editor cannot save (already true at service); UI shows unauthorized immediately.

### MFSA-041 — IMPORTANT — GetById include graph is extreme

- **File:** `EmployeeService.GetByIdAsync` lines 78–153
- **Observed:** Dozens of includes and ThenIncludes on one query.
- **Failure:** Slow edit/overview; cartesian explosion risk.
- **Impact:** Performance and maintainability.
- **Correction:** Split reads or use split queries.
- **Test:** Load employee with many children under a time budget on SQL Server.

### MFSA-042 — IMPORTANT — Service allows employees without supplement

- **Files:** `EmployeeValidatorTests.EmployeeWithoutSupplement_IsStillValid`; `ValidateAsync` only validates supplement when non-null
- **Observed:** Service create can persist an employee with no personnel code or position. UI mapper usually requires job fields when any job info is present.
- **Failure:** API/test path creates incomplete employment records that lists show as «—».
- **Impact:** Incomplete HR master data.
- **Correction:** Require supplement on create for production employees.
- **Test:** Create without supplement throws.

---

### MFSA-043 — DEFERRED — Attendance is absent

No attendance entity, table, service, or page exists. Do not treat this as a broken leave feature. Add only if product scope requires time clocks.

### MFSA-044 — DEFERRED — ATS / candidate pipeline is absent

Interviews hang off employees. There is no candidate record. Hiring rows are employee-file history.

### MFSA-045 — DEFERRED — Position catalog is not a domain entity

`Lookups.Positions` is a UI string array; persistence is `PositionTitle` text.

### MFSA-046 — DEFERRED — Password policy is length ≥ 8

`AuthService.ValidatePassword` lines 283–287. No complexity, history, or expiry.

### MFSA-047 — DEFERRED — Placeholder navigation

`MainWindow.SideMenu_Click` line 216; Settings/Profile menus lines 219–223.

### MFSA-048 — DEFERRED — No WPF UI automation tests

All tests are Core/xUnit. UI regressions rely on manual smoke (`HR/docs/smoke-test.md`).

### MFSA-049 — DEFERRED — Static LookupCache

`LookupCache` uses static current/factory/store. Acceptable for a single-user desktop process; awkward for tests (reset helper exists).

### MFSA-050 — DEFERRED — Default Trusted_Connection

`PersonnelConnection.Fallback` and `appsettings.json` use local integrated security. Reasonable for a desktop LAN app; document the trust model.

### MFSA-051 — DEFERRED — No CI workflow

No `.github/workflows` in the baseline tree.

---

### MFSA-U01 — UNCONFIRMED — Seeded admin password

The dump stores a hash, not a plaintext password. This audit did not crack or guess it. Treat the hash as sensitive regardless.

### MFSA-U02 — UNCONFIRMED — Windows runtime

WPF UI was not executed on this Linux agent. Source-level UI findings stand; visual/runtime confirmation needs Windows.

### MFSA-U03 — UNCONFIRMED — Live schema

SQL was not executed. EF vs dump differences are from source comparison only.

### MFSA-U04 — UNCONFIRMED — Rooted paths in stored files

`PersonFileChildMapper` stores the form path as given. Whether production data contains rooted paths was not inspected (no database access).

---

## 14. Inspected source inventory

**Exact inspected application source file count: 302.**

Inclusion rule: every tracked `*.cs`, `*.xaml`, `*.sql`, `*.csproj`, `*.slnx`, and `appsettings.json` under the baseline tree, excluding `docs/**` and `HR/Assets/**`. Supporting operator docs `README.md` and `HR/docs/smoke-test.md` were also read and are **not** included in the 302.

Inspection method: full read of composition, auth, employee/department/leave/assessment/interview/file services, DbContext, entities, primary pages, fixture, and schema excerpts; repository-wide search for authorization, service construction, leave UI, attendance, migrations, and logging; remaining XAML/control files searched for data access, commands, and disabled controls.

1. `HR/appsettings.json`
2. `HR/App.xaml`
3. `HR/App.xaml.cs`
4. `HR/AssemblyInfo.cs`
5. `HR/Composition/AppComposition.cs`
6. `HR/Controls/AchievementItem.xaml`
7. `HR/Controls/AchievementItem.xaml.cs`
8. `HR/Controls/AchievementsFeedbackCard.xaml`
9. `HR/Controls/AchievementsFeedbackCard.xaml.cs`
10. `HR/Controls/AddEmployees/Abilities.xaml`
11. `HR/Controls/AddEmployees/Abilities.xaml.cs`
12. `HR/Controls/AddEmployees/BankAccounts.xaml`
13. `HR/Controls/AddEmployees/BankAccounts.xaml.cs`
14. `HR/Controls/AddEmployees/BasicInfo.xaml`
15. `HR/Controls/AddEmployees/BasicInfo.xaml.cs`
16. `HR/Controls/AddEmployees/Citizenship.xaml`
17. `HR/Controls/AddEmployees/Citizenship.xaml.cs`
18. `HR/Controls/AddEmployees/Criminal.xaml`
19. `HR/Controls/AddEmployees/Criminal.xaml.cs`
20. `HR/Controls/AddEmployees/EducationInfo.xaml`
21. `HR/Controls/AddEmployees/EducationInfo.xaml.cs`
22. `HR/Controls/AddEmployees/Family.xaml`
23. `HR/Controls/AddEmployees/Family.xaml.cs`
24. `HR/Controls/AddEmployees/ForeignCooperation.xaml`
25. `HR/Controls/AddEmployees/ForeignCooperation.xaml.cs`
26. `HR/Controls/AddEmployees/ForeignRelatives.xaml`
27. `HR/Controls/AddEmployees/ForeignRelatives.xaml.cs`
28. `HR/Controls/AddEmployees/InterviewInfo.xaml`
29. `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
30. `HR/Controls/AddEmployees/JobHistory.xaml`
31. `HR/Controls/AddEmployees/JobHistory.xaml.cs`
32. `HR/Controls/AddEmployees/Languages.xaml`
33. `HR/Controls/AddEmployees/Languages.xaml.cs`
34. `HR/Controls/AddEmployees/OrganCollaboration.xaml`
35. `HR/Controls/AddEmployees/OrganCollaboration.xaml.cs`
36. `HR/Controls/AddEmployees/OtherActivity.xaml`
37. `HR/Controls/AddEmployees/OtherActivity.xaml.cs`
38. `HR/Controls/AddEmployees/PhoneInfo.xaml`
39. `HR/Controls/AddEmployees/PhoneInfo.xaml.cs`
40. `HR/Controls/AddEmployees/Recruitment.xaml`
41. `HR/Controls/AddEmployees/Recruitment.xaml.cs`
42. `HR/Controls/AddEmployees/Sacrifice.xaml`
43. `HR/Controls/AddEmployees/Sacrifice.xaml.cs`
44. `HR/Controls/AddEmployees/SelfAssessment.xaml`
45. `HR/Controls/AddEmployees/SelfAssessment.xaml.cs`
46. `HR/Controls/AddEmployees/Skills.xaml`
47. `HR/Controls/AddEmployees/Skills.xaml.cs`
48. `HR/Controls/AddEmployees/Supplementary.xaml`
49. `HR/Controls/AddEmployees/Supplementary.xaml.cs`
50. `HR/Controls/AddEmployees/TrainingCourse.xaml`
51. `HR/Controls/AddEmployees/TrainingCourse.xaml.cs`
52. `HR/Controls/AddEmployees/TripAbroad.xaml`
53. `HR/Controls/AddEmployees/TripAbroad.xaml.cs`
54. `HR/Controls/AddEmployees/WorkInterests.xaml`
55. `HR/Controls/AddEmployees/WorkInterests.xaml.cs`
56. `HR/Controls/Assessment/AssessmentFooterStatsControl.xaml`
57. `HR/Controls/Assessment/AssessmentFooterStatsControl.xaml.cs`
58. `HR/Controls/Assessment/AssessmentSidePanelControl.xaml`
59. `HR/Controls/Assessment/AssessmentSidePanelControl.xaml.cs`
60. `HR/Controls/Assessment/AssessmentTestRow.xaml`
61. `HR/Controls/Assessment/AssessmentTestRow.xaml.cs`
62. `HR/Controls/Assessment/ProfileHeroControl.xaml`
63. `HR/Controls/Assessment/ProfileHeroControl.xaml.cs`
64. `HR/Controls/CertificatesCard.xaml`
65. `HR/Controls/CertificatesCard.xaml.cs`
66. `HR/Controls/Chart.xaml`
67. `HR/Controls/Chart.xaml.cs`
68. `HR/Controls/CircularProgressBar.xaml`
69. `HR/Controls/CircularProgressBar.xaml.cs`
70. `HR/Controls/DepartmentCardControl.xaml`
71. `HR/Controls/DepartmentCardControl.xaml.cs`
72. `HR/Controls/Department/DepartmentContractsCard.xaml`
73. `HR/Controls/Department/DepartmentContractsCard.xaml.cs`
74. `HR/Controls/Department/DepartmentEvaluationsCard.xaml`
75. `HR/Controls/Department/DepartmentEvaluationsCard.xaml.cs`
76. `HR/Controls/Department/DepartmentFinanceCard.xaml`
77. `HR/Controls/Department/DepartmentFinanceCard.xaml.cs`
78. `HR/Controls/Department/DepartmentHeader.xaml`
79. `HR/Controls/Department/DepartmentHeader.xaml.cs`
80. `HR/Controls/Department/DepartmentKpiCard.xaml`
81. `HR/Controls/Department/DepartmentKpiCard.xaml.cs`
82. `HR/Controls/Department/DepartmentLeaderSidePanel.xaml`
83. `HR/Controls/Department/DepartmentLeaderSidePanel.xaml.cs`
84. `HR/Controls/Department/DepartmentProjectsCard.xaml`
85. `HR/Controls/Department/DepartmentProjectsCard.xaml.cs`
86. `HR/Controls/Department/DeptAchievementsCard.xaml`
87. `HR/Controls/Department/DeptAchievementsCard.xaml.cs`
88. `HR/Controls/Department/DeptRisksCard.xaml`
89. `HR/Controls/Department/DeptRisksCard.xaml.cs`
90. `HR/Controls/EmployeeRowControl.xaml`
91. `HR/Controls/EmployeeRowControl.xaml.cs`
92. `HR/Controls/EvaluationItem.xaml`
93. `HR/Controls/EvaluationItem.xaml.cs`
94. `HR/Controls/InsightItem.xaml`
95. `HR/Controls/InsightItem.xaml.cs`
96. `HR/Controls/KeyCompetenciesCard.xaml`
97. `HR/Controls/KeyCompetenciesCard.xaml.cs`
98. `HR/Controls/NeonNotification.xaml`
99. `HR/Controls/NeonNotification.xaml.cs`
100. `HR/Controls/NotchedBorder.xaml`
101. `HR/Controls/NotchedBorder.xaml.cs`
102. `HR/Controls/OrgChartBoard.cs`
103. `HR/Controls/OveralPerformance.xaml`
104. `HR/Controls/OveralPerformance.xaml.cs`
105. `HR/Controls/PerformanceMiniGauge.xaml`
106. `HR/Controls/PerformanceMiniGauge.xaml.cs`
107. `HR/Controls/PerformanceProgressCard.xaml`
108. `HR/Controls/PerformanceProgressCard.xaml.cs`
109. `HR/Controls/PhotoUploadControl.xaml`
110. `HR/Controls/PhotoUploadControl.xaml.cs`
111. `HR/Controls/ProfileCompletenessCard.xaml`
112. `HR/Controls/ProfileCompletenessCard.xaml.cs`
113. `HR/Controls/ProfileHeaderControl.xaml`
114. `HR/Controls/ProfileHeaderControl.xaml.cs`
115. `HR/Controls/QuickInsightsCard.xaml`
116. `HR/Controls/QuickInsightsCard.xaml.cs`
117. `HR/Controls/RecentEvaluationsCard.xaml`
118. `HR/Controls/RecentEvaluationsCard.xaml.cs`
119. `HR/Controls/ShiningStarsControl.xaml`
120. `HR/Controls/ShiningStarsControl.xaml.cs`
121. `HR/Controls/SideStatCardControl.xaml`
122. `HR/Controls/SideStatCardControl.xaml.cs`
123. `HR/Controls/SkillItem.xaml`
124. `HR/Controls/SkillItem.xaml.cs`
125. `HR/Controls/SkillsProficienciesCard.xaml`
126. `HR/Controls/SkillsProficienciesCard.xaml.cs`
127. `HR/Controls/SkillsTagsControl.xaml`
128. `HR/Controls/SkillsTagsControl.xaml.cs`
129. `HR/Controls/StatusBadgeControl.xaml`
130. `HR/Controls/StatusBadgeControl.xaml.cs`
131. `HR/Controls/StrengthAreaItem.xaml`
132. `HR/Controls/StrengthAreaItem.xaml.cs`
133. `HR/Controls/StrengthsAreasCard.xaml`
134. `HR/Controls/StrengthsAreasCard.xaml.cs`
135. `HR/Controls/SummaryCardControl.xaml`
136. `HR/Controls/SummaryCardControl.xaml.cs`
137. `HR.Core/Data/Entities/AssessmentAssignment.cs`
138. `HR.Core/Data/Entities/AssessmentEntities.cs`
139. `HR.Core/Data/Entities/AuthEntities.cs`
140. `HR.Core/Data/Entities/ChildEntities.cs`
141. `HR.Core/Data/Entities/Department.cs`
142. `HR.Core/Data/Entities/Document.cs`
143. `HR.Core/Data/Entities/Employee.cs`
144. `HR.Core/Data/Entities/EmployeeSupplement.cs`
145. `HR.Core/Data/Entities/Geo.cs`
146. `HR.Core/Data/Entities/InterviewRecord.cs`
147. `HR.Core/Data/Entities/LeaveRecord.cs`
148. `HR.Core/Data/Entities/Lookups.cs`
149. `HR.Core/Data/PersonnelConnection.cs`
150. `HR.Core/Data/PersonnelDbContext.cs`
151. `HR.Core/HR.Core.csproj`
152. `HR.Core/Services/Assessments/AssessmentAttemptScorer.cs`
153. `HR.Core/Services/Assessments/AssessmentModels.cs`
154. `HR.Core/Services/Assessments/AssessmentService.cs`
155. `HR.Core/Services/Assessments/ManagerAssessmentSeed.cs`
156. `HR.Core/Services/Assessments/PersonalityAssessmentCatalog.cs`
157. `HR.Core/Services/Assessments/SelfAssessmentCatalog.cs`
158. `HR.Core/Services/Auth/AppRoles.cs`
159. `HR.Core/Services/Auth/AuthService.cs`
160. `HR.Core/Services/Auth/LoginPolicy.cs`
161. `HR.Core/Services/Auth/PasswordHasher.cs`
162. `HR.Core/Services/Data/DashboardAggregator.cs`
163. `HR.Core/Services/Data/DashboardService.cs`
164. `HR.Core/Services/Data/DepartmentService.cs`
165. `HR.Core/Services/Data/EmployeeFormFields.cs`
166. `HR.Core/Services/Data/EmployeePhotos.cs`
167. `HR.Core/Services/Data/EmployeeService.cs`
168. `HR.Core/Services/Data/EmployeeValidator.cs`
169. `HR.Core/Services/Data/GeoService.cs`
170. `HR.Core/Services/Data/IDepartmentService.cs`
171. `HR.Core/Services/Data/IEmployeeService.cs`
172. `HR.Core/Services/Data/LeaveService.cs`
173. `HR.Core/Services/Data/LookupCache.cs`
174. `HR.Core/Services/Data/LookupResolver.cs`
175. `HR.Core/Services/Data/LookupStore.cs`
176. `HR.Core/Services/Data/OverviewFacts.cs`
177. `HR.Core/Services/Data/ProfileCompleteness.cs`
178. `HR.Core/Services/Data/ProfileInsights.cs`
179. `HR.Core/Services/Data/ProfileIssues.cs`
180. `HR.Core/Services/Data/SecurityLevels.cs`
181. `HR.Core/Services/Files/DocumentLinkService.cs`
182. `HR.Core/Services/Files/FileStorageService.cs`
183. `HR.Core/Services/Files/InterviewService.cs`
184. `HR.Core/Services/NationalCode.cs`
185. `HR.Core/Services/Org/OrgChartLayout.cs`
186. `HR.Core/Services/Org/OrgChartMapper.cs`
187. `HR/DB/Alter-AssessmentLevelSemantics.sql`
188. `HR/DB/DbScript.sql`
189. `HR/HR.csproj`
190. `HR/Models/AbilityItem.cs`
191. `HR/Models/AssessmentScoringEngine.cs`
192. `HR/Models/AssessmentTestModels.cs`
193. `HR/Models/DeptActivityItem.cs`
194. `HR/Models/EmployeeProfile.cs`
195. `HR/Models/FormInfrastructure.cs`
196. `HR/Models/IEmployeeSection.cs`
197. `HR/Models/InMemoryAssessmentCatalog.cs`
198. `HR/Models/InterestingItem.cs`
199. `HR/Models/Lookups.cs`
200. `HR/Models/SoftwareSkillItem.cs`
201. `HR/Pages/AddDepartmentPage.xaml`
202. `HR/Pages/AddDepartmentPage.xaml.cs`
203. `HR/Pages/AddEmployeePage.xaml`
204. `HR/Pages/AddEmployeePage.xaml.cs`
205. `HR/Pages/AssessmentEditorPage.xaml`
206. `HR/Pages/AssessmentEditorPage.xaml.cs`
207. `HR/Pages/AssessmentTestShellPage.xaml`
208. `HR/Pages/AssessmentTestShellPage.xaml.cs`
209. `HR/Pages/DashboardPage.xaml`
210. `HR/Pages/DashboardPage.xaml.cs`
211. `HR/Pages/DepartmentDetailPage.xaml`
212. `HR/Pages/DepartmentDetailPage.xaml.cs`
213. `HR/Pages/DepartmentsPage.xaml`
214. `HR/Pages/DepartmentsPage.xaml.cs`
215. `HR/Pages/EmployeeAssessmentCenterPage.xaml`
216. `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`
217. `HR/Pages/EmployeeListPage.xaml`
218. `HR/Pages/EmployeeListPage.xaml.cs`
219. `HR/Pages/EmployeOverview.xaml`
220. `HR/Pages/EmployeOverview.xaml.cs`
221. `HR/Pages/LeaveWindow.xaml`
222. `HR/Pages/LeaveWindow.xaml.cs`
223. `HR/Pages/LoginWindow.xaml`
224. `HR/Pages/LoginWindow.xaml.cs`
225. `HR/Pages/MainWindow.xaml`
226. `HR/Pages/MainWindow.xaml.cs`
227. `HR/Pages/OrgChartPage.xaml`
228. `HR/Pages/OrgChartPage.xaml.cs`
229. `HR/Pages/UsersPage.xaml`
230. `HR/Pages/UsersPage.xaml.cs`
231. `HR/Services/AssessmentDefinitionMapper.cs`
232. `HR/Services/Data/EmployeeMapper.cs`
233. `HR/Services/Data/IEmployeeChildMapper.cs`
234. `HR/Services/Data/LookupService.cs`
235. `HR/Services/Data/Mapping/AbilityChildMapper.cs`
236. `HR/Services/Data/Mapping/BackgroundChildMapper.cs`
237. `HR/Services/Data/Mapping/BankAccountChildMapper.cs`
238. `HR/Services/Data/Mapping/CitizenshipChildMapper.cs`
239. `HR/Services/Data/Mapping/CourseChildMapper.cs`
240. `HR/Services/Data/Mapping/EducationChildMapper.cs`
241. `HR/Services/Data/Mapping/FamilyChildMapper.cs`
242. `HR/Services/Data/Mapping/ForeignCooperationChildMapper.cs`
243. `HR/Services/Data/Mapping/ForeignRelativeChildMapper.cs`
244. `HR/Services/Data/Mapping/ForeignTravelChildMapper.cs`
245. `HR/Services/Data/Mapping/JobHistoryChildMapper.cs`
246. `HR/Services/Data/Mapping/LanguageChildMapper.cs`
247. `HR/Services/Data/Mapping/MapperHelpers.cs`
248. `HR/Services/Data/Mapping/OrganCooperationChildMapper.cs`
249. `HR/Services/Data/Mapping/OtherActivityChildMapper.cs`
250. `HR/Services/Data/Mapping/PersonFileChildMapper.cs`
251. `HR/Services/Data/Mapping/PhoneChildMapper.cs`
252. `HR/Services/Data/Mapping/RecruitmentChildMapper.cs`
253. `HR/Services/Data/Mapping/SacrificeChildMapper.cs`
254. `HR/Services/Data/Mapping/SelfAssessmentChildMapper.cs`
255. `HR/Services/Data/Mapping/WorkInterestChildMapper.cs`
256. `HR/Services/Data/SoftwareChildMapper.cs`
257. `HR/Services/ImagePicker.cs`
258. `HR/Services/IsLastItemToVisibilityConverter.cs`
259. `HR/Services/LookupBinder.cs`
260. `HR/Services/NotificationService.cs`
261. `HR/Services/SectionList.cs`
262. `HR/Services/ValidationHelper.cs`
263. `HR.slnx`
264. `HR.Tests/AppCompositionFactoryTests.cs`
265. `HR.Tests/AssessmentScoringIntegrityTests.cs`
266. `HR.Tests/AssessmentSeedTests.cs`
267. `HR.Tests/AssignmentTests.cs`
268. `HR.Tests/AuthFlowTests.cs`
269. `HR.Tests/AuthServiceFactoryLifetimeTests.cs`
270. `HR.Tests/AuthTests.cs`
271. `HR.Tests/DashboardServiceFactoryLifetimeTests.cs`
272. `HR.Tests/DashboardTests.cs`
273. `HR.Tests/DepartmentRulesTests.cs`
274. `HR.Tests/DirectManagerTests.cs`
275. `HR.Tests/EmployeeDeleteTests.cs`
276. `HR.Tests/EmployeeDepartmentFlowTests.cs`
277. `HR.Tests/EmployeeFileFlowTests.cs`
278. `HR.Tests/EmployeeFormFieldTests.cs`
279. `HR.Tests/EmployeeServiceFactoryLifetimeTests.cs`
280. `HR.Tests/EmployeeValidatorTests.cs`
281. `HR.Tests/FileStorageTests.cs`
282. `HR.Tests/GeoServiceFactoryLifetimeTests.cs`
283. `HR.Tests/GlobalUsings.cs`
284. `HR.Tests/HR.Tests.csproj`
285. `HR.Tests/InterviewTests.cs`
286. `HR.Tests/LeaveServiceFactoryLifetimeTests.cs`
287. `HR.Tests/LeaveTests.cs`
288. `HR.Tests/LookupCacheLifetimeTests.cs`
289. `HR.Tests/LookupSeedTests.cs`
290. `HR.Tests/NationalCodeTests.cs`
291. `HR.Tests/OrgChartLayoutTests.cs`
292. `HR.Tests/OrgChartMapperTests.cs`
293. `HR.Tests/OverviewFactsTests.cs`
294. `HR.Tests/PersonalityAssessmentTests.cs`
295. `HR.Tests/PhotoSelfAssessmentUpdateTests.cs`
296. `HR.Tests/ProfileCompletenessTests.cs`
297. `HR.Tests/ProfileInsightsTests.cs`
298. `HR.Tests/SecurityLevelTests.cs`
299. `HR.Tests/SelfAssessmentLevelTests.cs`
300. `HR.Tests/SqlServerFixture.cs`
301. `HR/Themes/DarkTheme.xaml`
302. `HR/Themes/EmployeeStyles.xaml`
End of inventory. Count = 302.

---

## Canonical finding ID index

This index is identical in all four reports. Full evidence is in `MASTER-FULL-SYSTEM-AUDIT.md`.

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
