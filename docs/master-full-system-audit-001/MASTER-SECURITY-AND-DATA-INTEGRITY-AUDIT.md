# MASTER-SECURITY-AND-DATA-INTEGRITY-AUDIT-001

Companion to `MASTER-FULL-SYSTEM-AUDIT.md`. Finding IDs, severities, and counts are identical to the canonical register.

| Class | Count |
|---|---|
| BLOCKER | 10 |
| IMPORTANT | 32 |
| DEFERRED | 9 |
| UNCONFIRMED | 4 |

Baseline: commit `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`, tree `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`. Read-only. No SQL executed. No production database accessed.

---

## 1. Security readiness: NOT READY

Authentication exists and is better than a plaintext password store. Authorization is incomplete, read paths leak PII, assessment writes are unguarded, the schema dump carries a password hash, and last-admin demotion can lock the tenant.

### 1.1 Authentication (what works)

- `PasswordHasher` uses PBKDF2-SHA256, 16-byte salt, 32-byte hash, 100,000 iterations, fixed-time compare (`HR.Core/Services/Auth/PasswordHasher.cs`).
- `LoginPolicy` locks after 5 failures for 15 minutes (`LoginPolicy.cs`).
- Inactive users cannot obtain a session (`LoginPolicy.Evaluate` lines 32–33).
- Bootstrap admin is allowed only when `AppUser` is empty (`CreateInitialAdminAsync`).

### 1.2 Authentication defects

**MFSA-019 IMPORTANT** — `LoginAsync` returns «این حساب غیرفعال است.» for inactive users and a generic message otherwise (`AuthService.cs` lines 181–187). Enables account enumeration.

**MFSA-020 IMPORTANT** — `AuthSession` is static process state with no timeout and no revalidation (`AppRoles.cs` lines 40–47). Deactivation does not kill an existing desktop session.

**MFSA-037 IMPORTANT** — `CreateInitialAdminAsync` checks emptiness then inserts without a serializable lock (`AuthService.cs` lines 37–45).

**MFSA-046 DEFERRED** — Password rule is length ≥ 8 only (`ValidatePassword` lines 283–287).

**MFSA-002 BLOCKER** — `DbScript.sql` line 1595 inserts user `admin` with hash and salt. First-run bootstrap is skipped whenever that dump is applied (`LoginWindow.PrepareAsync` uses `HasUsersAsync`).

**MFSA-U01 UNCONFIRMED** — Plaintext of the seeded password was not determined.

### 1.3 Authorization (authentication is not authorization)

Write guards that **do** exist:

| Surface | Guard |
|---|---|
| `EmployeeService` create/update/soft/hard/restore | `RequirePeopleManagement` |
| `DepartmentService` create/update/delete | `RequirePeopleManagement` |
| `LeaveService` register/end | `RequirePeopleManagement` |
| `InterviewService.ReplaceAsync` | `RequirePeopleManagement` |
| `AssessmentService.CreateAsync` / `AssignAsync` | `RequirePeopleManagement` |
| `AuthService` user admin methods | `RequireAdmin` |

UI hiding of buttons (`EmployeeListPage`, `EmployeeRowControl`, `AddEmployeePage.SaveBtn.IsEnabled = false`) is **not** the control. Service guards are.

**MFSA-003 BLOCKER** — `GetAllAsync`, `GetByIdAsync`, `SearchAsync`, dashboard, overview, and assessment center load employee PII with no read guard. List maps `NationalCode` (`EmployeeListPage.MapToModel` line 171). Viewer can open files.

**MFSA-004 BLOCKER** — `SaveAttemptAsync` (lines 222–280) has no `AccessGuard`.

**MFSA-039 IMPORTANT** — Assessment center leaves test rows clickable for Viewer (`EmployeeAssessmentCenterPage` lines 45–49, 343–395).

**MFSA-007 BLOCKER** — `EnsureHeadquartersAsync` and assessment ensure/seed methods write without a guard. Org chart calls ensure on load (`OrgChartPage.xaml.cs` line 31).

**MFSA-008 BLOCKER** — `AssignRolesAsync` can demote the last admin (`AuthService.cs` lines 121–136). `DeleteUserAsync` already protects last admin (lines 105–113).

**MFSA-040 IMPORTANT** — `AssessmentEditorPage` has no load-time role check.

