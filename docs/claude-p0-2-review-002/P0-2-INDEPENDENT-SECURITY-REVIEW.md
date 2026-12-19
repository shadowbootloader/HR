# P0-2 Employee Read Authorization — Independent Security Review (002)

- **Reviewed commit:** `03caf4df5db157660a6eaa87543f8d793ec3c564` (branch `p0/p0-2-orgchart-read-authorization-002`)
- **Parent (verified):** `1b4343de89d9b2d334a12177cd6f7a5dd2dbc427` (branch `p0/p0-2-employee-read-authorization-001`; its parent is `1a38235`, P0-3)
- **Official recovery baseline:** `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` — verified ancestor of the target. Note: `baseline..target` also contains DI/test-fixture/P0-3 commits (8 commits, 56 files); only P0-2 changes (`1a38235..03caf4d`) were judged for P0-2 intent, the rest read as context.
- **Method:** read-only static review of `git archive 03caf4d`. **No code was compiled or executed; no .NET SDK, no database, no Windows runtime validation.** Every "confirmed" below means *confirmed by reading the code against documented EF Core/C# semantics*, not by running it. Offline tests were not run.

## Verdict: **REJECT**

| Severity | Count |
|---|---|
| Blocker | 1 |
| Important | 5 |
| Deferred | 5 |

The rejection rests on B-1: the redaction that P0-2 introduces can be skipped for repeated references to the same person. The fix is small; the other findings are listed so they can be resolved in the same revision.

---

## What was verified as sound
- **Signed-out access:** every public read in `EmployeeService` (GetAll, GetById, GetByNationalCode, GetByPersonnelCode, Search, ListDirectManagerOptions, ExistsPersonnelCode), `DepartmentService` (GetAll, GetById, GetTree, ExistsTitle, ListMembers, CountMembers), `DashboardService.GetAsync`, `ProfileCompletenessReader.ReadAllAsync`, `InterviewService.ListAsync`, `OrgChartService.LoadAsync/LoadRedactedGraphsAsync` calls `EmployeeReadAccess.RequireAuthenticated()` **before** a context is created. Enforcement is at service level, not UI.
- **NationalCode search:** `SearchAsync` only matches NationalCode when `CanReadFullEmployeeFile`; `GetByNationalCodeAsync` requires full file.
- **OrgChart UI:** `OrgChartPage` and `DepartmentDetailPage.LoadChartAsync` now go through `OrgChartService`; no `EmployeeSupplements`/`db.Employees` query remains in either page (grep). Snapshot projection (`OrgChartService.Map`, l.145-178) emits only names, titles, logo/portrait path, deleted flag — no restricted field leaves in the public snapshot.
- Interview notes/transcript/audio are nulled for Viewer (`EmployeeReadAccess.Apply(IEnumerable<InterviewRecord>)`, l.69-81).

---

## BLOCKER

