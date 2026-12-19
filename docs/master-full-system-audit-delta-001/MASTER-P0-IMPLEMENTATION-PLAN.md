# MASTER-P0-IMPLEMENTATION-PLAN-001

Practical P0 sequence after TASK-MASTER-FULL-SYSTEM-AUDIT-DELTA-001. Preserve working CRUD and visual design. Do not start a redesign. Do not duplicate in-flight DI or Recovery ownership except where this plan names those branches as dependencies.

Finding IDs, statuses, and counts match `MASTER-FINDING-STATUS-MATRIX.md` and `MASTER-UPDATED-PRODUCT-READINESS.md`:

| Status | Count |
|---|---|
| OPEN | 48 |
| PARTIALLY FIXED | 2 |
| FIXED IN CANDIDATE BRANCH | 1 |
| FIXED AND VALIDATED | 0 |
| SUPERSEDED | 0 |
| NOT VERIFIED | 4 |
| **Total** | **55** |

Overall readiness today: **NOT READY**.

Integrated baseline: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.

Suggested owners are role labels for planning, not assignments of unpublished work.

Windows validation = WPF smoke on Windows. SQL Server validation = apply schema and run tests against a **disposable** database that is not `Personnel`. This plan does not authorize SQL execution, LocalDB, migrations, `Personnel` access, or `FeatureEnabled` changes.

---

## 1. What candidate branches already address

| Item | Status | Candidate | P0 implication |
|---|---|---|---|
| MFSA-012 UI factory call sites | FIXED IN CANDIDATE BRANCH | `efce1222099447df2d2efaa723c230e63fc041a8` | Do not re-implement call-site routing. Merge and validate that SHA (or a descendant that still contains it). `2f031841` and `413bb9ad` are not sufficient. |
| MFSA-018 file promote vs commit | PARTIALLY FIXED | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` | Recovery owners keep the journal path. Default `FeatureEnabled` is false, so P0 still needs a legacy-path decision if the flag stays off. Do not flip the flag in unrelated P0 work. |
| MFSA-031 migration pipeline | PARTIALLY FIXED | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` | Journal migration exists on the Recovery candidate. Personnel install is still the dump. P0-1 remains a schema/docs/fixture task. |
| Isolated DI SQL fixture | Does not close MFSA-001 or MFSA-033 | `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` | Keep as DI test infrastructure. Still repair `SqlServerFixture`. |
| MFSA-011 composition root | OPEN | DI candidates add factory constructors only | Still P1 after call-site merge. |
| All 10 blockers | OPEN | None of the four commits close a blocker | P0-1 through P0-8 remain mandatory. |

---

## 2. Still-open P0 blockers

P0 remains the previous blocker set. No blocker moved to FIXED AND VALIDATED.

| P0 | Findings | Current status |
|---|---|---|
| P0-1 Schema / fixture / docs | MFSA-001, MFSA-002, MFSA-031 | MFSA-001 OPEN, MFSA-002 OPEN, MFSA-031 PARTIALLY FIXED on Recovery candidate only |
| P0-2 Read authorization | MFSA-003 | OPEN |
| P0-3 Assessment attempt guard | MFSA-004, MFSA-039, MFSA-040 | OPEN |
| P0-4 Leave UI and overlap | MFSA-005, MFSA-006, MFSA-027 | OPEN |
| P0-5 Seed-on-read writes | MFSA-007 | OPEN |
| P0-6 Last-admin invariant | MFSA-008 | OPEN |
| P0-7 History retention | MFSA-009 | OPEN |
| P0-8 Atomic employee + interview save | MFSA-010, MFSA-026 | OPEN |

---

## 3. P0 tasks

### P0-1 Restore a single schema source and fixture path

