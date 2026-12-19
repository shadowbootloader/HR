# DI transaction-boundary Option B independent review

| Field | Value |
| --- | --- |
| Task | `TASK-GROK-B-DI-TRANSACTION-BOUNDARY-INDEPENDENT-REVIEW-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Role | Independent read-only reviewer |
| Exact reviewed implementation commit | `51fa53915960ad35662b3e3fcabe7ed0da919d87` (`origin/di/transaction-boundary-option-b-001`) |
| Implementation parent | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Architecture review reference | `75988029fa571305e529cf59d0a85f4c71ef39ee` (`docs/sami-di-transaction-boundary-review-002/DI-TRANSACTION-BOUNDARY-REVIEW.md`) |
| Official docs baseline / expected parent of this report | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Report path | `docs/di-grok-b-di-transaction-boundary-review-001/DI-TRANSACTION-BOUNDARY-INDEPENDENT-REVIEW.md` |
| Application source and test files | Not modified |
| SQL Server / LocalDB / `Personnel` / migrations / schema scripts | Not connected. Not executed. |
| SQL tests | Not executed. Skipped SQL tests are not treated as passed. |
| Pull request / merge / cherry-pick | Not opened. Not merged. Not cherry-picked. |

All production and test line numbers below refer to files at `51fa53915960ad35662b3e3fcabe7ed0da919d87` unless a parent citation is marked otherwise.

---

## 1. Verdict

**APPROVE WITH CONDITIONS**

Static inspection of `EmployeeService.CreateAsync`, `UpdateAsync`, and `HardDeleteAsync` shows that Option B is implemented as specified by the architecture review:

- Create and update begin the employee transaction before `DocumentLinkService.SyncEmployeeAsync`.
- Create adds the employee to the tracker before document synchronization.
- Update still attaches incoming `PersonFile` rows before the transaction, then synchronizes the incoming graph.
- Hard delete opens one explicit transaction before the employee-graph reads and commits only after `SaveChangesAsync`.
- `DocumentLinkService` still borrows the caller context and never begins a transaction.
- Borrowed `AssessmentService.SaveAttemptAsync` still joins an ambient transaction when `CurrentTransaction` is not null.
- Factory `Enter()` / `OperationScope` ownership is unchanged.
- `git diff ade90e9d007c3a48ad1e919ee18ca297de0e3fe2..51fa53915960ad35662b3e3fcabe7ed0da919d87` changes only `EmployeeService.cs` in production, plus tests and the implementation report.

The implementation is safe to proceed to isolated SQL integration testing on the fail-closed `DiLifetimeSql` fixture. That next step is required because every SQL membership, rollback, and uniqueness assertion in the new and modified SQL tests remains unexecuted.

Conditions:

1. Isolated SQL tests must run only through `DiLifetimeSql` / `HR_DI_LIFETIME_*` against a disposable `HR_DI_LIFETIME_*` catalog. They must not use `Personnel`, `HR_TEST_SQL`, or `SqlServerFixture`.
2. The nine new SQL tests and three modified SQL tests must pass before transaction membership, rollback, or file-timing claims are treated as runtime-proven.
3. Skipped SQL tests must not be recorded as passed.
4. Filesystem `Promote` / `TryDelete` remain outside SQL rollback. Option B does not close that residual risk.
5. This review did not re-execute the implementer's claimed `dotnet build` / offline `dotnet test` results. No .NET SDK was available on the review machine. Those claimed offline results are not independently re-confirmed here.

Finding counts:

| Class | Count |
| --- | --- |
| Blocker | 0 |
| Important | 0 |
| Deferred | 7 |

---

## 2. Inspection method

This report branch was created directly at `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.

Read-only commands used:

- `git fetch` of `origin/di/transaction-boundary-option-b-001`, `51fa53915960ad35662b3e3fcabe7ed0da919d87`, `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`, and `75988029fa571305e529cf59d0a85f4c71ef39ee`
- `git rev-parse origin/di/transaction-boundary-option-b-001` = `51fa53915960ad35662b3e3fcabe7ed0da919d87`
- `git log -1 --format='%H %P'` on the implementation commit: parent is exactly `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`
- `git diff --stat` and full file reads via `git show` of production services, collaborators, tests, fixture safety code, and `HR/DB/DbScript.sql`
- Architecture review and implementation report read with `git show` only

Nothing from the implementation branch was merged or cherry-picked. No application source or test file was edited. No SQL Server, LocalDB, migration, schema script, or `Personnel` connection was used.

`e36eeb959af3db81482450ddf21d8c0f1d9a9c55` is an ancestor of `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`. The architecture review inspected `b601c840901cad4c00b9f70b95b6a2e0de787db8`. The implementation parent `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` still had the pre-Option-B order: `SyncEmployeeAsync` before `BeginTransactionAsync` on create/update, and no explicit transaction in `HardDeleteAsync`.

---

## 3. Diff scope