### B-1 — Redaction is skipped for the 2nd+ object that represents an already-redacted person
- **File/method:** `HR.Core/Services/Auth/EmployeeReadAccess.cs` — `Redact(Employee?, HashSet<Guid>)` l.83-140, specifically l.88 `if (employee.EmployeeId != Guid.Empty && !visited.Add(employee.EmployeeId)) return;`; callers `Apply(IEnumerable<Employee>)` l.39-47, `Apply(Department)` l.49-58, `Apply(IEnumerable<Department>)` l.60-67 (new `visited` per department, but one shared set inside a department), and `OrgChartService.ApplyReadPolicy` l.136-143.
- **Reasoning:** `visited` is keyed by `EmployeeId`, intended to stop cycles. But all reads use `.AsNoTracking()` (EmployeeService l.69/160/172/184/215, DepartmentService, OrgChartService l.89/123) and the context has no `QueryTrackingBehavior`/`AsNoTrackingWithIdentityResolution` (grep, none). EF Core no-tracking queries do **not** perform identity resolution: the same person that appears in several rows/navigations is materialized as **different objects with the same `EmployeeId`**. The first object is redacted; every later object returns early at l.88 and keeps `NationalCode`, `BirthCertificateNumber`, `InsuranceNumber`, `BankAccounts`, `BackgroundRecords`, `RelatedPersons`, `ForeignRelatives`, all file links and `Supplement.Salary`.
- **Exploit/failure scenarios (Viewer session):**
  1. `DepartmentService.GetByIdAsync` (l.83-97): one person is Manager *and* CashCustodian (or Deputy) of a department → `Apply(department)` redacts `Manager`, then returns early for `CashCustodian` (same id) → CashCustodian object carries the full `NationalCode`.
  2. `DepartmentService.GetAllAsync` (l.63-80) → `Apply(IEnumerable<Department>)`: the set is per department, so a manager of two departments is redacted in each; but within `EmployeeReadAccess.Apply(IEnumerable<Employee>)` over `GetAllAsync`/`SearchAsync` rows, any employee that is also reachable as a nested `Supplement.DirectManager` object (included by other callers/`OrgChartService`) is skipped.
  3. `OrgChartService.ApplyReadPolicy` l.140-142: `graphs.People.Select(i => i.DirectManager)` yields one object **per subordinate**; a manager with ≥2 reports is redacted once, the other instances (including `Supplement.Salary`, `BankAccounts`, `NationalCode`) stay intact in `LoadRedactedGraphsAsync()` results (`internal`, visible to `HR` and `HR.Tests`).
- **Impact:** Service-boundary redaction for Viewer is defeated under ordinary data (a manager with two reports; a person in two department roles). Today's pages mostly do not render these fields, so exposure is via returned objects, not visible UI — but P0-2's contract is the service boundary.
- **Why tests miss it:** `OrgChartAuthorizationTests.SeedAsync` and `EmployeeReadAuthorizationTests` seed exactly one subordinate per manager and one department role per person, so each `Apply` call only ever sees one object per id.
- **Recommended correction:** make the cycle guard reference-based: `new HashSet<Employee>(ReferenceEqualityComparer.Instance)` (or drop the guard — the graph depth is bounded: Employee→Supplement→DirectManager, no back-reference is loaded). Add tests with (a) a manager with two reports, (b) one person as Manager+CashCustodian, (c) a manager of two departments.
- **Status:** **Confirmed by code reading and EF Core documented behaviour; not executed.** An in-memory-provider test (same no-tracking pipeline) can reproduce it offline.

---

## IMPORTANT

### I-1 — Viewer redaction list is incomplete and inconsistent
- **File/method:** `EmployeeReadAccess.Redact` l.83-140 vs `EmployeeService.GetByIdAsync` includes (l.75-162).
- **Not redacted for Viewer:** `Addresses` (home address text), `PhoneNumbers`, `Citizenships`, `ForeignTravels`, `HiringRecords`, `SacrificeRecords` (includes `Amount`), `EmploymentHistories`, `OrganizationCooperations`, `OtherActivities`, `Employee.Description`, `FatherName`, `BirthDate`, `ExemptionType/ExemptionReason`, `Supplement.StartDate/EndDate/InsuranceType`, `Courses`/`Educations` descriptions, `SelfAssessment` (10 scores), `Leaves`. `ForeignRelatives` and `BackgroundRecords` *are* redacted, which makes `ForeignTravels`, `Citizenships`, `HiringRecords` and `SacrificeRecords` (same security-clearance class of data) inconsistent.
- **Appropriateness of currently visible fields (policy opinion, for Architect decision):** email, portrait, position, personnel code, department: acceptable directory data. Phone: acceptable only if business phone — `PhoneNumber` has no business/personal flag beyond type. **Home address and date of birth are personal data and should be redacted for Viewer** unless the Architect decides otherwise. Sacrifice amounts, foreign travel, citizenship, hiring records: should be redacted (same class as ForeignRelatives). Leave data: acceptable as availability (type/dates only, no reason field exists). Assessment scores and `SelfAssessment`: P0-3 policy decision.
- **Impact:** Viewer receives sensitive personal/financial data through `GetByIdAsync`.
- **Correction:** switch to an allow-list projection for Viewer (preferred) or extend `Redact` with the collections above; add one test per field.
- **Status:** Confirmed (source). Policy items require Architect decision.

