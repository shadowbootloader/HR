# MASTER-PRIORITIZED-IMPLEMENTATION-ROADMAP-001

Practical sequence after TASK-MASTER-FULL-SYSTEM-AUDIT-001. Preserve working CRUD and visual design. Do not start a redesign. Do not duplicate in-flight DI finalization, Windows validation, DI lifetime tests, or Recovery R2.1 except where a roadmap item names those owners as dependencies.

Finding IDs and counts match the other three reports:

| Class | Count |
|---|---|
| BLOCKER | 10 |
| IMPORTANT | 32 |
| DEFERRED | 9 |
| UNCONFIRMED | 4 |

Overall readiness today: **NOT READY**.

Suggested owners are role labels for planning, not assignments of unpublished work.

Windows validation = WPF smoke on Windows. SQL Server validation = apply schema and run `HR.Tests` with `HR_TEST_SQL` against a **disposable** server.

---

## P0 — Must fix before production

### P0-1 Restore a single schema source and fixture path
- **Findings:** MFSA-001, MFSA-002, MFSA-031
- **Scope:** Make `SqlServerFixture`, README, login/document errors, and the committed SQL file agree. Replace machine-specific `CREATE DATABASE` paths. Remove seeded admin hash and sample employee PII from the installer script. Keep lookup/geo seed. Do not execute SQL in the documentation change itself; implementation is a later code/SQL task.
- **Dependencies:** None
- **Files:** `HR/DB/DbScript.sql`, `HR.Tests/SqlServerFixture.cs`, `README.md`, `HR/Pages/LoginWindow.xaml.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`
- **Acceptance:** Fresh disposable SQL Server can create `Personnel` from repo files only; `AppUser` empty after install; fixture finds the script; first launch offers bootstrap admin.
- **Tests:** `LookupSeedTests`; fixture initialize; login bootstrap.
- **Owner:** Backend / data
- **Windows:** No. **SQL Server:** Yes.

### P0-2 Enforce read authorization and Viewer redaction
- **Findings:** MFSA-003
- **Scope:** Require a signed-in session on employee reads. Viewer receives a reduced field set (no national code, bank, background, salary, documents). HR/Admin keep full file.
- **Dependencies:** P0-1 for SQL tests
- **Files:** `EmployeeService.cs`, `EmployeeListPage.xaml.cs`, `EmployeOverview.xaml.cs`, `DashboardService.cs`
- **Acceptance:** Viewer cannot retrieve bank or national code through service APIs.
- **Tests:** Auth flow SQL test extended for reads; Windows Viewer smoke.
- **Owner:** Security / backend
- **Windows:** Yes. **SQL Server:** Yes.

### P0-3 Guard assessment attempt save and hide take-test from Viewer
- **Findings:** MFSA-004, MFSA-039, MFSA-040
- **Scope:** `AccessGuard.RequirePeopleManagement()` in `SaveAttemptAsync`. Hide test start for Viewer. Gate `AssessmentEditorPage` on load.
- **Dependencies:** None
- **Files:** `AssessmentService.cs`, `EmployeeAssessmentCenterPage.xaml.cs`, `AssessmentEditorPage.xaml.cs`
- **Acceptance:** Viewer `SaveAttemptAsync` throws; Viewer cannot open the test shell.
- **Tests:** Assignment/auth SQL tests; Windows Viewer smoke.
- **Owner:** Security / assessments
- **Windows:** Yes. **SQL Server:** Yes.

### P0-4 Restore leave UI and fix overlap
- **Findings:** MFSA-005, MFSA-006, MFSA-027 (document HR-direct model)
- **Scope:** Uncomment/restore `LeaveBtn` with existing visual style. Keep Viewer hidden. Reject intersecting non-cancelled leave ranges. Do not build a full approval engine in P0; document HR-direct register as current product behavior.
- **Dependencies:** None
- **Files:** `EmployeeRowControl.xaml`, `EmployeeRowControl.xaml.cs`, `LeaveService.cs`, `LeaveTests.cs`
- **Acceptance:** HR can register and end leave from the row; overlapping future leave is rejected.
- **Tests:** `LeaveTests` overlap cases; Windows leave smoke.
- **Owner:** Leave / UI
- **Windows:** Yes. **SQL Server:** Yes.