```text
HR.Core/Services/Data/EmployeeService.cs           |  14 +-
HR.Tests/DiLifetimeCrossServiceTests.cs            |   3 +-
HR.Tests/DiLifetimeSqlServerTests.cs               | 533 ++++++++++++++++++++-
HR.Tests/DiLifetimeTransactionBoundaryTests.cs     | 134 ++++++
HR.Tests/EmployeeWriteOrderSourceTests.cs          | 121 +++++
docs/di-transaction-boundary-option-b-001/DI-TRANSACTION-BOUNDARY-IMPLEMENTATION-REPORT.md | 248 ++++++++++
```

Production change is confined to `EmployeeService.cs`. `DepartmentService`, `DocumentLinkService`, `AssessmentService`, `FileStorageService`, `PersonnelDbContext`, Recovery, `FeatureEnabled`, migrations, and schema scripts are unchanged.

The only production hunks are:

- `CreateAsync`: move `SyncEmployeeAsync` to after `BeginTransactionAsync` and after `Db.Employees.Add(employee)`.
- `UpdateAsync`: move `SyncEmployeeAsync` to after `BeginTransactionAsync`.
- `HardDeleteAsync`: begin a transaction after the access check; commit and return `false` when the employee is missing; commit after successful `SaveChangesAsync`.

---

## 4. Production review

### 4.1 Context ownership, `Enter()`, `OperationScope`, disposal

Factory mode still creates one `PersonnelDbContext` per public operation:

```913:947:HR.Core/Services/Data/EmployeeService.cs
        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }
        // ...
            public async ValueTask DisposeAsync()
            {
                if (_owner == null || _db == null)
                    return;

                _owner._operation.Value = null;
                await _db.DisposeAsync();
            }
```

Borrowed construction `new EmployeeService(db)` leaves `_factory == null`, so `Enter()` is a no-op and `Dispose()` does not dispose the caller context (`_ownsContext == false`).

Create and update declare `await using var operation = Enter()` first, then later `await using var tx`. On failure, the transaction is disposed before the operation context. Hard delete uses the same order: operation, access check, then transaction.

`DocumentLinkService` never opens or disposes a context. Create, update, and hard delete still pass the operation `Db`.

`new AssessmentService(Db)` uses the borrowed constructor (`AssessmentService.cs` lines 19–29). Nested `Enter()` is a no-op when `_factory == null` (`AssessmentService.cs` lines 530–533). `AssessmentService.Dispose` does not dispose a borrowed context.

Static conclusion: ownership and disposal are unchanged by Option B.

### 4.2 `CreateAsync` transaction order and failure paths

```223:252:HR.Core/Services/Data/EmployeeService.cs
        public async Task<Employee> CreateAsync(Employee employee)
        {
            await using var operation = Enter();
            AccessGuard.RequirePeopleManagement();
            if (employee == null)
                throw new ArgumentNullException(nameof(employee));

            if (employee.EmployeeId == Guid.Empty)
                employee.EmployeeId = Guid.NewGuid();

            employee.IsDeleted = false;

            NormalizeForInsert(employee);
            await ValidateAsync(employee);

            try
            {
                await using var tx = await Db.Database.BeginTransactionAsync();
                Db.Employees.Add(employee);
                await new DocumentLinkService().SyncEmployeeAsync(Db, employee);
                await Db.SaveChangesAsync();
                if (employee.SelfAssessment != null)
                    await new AssessmentService(Db).RecordSelfAssessmentAsync(employee.EmployeeId, ToScores(employee.SelfAssessment));
                await tx.CommitAsync();
                return employee;
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatDbError(ex), ex);
            }
        }
```

Order versus the parent:

| Step | Parent `ade90e9` | Implementation `51fa539` | Inside explicit transaction? |
| --- | --- | --- | --- |
| `Enter`, access, id assignment, normalize | Yes | Yes | No |
| `ValidateAsync` | Before sync and before transaction | Unchanged | No |
| `SyncEmployeeAsync` | Before `BeginTransactionAsync` | After `BeginTransactionAsync` and after `Employees.Add` | Yes |
| `SaveChangesAsync` | Inside transaction | Inside transaction | Yes |
| `RecordSelfAssessmentAsync` | Inside transaction | Inside transaction | Yes |
| `CommitAsync` | After writes | After writes | Yes |

`EmployeeId` is assigned at lines 230–231 before sync, so folder naming `employees/{employeeId:N}` does not need a flushed insert. Adding the employee before sync keeps the new graph, including `PersonFile` instances, in the tracker before `Document` entities are staged. `Document.EmployeeId` is `OnDelete(NoAction)` (`PersonnelDbContext.cs` line 615). EF Core still orders the employee insert before dependent document rows at `SaveChangesAsync`.

Failure paths, static:

- Access, null, normalize, or validation failure: no transaction has started. Operation context is disposed.
- `BeginTransactionAsync` failure: `SyncEmployeeAsync` has not run. No document query, no `Promote`.
- `SyncEmployeeAsync` failure after transaction start: `await using var tx` rolls back. Tracker inserts are discarded with the context. Files may already have been promoted.
- `SaveChangesAsync` `DbUpdateException`: rewritten to `InvalidOperationException`. Uncommitted transaction disposes and rolls back.
- Assessment failure throws `InvalidOperationException` and is not rewritten. The `await using` transaction still rolls back because it is declared inside the `try`.
- `CommitAsync` failure leaves the transaction uncommitted; dispose rolls back.

