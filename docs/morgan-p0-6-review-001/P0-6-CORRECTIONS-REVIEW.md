# P0-6 corrections independent review

| Field | Value |
| --- | --- |
| Task | `TASK-MORGAN-P0-6-CORRECTIONS-INDEPENDENT-REVIEW-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review branch | `docs/morgan-p0-6-review-001` |
| Review branch parent (official recovery baseline) | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Implementation commit under review | `3c44a1aba4414793f6623710e841646145e1232f` |
| Implementation parent (verified) | `eb42c4641a7a4ca4f36fddbb59dffb6153057599` |
| Implementation branch | `p0/p0-6-corrections-001` |
| Prior independent review | `d24afc65abc8858f2ee0554363271117c235268d` (`docs/grok-b-p0-6-review-001/P0-6-INDEPENDENT-REVIEW.md`) |
| Review mode | Read-only static review. No source or test edits. No SQL Server, LocalDB, migration, SQLite execution, or production database access. |
| SQL Server runtime | Not executed in this review. |
| Offline tests | Not re-executed in this review. Implementation-report pass counts are treated as unverified claims. |

This review inspects `3c44a1aba4414793f6623710e841646145e1232f` against parent `eb42c4641a7a4ca4f36fddbb59dffb6153057599`, and inspects the full `AuthService`, `UsersPage`, `AppUser`, and last-admin test files at `3c44a1ab`. Line numbers below refer to `3c44a1ab` unless a parent or baseline citation is marked explicitly.

---

## 1. Verdict

**APPROVE WITH CONDITIONS**

| Class | Count |
| --- | --- |
| Blocker | 0 |
| Important | 5 |
| Deferred | 10 |

**Finding summary**

| ID | Class | Summary |
| --- | --- | --- |
| I-1 | Important | Prior **I-1** remains open: SQL Server runtime validation and SQL integration tests are still missing. Cross-process last-admin safety still depends on unexecuted `sp_getapplock` / `SERIALIZABLE` behavior. |
| I-2 | Important | Prior **I-4** remains open: `SERIALIZABLE` admin mutations can still block or deadlock with `LoginAsync` and other `AppUser` writers that do not take `HR.Auth.LastActiveAdmin`. Combined UsersPage save now holds that serializable unit for every role/name save, including non-Admin users. |
| I-3 | Important | Prior **I-7** remains open: UsersPage recovery is still proven only in source. `Create_Click` and `Reset_Click` still skip persisted reload. WPF runtime was not executed. |
| I-4 | Important | A successful admin mutation on a borrowed `PersonnelDbContext` still calls `SaveChangesAsync`, which flushes unrelated pending `Added` / `Modified` / `Deleted` entities already on that tracker. Failure-path preservation is tested for one `Modified` `AppUser`; the success-path flush is untested. Production `UsersPage` uses the factory and is unaffected. |
| I-5 | Important | New tests improve offline coverage, but several claimed proofs remain weak or unexecuted here: the failed-save interceptor aborts before SQL, lock-mapping tests never run the T-SQL batch, source tests remain string proofs, and no test covers unrelated `Added`/`Deleted` pending entities or login-versus-mutation concurrency. |
| D-1 | Deferred | Direct database edits can still remove the last active Admin. |
| D-2 | Deferred | Manual `Role` rename or delete is outside the application and can desynchronize Admin detection. |
| D-3 | Deferred | C# ordinal Admin matching and SQL collation matching can diverge on non-canonical `Role.Name` values. |
| D-4 | Deferred | Enabling `EnableRetryOnFailure` later would break the user-initiated transactions unless they run inside the execution strategy. |
| D-5 | Deferred | UsersPage displays only the first role on a multi-role user. |
| D-6 | Deferred | `CreateInitialAdminAsync` can race on an empty user table and create two initial Admins. |
| D-7 | Deferred | Session roles are not refreshed after a successful self-demotion when another Admin remains; toggle success text is written before reload. |
| D-8 | Deferred | Process-gate wait has no timeout; application-lock timeout is a fixed 15 seconds. |
| D-9 | Deferred | `ExecuteAdminSensitiveMutationAsync` does not detect an ambient transaction on a borrowed context. Nested `BeginTransactionAsync` fails closed. |
| D-10 | Deferred | `SaveChangesAsync` / commit provider failures after lock acquisition are not mapped to the new domain SQL message. UsersPage can still show provider exception text for those failures. |

**Integration statement.** Static review supports that the corrections close prior **I-2** on the UsersPage save path, split prior **I-3** lock-batch diagnostics, add a shared-context tracker restore for prior **I-5**, and add SQLite behavioral tests for several prior **I-6** gaps. Supported production mutation paths still appear unable to persist zero active Admins. The implementation is **not** proven safe for production SQL Server integration. Isolated SQL Server runtime validation remains **mandatory** before this change is treated as closed or merged into a SQL Server deployment.

The original P0-6 acceptance required an Auth SQL Server test. This commit still adds SQLite, source, and reflection-built `SqlException` tests only.

---

## 2. Git verification performed for this review

- Fetched `origin` with tags, including `p0/p0-6-corrections-001`, `p0/p0-6-last-admin-invariant-001`, and `docs/grok-b-p0-6-review-001`.
- `git rev-parse 3c44a1aba4414793f6623710e841646145e1232f^` = `eb42c4641a7a4ca4f36fddbb59dffb6153057599`.
- `origin/p0/p0-6-corrections-001` tip = `3c44a1aba4414793f6623710e841646145e1232f`.
- Review branch created with `git checkout -B docs/morgan-p0-6-review-001 e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
- Implementation files were read with `git show 3c44a1aba4414793f6623710e841646145e1232f:<path>` and `git diff eb42c4641a7a4ca4f36fddbb59dffb6153057599..3c44a1aba4414793f6623710e841646145e1232f`. The working tree stayed on `e36eeb9`.
- Prior review located at `d24afc65abc8858f2ee0554363271117c235268d`. Prior findings **I-1** and **I-4** are quoted in section 13.
- Windows candidate validation `d356ce73e792be84125cfc9f5a9dcc66bfb06f63` tested parent `eb42c464`, not this corrections commit, and also recorded zero SQL Server connections.