### P0-5 Stop unauthorized seed writes
- **Findings:** MFSA-007
- **Scope:** `EnsureHeadquartersAsync` and assessment ensure methods require people management, or run once at startup after Admin/HR login. List/read methods become read-only.
- **Dependencies:** P0-3
- **Files:** `DepartmentService.cs`, `OrgChartPage.xaml.cs`, `AssessmentService.cs`
- **Acceptance:** Viewer opening org chart or assessment center does not insert rows.
- **Tests:** SQL test with Viewer session; row counts unchanged.
- **Owner:** Backend
- **Windows:** Yes. **SQL Server:** Yes.

### P0-6 Last-admin invariant on role change
- **Findings:** MFSA-008
- **Scope:** `AssignRolesAsync` refuses to leave zero active admins. Optionally block deactivating the last other admin.
- **Dependencies:** None
- **Files:** `AuthService.cs`, `UsersPage.xaml.cs`, `AuthFlowTests.cs`
- **Acceptance:** Sole admin cannot be demoted.
- **Tests:** Auth SQL test.
- **Owner:** Security
- **Windows:** Yes. **SQL Server:** Yes.

### P0-7 Retain evaluation and leave history
- **Findings:** MFSA-009
- **Scope:** Production hard delete either forbidden or archives attempts/leave/interviews first. Soft delete remains the normal path. Restrict hard delete to Admin if it remains.
- **Dependencies:** P0-1 (FK/cascade changes need schema)
- **Files:** `EmployeeService.HardDeleteAsync`, `DbScript.sql` / future migration, `EmployeeDeleteTests.cs`, `EmployeeRowControl.xaml.cs`
- **Acceptance:** Hard delete cannot silently destroy assessment history.
- **Tests:** Delete tests updated; SQL Server.
- **Owner:** Data integrity
- **Windows:** Yes. **SQL Server:** Yes.

### P0-8 Make employee save and interview persist atomic
- **Findings:** MFSA-010, MFSA-026
- **Scope:** Persist interviews in the same application operation as employee save. Prefer append/update over replace-all.
- **Dependencies:** None
- **Files:** `AddEmployeePage.xaml.cs`, `InterviewInfo.xaml.cs`, `InterviewService.cs`, `EmployeeService.cs`
- **Acceptance:** Interview persist failure does not leave a newly created employee without a clear rollback or explicit partial-save state; adding an interview does not drop prior interviews.
- **Tests:** `InterviewTests` extended; Windows save smoke.
- **Owner:** Employee lifecycle
- **Windows:** Yes. **SQL Server:** Yes.

---

## P1 — Required for reliable operation

### P1-1 Pass the DbContext factory through remaining UI call sites
- **Findings:** MFSA-011, MFSA-012
- **Scope:** After in-flight DI finalization, eliminate parameterless `DepartmentService` / `AssessmentService` / `EmployeeService` / `InterviewService` construction in pages. Do not redo DI lifetime design here.
- **Dependencies:** DI finalization (Morgan) and lifetime tests (Grok C)
- **Files:** Pages and controls listed in MFSA-012
- **Acceptance:** UI operations use the startup factory.
- **Tests:** Existing factory lifetime tests plus a call-site scan.
- **Owner:** DI (coordinate; do not duplicate)
- **Windows:** Yes. **SQL Server:** Optional.

### P1-2 Employee validation and deleted-record reads
- **Findings:** MFSA-014, MFSA-015, MFSA-016, MFSA-042
- **Scope:** Require father name; require supplement on create; `GetByIdAsync` hides deleted by default; UI national-code check includes deleted owners.
- **Dependencies:** P0-2
- **Files:** `EmployeeService.cs`, `EmployeeValidator.cs`, `AddEmployeePage.xaml.cs`
- **Acceptance:** Deleted files are not editable by default; blank father name fails in Persian; create without job data fails.
- **Tests:** Validator and employee flow SQL tests.
- **Owner:** Employee lifecycle
- **Windows:** Yes. **SQL Server:** Yes.

### P1-3 File promote inside the save transaction / compensate
- **Findings:** MFSA-018, MFSA-036
- **Scope:** Do not leave promoted files after rollback. Reject rooted stored paths.
- **Dependencies:** P0-8
- **Files:** `EmployeeService.cs`, `DocumentLinkService.cs`, `FileStorageService.cs`
- **Acceptance:** Failed save does not orphan promoted files; rooted paths rejected.
- **Tests:** `FileStorageTests`; employee file flow SQL tests.
- **Owner:** Files
- **Windows:** Yes. **SQL Server:** Yes.