`CreateAsync` still catches only `DbUpdateException`. That is pre-existing and does not skip rollback.

### 4.3 `UpdateAsync` transaction order, tracked `PersonFile` references, rollback

Update still loads `existing` with children, validates, and mutates the tracker before the transaction (`EmployeeService.cs` lines 265–382). That matches Option B in the architecture review: load, validate, mutate, then begin.

`ReplaceChildren` for `PersonFiles` still runs before the transaction:

```332:332:HR.Core/Services/Data/EmployeeService.cs
            ReplaceChildren(existing.PersonFiles, employee.PersonFiles, id, (x, empId) => { x.EmployeeId = empId; if (x.PersonFileId == Guid.Empty) x.PersonFileId = Guid.NewGuid(); });
```

```469:488:HR.Core/Services/Data/EmployeeService.cs
        private void ReplaceChildren<T>(
            ICollection<T> existing,
            ICollection<T>? incoming,
            Guid employeeId,
            Action<T, Guid> prepare) where T : class
        {
            foreach (var old in existing.ToList())
            {
                existing.Remove(old);
                Db.Remove(old);
            }

            if (incoming == null) return;
            foreach (var item in incoming)
            {
                prepare(item, employeeId);
                existing.Add(item);
                Db.Entry(item).State = EntityState.Added;
            }
        }
```

The incoming `PersonFile` instances are the objects attached to `existing` and marked `Added`. `SyncEmployeeAsync` is then called on the incoming graph:

```384:391:HR.Core/Services/Data/EmployeeService.cs
            try
            {
                await using var tx = await Db.Database.BeginTransactionAsync();
                await new DocumentLinkService().SyncEmployeeAsync(Db, employee);
                await Db.SaveChangesAsync();
                if (existing.SelfAssessment != null)
                    await new AssessmentService(Db).RecordSelfAssessmentAsync(existing.EmployeeId, ToScores(existing.SelfAssessment));
                await tx.CommitAsync();
            }
```

`SyncEmployeeAsync` rewrites `file.FileAddress` and `file.FileSize` on those same incoming instances (`DocumentLinkService.cs` lines 55–56). Because those instances are tracked, the later `SaveChangesAsync` persists the rewritten paths.

`GetByIdAsync` returns `AsNoTracking()` graphs (`EmployeeService.cs` lines 155–157). Update tests that reload through `GetByIdAsync` therefore pass a detached incoming graph. `ReplaceChildren` is what re-attaches the incoming `PersonFile` objects. That remains correct after Option B because replacement still happens before sync.

Rollback, static:

- Transaction-start failure: load, validate, and tracker mutations have already happened in memory. `SyncEmployeeAsync` has not run. Dispose discards the tracker. Database row is unchanged.
- Sync, save, assessment, or commit failure: uncommitted transaction rolls back. Unsaved tracker edits are discarded with the operation context.
- Filesystem promote/retire during sync is not restored.

### 4.4 `HardDeleteAsync` transaction coverage and exception paths

```502:596:HR.Core/Services/Data/EmployeeService.cs
        public async Task<bool> HardDeleteAsync(Guid employeeId)
        {
            await using var operation = Enter();
            AccessGuard.RequirePeopleManagement();

            await using var tx = await Db.Database.BeginTransactionAsync();
            var employee = await Db.Employees
                // includes omitted
                .FirstOrDefaultAsync(e => e.EmployeeId == employeeId);

            if (employee == null)
            {
                await tx.CommitAsync();
                return false;
            }
            // department and direct-report pointer clears
            await new DocumentLinkService().RemoveEmployeeAsync(Db, employeeId);
            // attempt and child staging
            await Db.SaveChangesAsync();
            await tx.CommitAsync();
            return true;
        }
```

Coverage, static:

- Unauthorized callers still fail at `AccessGuard.RequirePeopleManagement()` before any transaction.
- Transaction starts before the employee-graph load, department reads, direct-report reads, `RemoveEmployeeAsync`, attempt load, and `SaveChangesAsync`.
- Missing employee: commit empty transaction and return `false`. No writes were staged.
- Success: commit only after `SaveChangesAsync`.
- Hard delete still does not catch `DbUpdateException`. Original exception type is preserved.
- Any exception skips commit. `await using var tx` disposes the uncommitted transaction.

`RemoveEmployeeAsync` still queries documents, stages `RemoveRange`, and `TryDelete`s files immediately (`DocumentLinkService.cs` lines 91–95 and 167–178). Database deletes remain unflushed until `SaveChangesAsync`. A failure after file deletion and before commit can leave database rows intact and files gone. That is residual filesystem risk, not partial committed database state.

Static conclusion: hard delete no longer leaves partial committed database state on failure, provided SQL Server rollback on dispose behaves as EF Core documents. That runtime behavior was not executed in this review.

### 4.5 `DocumentLinkService` and `AssessmentService` sharing

`DocumentLinkService.SyncEmployeeAsync` issues document `SELECT`s, `FileType` / `DocumentType` lookups, tracker adds, and filesystem work. It never calls `BeginTransactionAsync` or `SaveChangesAsync` (`DocumentLinkService.cs` lines 27–61, 103–149, 180–205).

