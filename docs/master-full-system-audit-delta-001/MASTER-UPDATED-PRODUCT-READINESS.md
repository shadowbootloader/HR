# MASTER-UPDATED-PRODUCT-READINESS-001

Updated product-readiness classification after reconciling `MASTER-FULL-SYSTEM-AUDIT-001` with later implementation commits.

| Field | Value |
|---|---|
| Task | TASK-MASTER-FULL-SYSTEM-AUDIT-DELTA-001 |
| Integrated baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Previous audit commit | `477fb2497249ff1c37e502fc3fd9fce81d122a88` |
| Candidate commits inspected | `2f031841`, `efce1222`, `413bb9ad`, `f594ad13` |
| Scale | `READY` \| `PARTIALLY READY` \| `NOT READY` \| `NOT VERIFIED` |

Finding IDs, statuses, and counts match `MASTER-FINDING-STATUS-MATRIX.md`:

| Status | Count |
|---|---|
| OPEN | 48 |
| PARTIALLY FIXED | 2 |
| FIXED IN CANDIDATE BRANCH | 1 |
| FIXED AND VALIDATED | 0 |
| SUPERSEDED | 0 |
| NOT VERIFIED | 4 |
| **Total** | **55** |

Previous severity counts are unchanged: BLOCKER 10, IMPORTANT 32, DEFERRED 9, UNCONFIRMED 4.

A domain classification changes only when verified evidence from the inspected commits justifies it. Unmerged candidate source is recorded as a candidate-branch delta. It does not raise integrated readiness.

Windows runtime remains **NOT VERIFIED** (MFSA-U02). Live SQL remains **NOT VERIFIED** (MFSA-U03).

---

## 1. Two baselines

| Baseline | What it is | Readiness use |
|---|---|---|
| Integrated baseline `e36eeb95` | Source the previous audit inspected. Current product tree for this delta. | **Authoritative** for overall and per-domain verdicts |
| Candidate-branch delta | Unmerged DI (`2f031841` → `efce1222`; lifetime tests `413bb9ad` on `2f031841` only) and Recovery R2.1 (`f594ad13`) | Describes work that could change readiness **after** merge and validation |

None of `2f031841`, `efce1222`, `413bb9ad`, or `f594ad13` is an ancestor of `e36eeb95` or `origin/master`.

---

## 2. Overall product readiness: NOT READY

The integrated product is unchanged from the previous audit. It still implements login, personnel files, departments, assessments, and interviews, and it is still not production-ready because:

1. Security read-authorization is missing (MFSA-003) and assessment writes are unguarded (MFSA-004). Both remain OPEN.
2. Leave is unreachable in the UI (MFSA-005) and overlap rules are incomplete (MFSA-006). Both remain OPEN.
3. Schema install/test path is broken (MFSA-001, MFSA-002). Both remain OPEN.
4. Hard delete destroys evaluation history (MFSA-009). OPEN.
5. Last-admin lockout is possible (MFSA-008). OPEN.
6. Employee save and interview persist are separate commits (MFSA-010). OPEN.

Until those blockers close **on the integrated baseline** and are validated, overall readiness cannot rise above `NOT READY`.

Candidate work does not change this verdict:

- MFSA-012 is FIXED IN CANDIDATE BRANCH on `efce1222` only.
- MFSA-018 and MFSA-031 are PARTIALLY FIXED on `f594ad13` only.
- FIXED AND VALIDATED count is 0.

---

## 3. Per-domain readiness

Classifications below are for the **integrated baseline**. Candidate notes follow each domain and do not replace the classification.

### 3.1 Core HR functionality: PARTIALLY READY

**Unchanged evidence of implementation**

- Employee create/edit/list/search/overview/soft-delete/restore/hard-delete.
- Department CRUD, tree, org chart.
- Multi-section personnel file and document staging.
- Assessment catalog, assign, take, history.
- Interview records on the employee file.
- Dashboard KPIs from live queries.

**Unchanged evidence against READY**