### P1-4 Session revalidation and login message unification
- **Findings:** MFSA-019, MFSA-020, MFSA-037
- **Scope:** Generic login failure for inactive users; re-read `IsActive`/roles on guarded calls; serialize initial admin create.
- **Dependencies:** P0-6
- **Files:** `AuthService.cs`, `LoginPolicy.cs`, `AccessGuard`
- **Acceptance:** Deactivated user cannot complete a subsequent write; inactive login message matches unknown user.
- **Tests:** `AuthTests`, `AuthFlowTests`.
- **Owner:** Security
- **Windows:** Yes. **SQL Server:** Yes.

### P1-5 Department officer validation and concurrency tokens
- **Findings:** MFSA-022, MFSA-029, MFSA-030
- **Scope:** Validate manager/deputy/cashier; add rowversion on Employee/Department/AppUser; align CardNumber unique index in EF.
- **Dependencies:** P0-1
- **Files:** `DepartmentService.cs`, entities, `PersonnelDbContext.cs`, schema script
- **Acceptance:** Invalid officer rejected; concurrent edit fails closed; duplicate card rejected by model-created and script-created databases.
- **Tests:** Department rules; concurrency test.
- **Owner:** Data
- **Windows:** Optional. **SQL Server:** Yes.

### P1-6 Assessment submit errors and server score display
- **Findings:** MFSA-023, MFSA-024, MFSA-025
- **Scope:** try/catch on submit; show persisted score; stop mutating definitions on read (move seed to P0-5). Versioning can start as a stored definition hash on the attempt.
- **Dependencies:** P0-3, P0-5
- **Files:** `EmployeeAssessmentCenterPage.xaml.cs`, `AssessmentService.cs`
- **Acceptance:** Failed save shows an error; displayed score equals stored score.
- **Tests:** Scoring integrity; Windows assessment smoke.
- **Owner:** Assessments
- **Windows:** Yes. **SQL Server:** Yes.

### P1-7 Soft-delete closes leave; dashboard consistency
- **Findings:** MFSA-028
- **Scope:** Soft delete ends or cancels covering leave.
- **Dependencies:** P0-4
- **Files:** `EmployeeService.SoftDeleteAsync`, `LeaveService.cs`
- **Acceptance:** Deleted employee is not on leave today.
- **Tests:** Leave + delete SQL tests.
- **Owner:** Leave
- **Windows:** Yes. **SQL Server:** Yes.

### P1-8 Logging and safe error UI
- **Findings:** MFSA-034, MFSA-035
- **Scope:** File logger; generic unhandled-exception dialog.
- **Dependencies:** None
- **Files:** `App.xaml.cs`, new logger helper
- **Acceptance:** Failures write a log; UI does not show SQL text.
- **Tests:** Unit test for message sanitizer; Windows smoke.
- **Owner:** Operations
- **Windows:** Yes. **SQL Server:** No.

### P1-9 Test fixture must not drop a shared `Personnel` database
- **Findings:** MFSA-033
- **Scope:** Dedicated test database name; explicit allow flag to drop.
- **Dependencies:** P0-1
- **Files:** `SqlServerFixture.cs`, `README.md`
- **Acceptance:** Fixture refuses to drop unless allowed.
- **Tests:** Fixture unit/integration.
- **Owner:** Test infrastructure
- **Windows:** No. **SQL Server:** Yes.

### P1-10 Honest department metrics
- **Findings:** MFSA-032
- **Scope:** Do not display spend/leadership as zero when unimplemented. Keep layout.
- **Dependencies:** None
- **Files:** `DepartmentDetailPage.xaml.cs`
- **Acceptance:** Unmeasured metrics show unavailable, not 0.
- **Tests:** Windows visual check.
- **Owner:** UI
- **Windows:** Yes. **SQL Server:** No.

---

## P2 — Important improvements

### P2-1 Employee change history
- **Findings:** MFSA-013
- **Scope:** Append-only log for department, position, salary, status, national code changes.
- **Dependencies:** P1-2
- **Files:** new entity/service, `EmployeeService.UpdateAsync`, schema
- **Acceptance:** Update writes actor, timestamp, old/new values.
- **Tests:** SQL history test.
- **Owner:** Employee lifecycle
- **Windows:** Optional. **SQL Server:** Yes.

