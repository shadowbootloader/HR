# DI transaction-boundary Option B implementation

| Field | Value |
| --- | --- |
| Task | `TASK-SAMI-DI-TRANSACTION-BOUNDARY-OPTION-B-IMPLEMENTATION-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/transaction-boundary-option-b-001` |
| Exact parent | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Implementation commit | The single commit on this branch whose parent is `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`. Resolve with `git rev-parse HEAD` after checkout. |
| Reference review (read-only, not merged) | `75988029fa571305e529cf59d0a85f4c71ef39ee` (`docs/sami-di-transaction-boundary-review-002/DI-TRANSACTION-BOUNDARY-REVIEW.md`) |
| SQL Server / LocalDB / `Personnel` / migrations | Not executed. Not connected. |
| Pull request / merge | Not opened. Not merged. |

This report is part of the single implementation commit. `git rev-parse HEAD^` on that commit is exactly `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`.

---

## 1. What changed

Option B from the transaction-boundary review is implemented on `EmployeeService` only:

1. `CreateAsync` begins the explicit employee transaction **before** `DocumentLinkService.SyncEmployeeAsync`.
2. `UpdateAsync` begins the explicit employee transaction **before** document synchronization.
3. `HardDeleteAsync` now uses one explicit transaction covering the employee-graph reads, related-row staging, document-row removal, `SaveChangesAsync`, and commit.

Assessment recording stays inside the same create/update transaction. `DocumentLinkService` still borrows the caller context. Factory `Enter()` / `OperationScope` ownership is unchanged. `DepartmentService` was not modified.

### Files changed

- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DiLifetimeCrossServiceTests.cs`
- `HR.Tests/DiLifetimeTransactionBoundaryTests.cs` (new)
- `HR.Tests/EmployeeWriteOrderSourceTests.cs` (new)
- `docs/di-transaction-boundary-option-b-001/DI-TRANSACTION-BOUNDARY-IMPLEMENTATION-REPORT.md` (this report)

Not changed: `DepartmentService`, Recovery, `FeatureEnabled`, migrations, schema scripts, `SqlServerFixture`, `HR_TEST_SQL`.

---

## 2. Transaction ordering and context ownership

Line numbers below refer to `HR.Core/Services/Data/EmployeeService.cs` in this commit.

### 2.1 Shared ownership (unchanged)

- Factory mode: `Enter()` creates one `PersonnelDbContext` per public operation and `OperationScope.DisposeAsync` disposes it.
- Borrowed mode (`new EmployeeService(db)`): `Enter()` is a no-op; the caller owns the context. `Dispose()` on the service does not dispose a borrowed context (`_ownsContext == false`).
- `DocumentLinkService` never opens or disposes a context. Create, update, and hard delete still pass the operation `Db`.
- `new AssessmentService(Db)` borrows the same context. `SaveAttemptAsync` starts its own transaction only when `CurrentTransaction` is null, so assessment writes join the employee transaction.

### 2.2 `CreateAsync`

Order:

1. `Enter()`, access check, assign `EmployeeId` if empty, `NormalizeForInsert`, `ValidateAsync` (lines 225–236). Validation queries still run **before** the transaction. That preserves the existing uniqueness checks and the client-assigned GUID used for `employees/{employeeId:N}`.
2. `BeginTransactionAsync` (line 240).
3. `Db.Employees.Add(employee)` (line 241). The employee is tracked before document rows are staged. `PersonFile` instances on that same graph remain the objects `SyncEmployeeAsync` rewrites.
4. `SyncEmployeeAsync(Db, employee)` (line 242). Document `SELECT`s, `FileType` / `DocumentType` lookups, and later deferred `Document` inserts now start while `CurrentTransaction` is non-null.
5. `SaveChangesAsync` (line 243). Employee insert and tracked document writes flush in this transaction. EF still orders the employee insert before dependent document rows.
6. Optional `RecordSelfAssessmentAsync` on the borrowed assessment service (lines 244–245).
7. `CommitAsync` (line 246).
8. `DbUpdateException` is still rewritten to `InvalidOperationException`. Any exception leaves `await using var tx` uncommitted; dispose rolls the SQL transaction back. The operation context is then disposed by `await using var operation`.

`EmployeeId` is assigned before sync, so folder naming does not need the insert to have been flushed. Adding the employee before sync keeps the new row in the tracker before `Document` entities are added.

### 2.3 `UpdateAsync`

Order:

1. `Enter()`, access check, load `existing` with children, `ValidateAsync`, tracker mutations including `ReplaceChildren(..., existing.PersonFiles, employee.PersonFiles, ...)` (lines 257–382). These steps stay outside the transaction, matching the previous load/validate/mutate sequence.
2. `BeginTransactionAsync` (line 386).
3. `SyncEmployeeAsync(Db, employee)` (line 387) on the **incoming** graph after `PersonFile` rows have been attached to `existing`. Path rewrites still land on the tracked `PersonFile` instances that `SaveChangesAsync` will persist.
4. `SaveChangesAsync` (line 388).
5. Optional `RecordSelfAssessmentAsync` (lines 389–390).
6. `CommitAsync` (line 391).

Failure after transaction start disposes the uncommitted transaction. Tracker edits that were never saved are discarded with the operation context.

### 2.4 `HardDeleteAsync`

Order:

1. `Enter()`, access check (lines 504–505). Unauthorized callers still fail before any transaction starts.
2. `BeginTransactionAsync` (line 507).
3. Load the employee graph and related department / direct-report rows (lines 508–558). These reads now run inside the explicit transaction.
4. Missing employee: `CommitAsync` and return `false` (lines 536–539). No writes were staged.
5. `RemoveEmployeeAsync` (line 560), assessment-attempt load, staged child removals, `SaveChangesAsync` (line 594).
6. `CommitAsync` only after `SaveChangesAsync` succeeds (line 595).
7. Any exception skips commit. `await using var tx` disposes the uncommitted transaction, which rolls SQL work back. The operation context is then disposed.

Hard delete still does not catch `DbUpdateException`; the original exception type is preserved. The new guarantee is transactional disposal, not exception rewriting.

### 2.5 Static inspection result

Inspected on this working tree after the production edit:

| Method | Transaction starts before document-link SQL | Assessment inside the same transaction | Commit only after successful writes | Context ownership unchanged |
| --- | --- | --- | --- | --- |
| `CreateAsync` | Yes. `BeginTransactionAsync` line 240, `SyncEmployeeAsync` line 242 | Yes. Lines 244–246 | Yes | Yes. Same `Enter()` / borrowed `Db` |
| `UpdateAsync` | Yes. `BeginTransactionAsync` line 386, `SyncEmployeeAsync` line 387 | Yes. Lines 389–391 | Yes | Yes |
| `HardDeleteAsync` | Yes. Transaction begins line 507, before employee load and `RemoveEmployeeAsync` line 560 | Hard delete does not call `AssessmentService`; attempt rows are removed on the same context and transaction | Yes. Commit line 595 after `SaveChangesAsync` line 594 | Yes |

Offline source-order tests in `HR.Tests/EmployeeWriteOrderSourceTests.cs` lock this order. They do not execute SQL.

---

## 3. Build

Command:

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: **succeeded**. `0 Warning(s)`, `0 Error(s)`.

SDK used: .NET SDK `10.0.405`.

---

## 4. Offline tests

SQL opt-in variables were unset for every test run:

- `HR_DI_LIFETIME_SQL_OPT_IN`
- `HR_DI_LIFETIME_SQL`
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`
- `HR_TEST_SQL`
- `HR_TEST_SQL_OPT_IN`