- Leave UI disabled (MFSA-005 OPEN); overlap incomplete (MFSA-006 OPEN); no approval model (MFSA-027 OPEN).
- Interview persist not atomic with employee save (MFSA-010 OPEN).
- No employee history (MFSA-013 OPEN).
- Attendance absent (MFSA-043 OPEN, deferred).
- Placeholder nav (MFSA-047 OPEN, deferred).

**Candidate-branch delta:** Recovery R2.1 journals employee document publication when `FeatureEnabled` is true. The seed keeps that flag false. Leave, interviews, and history are unchanged. Classification stays `PARTIALLY READY`.

### 3.2 Security readiness: NOT READY

**Unchanged evidence**

- Hashing and lockout exist (`PasswordHasher`, `LoginPolicy`).
- Write guards exist on employee/department/leave/interview/user-admin and assessment create/assign.
- Read guards absent (MFSA-003 OPEN).
- `SaveAttemptAsync` unguarded (MFSA-004 OPEN).
- Seed writes unguarded (MFSA-007 OPEN).
- Last admin demotion possible (MFSA-008 OPEN).
- Dump contains admin hash (MFSA-002 OPEN).
- Session not revalidated (MFSA-020 OPEN).
- Viewer take-test path remains (MFSA-039 OPEN).

**Candidate-branch delta:** DI commits inject factories. They do not add `AccessGuard` to reads, attempt save, or seed-on-read. `AuthService.cs` is identical on all four candidates. Classification stays `NOT READY`.

### 3.3 Data integrity: NOT READY

**Unchanged evidence**

- Unique national code / personnel code / username exist in the dump.
- Direct-manager same-department rule exists.
- Assessment server rescoring exists.
- Leave overlap does not cover future ranges (MFSA-006 OPEN).
- Hard delete cascades history (MFSA-009 OPEN).
- Child rewrite remains (MFSA-017 OPEN).
- File promote before commit remains on the default path (MFSA-018 PARTIALLY FIXED only on Recovery candidate, default flag false).
- No employee/department/user concurrency tokens (MFSA-029 OPEN).
- EF/SQL card-index drift remains (MFSA-030 OPEN).
- Schema source mismatch remains (MFSA-001 OPEN, MFSA-031 PARTIALLY FIXED only as a journal migration on the Recovery candidate).

**Candidate-branch delta:** R2.1 journal paths address publication races when the feature flag is on. Default `FeatureEnabled` is false, so integrated and default candidate save still promote before the employee transaction. Classification stays `NOT READY`.

### 3.4 Maintainability: PARTIALLY READY

**Unchanged evidence**

- Three-project split; Core does not reference WPF.
- Services remain readable.
- Composition root still registers only the context factory (MFSA-011 OPEN).
- Static session and lookup cache remain (MFSA-020, MFSA-049).

**Candidate-branch delta:** `efce1222` routes remaining UI call sites through the factory (MFSA-012 FIXED IN CANDIDATE BRANCH). That is real maintainability progress on an unmerged branch. Integrated baseline UI still constructs parameterless services. Classification stays `PARTIALLY READY`.

### 3.5 Operational readiness: NOT READY

**Unchanged evidence**

- README and login errors still name missing `LastPersonnel.sql` (MFSA-001 OPEN).
- Dump still hardcodes `D:\...\MSSQL17...` (MFSA-002 OPEN).
- No structured logs (MFSA-034 OPEN).
- Unhandled errors still show raw messages (MFSA-035 OPEN).
- No CI (MFSA-051 OPEN).
- Legacy test fixture still drops `Personnel` (MFSA-033 OPEN).

**Candidate-branch delta:** Isolated DI fixture on `413bb9ad` refuses `Personnel` and uses `HR_DI_LIFETIME_*` databases. That fixture is not the operator install path and is not merged. Classification stays `NOT READY`.

### 3.6 Testability: NOT READY

**Unchanged evidence**

- Offline unit tests exist for hashing, lockout, validation, scoring, files, org layout.
- Legacy SQL tests depend on `SqlServerFixture`, which still looks for missing `LastPersonnel.sql` (MFSA-001 OPEN) and still drops `Personnel` (MFSA-033 OPEN).
- No WPF tests (MFSA-048 OPEN).