Commit contents:

| Path | Change |
| --- | --- |
| `HR.Core/Services/Auth/AuthService.cs` | Combined role/name save, lock-failure mapping, shared-context tracker snapshot/restore |
| `HR/Pages/UsersPage.xaml.cs` | `SaveChanges_Click` now calls `UpdateRolesAndDisplayNameAsync` once |
| `HR.Tests/LastAdminInvariantTests.cs` | Additional SQLite behavioral tests, interceptors, shared-context cases |
| `HR.Tests/LastAdminInvariantSourceTests.cs` | Source proofs updated for the combined save |
| `HR.Tests/LastAdminLockMappingTests.cs` | New offline lock-mapping tests |
| `docs/p0/p0-6-corrections-001/IMPLEMENTATION-REPORT.md` | Implementation report |

No schema script, migration, `PersonnelDbContext` mapping, login flow, or Recovery file changed. Diff scope is limited to the six paths above.

Ancestry note: `e36eeb9` is an ancestor of `3c44a1ab`. The implementation parent is `eb42c464`, whose parent is `51fa539`, not `e36eeb9`. That matches the P0-6 implementation lineage. This review branch is documentation-only on the official recovery baseline, as required.

---

## 3. What the corrections change

Parent `eb42c464` already serialized last-admin demotion, deactivation, and deletion through `ExecuteAdminSensitiveMutationAsync`, a process `SemaphoreSlim`, a serializable transaction, and a SQL Server application lock. UsersPage save still called `AssignRolesAsync` and then `UpdateDisplayNameAsync` on two factory contexts (parent `HR/Pages/UsersPage.xaml.cs` lines 154–156). Parent lock acquisition wrapped every non-`InvalidOperationException` as `LastActiveAdminLockFailedMessage` (parent `AuthService.cs` lines 335–337). Parent shared-context `RunAsync` did not restore the tracker after failure.

`3c44a1ab` adds:

1. `AuthService.UpdateRolesAndDisplayNameAsync` (`AuthService.cs` lines 125–138), which applies roles and display name on one context, one serializable transaction, and one `SaveChangesAsync`.
2. UsersPage save now calls only that method (`UsersPage.xaml.cs` lines 154–155).
3. `MapAdminMutationLockFailure` (`AuthService.cs` lines 391–405): SQL error `50001` or the exact lock domain message keeps `LastActiveAdminLockFailedMessage`; other lock-batch failures become `AdminMutationSqlFailedMessage`. Both keep the original exception as `InnerException`.
4. `ChangeTrackerSnapshot` (`AuthService.cs` lines 439–514) captured after the process gate and restored on any mutation failure.
5. Additional SQLite tests and four lock-mapping tests.

The implementation report states that prior **I-2**, **I-3**, **I-5**, and **I-6** were the correction targets, and that **I-1**, **I-4**, **I-7**, and **D-1** through **D-8** remain open. This review agrees with that scope statement and then re-evaluates the remaining items independently.

---

## 4. Mandatory review area 1 — exact ancestry and diff scope

- Parent check: **pass**. `3c44a1ab^` is exactly `eb42c4641a7a4ca4f36fddbb59dffb6153057599`.
- Changed files: the six paths in section 2. No unrelated production service, schema, or migration file changed.
- Prohibited modifications: none found in the corrections commit.
- `UsersPage.xaml.cs` change is three lines: the two sequential service calls become one combined call.

---

## 5. Mandatory review area 2 — atomic role and display-name update

### 5.1 Production UI path

`UsersPage` constructs `AuthService` with the factory (`UsersPage.xaml.cs` lines 20–22, 154). `SaveChanges_Click` now does:

```154:157:HR/Pages/UsersPage.xaml.cs
                using var auth = new AuthService(_dbContextFactory);
                await auth.UpdateRolesAndDisplayNameAsync(_selectedId.Value, new[] { SelectedRole() }, DisplayNameBox.Text);
                await ReloadAsync();
                StatusText.Text = "تغییرات ذخیره شد.";
```

`git grep` at `3c44a1ab` finds no remaining production caller of `AssignRolesAsync` or `UpdateDisplayNameAsync`. Those methods remain public (`AuthService.cs` lines 110–119 and 161–173).

### 5.2 Service path

`UpdateRolesAndDisplayNameAsync`:

1. `AccessGuard.RequireAdmin()` (line 127).
2. Factory `RunAsync` creates one `PersonnelDbContext` (lines 516–522).
3. `ExecuteAdminSensitiveMutationAsync` waits on `AdminMutationGate`, begins `IsolationLevel.Serializable`, and on SQL Server takes the application lock (lines 332–343).
4. `RequireUserWithRolesAsync` loads the user with roles (lines 132, 315–318).
5. `ApplyRoleAssignmentAsync` resolves roles, recounts last active Admin, then replaces `UserRole` rows in the tracker (lines 133, 283–296).
6. `ApplyDisplayName` writes the trimmed name or null (lines 134, 277–281).
7. One `await db.SaveChangesAsync()` (line 135), then commit (line 343).

Validation order is: unknown/empty roles throw in `ResolveRolesAsync` (lines 298–308) before any tracker write; last-admin demotion throws at lines 287–290 before `RemoveRange`; display name is applied only after role assignment succeeds. A rejected last-admin demotion therefore never reaches `ApplyDisplayName` or `SaveChangesAsync`. Test `UpdateRolesAndDisplayName_RejectedDemotion_LeavesRoleAndDisplayNameUnchanged` (`LastAdminInvariantTests.cs` lines 290–306) asserts persisted role and display name stay unchanged.