`RemoveEmployeeAsync` likewise only queries and stages (`DocumentLinkService.cs` lines 91–95).

Production `BeginTransactionAsync` call sites at this commit:

- `EmployeeService.cs` lines 240, 386, 507
- `AssessmentService.cs` line 287, gated by `CurrentTransaction == null`

```286:298:HR.Core/Services/Assessments/AssessmentService.cs
            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                Db.AssessmentAttempts.Add(attempt);
                await Db.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
```

When `EmployeeService` has already begun the employee transaction, `ownsTransaction` is false. Assessment `SaveChangesAsync` joins the employee transaction and does not commit independently.

`RecordSelfAssessmentAsync` calls `EnsureSelfAssessmentAsync` first (`AssessmentService.cs` lines 100–114). That method may `SaveChangesAsync` if the catalog is missing or stored levels need repair (`AssessmentService.cs` lines 80–95). Those writes already enlisted in the employee transaction before Option B. Option B does not change that.

`SaveAttemptAsync` checks that the employee exists and is not deleted (`AssessmentService.cs` lines 247–248). On create, that check runs after the employee `SaveChangesAsync` on the same context and transaction.

Static conclusion: collaborators share the operation context. Assessment recording joins the employee transaction. No collaborator used by these write paths begins a second transaction while the employee transaction is open.

### 4.6 Validation reads outside the transaction

Create still validates before `BeginTransactionAsync` (`EmployeeService.cs` lines 236 and 240). Update still loads and validates before `BeginTransactionAsync` (`EmployeeService.cs` lines 265–294 and 386).

`ValidateAsync` reads:

- national-code uniqueness (`EmployeeService.cs` lines 787–796)
- department existence (`EmployeeService.cs` lines 825–828)
- direct-manager department membership (`EmployeeService.cs` lines 843–848)
- personnel-code uniqueness (`EmployeeService.cs` lines 855–858)

These reads remaining outside the transaction is intentional. The architecture review Option B shape keeps validate-before-begin. Client-assigned employee GUIDs and the existing uniqueness checks were preserved by the implementation.

Consistency assessment, static:

- National code has a unique index (`PersonnelDbContext.cs` line 208). Personnel code has a unique index (`PersonnelDbContext.cs` line 242). A race between validation and insert fails at `SaveChangesAsync` inside the transaction and is rewritten by `FormatDbError`.
- Department and lookup foreign keys fail at `SaveChangesAsync` if the referenced row disappears after validation.
- Direct-manager "same department / active" is an application check, not a uniqueness constraint. That race existed before Option B.
- Update load-before-transaction remains a lost-update window. That also existed before Option B. Option B did not move the load inside the transaction, matching the architecture review.

This review does not treat the remaining pre-transaction validation window as a material new consistency defect introduced by Option B. Unique indexes and foreign keys remain the database backstop for the uniqueness and FK races.

### 4.7 Filesystem side effects

`FileStorageService.Promote` moves or copies a file immediately (`FileStorageService.cs` lines 88–118). `TryDelete` deletes the file and `.meta.json` immediately (`FileStorageService.cs` lines 138–159). Neither operation participates in a SQL transaction.

Create/update timing after Option B:

- File work now starts only after `BeginTransactionAsync` succeeds.
- A later `SaveChanges`, assessment, or commit failure still rolls back SQL rows and can leave promoted or retired files on disk.

Hard-delete timing:

- `RemoveEmployeeAsync` still deletes files before `SaveChangesAsync`.
- SQL rollback cannot restore those files.

No compensation, restore, or `DeleteUnreferenced` call was added. The implementation report states this residual risk. This review agrees.

### 4.8 Isolation level and longer transaction duration

`BeginTransactionAsync()` is called with no isolation-level argument (`EmployeeService.cs` lines 240, 386, 507). EF Core / SQL Server therefore use the provider default, typically Read Committed.

Option B lengthens the open transaction:

- Create/update now keep the transaction open during document `SELECT`s, type lookups, file hashing, `Promote`, and `TryDelete`.
- Hard delete now keeps the transaction open during the full graph load, related-row reads, document query, and file deletion, then `SaveChangesAsync`.

Under Read Committed, shared locks from the document-link `SELECT`s are statement-scoped. On create and update, exclusive write locks are taken at `SaveChangesAsync`, which currently runs after the file I/O. Hard delete likewise deletes files before `SaveChangesAsync`. The open transaction still occupies a connection for the duration of filesystem work and increases the window in which the operation can block or time out.

The architecture review deferred isolation-level choice. This implementation does not change isolation. This review records the longer duration as deferred, not as a blocker for isolated SQL testing.

### 4.9 Regression check beyond the requested scope

`git diff ade90e9d007c3a48ad1e919ee18ca297de0e3fe2..51fa53915960ad35662b3e3fcabe7ed0da919d87 -- HR.Core` shows only `EmployeeService.cs`.

Unchanged production behavior confirmed by reading surrounding code:

- `SoftDeleteAsync` and `RestoreAsync` still have no explicit transaction.
- `DepartmentService` create still saves, then `SyncDepartmentLogoAsync`, then saves again (`DepartmentService.cs` lines 146–148). Update still syncs then saves (lines 248–249). Delete still removes documents then saves (lines 312–314). No `BeginTransactionAsync` in `DepartmentService`.
- `DocumentLinkService` and `AssessmentService` source are unchanged.

