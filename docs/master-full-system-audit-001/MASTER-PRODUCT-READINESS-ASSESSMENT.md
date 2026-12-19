# MASTER-PRODUCT-READINESS-ASSESSMENT-001

Independent product-readiness classification for shadowbootloader/HR at baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` (tree `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`).

Finding IDs and counts match `MASTER-FULL-SYSTEM-AUDIT.md`:

| Class | Count |
|---|---|
| BLOCKER | 10 |
| IMPORTANT | 32 |
| DEFERRED | 9 |
| UNCONFIRMED | 4 |

Scale (strict): `READY` | `PARTIALLY READY` | `NOT READY` | `NOT VERIFIED`.

No percentage scores. A domain is `READY` only if core workflows work, authorization matches the role model, and data rules hold. `NOT VERIFIED` is used only when evidence could not be obtained. Windows runtime was not executed (**MFSA-U02**); UI classification is from source, not from a live WPF session.

---

## Overall product readiness: NOT READY

The product implements a substantial desktop HR file, department tree, assessments, and login. It is not production-ready because:

1. Security read-authorization is missing (MFSA-003) and assessment writes are unguarded (MFSA-004).
2. Leave, a core roster workflow, is unreachable in the UI (MFSA-005) and overlap rules are incomplete (MFSA-006).
3. Schema install/test path is broken (MFSA-001, MFSA-002).
4. Hard delete destroys evaluation history (MFSA-009).
5. Last-admin lockout is possible (MFSA-008).

Until those blockers close, overall readiness cannot rise above `NOT READY`.

---

## Core HR functionality: PARTIALLY READY

**Evidence of implementation**

- Employee create/edit/list/search/overview/soft-delete/restore/hard-delete (`EmployeeService`, `AddEmployeePage`, `EmployeeListPage`, `EmployeOverview`).
- Department CRUD, tree, org chart (`DepartmentService`, `OrgChartPage`).
- Multi-section personnel file and document staging.
- Assessment catalog, assign, take, history.
- Interview records on the employee file.
- Dashboard KPIs from live queries (`DashboardService`).

**Evidence against READY**

- Leave UI disabled (MFSA-005); overlap incomplete (MFSA-006); no approval model (MFSA-027).
- Interview persist not atomic with employee save (MFSA-010).
- No employee history (MFSA-013).
- Attendance absent (MFSA-043) — absent, not a broken existing module.
- Placeholder nav (MFSA-047).

Core personnel CRUD is usable for a trusted single-role pilot. The HR product as described (including leave and protected files) is not complete.

---

## Security readiness: NOT READY

**Evidence**

- Hashing and lockout: implemented (`PasswordHasher`, `LoginPolicy`, `AuthFlowTests` design).
- Write guards: present on employee/department/leave/interview/user-admin.
- Read guards: absent (MFSA-003).
- `SaveAttemptAsync`: unguarded (MFSA-004).
- Seed writes: unguarded (MFSA-007).
- Last admin demotion: possible (MFSA-008).
- Dump contains admin hash (MFSA-002).
- Session not revalidated (MFSA-020).

A Viewer account is sufficient to read national codes and to persist assessments if the UI path is used. That fails a production HR security bar.

---

## Data integrity: NOT READY

**Evidence**

- Unique national code / personnel code / username exist in schema.
- Direct-manager same-department rule exists.
- Assessment server rescoring exists.
- Leave overlap does not cover future ranges (MFSA-006).
- Hard delete cascades history (MFSA-009).
- Child rewrite and file-promote ordering (MFSA-017, MFSA-018).
- No concurrency tokens (MFSA-029).
- EF/SQL card-index drift (MFSA-030).
- Schema source mismatch (MFSA-001, MFSA-031).

Integrity controls that exist are real, but leave, history retention, and provisioning gaps are release blockers.

---

## Maintainability: PARTIALLY READY

**Evidence**

- Clear three-project split; Core does not reference WPF.
- Services are readable and mostly cohesive.
- Lookup cache and factory migration are underway on the baseline (factory exists; many call sites still `new` services — MFSA-011, MFSA-012).
- Persian user messages on many validation paths.
- Large `GetByIdAsync` graph (MFSA-041); dual scoring engines (MFSA-024); static session and lookup cache (MFSA-020, MFSA-049).

Maintainable enough to continue targeted fixes. Not yet a composed application.

---

## Operational readiness: NOT READY

**Evidence**

- README and login errors name missing `LastPersonnel.sql` (MFSA-001).
- Dump hardcodes `D:\...\MSSQL17...` (MFSA-002).
- No structured logs (MFSA-034).
- Unhandled errors show raw messages (MFSA-035).
- No CI (MFSA-051).
- Test fixture drops `Personnel` (MFSA-033).
- File storage defaults to `%ProgramData%\HRSuite\files` (documented).

Operators cannot follow the repository’s own setup text against the committed files.

---

## Testability: NOT READY

**Evidence**

- Offline unit tests exist for hashing, lockout, validation, scoring, files, org layout.
- SQL tests are skippable and depend on `SqlServerFixture`.
- Fixture looks for a file that is not in the tree (MFSA-001), so SQL coverage cannot initialize from the repo.
- No WPF tests (MFSA-048).
- Tests mutate static `AuthSession`.
- Factory lifetime tests exist; they do not replace workflow tests.

Testability of pure functions is `PARTIALLY READY`. Testability of the integrated product is `NOT READY` because the SQL fixture cannot find its schema script. Domain classification uses the integrated bar: **NOT READY**.

---

## Deployment readiness: NOT READY

**Evidence**

- Requires Windows + .NET 10 + SQL Server + hierarchyid (`README.md`, `HR.csproj`).
- Documented script name does not match the tree (MFSA-001).
- Dump is machine-specific and seeded (MFSA-002).
- `Alter-AssessmentLevelSemantics.sql` is review-only.
- No installer, no migration runner, no CI (MFSA-031, MFSA-051).
- Windows runtime of this baseline was not executed here (MFSA-U02).

Even a careful operator following README cannot apply `LastPersonnel.sql` from this commit.

---

## Per-domain summary

| Domain | Classification |
|---|---|
| Core HR functionality | PARTIALLY READY |
| Security readiness | NOT READY |
| Data integrity | NOT READY |
| Maintainability | PARTIALLY READY |
| Operational readiness | NOT READY |
| Testability | NOT READY |
| Deployment readiness | NOT READY |
| **Overall** | **NOT READY** |

Audit domains A–J from the task (architecture through testing) were inspected in source. None were skipped. Runtime Windows verification remains **NOT VERIFIED** (MFSA-U02) and live SQL remains **NOT VERIFIED** (MFSA-U03). Those UNCONFIRMED items do not change the source-based `NOT READY` classifications above, because the blockers are visible in code and committed files.

---

## What would be required to reach PARTIALLY READY overall

Close all 10 BLOCKER findings, restore a working schema/test fixture, and re-run SQL tests plus a Windows smoke of login, employee CRUD, leave, and Viewer denial. IMPORTANT items can remain for a controlled internal pilot only after blockers are gone.

## What would be required to reach READY

Blockers closed; read authorization in place; leave operable and overlap-safe; history retained; schema install reproducible; SQL tests green on a disposable database; Windows smoke signed off; logging present; last-admin invariant held.

---

## Canonical finding ID index

This index is identical in all four reports. Full evidence is in `MASTER-FULL-SYSTEM-AUDIT.md`.

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