### 5.3 Failure atomicity

If `SaveChangesAsync` or commit fails, the serializable transaction dispose rolls the database back, then `trackerSnapshot.Restore` runs (lines 340–348). On the production factory path the context is then disposed, so tracker residue cannot be reused.

Prior **I-2** is closed on the supported UsersPage path: role and display name now share one commit. A display-name length violation against `AppUser.DisplayName` max 100 (`PersonnelDbContext.cs` lines 724–725; `DbScript.sql` `AppUser.DisplayName nvarchar(100)`) would fail `SaveChangesAsync` and roll back the role replacement as well.

Residual: `AssignRolesAsync` and `UpdateDisplayNameAsync` can still be called separately by a future caller. That is an API leftover, not the current UsersPage path.

---

## 6. Mandatory review area 3 — transaction and DbContext ownership

### 6.1 Factory versus borrowed context

`AuthService` still has the borrowed-context constructor (`AuthService.cs` lines 30–41) and the factory constructor (lines 43–46). Production `UsersPage` and `LoginWindow` use the factory (`UsersPage.xaml.cs` lines 20–22; `LoginWindow.xaml.cs` line 16). `AppComposition.Configure` registers `AddDbContextFactory<PersonnelDbContext>` and removes the scoped shared context (`AppComposition.cs` lines 15–19, 26–32).

Factory `RunAsync` uses `await using var db = _factory.CreateDbContext()` and disposes on success and failure (lines 518–522, 530–534). `AuthService.Dispose` does not dispose factory contexts (lines 574–577). `AuthServiceFactoryLifetimeTests` still cover factory construction and dispose-on-throw for self-deactivation.

Borrowed `RunAsync` reuses `_db` (lines 525, 536, 539–540). `AuthFlowTests` and most last-admin tests use that constructor.

### 6.2 Ambient transaction and nested transactions

`ExecuteAdminSensitiveMutationAsync` always calls `BeginTransactionAsync(IsolationLevel.Serializable)` (line 340). It does not read `Database.CurrentTransaction`. `AssessmentService` does detect an existing transaction (`AssessmentService.cs` lines 286–287). No production caller opens an outer transaction on the `AuthService` context. If a borrowed-context caller already had a transaction, EF Core would throw because the connection is already in a transaction. That failure is fail-closed. See **D-9**.

### 6.3 Disposal, rollback, and restore order

The inner `await using` transaction is disposed before the `catch` restore runs, because dispose of the `await using` local occurs as the inner `try` exits. Rollback therefore happens before tracker restore. The process gate is released in `finally` (lines 351–354), including when restore throws.

### 6.4 Execution strategy

`PersonnelDbContext.OnConfiguring` calls `UseSqlServer` with `UseHierarchyId` only (`PersonnelDbContext.cs` lines 17–25). `AppComposition.Configure` does the same (`AppComposition.cs` lines 28–31). Neither enables `EnableRetryOnFailure`. User-initiated transactions remain compatible with the current configuration. See **D-4**.

### 6.5 Area 3 conclusion

Production factory ownership remains consistent. Shared-context callers now get snapshot restore after failure. Nested-transaction join is still absent and fail-closed.

---

## 7. Mandatory review area 4 — last-active-Admin invariant across mutation paths

An active Admin is still `AppUser.IsActive == true` plus a `UserRole` whose `Role.Name` equals `AppRoles.Admin` (`AppRoles.cs` lines 5–6; `AuthService.IsAdmin` lines 320–321; `CountOtherActiveAdminsAsync` lines 323–326).

### 7.1 Production writers of `AppUser` / `UserRole` / `IsActive`

A full-tree `git grep` of `*.cs` at `3c44a1ab` found these production mutation sites:

| Site | Touches | Last-admin effect | Protected? |
| --- | --- | --- | --- |
| `AssignRolesAsync` (lines 161–173) | `UserRole` replace | Can demote last active Admin | Yes. `ApplyRoleAssignmentAsync` lines 287–290 inside the mutation helper. |
| `UpdateRolesAndDisplayNameAsync` (lines 125–138) | `UserRole` + `DisplayName` | Can demote last active Admin | Yes. Same helper and recount. |
| `SetActiveAsync(..., false)` (lines 98–106) | `IsActive` | Can deactivate last active Admin | Yes. Recount at lines 101–102. Self-deactivation still throws first (lines 87–88). |
| `DeleteUserAsync` (lines 140–158) | `UserRole` + `AppUser` delete | Can delete last active Admin | Yes. Recount at lines 151–152. Self-delete still throws first (lines 145–146). |
| `SetActiveAsync(..., true)` (lines 90–96) | `IsActive = true` | Increases or restores active users | Cannot reduce the count. Intentionally outside the gate. |
| `CreateUserAsync` / `CreateUserCoreAsync` (lines 62–66, 243–275) | Inserts active user and roles | Can add an Admin | Cannot reduce the count. |
| `CreateInitialAdminAsync` (lines 52–60) | Inserts first Admin when `AppUsers` is empty | Creates the first Admin | Cannot reduce the count. Called from `LoginWindow.xaml.cs` line 60. |
| `EnsureRolesAsync` / `EnsureRolesCoreAsync` (lines 50, 229–241) | Inserts missing `Role` rows | Adds catalog rows | Does not rename or delete roles. |
| `UpdateDisplayNameAsync` (lines 110–119) | `DisplayName` | None | N/A. No remaining production UI caller. |
| `ResetPasswordAsync` (lines 68–80) | Password / lockout fields | None | N/A. |
| `LoginAsync` (lines 185–227) | Failed-attempt, lockout, `LastLoginAt`; also `EnsureRolesCoreAsync` | Does not change `IsActive` or roles | N/A for the invariant. Login still requires `IsActive` (`LoginPolicy.cs` lines 32–33). |
| `UsersPage` create / save / toggle / delete (`UsersPage.xaml.cs` lines 109–110, 133, 155, 197) | Calls the `AuthService` methods above | UI only | Enforcement is in `AuthService`. |
| `EmployeeService.SoftDeleteAsync` / `HardDeleteAsync` | Employee rows | `FK_AppUser_Employee` is `ON DELETE SET NULL` (`DbScript.sql` lines 2808–2810; `PersonnelDbContext.cs` line 729) | User, roles, and `IsActive` remain. |