Offline collaborator test change: `DiLifetimeCrossServiceTests.HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` now uses `ThrowsAnyAsync` and no longer asserts `HierarchyId`. That is a consequence of hard delete attempting `BeginTransactionAsync` before the employee load. The test still asserts one factory context and disposal. It remains a closed-endpoint ownership test, not a collaborator-invocation proof.

No out-of-scope production regression was found in the static diff.

---

## 5. Critical questions

### 5.1 Does any database operation happen before transaction start that should be inside it?

**Answer: No remaining Option B database operation that should be inside the employee transaction is still outside it.**

Create: `ValidateAsync` still runs before the transaction (`EmployeeService.cs` line 236). That is intentional. The first document-link SQL is now after `BeginTransactionAsync`:

```240:243:HR.Core/Services/Data/EmployeeService.cs
                await using var tx = await Db.Database.BeginTransactionAsync();
                Db.Employees.Add(employee);
                await new DocumentLinkService().SyncEmployeeAsync(Db, employee);
                await Db.SaveChangesAsync();
```

`SyncEmployeeAsync` begins with a `Documents` query (`DocumentLinkService.cs` lines 29–31) and later issues `FileType` and `DocumentType` lookups (lines 180–205). Those commands now start while the employee transaction is open.

Update: load, validate, and tracker mutation remain before the transaction, matching Option B. Document sync is now inside:

```386:388:HR.Core/Services/Data/EmployeeService.cs
                await using var tx = await Db.Database.BeginTransactionAsync();
                await new DocumentLinkService().SyncEmployeeAsync(Db, employee);
                await Db.SaveChangesAsync();
```

Hard delete: the employee-graph load now runs after transaction start:

```505:508:HR.Core/Services/Data/EmployeeService.cs
            AccessGuard.RequirePeopleManagement();

            await using var tx = await Db.Database.BeginTransactionAsync();
            var employee = await Db.Employees
```

Parent hard delete loaded the employee with no explicit transaction (`ade90e9` `EmployeeService.cs` lines 503–507).

Validation and update-load reads remain outside by design. They are not document-link or hard-delete graph operations that Option B required to move inside.

### 5.2 Can any collaborator accidentally create a second transaction?

**Answer: Not on the employee create, update, or hard-delete paths as written.**

`DocumentLinkService` has no `BeginTransactionAsync` call. It only uses the supplied `PersonnelDbContext`.

`AssessmentService` is constructed as `new AssessmentService(Db)`, so it borrows the employee context. `SaveAttemptAsync` starts a transaction only when `Db.Database.CurrentTransaction == null` (`AssessmentService.cs` lines 286–287). After `EmployeeService` has successfully begun its transaction, `CurrentTransaction` is non-null, so assessment recording joins rather than opening a second transaction.

`EnsureSelfAssessmentAsync` may call `SaveChangesAsync` and does not begin a transaction.

Hard delete does not call `AssessmentService`. It removes attempt rows on the same context and transaction (`EmployeeService.cs` lines 562–567).

A second transaction would still occur if `RecordSelfAssessmentAsync` were invoked with no ambient transaction. That is the standalone assessment path, not the employee write path after Option B.

This answer is static. Live proof that `CurrentTransaction` is visible to the interceptor and that SQL Server enlisted every collaborator command was not executed.

### 5.3 Does `HardDelete` leave partial database state on failure?

**Answer: Static control flow does not leave partial committed database state. Runtime rollback was not executed.**

All hard-delete reads and staged writes now sit inside one explicit transaction (`EmployeeService.cs` lines 507–595). The only flush is `SaveChangesAsync` at line 594. Commit happens only after that flush succeeds (line 595), or after a missing-employee read with no writes (lines 536–539).

If `SaveChangesAsync` or any earlier step throws, commit is skipped and `await using var tx` disposes the uncommitted transaction. Tracker deletes that were never committed are discarded with the operation context.

The remaining failure residue is filesystem state: `RemoveRows` deletes files before `SaveChangesAsync` (`DocumentLinkService.cs` lines 167–178). Database rows can survive while files are already gone. That is not partial committed database state.

The skipped SQL test `HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted` is designed to check surviving employee and document rows. It was not run.

### 5.4 Are tests capable of detecting a false-positive transaction-sharing result?

**Answer: Yes for the tightened SQL assertions, with the limitations recorded in the per-test audit. Those SQL tests were not run, so their ability is design-level only.**

The architecture review's false-positive case was a test that only checked "some `[Document]` command occurred" while the document `SELECT` still ran before the transaction and the later document write hitchhiked on the in-transaction `SaveChangesAsync`.

The modified and new tests close that hole in design:

- Document sharing now requires every recorded `[Document]` command to have `CommandHadTransaction == true`, and requires at least one such command (`DiLifetimeSqlServerTests.cs` lines 831–839).
- Assessment sharing now requires every `AssessmentAttempt` command to have `CommandHadTransaction == true` (lines 841–849).
- Create with a real file also requires a `[Document]` command whose text contains `SELECT` (lines 407–410).
- Transaction-start failure tests assert that no `[Document]` command ran (`DiLifetimeSqlServerTests.cs` lines 329, 458, 687).
- Hard-delete tests assert `Assert.All(recorder.CommandHadTransaction, Assert.True)` (lines 188, 732, 781).