- **Findings:** MFSA-001 OPEN, MFSA-002 OPEN, MFSA-031 PARTIALLY FIXED (Recovery candidate journal migration only)
- **Already addressed in candidates:** Isolated DI fixture `DiLifetimeSqlFixture.FindScript` on `413bb9ad` looks for `HR/DB/DbScript.sql` and skips dump `CREATE DATABASE` batches. Recovery R2.1 adds `JournalSchema` EF migration. Neither changes `SqlServerFixture`, README, `LoginWindow`, or `DbScript.sql`.
- **Still open:** Legacy fixture and operator docs still require missing `LastPersonnel.sql`. Dump still has machine paths, admin hash, and sample PII. Personnel databases still have no full upgrade pipeline.
- **Scope:** Make `SqlServerFixture`, README, login/document errors, and the committed SQL file agree. Replace machine-specific `CREATE DATABASE` paths. Remove seeded admin hash and sample employee PII from the installer script. Keep lookup/geo seed. Do not treat the isolated DI fixture as the product installer. Do not apply Recovery migrations as a substitute for a clean personnel installer. Do not execute SQL in a documentation change.
- **Dependencies:** None for the installer/docs/fixture repair. Recovery journal migration remains a Recovery-owner follow-up after P0-1 names one personnel schema source.
- **Affected files:** `HR/DB/DbScript.sql`, `HR.Tests/SqlServerFixture.cs`, `README.md`, `HR/Pages/LoginWindow.xaml.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`. Isolated fixture `HR.Tests/DiLifetimeSqlFixture.cs` stays on its candidate until reviewed.
- **Acceptance:** Fresh disposable SQL Server can create the HR database from repo files only; `AppUser` empty after install; `SqlServerFixture` finds the committed script; first launch offers bootstrap admin. README no longer names a missing file.
- **Required tests:** Fixture initialize using only repo files; `LookupSeedTests`; login bootstrap. Isolated DI fixture safety tests remain separate.
- **Owner:** Backend / data
- **Windows:** No. **SQL Server:** Yes, isolated disposable server. Not `Personnel`. Not LocalDB for this plan.

### P0-2 Enforce read authorization and Viewer redaction

- **Findings:** MFSA-003 OPEN
- **Already addressed in candidates:** Nothing. DI commits only change `new EmployeeService(_dbContextFactory)`.
- **Still open:** `GetAllAsync` / `GetByIdAsync` / `SearchAsync` have no `AccessGuard`. List still maps `NationalCode`.
- **Scope:** Require a signed-in session on employee reads. Viewer receives a reduced field set (no national code, bank, background, salary, documents). HR/Admin keep full file.
- **Dependencies:** P0-1 for SQL tests
- **Affected files:** `HR.Core/Services/Data/EmployeeService.cs`, `HR/Pages/EmployeeListPage.xaml.cs`, `HR/Pages/EmployeOverview.xaml.cs`, `HR.Core/Services/Data/DashboardService.cs`
- **Acceptance:** Viewer cannot retrieve bank or national code through service APIs.
- **Required tests:** Auth flow SQL test extended for reads; Windows Viewer smoke.
- **Owner:** Security / backend
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-3 Guard assessment attempt save and hide take-test from Viewer

- **Findings:** MFSA-004 OPEN, MFSA-039 OPEN, MFSA-040 OPEN
- **Already addressed in candidates:** `efce1222` injects the factory into assessment center and editor. `SaveAttemptAsync` still has no guard. Viewer rows remain clickable. Editor still has no load-time role gate.
- **Still open:** Unauthorized attempt persist; Viewer take-test; editor defense in depth.
- **Scope:** `AccessGuard.RequirePeopleManagement()` in `SaveAttemptAsync`. Hide test start for Viewer. Gate `AssessmentEditorPage` on load.
- **Dependencies:** Prefer landing after DI hardening merge so edits sit on factory-injected pages. Not blocked on Recovery.
- **Affected files:** `HR.Core/Services/Assessments/AssessmentService.cs`, `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs`, `HR/Pages/AssessmentEditorPage.xaml.cs`
- **Acceptance:** Viewer `SaveAttemptAsync` throws; Viewer cannot open the test shell; editor shows unauthorized on load.
- **Required tests:** Assignment/auth SQL tests; Windows Viewer smoke.
- **Owner:** Security / assessments
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-4 Restore leave UI and fix overlap

- **Findings:** MFSA-005 OPEN, MFSA-006 OPEN, MFSA-027 OPEN (document HR-direct model)
- **Already addressed in candidates:** Nothing. Leave XAML and `LeaveService.cs` are identical on all four candidates. DI finalization left `LeaveBtn_Click` in place and did not restore the button.
- **Still open:** Leave unreachable; overlap only against today.
- **Scope:** Restore `LeaveBtn` with existing visual style. Keep Viewer hidden. Reject intersecting non-cancelled leave ranges. Do not build a full approval engine in P0; document HR-direct register as current product behavior.
- **Dependencies:** None
- **Affected files:** `HR/Controls/EmployeeRowControl.xaml`, `HR/Controls/EmployeeRowControl.xaml.cs`, `HR.Core/Services/Data/LeaveService.cs`, `HR.Tests/LeaveTests.cs`
- **Acceptance:** HR can register and end leave from the row; overlapping future leave is rejected.
- **Required tests:** `LeaveTests` overlap cases; Windows leave smoke.
- **Owner:** Leave / UI
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-5 Stop unauthorized seed writes