### P2-2 Stable child identities on update
- **Findings:** MFSA-017
- **Scope:** Update children in place.
- **Dependencies:** P1-2
- **Files:** `EmployeeService.ReplaceChildren`
- **Acceptance:** Unchanged save keeps child PKs.
- **Tests:** Employee form field SQL tests.
- **Owner:** Employee lifecycle
- **Windows:** Yes. **SQL Server:** Yes.

### P2-3 Link users to employees
- **Findings:** MFSA-021
- **Scope:** Optional employee picker on `UsersPage`.
- **Dependencies:** P0-2
- **Files:** `UsersPage.xaml(.cs)`, `AuthService.CreateUserAsync`
- **Acceptance:** Created user can store `EmployeeId`.
- **Tests:** Auth SQL test.
- **Owner:** Security / UI
- **Windows:** Yes. **SQL Server:** Yes.

### P2-4 Replace magic gender IDs
- **Findings:** MFSA-038
- **Scope:** Rules keyed by stable codes/titles.
- **Dependencies:** P0-1
- **Files:** `EmployeeService.ValidateAsync`, seed contract test
- **Acceptance:** Rules follow seed titles, not undocumented IDs.
- **Tests:** Validator + lookup seed.
- **Owner:** Domain
- **Windows:** No. **SQL Server:** Yes.

### P2-5 Split employee detail reads
- **Findings:** MFSA-041
- **Scope:** Split query or sectional loads for edit/overview.
- **Dependencies:** P1-1
- **Files:** `EmployeeService.GetByIdAsync`
- **Acceptance:** Edit load stays correct with large child sets.
- **Tests:** SQL load test.
- **Owner:** Performance
- **Windows:** Yes. **SQL Server:** Yes.

### P2-6 CI for offline tests
- **Findings:** MFSA-051
- **Scope:** Workflow running `dotnet test` without SQL; optional SQL job on a disposable server.
- **Dependencies:** P0-1
- **Files:** new workflow
- **Acceptance:** PR/push runs offline tests.
- **Tests:** CI itself.
- **Owner:** Operations
- **Windows:** No. **SQL Server:** Optional.

---

## P3 — Future enhancements

| Task | Findings | Scope | Windows | SQL |
|---|---|---|---|---|
| Attendance module | MFSA-043 | New domain; do not overload leave | Yes | Yes |
| Candidate/ATS | MFSA-044 | New entities; keep employee interviews | Yes | Yes |
| Position catalog | MFSA-045 | Lookup table; keep current titles | Yes | Yes |
| Stronger passwords | MFSA-046 | Complexity/history | Yes | Yes |
| Implement or remove placeholder nav | MFSA-047 | Hide until real | Yes | No |
| WPF UI tests | MFSA-048 | Smoke automation | Yes | Yes |
| LookupCache composition | MFSA-049 | After DI settles | No | No |
| Connection trust documentation | MFSA-050 | Ops doc | No | No |
| Leave approval workflow | MFSA-027 | Only if product requires requests | Yes | Yes |

---

## Top 10 ordered tasks (execution order)

1. P0-1 Schema/fixture/docs alignment and clean installer script  
2. P0-2 Read authorization and Viewer redaction  
3. P0-3 Guard assessment attempts  
4. P0-4 Restore leave UI and interval overlap  
5. P0-6 Last-admin role invariant  
6. P0-5 Stop seed-on-read writes  
7. P0-8 Atomic employee + interview save  
8. P0-7 Retain assessment/leave history on delete  
9. P1-4 Session revalidation and login message unification  
10. P1-9 / P1-8 Fixture safety and logging  

P0-1 unblocks honest SQL verification. Security and leave follow because they are user-visible production failures. DI call-site cleanup waits on the in-flight DI owners.

---

## Out of scope for this roadmap

- Recovery Phase 3
- Changing `FeatureEnabled`
- Redesigning the WPF visual language
- Duplicating Morgan / Martin / Grok C / Grok B assignments
- Executing SQL as part of this audit delivery

---

## Canonical finding ID index

This index is identical in all four reports. Full evidence is in `MASTER-FULL-SYSTEM-AUDIT.md`.

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
