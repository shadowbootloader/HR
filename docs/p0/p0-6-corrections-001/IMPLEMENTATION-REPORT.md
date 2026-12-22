# P0-6 corrections — implementation report

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-CORRECTIONS-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-6-corrections-001` |
| Exact parent | `eb42c4641a7a4ca4f36fddbb59dffb6153057599` |
| Review reference | `d24afc65abc8858f2ee0554363271117c235268d` (`docs/grok-b-p0-6-review-001/P0-6-INDEPENDENT-REVIEW.md`) |
| Implementation commit | The single commit on this branch whose parent is `eb42c4641a7a4ca4f36fddbb59dffb6153057599`. Resolve with `git rev-parse HEAD` after checkout. |
| SQL Server / LocalDB / `Personnel` | **NOT RUN**. Not connected. |
| Schema migration | None. |
| Pull request / merge | Not opened. Not merged. |

This report is part of the single implementation commit. `git rev-parse HEAD^` on that commit is exactly `eb42c4641a7a4ca4f36fddbb59dffb6153057599`.

The independent review findings addressed here are **I-2**, **I-3**, **I-5**, and **I-6**. Findings **I-1**, **I-4**, **I-7**, and deferred items **D-1** through **D-8** remain open.

---

## 1. What changed

### Files changed

- `HR.Core/Services/Auth/AuthService.cs`
- `HR/Pages/UsersPage.xaml.cs`
- `HR.Tests/LastAdminInvariantTests.cs`
- `HR.Tests/LastAdminInvariantSourceTests.cs`
- `HR.Tests/LastAdminLockMappingTests.cs` (new)
- `docs/p0/p0-6-corrections-001/IMPLEMENTATION-REPORT.md` (this report)

Not changed: schema scripts, migrations, Recovery, `FeatureEnabled`, login flow, SQL opt-in variables, production `PersonnelDbContext` mapping.

---

## 2. I-2 — Atomic UsersPage save

**Review finding.** `UsersPage.SaveChanges_Click` called `AssignRolesAsync` and then `UpdateDisplayNameAsync` on separate factory contexts. A rejected demotion no longer wrote the display name, but a successful role write followed by a failed display-name write left the role change committed.

**Correction.**

- Added `AuthService.UpdateRolesAndDisplayNameAsync(userId, roles, displayName)`.
- The method uses one `DbContext` from `RunAsync` and one serializable transaction through `ExecuteAdminSensitiveMutationAsync`.
- Role replacement and display-name assignment happen in that same unit of work, then a single `SaveChangesAsync` and commit.
- The last-active-Admin recount still runs after the process gate and, on SQL Server, after the application lock. Demotion of the last active Admin still throws `LastActiveAdminDemotionMessage`.
- A failure in role resolution, last-admin rejection, `SaveChanges`, or commit leaves both persisted values unchanged.
- `UsersPage.SaveChanges_Click` now calls only `UpdateRolesAndDisplayNameAsync`.
- `AssignRolesAsync` and `UpdateDisplayNameAsync` remain available for other callers.

**Behavioral proof.**

- `UpdateRolesAndDisplayName_PersistsBothValuesTogether`
- `UpdateRolesAndDisplayName_RejectedDemotion_LeavesRoleAndDisplayNameUnchanged`
- `UpdateRolesAndDisplayName_FailedSave_RollsBackRoleAndDisplayName`

---

## 3. I-3 — SQL error diagnostics

**Review finding.** `AcquireSqlServerAdminMutationLockAsync` wrapped every exception other than `InvalidOperationException` as `LastActiveAdminLockFailedMessage`. Timeout, deadlock victim, permission errors, and batch failures became the same retry text, and operators lost the underlying SQL cause.

**Correction.**

- The stable lock message is unchanged: `قفل تغییر مدیران سامانه گرفته نشد. دوباره تلاش کنید.`
- Unrelated SQL failures now use a different stable domain message: `تغییر مدیران سامانه انجام نشد. دوباره تلاش کنید.`
- `MapAdminMutationLockFailure` classifies a failure as lock acquisition only when the exception chain contains SQL Server error `50001` (`THROW` from the `sp_getapplock` batch) or the exact lock domain message.
- Every other SQL or provider failure is mapped to `AdminMutationSqlFailedMessage`.
- Both mapped exceptions keep the original exception as `InnerException`.
- `UsersPage` still writes `error.Message` to `StatusText`. The domain messages contain no SQL text, permission text, or connection details.
- `OperationCanceledException` is rethrown unchanged.

Live `sp_getapplock` execution remains **NOT RUN**. Mapping is covered offline by constructing `SqlException` instances with error numbers `50001`, `229`, and `53`.

**Behavioral proof.**

- `LastAdminLockMappingTests.LockFailure_MapsToStableDomainMessage_AndPreservesOriginalException`
- `LastAdminLockMappingTests.SqlError50001_IsClassifiedAsLockAcquisitionFailure`
- `LastAdminLockMappingTests.UnrelatedSqlFailure_IsNotClassifiedAsApplicationLockTimeout`
- `LastAdminLockMappingTests.NestedUnrelatedSqlFailure_KeepsOriginalException_AndHidesSqlDetailsFromTheDomainMessage`

---

## 4. I-5 — Shared-context failure safety

**Review finding.** The shared-context constructor remains public. After `SaveChangesAsync` mutated tracked entities, a failed save or commit rolled back the database while the tracker still held deleted, modified, or post-save unchanged entities. The next `SaveChangesAsync` on that context could persist a rolled-back mutation.

**Correction.**

- `ExecuteAdminSensitiveMutationAsync` now captures a `ChangeTracker` snapshot before the mutation.
- On any failure, including failed `SaveChanges` and failed commit, the snapshot is restored after the transaction rolls back.
- Entities loaded or written only by the mutation are detached.
- Caller-owned entries that were already tracked keep their pre-mutation state, current values, and original values.
- Unrelated pending caller changes are not cleared.

Production `UsersPage` still uses the factory constructor, which disposes the context after each call. The snapshot restore protects tests and any shared-context caller.

**Behavioral proof.**

- `SharedContext_FailedSaveChanges_DoesNotPersistRolledBackMutation_AndKeepsCallerPendingChanges`
- `SharedContext_FailedCommit_DoesNotLeaveReusableDirtyTrackedEntities`
- `SharedContext_FailedCommit_PreservesUnrelatedCallerPendingChanges`

---

## 5. I-6 — Regression tests

The review recorded these gaps: the mixed concurrency test accepted any `InvalidOperationException`; source tests proved strings rather than runtime; there was no test for lock-failure mapping, reactivation concurrent with demotion, shared-context tracker state, last-Admin self-demotion, or atomic role-plus-name save.

This change adds behavioral tests for each of those cases. Existing source tests were updated only where the production call site changed (`UsersPage` now uses the combined save). New coverage is runtime behavior, not source-string replacement.

| Required case | Test |
| --- | --- |
| Mixed demotion/deactivation concurrency | `ConcurrentDemotionAndDeactivation_OfTheLastTwoAdmins_LeaveAtLeastOneActiveAdmin` now requires exactly one success, one last-admin domain failure, and a persisted state that matches the losing operation. |
| Last-admin self-demotion | `LastAdmin_SelfDemotion_IsRejected` |
| Reactivation concurrent with demotion | `ConcurrentReactivationAndDemotion_NeverLeaveZeroActiveAdmins` |
| Shared-context failure and recovery | The three shared-context tests listed under I-5 |
| Atomic role plus display-name update, success | `UpdateRolesAndDisplayName_PersistsBothValuesTogether` |
| Atomic role plus display-name update, failure rollback | `UpdateRolesAndDisplayName_RejectedDemotion_LeavesRoleAndDisplayNameUnchanged` and `UpdateRolesAndDisplayName_FailedSave_RollsBackRoleAndDisplayName` |
| Lock failure mapping without SQL Server | `LastAdminLockMappingTests` |

WPF interactive runtime remains deferred. UsersPage recovery is still not executed as a live WPF session in this environment.

---

## 6. Validation

SQL opt-in variables were unset: `HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL_SERVER_IDENTITY`, and `HR_DI_LIFETIME_SQL_OPT_IN`. No SQL Server, LocalDB, or `Personnel` connection was opened.

### Release build, warnings as errors

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: Build succeeded. **0 Warning(s). 0 Error(s).** Projects built: `HR.Core`, `HR` (`net10.0-windows` with Windows targeting), `HR.Tests`.

### Full offline suite

```text
dotnet test HR.slnx -c Release --no-build
```

Result: **Failed 0, Passed 304, Skipped 35, Total 339.**

Parent `eb42c4641a7a4ca4f36fddbb59dffb6153057599` reported Passed 292, Skipped 35, Total 327. This commit adds 12 tests. The 35 skipped tests remain the existing SQL-backed cases.

### Focused P0-6 tests

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~LastAdmin
```