- **Findings:** MFSA-007 OPEN
- **Already addressed in candidates:** Nothing. `EnsureHeadquartersAsync` still writes with no guard on DI hardening (`efce1222` lines 47–61). `ListAsync` still seeds. `OrgChartPage` still ensures on load.
- **Still open:** Viewer org chart / assessment list can insert or rewrite rows.
- **Scope:** `EnsureHeadquartersAsync` and assessment ensure methods require people management, or run once at startup after Admin/HR login. List/read methods become read-only.
- **Dependencies:** P0-3
- **Affected files:** `HR.Core/Services/Data/DepartmentService.cs`, `HR/Pages/OrgChartPage.xaml.cs`, `HR.Core/Services/Assessments/AssessmentService.cs`
- **Acceptance:** Viewer opening org chart or assessment center does not insert rows.
- **Required tests:** SQL test with Viewer session; row counts unchanged.
- **Owner:** Backend
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-6 Last-admin invariant on role change

- **Findings:** MFSA-008 OPEN
- **Already addressed in candidates:** Nothing. `AuthService.cs` is identical on all four candidates. `DeleteUserAsync` still protects last admin; `AssignRolesAsync` does not.
- **Still open:** Sole admin can be demoted.
- **Scope:** `AssignRolesAsync` refuses to leave zero active admins. Optionally block deactivating the last other admin.
- **Dependencies:** None
- **Affected files:** `HR.Core/Services/Auth/AuthService.cs`, `HR/Pages/UsersPage.xaml.cs`, `HR.Tests/AuthFlowTests.cs`
- **Acceptance:** Sole admin cannot be demoted.
- **Required tests:** Auth SQL test.
- **Owner:** Security
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-7 Retain evaluation and leave history

- **Findings:** MFSA-009 OPEN
- **Already addressed in candidates:** Nothing. Recovery R2.1 `HardDeleteAsync` still removes attempts and leave. R2 report leaves hard delete to a later phase. `EmployeeDeleteTests` still assert history is gone. `DbScript.sql` CASCADE unchanged.
- **Still open:** Hard delete destroys assessment, leave, and interview history.
- **Scope:** Production hard delete either forbidden or archives attempts/leave/interviews first. Soft delete remains the normal path. Restrict hard delete to Admin if it remains.
- **Dependencies:** P0-1 (FK/cascade changes need a real schema source)
- **Affected files:** `HR.Core/Services/Data/EmployeeService.cs` `HardDeleteAsync`, schema script / future migration, `HR.Tests/EmployeeDeleteTests.cs`, `HR/Controls/EmployeeRowControl.xaml.cs`
- **Acceptance:** Hard delete cannot silently destroy assessment history.
- **Required tests:** Delete tests updated; isolated SQL Server.
- **Owner:** Data integrity
- **Windows:** Yes. **SQL Server:** Yes, isolated.

### P0-8 Make employee save and interview persist atomic

- **Findings:** MFSA-010 OPEN, MFSA-026 OPEN
- **Already addressed in candidates:** `efce1222` passes the factory into `InterviewInfo` / `InterviewService`. Persist still runs after `CreateAsync` / `UpdateAsync`. `ReplaceAsync` still deletes and reinserts interview rows.
- **Still open:** Split commit; replace-all interviews.
- **Scope:** Persist interviews in the same application operation as employee save. Prefer append/update over replace-all.
- **Dependencies:** Prefer DI hardening merge so interview persist already uses the factory. Recovery journal does not cover interview files in R2.1.
- **Affected files:** `HR/Pages/AddEmployeePage.xaml.cs`, `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`, `HR.Core/Services/Files/InterviewService.cs`, `HR.Core/Services/Data/EmployeeService.cs`
- **Acceptance:** Interview persist failure does not leave a newly created employee without a clear rollback or explicit partial-save state; adding an interview does not drop prior interviews.
- **Required tests:** `InterviewTests` extended; Windows save smoke.
- **Owner:** Employee lifecycle
- **Windows:** Yes. **SQL Server:** Yes, isolated.

---

## 4. Candidate-merge track (not a substitute for P0 blockers)

These items are already implemented on unmerged candidates. They are not P0 blockers, but they should not be rewritten.

### C-1 Merge and validate DI hardening for MFSA-012