### I-2 — Soft-deleted employees are readable by Viewer
- **File/method:** `EmployeeService.GetByIdAsync` l.75-162 (no `IsDeleted` filter, no role check); `GetAllAsync(bool includeDeleted)` l.48-71 (caller-controlled flag, not role-gated); UI callers pass `includeDeleted: true` (`EmployeeListPage.LoadEmployeesAsync`, `DepartmentDetailPage.LoadStaffAsync`).
- **Scenario:** Viewer opens Employees → sees deleted employees (rows only hide the restore buttons); or calls `GetByIdAsync(deletedId)` → redacted but still populated file.
- **Impact:** Record-lifecycle bypass: "deleted" data stays visible to the least-privileged role.
- **Correction:** in `GetAllAsync` ignore `includeDeleted` unless `CanReadFullEmployeeFile`; in `GetByIdAsync` add `!IsDeleted` for non-managers.
- **Status:** Confirmed (source). Whether Viewer should see deleted rows is a policy call — flagged because it contradicts the soft-delete semantics.

### I-3 — Assessment and leave reads still have no authentication check
- **File/method:** `AssessmentService.HistoryAsync` (l.305), `ScoreAveragesAsync` (l.331), `RecentAsync` (l.346), `PendingAsync` (l.187), `ListAsync` (l.130), `GetByCodeAsync` (l.143); `LeaveService.OpenAsync` (l.63). Only writes carry `AccessGuard`.
- **Scenario:** a signed-out caller (or any code path before login) with a factory/context obtains per-employee attempt scores, levels and submission dates by employee id; `LeaveService.OpenAsync` returns an employee's open leave.
- **Impact:** Per-employee evaluation data readable without a session; inconsistent with P0-2's "no employee data without a session". Self-assessment rows are excluded by code but all other attempts are returned.
- **Correction:** add `EmployeeReadAccess.RequireAuthenticated()` (and a Viewer policy decision) to those methods; add signed-out tests.
- **Status:** Confirmed (source). May overlap P0-3 scope — Architect to assign.

### I-4 — OrgChart read path performs an unauthorized write for Viewer
- **File/method:** `OrgChartService.LoadAsync(ensureHeadquarters: true)` l.44-54 → `DepartmentService.EnsureHeadquartersAsync` (`DepartmentService.cs` l.47-61, no `AccessGuard.RequirePeopleManagement()`); caller `OrgChartPage.xaml.cs:30`.
- **Scenario:** a Viewer (or any signed-in role) opens the org-chart page on a database without the HQ department → a `Department` row is inserted and saved.
- **Impact:** write authorization bypass through a "read" entry point; the new test `LoadAsync_EnsureHeadquarters_CreatesTheRootDepartmentOnce` documents the behaviour but not who may trigger it.
- **Correction:** guard `EnsureHeadquartersAsync` (HR/Admin) and have `LoadAsync` skip creation for Viewer, or seed HQ at startup/migration.
- **Status:** Confirmed (source).

### I-5 — Test adequacy gaps (new tests partly assert source text, not behaviour)
- `EmployeeReadAuthorizationTests.EmployeeUiPages_KeepServiceReadsAndDoNotReintroduceNationalCodeForViewer` and `OrgChartAuthorizationTests.OrgChartPages_DoNotQueryPersonnelDbContextForEmployees` only `Contains/DoesNotContain` strings in `.xaml.cs` files — they pass for any code that keeps those literals.
- Service-level tests are genuine (EF InMemory via `OfflinePersonnelDbContext`, real `EmployeeService`/`DepartmentService`/`OrgChartService`, role set via `AuthSession.SignIn`), which is good; but missing adversarial cases: duplicate-instance people (B-1), deleted employees (I-2), every non-redacted collection (I-1), role-less authenticated user, role switch mid-session, `GetByIdAsync(includeDetails:false)` for Viewer, `Apply(IEnumerable<Department>)` with shared persons, signed-out assessment/leave reads (I-3), Viewer calling `EnsureHeadquarters` (I-4), `GetTreeAsync`.
- All these classes carry `[Collection("AuthSession")]`, which binds them to `SqlServerFixture` (collection fixture); they are therefore not purely offline — the fixture was hardened in this baseline to fail closed, but an operator must still confirm it does not touch `Personnel` before running them. Not run here.
- **Status:** Confirmed (source).