`RecordingInterceptor` records `eventData.Context.Database.CurrentTransaction != null` at command execution (`DiLifetimeSupport.cs` lines 356–364). That is the seam the architecture review specified. It proves EF considered a current transaction present. It does not independently inspect `DbCommand.Transaction`.

A remaining design limitation: `HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted` injects `SaveChangesError` before `base.SaveChangesAsync` (`DiLifetimeSupport.cs` lines 127–132). Surviving rows would also be observed if hard delete had no explicit transaction, because the flush never ran. The same test also asserts one transaction start, zero commits, at least one rollback, and `CommandHadTransaction` on every command. Those interceptor assertions are what make a missing-transaction false positive detectable.

Because the SQL tests were not executed, this review does not claim that they currently pass or that the interceptor records the expected SQL text on a live provider.

### 5.5 Is the implementation safe to proceed to isolated SQL integration testing?

**Answer: Yes, with the conditions in section 1.**

Static review found no blocker in transaction order, collaborator enlistment, hard-delete coverage, or out-of-scope production change. The new SQL tests are gated, skip unless `HR_DI_LIFETIME_SQL_OPT_IN` is set, and are written against `DiLifetimeSql`. Fixture code refuses a `Personnel` catalog and uses a unique `HR_DI_LIFETIME_*` database name (`DiLifetimeSqlFixture.cs`, `DisposableSqlCatalog.cs`, `SqlFixtureSafety.cs`).

Isolated SQL testing is the next required proof. It is not a substitute for this static review, and this static review is not a substitute for those tests.

This review did not execute those tests and did not initialize the live fixture.

---

## 6. Per-test audit of SQL tests

All tests in this section are `[Collection("DiLifetimeSql")]` / `[SkippableFact]` / `[Trait("Requirement", "SQL-SERVER-REQUIRED")]`. **None were executed in this review.** Design comments below are static.

Schema note used by the file tests: `HR/DB/DbScript.sql` seeds `FileType` title `رزومه` and `DocumentType` title `رزومه`. `SqlFixtureSafety.OperationalSeedTables` skips operational inserts such as `Employee` and `Document`, and does not skip `FileType` / `DocumentType` lookup inserts. Whether a live fixture apply actually leaves those lookup rows present was not executed.

### 6.1 Nine new SQL tests

#### 1. `CreateAsync_DocumentSelectAndWrite_RunInsideTheEmployeeTransaction`

File: `HR.Tests/DiLifetimeSqlServerTests.cs` lines 377–427.

Setup pins temp storage, stages a real resume, and creates an employee with that `PersonFile` plus self-assessment.

Meaningful assertions:

- one factory context, one transaction start, one commit
- every command context is the operation context
- every `[Document]` command has `CommandHadTransaction`
- every `AssessmentAttempt` command has `CommandHadTransaction`
- at least one `[Document]` command text contains `SELECT`
- employee, live document, assessment attempt, rewritten `PersonFile` path, promoted file present, staged path gone

False-positive assessment: a pre-Option-B create would fail the document `CommandHadTransaction` assertion if the initial `Documents` `SELECT` ran outside the transaction. The test also requires a persisted `Document` row, so a create that never entered `SyncEmployeeAsync` would fail. Residual limitation: it does not separately assert that the document `INSERT` text contains `INSERT`; `Assert.All` on `[Document]` commands covers whatever document commands were recorded. It does not record leftover-file behavior on failure because this is a success path.

#### 2. `CreateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`

Lines 429–471.

Meaningful assertions:

- thrown message, zero starts, zero commits
- no `[Document]` command
- staged file still present
- `employees/{id}` directory absent
- employee row absent, document row absent
- context disposed

False-positive assessment: this is the Option B inversion of the old "document link already ran" risk. If sync still ran before transaction start, `SyncEmployeeAsync` would query `[Document]` even before promotion, and the `DoesNotContain("[Document]")` assertion would fail. The file assertions additionally detect promotion. The employee has a staged file, so the test is stronger than the modified no-file transaction-start test.

#### 3. `UpdateAsync_DocumentAndAssessmentCommands_ShareTheEmployeeTransaction`

Lines 473–533.

Setup creates an employee with a file and self-assessment, reloads through `GetByIdAsync`, changes last name and scores, and replaces the person file.

Meaningful assertions:

- one start, one commit, one operation context
- document and assessment commands share the transaction
- last name persisted
- one live document named `resume-2.pdf`
- rewritten person-file path exists on disk

False-positive assessment: document `CommandHadTransaction` would fail if update still queried documents before begin. The live-document assertion proves sync actually ran. Limitation: the test does not assert that the retired original document is `IsDeleted`, nor that the original promoted file was deleted. Those are success-path completeness gaps, not transaction-sharing false positives.

#### 4. `CreateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`

Lines 535–585.