- **Finding:** MFSA-012 FIXED IN CANDIDATE BRANCH
- **Scope:** Integrate `efce1222` (includes `2f031841`). Do not merge `413bb9ad` as a substitute; that tree lacks hardening. Run `UiCreationSiteAuditTests`. Windows smoke of departments, interview persist, assessment editor, overview, assessment center.
- **Dependencies:** Independent of P0 security/leave, but P0-3 and P0-8 should rebase onto the factory-injected pages after this merge.
- **Affected files:** UI pages/controls listed in the matrix; `HR.Tests/UiCreationSiteAuditTests.cs`; factory constructors on Assessment/Department/Interview services.
- **Acceptance:** Integrated UI no longer constructs parameterless services; creation-site tests pass; Windows smoke succeeds.
- **Owner:** DI
- **Windows:** Yes. **SQL Server:** Optional for call-site merge; lifetime SQL tests on `413bb9ad` need isolated SQL after fixture review.
- **Still open after this merge:** MFSA-011 composition root.

### C-2 Recovery R2.1 remains a Recovery-owner track for MFSA-018 / MFSA-031

- **Findings:** MFSA-018 PARTIALLY FIXED, MFSA-031 PARTIALLY FIXED
- **Scope:** Keep R2.1 journal corrections. Validate on isolated SQL Server and Windows/NTFS under the approved Recovery plan. Leave `FeatureEnabled` false unless Recovery owners explicitly change it. Legacy promote-before-transaction remains the default path while the flag is false.
- **Dependencies:** Journal schema migration; isolated recovery database; no production `Personnel`.
- **Affected files:** `EmployeeService.cs`, `HR.Core/Services/Files/Journal/*`, `DocumentLinkService.cs`, Recovery tests.
- **Acceptance:** Documented Recovery validation plan signed off. Default-path MFSA-018 either remains accepted as gated or is separately fixed if the flag stays false.
- **Owner:** Recovery
- **Windows:** Yes for publication. **SQL Server:** Yes, isolated recovery database.
- **This delta did not execute those validations.** MFSA-U02 and MFSA-U03 stay NOT VERIFIED.

### C-3 Isolated DI lifetime fixture does not close P0-1 or MFSA-033

- **Findings:** MFSA-001 OPEN, MFSA-033 OPEN
- **Scope:** Review `DiLifetimeSqlFixture` independently. Do not point it at `Personnel`. Do not treat it as a repair of `SqlServerFixture`.
- **Owner:** DI lifetime tests
- **Windows:** No. **SQL Server:** Yes, isolated, only after authorization.

---

## 5. Execution order

1. P0-1 Schema/fixture/docs alignment and clean installer script  
2. C-1 Merge DI hardening `efce1222` and validate MFSA-012 (does not close blockers)  
3. P0-2 Read authorization and Viewer redaction  
4. P0-3 Guard assessment attempts  
5. P0-4 Restore leave UI and interval overlap  
6. P0-6 Last-admin role invariant  
7. P0-5 Stop seed-on-read writes  
8. P0-8 Atomic employee + interview save  
9. P0-7 Retain assessment/leave history on delete  
10. C-2 Recovery validation remains on the Recovery track; do not flip `FeatureEnabled` from this plan  

P0-1 unblocks honest SQL verification. Security and leave follow because they are user-visible production failures. DI call-site work is already on `efce1222` and should be merged rather than redone.

P1 items from the previous roadmap (MFSA-011, MFSA-014–016, MFSA-019–020, MFSA-033–035, and others) stay open and stay behind P0.

---

## 6. Validation still required

| Gate | Findings | Status now |
|---|---|---|
| Windows WPF smoke | MFSA-U02 and UI blockers MFSA-003/004/005/007/008/010/039 | NOT VERIFIED / OPEN |
| Isolated SQL Server | MFSA-U03, MFSA-001/002/006/009, DI lifetime SQL, Recovery SQL | NOT VERIFIED / OPEN or PARTIALLY FIXED |
| No production `Personnel` | MFSA-033, MFSA-U03, MFSA-U04 | Must remain unused |

---

## 7. Out of scope for this plan

- Changing `FeatureEnabled`
- Opening production or shared `Personnel`
- LocalDB
- Executing migrations as part of this audit delivery
- Redesigning the WPF visual language
- Duplicating DI hardening or Recovery R2.1 implementation
- Treating candidate reports as validation

---

## 8. Canonical finding ID index

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Delta status counts:** OPEN 48. PARTIALLY FIXED 2 (MFSA-018, MFSA-031). FIXED IN CANDIDATE BRANCH 1 (MFSA-012). FIXED AND VALIDATED 0. SUPERSEDED 0. NOT VERIFIED 4 (MFSA-U01–U04).

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