**MFSA-021 IMPORTANT** — Users are created with `employeeId: null` (`UsersPage.xaml.cs` line 139), so employee-scoped access cannot be expressed.

Privilege model today: any signed-in role can read essentially all HR data; only writes are role-gated, and not all writes.

### 1.4 Sensitive data and files

Employee files include national code, insurance number, bank account/Sheba/card, family, background/criminal, foreign relatives, salary, photos, interview audio.

**MFSA-036 IMPORTANT** — `FileStorageService.FullPath` returns rooted paths unchanged (lines 124–125). Overview plays interview audio via `FullPath` (`EmployeOverview.xaml.cs` lines 129–132).

**MFSA-U04 UNCONFIRMED** — Whether stored addresses are ever rooted was not checked against a database.

**MFSA-035 IMPORTANT** — Unhandled exceptions show `Exception.Message` (`App.xaml.cs` lines 88–91).

**MFSA-034 IMPORTANT** — No durable security log of login failures, role changes, or hard deletes.

Default connection uses `Trusted_Connection` (**MFSA-050 DEFERRED**).

### 1.5 Realistic attack / abuse scenarios

1. Viewer signs in, lists employees, copies national codes and opens bank details (MFSA-003).
2. Viewer submits an assessment for another employee (MFSA-004, MFSA-039).
3. Viewer opens org chart on an empty department set and inserts headquarters (MFSA-007).
4. Sole admin changes own role to Viewer (MFSA-008).
5. Installer applies `DbScript.sql` and inherits a known-or-unknown admin hash (MFSA-002, MFSA-U01).

---

## 2. Data integrity: NOT READY

### 2.1 What holds

- Unique national code and personnel code in SQL and EF.
- National-code service check includes soft-deleted owners (`ValidateAsync` lines 781–789).
- Department delete blocked while children or any employee rows remain.
- Direct manager must be an active member of the same department (`ValidateAsync` lines 830–843).
- Department parent cycle check (`IsDescendantAsync`).
- Assessment scoring ignores client totals (`AssessmentAttemptScorer`; `AssessmentScoringIntegrityTests`).
- Leave end/cancel rules exist for a leave that is already stored.

### 2.2 Integrity blockers

**MFSA-006 BLOCKER** — `LeaveService.RegisterCoreAsync` rejects a new leave only when another leave covers **today** (lines 76–78, 106–111). Overlapping future ranges persist.

**MFSA-009 BLOCKER** — Hard delete plus SQL `ON DELETE CASCADE` removes assessment attempts, answers, leave, interviews, and assignments (`DbScript.sql` 2847–2849, 3244–3254; `HardDeleteAsync`; `EmployeeDeleteTests` lines 137–139). Historical evaluation results can be destroyed.

**MFSA-010 BLOCKER** — Employee commit then `InterviewInfo.PersistAsync` (`AddEmployeePage.xaml.cs` lines 272–286). Partial files.

**MFSA-005 BLOCKER** — Leave cannot be operated from the UI, so stored leave and roster status diverge from operator intent (workflow integrity).

### 2.3 Integrity importants

**MFSA-013** No change history.  
**MFSA-014** Deleted employees remain loadable by id.  
**MFSA-017** Child PK churn on every update.  
**MFSA-018** File promote before employee transaction.  
**MFSA-022** Department officers unvalidated.  
**MFSA-023** Definition mutation without versions; stored attempt labels remain, later scoring inputs change.  
**MFSA-026** Interview replace-all.  
**MFSA-028** Soft delete leaves covering leave rows.  
**MFSA-029** No concurrency tokens.  
**MFSA-030** Card unique index in SQL only.  
**MFSA-031** No migration pipeline.  
**MFSA-001 / MFSA-002** Schema provisioning is unreliable, so constraints may never be applied as intended.  
**MFSA-033** Test fixture can drop `Personnel`.  
**MFSA-038** Gender rules tied to magic IDs.  
**MFSA-042** Supplement optional at service boundary.

### 2.4 Silent historical evaluation change

Paths that can change or destroy stored evaluation outcomes:

| Path | Silent? | Finding |
|---|---|---|
| Hard delete employee | Explicit UI, irreversible | MFSA-009 |
| `SaveAttemptAsync` by unauthorized caller | Yes, new official row | MFSA-004 |
| `ApplyStoredLevels` / category rewrite | Mutates definition, not stored attempt labels | MFSA-023 |
| Client total tampering | No — server rescoring | mitigated |