**Candidate-branch delta:** `413bb9ad` adds an isolated fail-closed DI SQL fixture and offline safety tests. Its own report states 10 SQL lifetime tests were not executed. `efce1222` adds `UiCreationSiteAuditTests`. Recovery R2.1 adds journal tests, many of them SQLite/offline; SQL Server recovery tests were not executed in this audit. Integrated testability stays `NOT READY` because the legacy SQL fixture cannot initialize from the repo.

### 3.7 Deployment readiness: NOT READY

**Unchanged evidence**

- Requires Windows + .NET 10 + SQL Server + hierarchyid.
- Documented script name does not match the tree (MFSA-001 OPEN).
- Dump is machine-specific and seeded (MFSA-002 OPEN).
- `Alter-AssessmentLevelSemantics.sql` remains review-only.
- No CI (MFSA-051 OPEN).
- Windows runtime of this baseline was not executed (MFSA-U02 NOT VERIFIED).

**Candidate-branch delta:** Recovery R2.1 adds a journal EF migration (MFSA-031 PARTIALLY FIXED on that branch). The app still does not run migrations at startup. Personnel install is still the dump. Classification stays `NOT READY`.

---

## 4. Per-domain summary

| Domain | Integrated baseline `e36eeb95` | Candidate-branch delta | Classification used |
|---|---|---|---|
| Core HR functionality | Leave unreachable; interviews split; no history | Recovery journal does not restore leave or atomic interviews | PARTIALLY READY |
| Security readiness | Reads, attempt save, seed writes, last admin still open | DI factory wiring does not add guards | NOT READY |
| Data integrity | Overlap, hard delete, default file promote, schema mismatch | MFSA-018 / MFSA-031 partial on Recovery candidate only | NOT READY |
| Maintainability | Factory exists; UI still parameterless on baseline | MFSA-012 fixed on `efce1222` only | PARTIALLY READY |
| Operational readiness | Docs/script mismatch; fixture drops `Personnel` | Isolated DI fixture unmerged | NOT READY |
| Testability | Legacy SQL fixture cannot find schema script | Isolated fixture and source-scan tests unmerged; SQL unexecuted | NOT READY |
| Deployment readiness | README cannot apply named script | Journal migration unmerged; dump remains | NOT READY |
| **Overall** | All 10 blockers OPEN | 0 FIXED AND VALIDATED | **NOT READY** |

No domain moved to `READY`. No domain moved from `NOT READY` to `PARTIALLY READY`. Maintainability and Core HR stay `PARTIALLY READY` for the same reasons as the previous audit.

---

## 5. What would be required to raise readiness

### To reach PARTIALLY READY overall

Close all 10 BLOCKER findings on the integrated baseline, restore a working schema/test fixture, and re-run isolated SQL tests plus a Windows smoke of login, employee CRUD, leave, and Viewer denial. Candidate merges of MFSA-012 / Recovery do not substitute for those blockers.

### To reach READY

Blockers closed; read authorization in place; leave operable and overlap-safe; history retained; schema install reproducible; SQL tests green on a disposable database that is not `Personnel`; Windows smoke signed off; logging present; last-admin invariant held.

### Candidate work that may be merged later, after its own validation

1. DI hardening `efce1222` for MFSA-012, after creation-site tests and Windows smoke.
2. Recovery R2.1 `f594ad13` only under the approved Recovery plan, with `FeatureEnabled` left to the Recovery owners. This delta does not authorize turning the flag on.
3. Isolated DI lifetime fixture `413bb9ad` after independent fixture review and authorized SQL, without replacing the still-required `SqlServerFixture` repair.

---

## 6. Canonical finding ID index

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Delta status counts:** OPEN 48. PARTIALLY FIXED 2 (MFSA-018, MFSA-031). FIXED IN CANDIDATE BRANCH 1 (MFSA-012). FIXED AND VALIDATED 0. SUPERSEDED 0. NOT VERIFIED 4 (MFSA-U01–U04).

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