No SQL Server, LocalDB, `Personnel`, migration, or schema script was executed.

### 4.1 Full offline suite

```text
dotnet test HR.slnx -c Release --no-build
```

| Total | Passed | Failed | Skipped |
| --- | --- | --- | --- |
| 315 | 280 | 0 | 35 |

Skipped tests are the existing legacy SQL suite plus the `DiLifetimeSqlServerTests` collection. Skip reason for DI SQL tests: `HR_DI_LIFETIME_SQL_OPT_IN` is not set.

### 4.2 Focused DI lifetime / transaction-boundary tests

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~DiLifetime|FullyQualifiedName~EmployeeWriteOrderSourceTests|FullyQualifiedName~EmployeeServiceFactoryLifetimeTests|FullyQualifiedName~DiFinalizationFactoryLifetimeTests"
```

| Total | Passed | Failed | Skipped |
| --- | --- | --- | --- |
| 96 | 77 | 0 | 19 |

The 19 skipped tests are all `DiLifetimeSqlServerTests`. The 77 passed tests include the new offline source-order and closed-endpoint transaction-boundary tests.

Offline tests that actually ran and are relevant to this change:

- `EmployeeWriteOrderSourceTests.CreateAsync_BeginsTransaction_BeforeDocumentSync_AndKeepsAssessmentInside`
- `EmployeeWriteOrderSourceTests.UpdateAsync_BeginsTransaction_BeforeDocumentSync_AndKeepsAssessmentInside`
- `EmployeeWriteOrderSourceTests.HardDeleteAsync_BeginsTransaction_BeforeReads_AndCommitsAfterSaveChanges`
- `EmployeeWriteOrderSourceTests.DepartmentService_WriteOrder_WasNotChangedByThisTask`
- `DiLifetimeTransactionBoundaryTests.CreateAsync_ValidationFailure_DoesNotStartATransaction_AndDisposesTheContext`
- `DiLifetimeTransactionBoundaryTests.UpdateAsync_LoadFailure_DoesNotStartATransaction_AndDisposesTheContext`
- `DiLifetimeTransactionBoundaryTests.HardDeleteAsync_ClosedEndpoint_StartsTransactionBeforeDocumentLink_AndDisposesTheContext`
- `DiLifetimeTransactionBoundaryTests.HardDeleteAsync_Unauthorized_DoesNotStartATransaction_AndDisposesTheContext`
- `DiLifetimeTransactionBoundaryTests.BorrowedEmployeeService_HardDeleteFailure_DoesNotDisposeTheCallerContext`
- Existing DI lifetime ownership, nested-operation, failure-path, and factory tests

`DiLifetimeCrossServiceTests.HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` was updated: hard delete now attempts `BeginTransactionAsync` before the employee load, so the closed-endpoint failure is no longer the `HierarchyId` mapping error. The test still asserts one operation context and disposal.

These offline tests prove source order, closed-endpoint disposal, and that create/update validation still fails before a transaction. They do **not** prove live SQL membership of `Document` or `AssessmentAttempt` commands.

---

## 5. SQL tests added or tightened — **NOT RUN**

All tests below are gated by `DiLifetimeSql` / `[Collection("DiLifetimeSql")]` / `[SkippableFact]`. They use `RecordingInterceptor` and, where files are involved, `DiLifetimeSql.UseTempStorage()`. They were **NOT RUN**. No SQL opt-in environment variable was set. Independent Grok C approval of the SQL fixture remediation is still required before these tests may be executed.

### 5.1 New SQL tests (NOT RUN)

1. `CreateAsync_DocumentSelectAndWrite_RunInsideTheEmployeeTransaction`
2. `CreateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`
3. `UpdateAsync_DocumentAndAssessmentCommands_ShareTheEmployeeTransaction`
4. `CreateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`
5. `UpdateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`
6. `UpdateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`
7. `HardDeleteAsync_UsesOneExplicitTransaction_CoveringReadsAndWrites`
8. `HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted`
9. `HardDeleteAsync_WhenTransactionStartFails_DoesNotReadOrDelete`

### 5.2 Existing SQL tests updated for Option B (NOT RUN)

1. `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` — now asserts every `[Document]` and `AssessmentAttempt` command has `CommandHadTransaction == true`.
2. `HardDelete_PassesTheOperationContextToDocumentLinkService` — now asserts one transaction start, one commit, and `CommandHadTransaction` on every recorded command.
3. `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist` — now asserts no `[Document]` command ran.

### 5.3 Existing SQL tests left in place (NOT RUN)

- `SuccessfulIndependentReads_UseAndDisposeSeparateContexts`
- `NestedSearch_ReusesContext_AndDoesNotStartATransaction`
- `ConcurrentReads_DoNotShareTrackedEntities`
- `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`
- `SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged`
- `TransactionCommitFailure_RollsBack_AndDisposesTheContext`
- `IndependentCreates_RemainIsolated_WhenOneTransactionFails`

Confirmation: **every SQL test listed in this section was NOT RUN.**

---

## 6. Remaining risks and deferred items

### 6.1 Filesystem side effects are not covered by SQL rollback

This is a residual risk. Option B moves **SQL** document-link work into the employee transaction. It does not make file operations transactional.

- Create/update still call `FileStorageService.Promote` and `TryDelete` inside `SyncEmployeeAsync` as soon as linking runs. That now happens after `BeginTransactionAsync` succeeds, so a transaction-start failure no longer promotes files. A later `SaveChanges`, assessment, or commit failure still rolls back SQL rows and can leave promoted or deleted files on disk.
- Hard delete still calls `TryDelete` from `RemoveEmployeeAsync` before `SaveChangesAsync`. If `SaveChanges` or commit fails, the explicit SQL transaction rolls back database rows. Deleted files are not restored.
- No compensation, restore, or `DeleteUnreferenced` call was added on failure paths.
- This implementation does **not** claim that filesystem operations participate in SQL rollback.

The skipped SQL test `HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted` records the current file-delete-before-save behavior. That assertion documents the residual filesystem risk; it is not evidence that files roll back.

### 6.2 Other deferred items

- Isolated SQL Server execution of the tests in section 5, pending independent Grok C approval of the SQL fixture remediation.
- Deferring `Promote` / `TryDelete` until after successful commit, or adding a compensation log.
- Applying the same explicit-transaction treatment to `DepartmentService` logo sync and delete.
- Choosing a non-default isolation level for employee writes now that document-link queries hold the transaction longer.
- `EnsureSelfAssessmentAsync` catalog seed/repair still runs inside the employee write transaction when self-assessment is recorded.
- Live proof that `Document` `SELECT`s and writes share `CurrentTransaction` remains unexecuted until the gated SQL tests are approved and run.

---

## 7. Scope confirmation

- Started from exact commit `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`.
- Reference review `75988029fa571305e529cf59d0a85f4c71ef39ee` was read with `git fetch` / `git show` only. It was not merged or cherry-picked.
- SQL Server and LocalDB tests were not executed.
- `Personnel` was not connected.
- `HR_TEST_SQL` and `SqlServerFixture` were not used to run tests.
- Migrations and schema scripts were not executed.
- Recovery was not enabled. `FeatureEnabled` was not changed.
- `DepartmentService` behavior was not modified.
- Filesystem promotion/deletion was not redesigned. No compensation logic was added.
- No pull request was opened. Nothing was merged.