`SaveChangesError = call => call >= 2` forces the later assessment save to fail after the employee/document flush. Catalog seed is ensured first so the second save is intended to be the assessment path.

Meaningful assertions:

- one start, zero commits, rollback count at least 1
- document commands share the transaction
- employee, document, and assessment-attempt rows absent
- context disposed

False-positive assessment: row absence after a failed create is the rollback proof. Document `CommandHadTransaction` prevents a pass in which documents were queried outside the transaction and then discarded with the context. Limitation: the test does not record whether the promoted file remains. That omission does not make the SQL rollback assertion a false positive. Runtime `SaveChanges` call numbering, including any catalog-repair save, was not executed.

#### 5. `UpdateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`

Lines 587–650.

Same second-save failure pattern after a successful create. Update changes last name, scores, and file.

Meaningful assertions:

- rollback interceptor counts
- document commands share the transaction
- last name remains `عمر`
- one live document still named `resume.pdf`

False-positive assessment: if update document writes committed independently, the live document name would change. If the employee update committed independently, last name would change. Limitation: filesystem leftovers of the replacement file are not asserted. `GetByIdAsync` reload is detached; the test then mutates that graph, which matches production update usage.

#### 6. `UpdateAsync_WhenTransactionStartFails_DocumentLinkHasNotRun`

Lines 652–699.

Creates an employee with no file, then attempts an update that adds a staged file, with transaction start forced to fail.

Meaningful assertions:

- no `[Document]` command
- staged file still present
- last name unchanged
- no document row for the employee
- context disposed

False-positive assessment: update load and validate do not query `[Document]`. If `SyncEmployeeAsync` still ran before begin, a document `SELECT` would be recorded and the test would fail. The created employee has no documents, so `Assert.False(Documents.Any(...))` is consistent with "no document work persisted."

#### 7. `HardDeleteAsync_UsesOneExplicitTransaction_CoveringReadsAndWrites`

Lines 701–745.

Creates an employee with a file, then hard-deletes on a recorder factory.

Meaningful assertions:

- one start, one commit
- every command had a transaction
- a `[Document]` command occurred
- employee gone, documents gone, promoted file gone
- context disposed

False-positive assessment: parent hard delete issued commands with no explicit transaction, so `CommandHadTransaction` would be false and `TransactionStarts` would be 0. The test can detect that regression. It is a success-path test and does not prove failure rollback.

#### 8. `HardDeleteAsync_SaveChangesFailure_LeavesTheTransactionUncommitted`

Lines 747–795.

Forces `SaveChangesAsync` to throw `DbUpdateException` before the real flush.

Meaningful assertions:

- one start, zero commits, rollback count at least 1
- every command had a transaction
- employee row still present
- live document row still present
- promoted file already deleted, with a comment that SQL rollback does not restore files

False-positive assessment: row-survival assertions alone would also pass with no explicit transaction, because `SaveChangesError` throws before `base.SaveChangesAsync`. The interceptor assertions are required to detect missing transaction coverage. The file-deleted assertion documents residual filesystem risk; it is not evidence that files roll back. No hard-delete commit-failure test exists after a successful `SaveChangesAsync`.

#### 9. `HardDeleteAsync_WhenTransactionStartFails_DoesNotReadOrDelete`

Lines 797–829.

Meaningful assertions:

- thrown message
- zero starts
- `CommandTexts` empty
- employee still present and not soft-deleted
- context disposed

False-positive assessment: empty command texts is a strong check that hard delete did not load the employee after a failed begin. If the load still ran first, commands would be recorded. The created employee has no file; the test does not need file assertions to prove "does not read."

### 6.2 Three modified SQL tests

#### 1. `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`

Lines 123–164. Parent version asserted that some `AssessmentAttempt` command had a transaction, and only that some `[Document]` command occurred.

Current assertions add:

- `AssertDocumentCommandsShareTheEmployeeTransaction`
- `AssertAssessmentCommandsShareTheEmployeeTransaction`

The employee still has no `PersonFiles` and the test still does not pin temp storage. `SyncEmployeeAsync` still queries `[Document]` when `PersonFiles` is empty, so the document helper's `Assert.NotEmpty` can succeed from the select alone. After Option B, that select must have `CommandHadTransaction == true`. The old false-positive path — document select outside the transaction, later write inside — would now fail.

Limitation: this modified test still does not persist a `Document` row. Insert membership is covered by the new create-with-file test, which was not run.

#### 2. `HardDelete_PassesTheOperationContextToDocumentLinkService`

Lines 166–198. Parent version asserted shared context and a `[Document]` command, with no transaction-start or `CommandHadTransaction` checks.

Current assertions add:

- `TransactionStarts == 1`
- `TransactionCommits == 1`
- `Assert.All(recorder.CommandHadTransaction, Assert.True)`

The created employee still has no person file. `RemoveEmployeeAsync` still queries `[Document]`. The all-commands transaction assertion is stronger than a document-only filter: any hard-delete read issued before begin would fail. Limitation: success path only; no file.

#### 3. `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`

Lines 308–340. Parent version asserted throw, one context, disposal, and no employee row.

Current assertions add:

- no `[Document]` command
- `TransactionStarts == 0`
- `TransactionCommits == 0`