No production API renames or deletes `Role` rows. `UserRole` → `Role` is `DeleteBehavior.NoAction` (`PersonnelDbContext.cs` line 737). `UserRole` → `AppUser` is cascade (`PersonnelDbContext.cs` line 736).

`MainWindow` opens `UsersPage` only for `CurrentUser.IsAdmin` (`MainWindow.xaml.cs` lines 32, 206). `AccessGuard.RequireAdmin` uses session role `Admin` (`AppRoles.cs` lines 67–70).

### 7.2 Paths that remain outside the invariant

Direct SQL against `AppUser` / `UserRole` / `Role` can still remove the last active Admin. See **D-1**.

The last-admin tests themselves deactivate a seed user by writing `IsActive` on the context (`LastAdminInvariantTests.cs` lines 446–450). That bypass is test-only.

Inactive Admins can be demoted or deleted because the recount requires `user.IsActive` (`AuthService.cs` lines 101, 151, 287). That matches the last-*active*-Admin invariant.

### 7.3 Area 4 conclusion

Every production path that can demote, deactivate, or delete a user still goes through `AuthService`. Those reducing operations, including the new combined save, share the last-admin recount and the mutation helper. No other service writes `AppUsers` or `UserRoles`. No supported-path bypass was found on static inspection.

---

## 8. Mandatory review area 5 — SQL application-lock resource and return-code handling

`AcquireSqlServerAdminMutationLockAsync` (`AuthService.cs` lines 357–384):

```364:373:HR.Core/Services/Auth/AuthService.cs
                await db.Database.ExecuteSqlRawAsync(
                    """
                    DECLARE @lockResult int;
                    EXEC @lockResult = sp_getapplock
                        @Resource = N'HR.Auth.LastActiveAdmin',
                        @LockMode = N'Exclusive',
                        @LockOwner = N'Transaction',
                        @LockTimeout = 15000;
                    IF @lockResult < 0
                        THROW 50001, N'قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.', 1;
                    """);
```

| Topic | Assessment |
| --- | --- |
| Invocation | `ExecuteSqlRawAsync` of a constant batch. Correct, because `ExecuteSqlRawAsync` returns rows-affected, not the `sp_getapplock` return code. The code is captured in T-SQL. |
| Resource identity | Constant `HR.Auth.LastActiveAdmin`. Application locks are database-scoped. |
| Lock mode / owner | `Exclusive` + `Transaction`. Released on commit or rollback. Matches the serializable transaction begun at line 340. |
| `@DbPrincipal` | Omitted; SQL Server default `public`. Acceptable. |
| Timeout | `@LockTimeout = 15000`. Default EF command timeout is 30 seconds, so the application-lock timeout should surface first. |
| Return codes | Documented codes are `0` (granted), `1` (granted after wait), `-1` (timeout), `-2` (canceled), `-3` (deadlock victim), `-999` (parameter or other error). `@lockResult < 0` treats `0` and `1` as success and all documented failure codes as `THROW 50001`. |
| Non-SQL Server | `IsSqlServer()` returns before the batch (lines 359–360). SQLite tests skip the lock. InMemory is unused. |
| Transaction enlistment | The batch runs after `BeginTransactionAsync`. EF Core `ExecuteSqlRawAsync` uses the context connection and current transaction, which is required for `@LockOwner = N'Transaction'`. |
| Cancellation | `OperationCanceledException` is rethrown unchanged (lines 376–378). |
| Mapping | `THROW 50001` is classified as lock failure (`SqlServerAdminMutationLockErrorNumber = 50001`, lines 18, 421–432). Other batch failures become `AdminMutationSqlFailedMessage` (lines 401–404). |

Prior **I-3** is closed at the mapping layer: permission error `229` and network error `53` are no longer classified as lock timeout (`LastAdminLockMappingTests.cs` lines 43–77). The C# layer still never sees numeric `-1`/`-2`/`-3`/`-999`; T-SQL folds them into `50001`. That is acceptable if the batch actually compiles and throws. Live compilation remains part of **I-1**.

`IsAdminMutationLockFailure` also returns true when any exception in the chain has message exactly `LastActiveAdminLockFailedMessage` (lines 414–415). The `THROW` text is that same Persian sentence, so a provider that surfaced the message without error `50001` would still classify as lock failure.

The source test `SqlServerLock_UsesTransactionOwnedExclusiveAppLock` (`LastAdminInvariantSourceTests.cs` lines 37–45) still checks resource name, `Exclusive`, `Transaction`, `sp_getapplock`, and `IsSqlServer()`. It does not execute the batch.

---

## 9. Mandatory review area 6 — ChangeTracker restoration after failures

On any exception inside the mutation `try`, `trackerSnapshot.Restore(db)` runs (lines 345–348). Capture happens after the gate wait and before `BeginTransactionAsync` (lines 334–335).

Restore behavior (`AuthService.cs` lines 452–467, 502–513):

1. Detach every currently tracked entity that was not in the snapshot.
2. For each snapshot entity, reattach via `db.Entry(Entity)`, restore current values, restore original values when the live state is `Unchanged`/`Modified`/`Deleted`, then restore the snapshot `EntityState`.

Expected outcomes:

| Failure | Database | Tracker intent |
| --- | --- | --- |
| Role resolution or last-admin rejection, before `SaveChangesAsync` | Unchanged; transaction dispose rolls back | Mutation-loaded entities detached if they were not caller-owned; caller-owned entries restored |
| `sp_getapplock` failure / timeout | Unchanged | Same restore |
| `SaveChangesAsync` throws | Unchanged if the provider aborted the save | Restore pre-mutation states, including caller pending changes |
| `SaveChangesAsync` succeeds and `CommitAsync` throws | Rolled back by transaction dispose | Snapshot must revert accepted values and reattach deleted `UserRole` rows |