There is no in-place update of `AssessmentAttempt.TotalScore` after insert in the inspected service. Destruction and unauthorized insert are the integrity failures.

### 2.5 Schema notes (read-only)

- `PersonnelDbContext` maps FKs and many uniques.
- Dump contains CHECK `CK_Employee_Military`.
- `Alter-AssessmentLevelSemantics.sql` is not an applied migration; header says do not execute until backup.
- Live apply was not performed (**MFSA-U03**).

---

## 3. Finding details (security and data only)

Full narrative for every ID lives in `MASTER-FULL-SYSTEM-AUDIT.md` section 13. This section repeats the security/integrity subset with the same IDs so the documents cannot drift.

### BLOCKER

**MFSA-001** `SqlServerFixture.FindScript` requires `LastPersonnel.sql`; file absent. Tests and README cannot provision schema. Correction: one real script name. Test: fixture finds a committed file.

**MFSA-002** Dump paths, admin hash, sample employees. Correction: clean installer script. Test: empty `AppUser` after install.

**MFSA-003** Unrestricted employee reads. Correction: service-level read authorization and Viewer redaction. Test: Viewer cannot read bank/national code.

**MFSA-004** Unguarded `SaveAttemptAsync`. Correction: require people management. Test: Viewer throws.

**MFSA-005** Leave button commented out (`EmployeeRowControl.xaml` line 95). Correction: restore action. Test: Windows HR can register leave.

**MFSA-006** Overlap only if covering today. Correction: interval intersection. Test: overlapping future leaves fail.

**MFSA-007** Seed/ensure writes on read. Correction: authorized explicit seed. Test: Viewer org chart does not insert.

**MFSA-008** Last admin demotion. Correction: last-admin rule on `AssignRolesAsync`. Test: demote sole admin throws.

**MFSA-009** History destroyed on hard delete. Correction: forbid or archive. Test: attempts remain or hard delete refused.

**MFSA-010** Interview persist after employee commit. Correction: one unit of work. Test: persist failure rolls back employee create.

### IMPORTANT (security / integrity subset)

MFSA-013, 014, 015, 016, 017, 018, 019, 020, 021, 022, 023, 026, 028, 029, 030, 031, 033, 034, 035, 036, 037, 038, 039, 040, 042.

### DEFERRED (security-adjacent)

MFSA-046 password complexity; MFSA-050 Trusted_Connection.

### UNCONFIRMED

MFSA-U01, MFSA-U03, MFSA-U04.

---

## 4. Security and integrity verdict

| Area | Classification | Evidence |
|---|---|---|
| Authentication mechanics | PARTIALLY READY | Hashing and lockout exist; enumeration, session, dump hash remain |
| Authorization | NOT READY | Reads open; attempt save open; seed writes open |
| Data integrity | NOT READY | Leave overlap, history destruction, split interview commit, no concurrency |
| Secrets in repo | NOT READY | Admin hash in `DbScript.sql` |

Do not ship to production until every BLOCKER in this document is closed.

---

## Canonical finding ID index

This index is identical in all four reports. Full evidence is in `MASTER-FULL-SYSTEM-AUDIT.md`.

**BLOCKER (10):** MFSA-001, MFSA-002, MFSA-003, MFSA-004, MFSA-005, MFSA-006, MFSA-007, MFSA-008, MFSA-009, MFSA-010

**IMPORTANT (32):** MFSA-011, MFSA-012, MFSA-013, MFSA-014, MFSA-015, MFSA-016, MFSA-017, MFSA-018, MFSA-019, MFSA-020, MFSA-021, MFSA-022, MFSA-023, MFSA-024, MFSA-025, MFSA-026, MFSA-027, MFSA-028, MFSA-029, MFSA-030, MFSA-031, MFSA-032, MFSA-033, MFSA-034, MFSA-035, MFSA-036, MFSA-037, MFSA-038, MFSA-039, MFSA-040, MFSA-041, MFSA-042

**DEFERRED (9):** MFSA-043, MFSA-044, MFSA-045, MFSA-046, MFSA-047, MFSA-048, MFSA-049, MFSA-050, MFSA-051

**UNCONFIRMED (4):** MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04

**Readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