The employee still has no `PersonFiles`. The no-document-command assertion is still meaningful because `SyncEmployeeAsync` queries `[Document]` even with an empty file list. If create still synced before begin, this test would fail. The new file-aware start-failure test is the stronger companion. This modified test does not check files.

### 6.3 Offline tests added or changed, not a substitute for SQL

These ran only if a later environment executes them. This review did not execute them.

- `EmployeeWriteOrderSourceTests` lock source order for create, update, hard delete, and unchanged `DepartmentService`. They can false-pass only if the source strings move without changing runtime order. They do not prove SQL membership.
- `DiLifetimeTransactionBoundaryTests` prove closed-endpoint disposal, that create validation and update load fail before a transaction, and that unauthorized hard delete starts no transaction. Closed-endpoint hard delete cannot distinguish every post-connect failure mode; `ThrowsAnyAsync` is used because `BeginTransactionAsync` now fails before the `HierarchyId` load.
- `DiLifetimeCrossServiceTests` hard-delete ownership test was weakened from a `HierarchyId` message assertion to `ThrowsAnyAsync`. It still checks one context and disposal.

The implementation report claims 280 passed / 35 skipped offline, and 77 passed / 19 skipped in the focused DI filter. This review did not re-run those commands.

---

## 7. Findings

### 7.1 Blocker

None.

Count: **0**

### 7.2 Important

None.

Count: **0**

No production defect was found that should stop isolated SQL testing. Test limitations below do not rise to Important because the tightened interceptor assertions can detect the specific false-positive sharing result identified by the architecture review.

### 7.3 Deferred

Count: **7**

**D1. Filesystem `Promote` / `TryDelete` remain outside SQL rollback.**  
Create/update promote or retire files during `SyncEmployeeAsync` after the transaction has started. Hard delete deletes files in `RemoveRows` before `SaveChangesAsync`. SQL rollback does not restore files. Documented residual risk. Not closed by Option B.

**D2. Default isolation and longer open-transaction duration.**  
`BeginTransactionAsync()` uses the provider default. Document-link queries and filesystem I/O now occur while the employee transaction is open. Isolation was deferred by the architecture review and is unchanged here.

**D3. Validation and update-load reads remain outside the transaction.**  
Intentional. Unique indexes on `NationalCode` and `PersonnelCode`, plus foreign keys, remain the database backstop. Application-level manager checks and update lost-update windows pre-exist Option B.

**D4. `EnsureSelfAssessmentAsync` catalog seed or repair can `SaveChangesAsync` inside the employee write transaction.**  
Pre-existing. Rollback of a failed employee write would also undo a first-time catalog seed performed on that path.

**D5. `DepartmentService` logo sync and delete still have no explicit transaction.**  
Out of scope for this implementation. Confirmed unchanged.

**D6. SQL test coverage limitations that do not create the architecture-review false-positive sharing result.**  
Includes: no hard-delete commit-failure test after a successful save; modified create-share test still has no `PersonFile`; `CommandHadTransaction` observes EF `CurrentTransaction`; assessment-failure tests do not record leftover files; `FileType` / `DocumentType` commands are not separately asserted; hard-delete save-failure row survival is not by itself proof of rollback.

**D7. Live SQL fixture initialize/dispose and every SQL test remain unexecuted in this review.**  
Static reading of fail-closed fixture code is not runtime proof. Independent fixture execution remains a precondition of treating SQL results as evidence.

---

## 8. Static verification versus unexecuted SQL runtime behavior

Verified by static inspection of `51fa53915960ad35662b3e3fcabe7ed0da919d87`:

- Create/update/hard-delete source order
- Collaborator construction and `CurrentTransaction` join rule
- `Enter()` / `OperationScope` ownership
- `ReplaceChildren` attaching incoming `PersonFile` instances before update sync
- `Promote` / `TryDelete` remaining non-transactional
- Diff scope limited to `EmployeeService` in production
- SQL test assertion design, including the tightened document `CommandHadTransaction` checks
- Fixture source refusing `Personnel` and using disposable catalog names

Not verified, because SQL Server / LocalDB / schema apply / SQL tests were not executed:

- Live `CommandHadTransaction` values for document `SELECT`s and writes
- Live rollback of employee, document, and assessment rows
- Live uniqueness or FK failure inside the new transaction window
- Live fixture initialize, schema apply, lookup seed presence, and dispose
- Live file promotion timing on transaction-start failure
- Live hard-delete rollback after `SaveChanges` failure
- Isolation level, lock duration, blocking, or timeout behavior
- The implementer's claimed offline build and test counts

Skipped SQL tests are unexecuted. They are not passes.

---

## 9. Scope confirmation

- Started this report branch from exact baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`.
- Inspected implementation `51fa53915960ad35662b3e3fcabe7ed0da919d87` against parent `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` read-only.
- Read architecture review `75988029fa571305e529cf59d0a85f4c71ef39ee` read-only. Did not merge or cherry-pick it.
- Did not modify application source or test files.
- Did not connect to SQL Server or LocalDB.
- Did not execute SQL tests, migrations, or schema scripts.
- Did not access `Personnel`.
- Did not open a pull request. Did not merge.
- This report is the only file added on the docs-only branch.