The new shared-context tests target the last two rows (`LastAdminInvariantTests.cs` lines 328–423). After a simulated commit failure, the test reloads the mutated user with `Include` on the same context and asserts Admin remains and HR is absent, then calls `SaveChangesAsync` and re-reads the database (lines 381–389). That is the right shape for the prior **I-5** dirty-tracker hazard.

Static residual risk: the snapshot stores entity instances and scalar `PropertyValues`, not a separate navigation-collection copy. Role replacement does `RemoveRange(user.Roles)` and `Add` new `UserRole` rows (lines 293–295). After a successful save, deleted `UserRole` entities become detached and new ones become `Unchanged`. Restore detaches entities that were not in the snapshot and reattaches snapshot `UserRole` instances. If relationship fixup later rediscovered a detached replacement `UserRole` still reachable from `user.Roles`, a later `SaveChangesAsync` could rewrite the rolled-back assignment. The failed-commit test would catch that specific SQLite case if it ran and failed. This review did not re-execute the test. Production factory contexts are disposed after the call, so this residual applies to borrowed-context reuse.

Prior **I-5** is addressed in code for the failure path. Production UsersPage remains protected by factory disposal even if restore were incomplete.

Validation failure before tracker writes, such as last-admin rejection, does not itself dirty `UserRole` rows. Restore still runs and is then mostly a detach of newly loaded entities.

---

## 10. Mandatory review area 7 — preservation of unrelated pending changes

The snapshot is explicitly designed to keep caller-owned entries (`AuthService.cs` lines 435–438, 452–467).

**Failure path.** `SharedContext_FailedSaveChanges_DoesNotPersistRolledBackMutation_AndKeepsCallerPendingChanges` loads a viewer, sets `pending.DisplayName = "caller-pending"`, fails `AssignRolesAsync` in `SavingChanges`, asserts the viewer entry is still `Modified`, then saves and asserts the pending display name persisted while the role mutation did not (`LastAdminInvariantTests.cs` lines 328–361). `SharedContext_FailedCommit_PreservesUnrelatedCallerPendingChanges` repeats the pending-change assertion after a simulated commit failure (lines 397–423). Those tests cover one unrelated `Modified` `AppUser`. They do not cover unrelated `Added` or `Deleted` entities.

**Success path.** `action()` still calls `db.SaveChangesAsync()` (`AuthService.cs` lines 105, 135, 156, 170). EF Core `SaveChangesAsync` writes every pending tracker change, not only the admin mutation. If a borrowed context already tracks an unrelated `Added`, `Modified`, or `Deleted` entity, a successful `AssignRolesAsync` / `SetActiveAsync(false)` / `DeleteUserAsync` / `UpdateRolesAndDisplayNameAsync` commits that unrelated work inside the admin serializable transaction. Restore does not run on success. No test asserts this success-path flush. See **I-4**.

Production `UsersPage` creates a fresh factory context per call, so the success-path flush does not affect the supported UI. The borrowed-context constructor remains public and is used by `AuthFlowTests` (`AuthFlowTests.cs` line 27).

Rollback/restore on failure is intended not to clobber unrelated pending changes. The two shared-context tests are the evidence for the `Modified` case. This review did not re-execute them.

---

## 11. Mandatory review area 8 — mixed concurrent demotion, deactivation, and reactivation

### 11.1 Serialization

Admin-reducing work still acquires locks in this order: process gate → serializable transaction → application lock → recount and write (`AuthService.cs` lines 332–343). Recount and user load happen after lock acquisition (`RequireUserWithRolesAsync` / `CountOtherActiveAdminsAsync` inside the action). That avoids a stale pre-lock recount on a fresh factory context.

`HR/DB/DbScript.sql` still sets `ALLOW_SNAPSHOT_ISOLATION OFF` (line 55) and `READ_COMMITTED_SNAPSHOT OFF` (line 59). Default reads are locking `READ COMMITTED`. Cross-process safety still depends on `SERIALIZABLE` plus `sp_getapplock`.

### 11.2 Two admins removing each other

In-process, `AdminMutationGate` serializes the two mutations. The first succeeds and leaves one active Admin. The second recounts and is rejected. SQLite tests cover concurrent demotion, concurrent deactivation, and mixed demotion/deactivation (`LastAdminInvariantTests.cs` lines 138–221). The mixed test now requires exactly one success, one last-admin domain message, and a persisted state matching the loser (lines 192–220). Those tests use the factory and two connections, but `IsSqlServer()` is false, so they exercise the process gate and SQLite transactions, not `sp_getapplock`.

Cross-process, the application lock is the intended serializer. That path is unexecuted. See **I-1**.

### 11.3 Reactivation concurrent with demotion

`SetActiveAsync(..., true)` still writes `IsActive = true` without the gate or application lock (lines 90–96). Reactivation cannot reduce the active-Admin count. Concurrent reactivation of a second Admin while the last active Admin is being demoted can only increase a later recount, or cause a conservative rejection if the demotion counted first. Neither outcome leaves zero active Admins, provided the demotion recount runs under `SERIALIZABLE` and does not dirty-read the uncommitted reactivation.

`ConcurrentReactivationAndDemotion_NeverLeaveZeroActiveAdmins` (`LastAdminInvariantTests.cs` lines 240–271) allows either demotion success after reactivation or last-admin rejection, and requires the inactive Admin to become active. It does not run on SQL Server.

### 11.4 Stale tracked reads on a borrowed context

`IsAdmin` reads the tracked `user.Roles` graph (lines 320–321), while `CountOtherActiveAdminsAsync` queries the database (lines 323–326). On a factory context both loads are fresh. On a borrowed context that already tracked the user, identity resolution can return the tracked instance. Production UsersPage does not use that constructor.