---

## DEFERRED

- **D-1 Session freshness:** `AuthSession.Current` (`AppRoles.cs` l.40-46) is a plain static set at login; `CurrentUser.Roles` is a snapshot. No idle timeout, no re-validation of `IsActive`/roles (grep for Timeout/Idle/Revalidate in `HR`, `HR.Core`: nothing). A deactivated user or a user whose role was reduced keeps the old privileges until logout/restart; `SignOut()` racing with an in-flight async continuation is not synchronised. Desktop single-user model limits exposure. Runtime verification needed; Architect decision on timeout/re-check.
- **D-2 No self-scope / no employee role:** `AppRoles.All = {Admin, Hr, Viewer}`; `CurrentUser.EmployeeId` exists but no read path uses it. Every signed-in user can read the whole directory. Acceptable only if that is the intended model.
- **D-3 Role-less sessions:** `ToCurrent` (`AuthService.cs` ~l.297-313) permits `Roles` empty; `RequireAuthenticated` only checks `Current != null`, so a user with no role reads like a Viewer. Suggest rejecting login with no roles.
- **D-4 Viewer aggregates:** `DashboardService.GetAsync` (l.34+) exposes per-person `BirthDate`-derived data, leave types/dates, and assessment attempts with employee names/scores to Viewer; `ProfileCompletenessReader` exposes which profile items are missing. Policy decision (ties to I-1/I-3).
- **D-5 Remaining UI direct context reads (reviewed, no sensitive bypass found):** `EmployeOverview.ReadCompletenessAsync`, `EmployeeListPage.ApplyRosterMetricsAsync`, `BasicInfo.LoadExemptionMapAsync` (lookup tables only), `AddEmployeePage` lookups. Lookup/exemption maps are reference data; completeness goes through the guarded reader. `AddEmployeePage` loads `GetByIdAsync(includeDetails:true)` for any role — a Viewer reaching it would hold a redacted entity; `UpdateAsync` is write-guarded, but a redacted entity must never be saved back (no guard besides the role).

---

## Files inspected
`HR.Core/Services/Auth/EmployeeReadAccess.cs`, `AppRoles.cs` (AuthSession/AccessGuard), `AuthService.cs`, `LoginPolicy.cs`; `HR.Core/Services/Data/EmployeeService.cs`, `DepartmentService.cs`, `DashboardService.cs`, `ProfileCompleteness.cs`, `LeaveService.cs`; `HR.Core/Services/Files/InterviewService.cs`; `HR.Core/Services/Org/OrgChartService.cs`; `HR.Core/Services/Assessments/AssessmentService.cs`; entities `Employee`, `EmployeeSupplement`, `ChildEntities`, `InterviewRecord`, `LeaveRecord`; `HR.Core/Data/PersonnelDbContext.cs`; UI `OrgChartPage`, `DepartmentDetailPage` (diff `1b4343d..03caf4d`), `EmployeeListPage`, `EmployeOverview`, `BasicInfo`; tests `EmployeeReadAuthorizationTests`, `OrgChartAuthorizationTests`, `OfflinePersonnelDbContext`.

## Not verified / limitations
- Nothing was compiled or run (no .NET SDK in the review environment); all tests are unexecuted. B-1 relies on EF Core's documented no-tracking identity behaviour and should be reproduced with a duplicate-instance test.
- No database or Windows runtime validation; session behaviour (D-1) and UI rendering paths not exercised.
- Branches outside the P0-2 chain (other agents) were not reviewed or modified.