Result: **Failed 0, Passed 24, Skipped 0, Total 24.**

That filter includes `LastAdminInvariantTests`, `LastAdminInvariantSourceTests`, and `LastAdminLockMappingTests`.

### SQL tests — NOT RUN

The following remain **NOT RUN** in this environment, as required:

- SQL Server cross-process integration tests
- Live `sp_getapplock` acquisition, timeout, and release
- Live SQL Server `SERIALIZABLE` recount-and-write
- Two OS processes against one SQL Server database
- `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate` (skipped; SQL fixture opt-in unset)
- All other `HR_TEST_SQL` / DI lifetime SQL Server cases (35 skipped)

SQLite offline tests exercise the process gate, serializable transactions, tracker restore, and atomic save. They do not execute `sp_getapplock`.

---

## 7. Schema migration status

No schema migration. No Recovery changes. No `FeatureEnabled` changes.

---

## 8. Unresolved and deferred findings

These items from review `d24afc65abc8858f2ee0554363271117c235268d` were explicitly out of scope or remain open:

### Important, not addressed in this task

- **I-1.** SQL Server runtime validation and SQL integration tests are missing. Isolated SQL Server execution is still mandatory before production integration. **NOT RUN.**
- **I-4.** Serializable Admin mutations can block or deadlock with login and other `AppUser` writers. Untested on SQL Server.
- **I-7.** UsersPage recovery is proven only in source, and create/reset errors still skip reload. WPF interactive runtime was deferred.

### Deferred

- **D-1.** Direct database edits can still remove the last active Admin.
- **D-2.** Manual role rename or delete is outside the application.
- **D-3.** C# ordinal Admin matching and SQL collation matching can diverge on non-canonical `Role.Name` values.
- **D-4.** Enabling `EnableRetryOnFailure` later would break user-initiated transactions unless they run inside the execution strategy.
- **D-5.** UsersPage displays only the first role on a multi-role user.
- **D-6.** `CreateInitialAdminAsync` can race on an empty user table and create two initial Admins.
- **D-7.** Session roles are not refreshed after a successful self-demotion when another Admin remains; toggle success text is written before reload.
- **D-8.** Process gate wait has no timeout; application-lock timeout is a fixed 15 seconds.

### Explicitly deferred by this task

- SQL Server cross-process integration test execution. **NOT RUN.**
- Live `sp_getapplock` and `SERIALIZABLE` validation. **NOT RUN.**
- WPF interactive runtime. **NOT RUN.**
- Broad `AuthService` refactoring. Not attempted.