### 11.5 Area 8 conclusion

The static design still addresses the last-two-Admin race for supported reducing operations. Combined UsersPage save now participates in the same helper. Reactivation remains outside the lock and remains invariant-safe on the analysis above. SQL Server confirmation is still missing.

---

## 12. Mandatory review area 9 — login and other AppUser write-path interactions

`LoginAsync` (`AuthService.cs` lines 185–227) still:

- calls `EnsureRolesCoreAsync`, which can insert missing `Role` rows and `SaveChangesAsync` (lines 229–241);
- loads the user with roles;
- updates `FailedAttemptCount`, `LockoutEndUtc`, and on success `LastLoginAt`;
- does **not** take `AdminMutationGate` or `HR.Auth.LastActiveAdmin`;
- does **not** upgrade the password hash. `PasswordHasher.Verify` only checks the stored hash (`PasswordHasher.cs` lines 28–35). There is no login-time rehash path.

Other unlocked `AppUser` writers:

- `ResetPasswordAsync` (lines 68–80) rewrites password and clears lockout.
- `UpdateDisplayNameAsync` (lines 110–119).
- `CreateUserAsync` (lines 62–66).
- `SetActiveAsync(..., true)` (lines 90–96).
- `CreateInitialAdminAsync` (lines 52–60).

Admin mutations now hold `SERIALIZABLE` range locks on the recount query over `AppUser` / `UserRole` / `Role`. A concurrent login update of the same `AppUser` row can block or deadlock. SQL Server chooses a deadlock victim; the failed transaction rolls back. That is an availability risk, not a last-admin bypass, provided the victim path does not commit.

The corrections make this interaction slightly broader: every UsersPage save, including a Viewer display-name or role edit, now enters `ExecuteAdminSensitiveMutationAsync` (`UsersPage.xaml.cs` line 155; `AuthService.cs` lines 130–136). Parent UsersPage already took that path for `AssignRolesAsync`; the display-name write is now inside the same serializable unit instead of a later non-serializable `SaveChangesAsync`.

No test runs login concurrently with an admin mutation. See **I-2** (prior **I-4**).

Lockout cannot deactivate an Admin or remove the Admin role (`LoginPolicy.cs`; `LoginAsync` writes only failure/lockout/`LastLoginAt`). A locked Admin still counts as active for the invariant. That is consistent with `IsActive`, and it is pre-existing.

---

## 13. Mandatory review area 10 — behavioral test quality and missing SQL integration coverage

At `3c44a1ab` the last-admin tests are:

| File | Facts | Provider |
| --- | --- | --- |
| `LastAdminInvariantTests.cs` | 17 | SQLite file via `OfflineAuthDbContext` |
| `LastAdminInvariantSourceTests.cs` | 3 | Source text only |
| `LastAdminLockMappingTests.cs` | 4 | In-memory `SqlException` via reflection; no connection |

The implementation report claims Release build with warnings as errors, full offline suite `304` passed / `35` skipped, and focused `LastAdmin` `24` passed. This review did not re-execute those commands.

### 13.1 What the new tests do well

- Combined save success, rejected demotion, and failed save assert persisted role and display name (`LastAdminInvariantTests.cs` lines 273–326).
- Mixed concurrency now checks the losing domain message and the persisted loser state (lines 192–220).
- Reactivation concurrent with demotion checks both legal outcomes (lines 240–271).
- Shared-context failed save and failed commit check that a later `SaveChangesAsync` does not persist the rolled-back role change (lines 351–361, 387–389).
- Lock mapping preserves `InnerException` and keeps SQL text out of the domain message (`LastAdminLockMappingTests.cs` lines 14–77).

These are runtime assertions against a real SQLite database or against mapper functions. They are not mocks of `AuthService`.

### 13.2 Weak or incomplete proofs

- `UpdateRolesAndDisplayName_FailedSave_RollsBackRoleAndDisplayName` arms `ControllableSaveChangesInterceptor`, which throws in `SavingChanges` **before** SQL (`LastAdminInvariantTests.cs` lines 309–326, 541–569). The database would remain unchanged even without a transaction. The test does not call `SaveChangesAsync` again on the same context, so it does not prove tracker restore. The stronger rollback proof is the commit interceptor, which throws in `TransactionCommitting` after save (lines 572–603).
- `LastAdmin_SelfDemotion_IsRejected` (lines 223–238) repeats `SoleAdmin_CannotBeDemoted` (lines 37–51) with the same actor and the same service call.
- `LastAdminLockMappingTests` construct `SqlException` by reflection (lines 79–101). They prove `MapAdminMutationLockFailure`, not that SQL Server returns `50001` for timeout/cancel/deadlock/`-999`.
- Source tests still prove strings and relative order (`LastAdminInvariantSourceTests.cs` lines 9–71).
- Concurrent SQLite tests still skip `AcquireSqlServerAdminMutationLockAsync` because `IsSqlServer()` is false (`AuthService.cs` lines 359–360).
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate` (`AuthFlowTests.cs` lines 16–64) still has no last-admin demotion, deactivation, lock, or concurrent SQL case. It is skipped unless the SQL fixture is opted in.
- No test covers unrelated pending `Added`/`Deleted` entities, success-path flush of pending changes, login-versus-mutation deadlock, or live `sp_getapplock` timeout.

### 13.3 SQL Server behaviors that remain untested offline

On an isolated non-production catalog, never `Personnel`:

1. Sole Admin demotion, deactivation, and deletion each throw and leave one active Admin.
2. Two active Admins: demote / deactivate / delete one succeeds.
3. Combined role-and-name save commits both values, and a rejected last-admin demotion writes neither.
4. Two connections, two processes: concurrent demotion of the last two Admins leaves one active Admin.
5. Mixed demotion + deactivation across two processes.
6. `sp_getapplock` is granted inside the transaction and released on commit and on rollback.
7. Lock timeout (`@LockTimeout = 15000`) returns `LastActiveAdminLockFailedMessage` and writes nothing.
8. Unrelated SQL failure during the lock batch returns `AdminMutationSqlFailedMessage`.
9. The T-SQL batch compiles and `THROW 50001` surfaces as the domain error.
10. Failed mutation leaves persisted `AppUser` / `UserRole` unchanged.
11. Login during an Admin mutation does not leave zero active Admins; record deadlock/timeout behavior.
12. UsersPage rejected save restores the persisted Admin role (Windows UI).

See **I-1** and **I-5**.

---

## 14. Mandatory review area 11 — remaining prior I-1 and I-4

Prior review `d24afc65abc8858f2ee0554363271117c235268d` recorded:

> **I-1. SQL Server runtime validation and SQL integration tests are missing.**  
> P0-6 required an Auth SQL Server test. The new tests use SQLite (`LastAdminInvariantTests.cs` lines 8–12, 272–275) and skip `AcquireSqlServerAdminMutationLockAsync` because `IsSqlServer()` is false (`AuthService.cs` lines 318–319). `AuthFlowTests.cs` lines 16–64 still contain no last-admin SQL case. Cross-process safety depends on unexecuted SQL Server behavior. This is the integration condition.

> **I-4. Serializable Admin mutations can block or deadlock with login and other `AppUser` writers.**  
> Admin-reducing work now runs at `IsolationLevel.Serializable` (`AuthService.cs` line 305). `LoginAsync` updates the same `AppUser` rows without the application lock (lines 192–205). The shipped database uses locking reads (`DbScript.sql` lines 55, 59). A deadlock victim or lock wait can fail a legitimate Admin change or a login. The invariant stays intact if the failed transaction rolls back. This interaction is untested.

### 14.1 Prior I-1 at `3c44a1ab` — still open; this review’s **I-1**

The corrections did not add a SQL Server last-admin test, did not execute `sp_getapplock`, and did not change `IsSqlServer()` short-circuiting. Current citations:

- SQLite-only invariant tests: `LastAdminInvariantTests.cs` lines 10–13, 508–516.
- Lock skipped off SQL Server: `AuthService.cs` lines 359–360.
- Mapping tests state live `sp_getapplock` is **NOT RUN**: `LastAdminLockMappingTests.cs` lines 9–10.
- `AuthFlowTests.cs` lines 16–64 still contain no last-admin SQL case.
- Implementation report section 6 lists SQL Server cross-process tests, live `sp_getapplock`, live `SERIALIZABLE` recount, and two-process races as **NOT RUN**.
- Windows validation `d356ce7` passed parent `eb42c464` offline (`292` tests, `12` focused last-admin tests) and recorded zero SQL Server connections. It did not validate `3c44a1ab`.

What remains unproven on SQL Server after the corrections:

- The T-SQL batch compiles, including semicolon termination before `THROW`.
- `@lockResult < 0` actually fires for timeout, cancel, deadlock victim, and `-999`.
- Transaction-owned lock release on commit and rollback, with no pooled-connection leak.
- Two processes cannot remove the last two active Admins.
- Combined save rollback on SQL Server.
- Shared-context restore after a real SQL Server failed commit.

This remains the integration condition. It is Important, not a static Blocker: no supported-path code was found that skips the lock helper on SQL Server, and fail-closed mapping still protects the invariant if the batch throws. Production SQL Server use is still unvalidated.

### 14.2 Prior I-4 at `3c44a1ab` — still open; this review’s **I-2**

The corrections did not change `LoginAsync`, `ResetPasswordAsync`, reactivation, or isolation level. Current citations:

- Serializable admin transaction: `AuthService.cs` line 340.
- Login writes: `AuthService.cs` lines 203–216.
- Locking reads: `DbScript.sql` lines 55 and 59.
- Combined UsersPage save now holds the serializable unit for the whole role-and-name write: `AuthService.cs` lines 130–136; `UsersPage.xaml.cs` line 155.

The deadlock/blocking analysis from the prior review still holds. The invariant remains intact if the victim rolls back. Availability of login and of admin mutation is untested under SQL Server locking. Combined save slightly lengthens the serializable window for ordinary user edits.

No code change in `3c44a1ab` closes prior **I-4**.

### 14.3 Prior findings the corrections targeted

| Prior ID | Status at `3c44a1ab` | Evidence |
| --- | --- | --- |
| I-2 two-commit UsersPage save | Closed on the UsersPage path | `UsersPage.xaml.cs` line 155; `UpdateRolesAndDisplayNameAsync` lines 125–138 |
| I-3 lock vs unrelated SQL message | Closed at the mapping layer; live batch unexecuted | `MapAdminMutationLockFailure` lines 391–405; `LastAdminLockMappingTests` |
| I-5 dirty shared tracker after failure | Addressed in code; tests added; this review did not re-run them | Snapshot/restore lines 334–348, 439–514; shared-context tests lines 328–423 |
| I-6 listed test gaps | Partially closed offline | Mixed-message assertions, reactivation, self-demotion, combined save, tracker tests, mapping tests. SQL and WPF remain open. |
| I-7 UsersPage WPF recovery | Still open | This review’s **I-3** |

---

## 15. Findings

### 15.1 Blocker (0)

No static defect was found that lets a supported `AuthService` or `UsersPage` path persist zero active Admins, or that makes the current SQL Server configuration unable to begin the new user transaction. The corrections do not reopen the last-admin hole on static inspection.

### 15.2 Important (5)

**I-1. Prior I-1 remains: SQL Server runtime validation and SQL integration tests are missing.**  
See section 14.1. Cross-process safety still depends on unexecuted SQL Server behavior. Isolated SQL Server execution is mandatory before production integration.

**I-2. Prior I-4 remains: serializable Admin mutations can block or deadlock with login and other `AppUser` writers.**  
See section 14.2. Combined UsersPage save now keeps display-name writes inside the same serializable unit. Untested on SQL Server.

**I-3. Prior I-7 remains: UsersPage recovery is proven only in source, and create/reset errors still skip reload.**  
`ShowMutationErrorAsync` is still the recovery shape (`UsersPage.xaml.cs` lines 211–234). This review could not run WPF. `Create_Click` and `Reset_Click` still only set `StatusText` (lines 138–141, 181–183). Reset cannot change Admin state. Create cannot remove the last Admin. The remaining gap is unverified UI behavior for the reducing operations.

**I-4. Successful borrowed-context admin mutations flush unrelated pending tracker changes.**  
`SaveChangesAsync` inside the mutation helper writes the whole tracker (`AuthService.cs` lines 105, 135, 156, 170). Failure-path tests preserve one unrelated `Modified` `AppUser` (`LastAdminInvariantTests.cs` lines 328–361, 397–423). No test covers success-path flush or unrelated `Added`/`Deleted` entities. Production factory contexts start empty, so UsersPage is unaffected. The public borrowed-context constructor remains in use by tests.

**I-5. Remaining test gaps leave SQL behavior and some rollback claims weakly proven.**  
See section 13.2 and 13.3. The failed-save interceptor aborts before SQL. Lock-mapping tests never execute the T-SQL batch. Source tests remain string proofs. This review did not re-execute the offline suite.

### 15.3 Deferred (10)

**D-1. Direct database edits can still remove the last active Admin.**  
No trigger or constraint encodes the invariant (`DbScript.sql` `AppUser` / `Role` / `UserRole`). Supported operations go through `AuthService`.

**D-2. Manual role rename or delete is outside the application and can desynchronize Admin detection.**  
`EnsureRolesCoreAsync` inserts missing canonical names only (`AuthService.cs` lines 229–237).

**D-3. C# ordinal Admin matching and SQL collation matching can diverge on non-canonical `Role.Name` values.**  
`IsAdmin` uses C# `==` (`AuthService.cs` lines 320–321). `CountOtherActiveAdminsAsync` uses SQL equality (lines 323–326). Seed data is exact `Admin` (`DbScript.sql` line 2197; `AppRoles.cs` line 5).

**D-4. Enabling `EnableRetryOnFailure` later would break the new user-initiated transactions unless they are wrapped in the execution strategy.**  
Current configuration does not enable retry (`PersonnelDbContext.cs` lines 17–25; `AppComposition.cs` lines 28–31).

**D-5. UsersPage displays only the first role on a multi-role user.**  
`UserRow.From` (`UsersPage.xaml.cs` line 281). Pre-existing. A later save writes a single combo role. Last-Admin demotion is refused by the service.

**D-6. `CreateInitialAdminAsync` can race on an empty user table and create two initial Admins.**  
`AuthService.cs` lines 55–58. This cannot produce zero Admins.

**D-7. Session roles are not refreshed after a successful self-demotion when another Admin remains; toggle success text is written before reload.**  
`AuthSession` is process memory (`AppRoles.cs` lines 40–46). `ToggleActive_Click` sets success text before `ReloadAsync` (`UsersPage.xaml.cs` lines 197–199).

**D-8. Process gate wait has no timeout; application-lock timeout is a fixed 15 seconds.**  
`AdminMutationGate.WaitAsync()` (`AuthService.cs` line 334) waits until the holder finishes. `@LockTimeout = 15000` (line 371).

**D-9. Borrowed-context admin mutations do not join an ambient transaction.**  
`BeginTransactionAsync` is unconditional (`AuthService.cs` line 340). An already-open transaction fails closed. Production factory contexts have no ambient transaction.

**D-10. Post-lock `SaveChangesAsync` and commit provider failures are not mapped to `AdminMutationSqlFailedMessage`.**  
Mapping wraps only the lock batch (`AuthService.cs` lines 376–383, 391–405). UsersPage writes `error.Message` (`UsersPage.xaml.cs` line 233). A later `DbUpdateException` can still surface provider text. The operation remains fail-closed.

---

## 16. Conditions for integration

1. Run the isolated SQL Server cases in section 13.3. Do not use production `Personnel`.
2. Confirm the `sp_getapplock` batch compiles, grants on `0`/`1`, and fails closed on `-1`/`-2`/`-3`/`-999` with `LastActiveAdminLockFailedMessage`.
3. Confirm unrelated SQL failures during that batch return `AdminMutationSqlFailedMessage` and preserve the inner exception.
4. Confirm two processes cannot remove the last two active Admins.
5. Confirm rollback after a rejected or failed combined save leaves both role and display name unchanged.
6. Record login-versus-admin-mutation blocking and deadlock behavior on SQL Server.
7. Treat Important findings **I-1** through **I-5** as open follow-up. They do not, on static evidence, reopen the last-admin hole on supported paths.
8. Do not merge this review branch as a substitute for that SQL Server run. This review commit contains documentation only.

---

## 17. Conclusion

`3c44a1aba4414793f6623710e841646145e1232f` is a focused correction on parent `eb42c4641a7a4ca4f36fddbb59dffb6153057599`. UsersPage role and display-name save is now one service transaction. Lock-batch failures are classified separately from unrelated SQL errors. Shared-context failures restore a tracker snapshot. Additional SQLite tests cover several hazards the prior review named.

Prior **I-1** and prior **I-4** remain open and are reclassified here as **I-1** and **I-2**. Supported production mutation paths were re-inspected across `AuthService`, `UsersPage`, `LoginWindow`, employee delete, and schema constraints. No supported path was found that can persist zero active Admins.

Static review supports **APPROVE WITH CONDITIONS**. The corrections are a credible close of the targeted prior findings on the factory UI path. They are **not** safe to treat as SQL Server-validated. SQL Server runtime validation remains mandatory.
