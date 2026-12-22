# P0-4 Concurrent Registration Hardening — Implementation Report

Task: `TASK-SAMI-P0-4-CONCURRENT-REGISTRATION-HARDENING-004`  
Repository: `https://github.com/shadowbootloader/HR`  
Parent commit: `f16edc02c21d20a6df8c224842549ca0fb6df92e`  
Branch: `p0/p0-4-concurrent-registration-hardening-004`  
Scope: close the same-employee leave registration race in which two concurrent `Register` calls can both pass overlap and open-leave checks and then both insert. Coordinate `Update` and `End` on the same per-employee serialization path. Keep inclusive date rules and existing leave business rules unchanged. No schema change.

This branch was created directly from `f16edc02c21d20a6df8c224842549ca0fb6df92e`. No pull request was opened and nothing was merged.

## 1. Schema and constraint audit

Inspection covered `LeaveRecord`, `Employee`, `PersonnelDbContext.OnModelCreating`, and `HR/DB/DbScript.sql`.

### `Employee`

| Source | Object | Role |
|---|---|---|
| EF / SQL | `PK_Employee` clustered on `EmployeeId` | Unique row identity; lock target used by this change |
| EF | `HasIndex(e => e.NationalCode).IsUnique()` | Unique national code |
| SQL | `UQ_Employee_NationalCode` unique nonclustered | Same uniqueness in `DbScript.sql` |
| EF / SQL | `IsDeleted` bit, default false | Soft-delete flag; `Register` still rejects deleted employees |

There is no employee-level leave counter, version column, or concurrency token.

### `LeaveRecord` / `Leave`

| Source | Object | Role |
|---|---|---|
| EF / SQL | `PK_LeaveRecord` clustered on `LeaveId` | Unique leave identity |
| EF | FK `EmployeeId` → `Employee`, cascade delete | Relationship only |
| SQL | `FK_LeaveRecord_Employee` | Same relationship |
| SQL | `IX_LeaveRecord_Employee` nonclustered, **not unique** | Lookup index on `EmployeeId` |
| SQL | `DF_LeaveRecord_IsCancelled` default 0 | Cancel flag default |
| SQL | `DF_LeaveRecord_CreatedAt` default `sysutcdatetime()` | Created timestamp default |
| EF | `LeaveType` max length 30, required | Type storage |
| EF | `CreatedBy` max length 100 | Actor name |

`PersonnelDbContext` maps `LeaveRecord` with a primary key, required type, and employee FK. It does **not** declare a unique index on `(EmployeeId, StartDate, EndDate)` and does **not** declare any overlap or open-leave constraint.

`DbScript.sql` likewise has no unique, check, or exclusion constraint that would reject two overlapping leave rows or two open leaves for the same employee. SQL Server cannot express inclusive date-range overlap as a simple unique key. A filtered unique index such as “one non-cancelled leave covering today” would also be incomplete: overlap applies to past and future ranges, cancelled rows must be excluded, and `Update`/`End` change dates after insert.

### Stop-rule conclusion

An acceptable guarantee **is** possible without a schema change:

- Every production leave mutation goes through `LeaveService.RegisterAsync`, `UpdateAsync`, or `EndAsync`.
- `Employee.EmployeeId` is a stable unique row that already exists for every leave owner.
- Serializing those mutations on that employee row, then re-checking the existing overlap and open-leave rules inside the same transaction, closes the race.

No migration and no `DbScript.sql` change were made. The stop rule was therefore not triggered.

## 2. Race on the parent commit

On `f16edc02c21d20a6df8c224842549ca0fb6df92e`, `RegisterCoreAsync`:

1. Confirmed the employee exists and is not deleted.
2. Queried non-cancelled leaves for overlap (`AsNoTracking`).
3. Queried whether any leave covers today.
4. Inserted and called `SaveChangesAsync`.

Those reads and the insert were not wrapped in a transaction and did not lock the employee. Two concurrent requests for the same employee could both observe “no overlap / no open leave” and both insert.

`UpdateCoreAsync` re-checked overlap, excluding the edited row, then saved. `EndCoreAsync` re-read the leave, closed it if still open, then saved. Neither path coordinated with `Register`, so these races were also open:

- `Register` overlapping a range that `Update` is moving into or out of
- `Register` of a replacement leave while `End` is closing the current open leave
- Two concurrent `Update` calls that move two leaves of the same employee onto overlapping ranges

`OpenAsync` remains a read and is not a mutation.

Inclusive overlap (`startA <= endB && startB <= endA` after `.Date`), the open-leave rule (reject a new leave when a non-cancelled leave covers **today**), cancelled-leave exclusion, and `End` close/cancel semantics were left unchanged.

## 3. Per-employee serialization design

Implementation: `LeaveEmployeeCoordinator` plus coordinated `Register` / `Update` / `End` in `LeaveService`.

### Why this is not a global lock

Each employee has its own in-process `SemaphoreSlim`, stored in a `ConcurrentDictionary<Guid, SemaphoreSlim>` keyed by `EmployeeId`. SQL Server locks only that employee’s primary-key row (`WHERE EmployeeId = @id`). A mutation for employee A does not take employee B’s gate or row lock. Two employees can register at the same time.

A process-wide mutex, `sp_getapplock` on a single application resource, or SQLite `BEGIN IMMEDIATE` as the production design would serialize unrelated employees. Those were not used.

### Lock order

For every coordinated mutation:

1. Acquire the per-employee in-process gate.
2. If the provider is relational (SQL Server, and SQLite if it were used), begin an explicit database transaction.
3. If the provider is SQL Server, lock the employee row:

```sql
SELECT [EmployeeId]
FROM [Employee] WITH (UPDLOCK, HOLDLOCK, ROWLOCK)
WHERE [EmployeeId] = @employeeId
```

4. Re-run the existing business checks against storage.
5. Insert or update, `SaveChangesAsync`, commit.
6. Dispose the transaction if one was opened, then release the in-process gate.

`UPDLOCK` takes an update lock so a second writer for the same employee waits. `HOLDLOCK` holds that lock until the transaction ends. `ROWLOCK` keeps the lock on the primary-key row. Different employees lock different rows.

The in-process gate is always taken, including on SQL Server. It serializes callers inside one process before they contend on the database. Cross-process safety on SQL Server comes from the employee row lock, which a second process cannot bypass by having its own semaphore.

EF Core InMemory throws `TransactionIgnoredWarning` as an error when `BeginTransaction` is called. Offline tests in this repository use InMemory, so the coordinator opens a transaction only when `Database.IsRelational()` is true. InMemory still takes the per-employee in-process gate and still re-checks under that gate.

### Re-check under lock

`Register`, after the lock:

1. Employee exists and `IsDeleted == false`.
2. `EnsureNoOverlapAsync` for the candidate inclusive range.
3. `FindOpenAsync` / `Covers` for today.
4. Authorization revalidation immediately before insert.
5. Insert and save.

`Update` first reads `EmployeeId` for the leave id (so the correct employee gate can be taken). Under the lock it re-reads the leave, rejects missing or cancelled rows, re-runs overlap excluding the edited id, revalidates authorization, then saves. `Update` still does **not** apply the open-leave rule, matching the existing business rule that an open leave must remain editable.

`End` first reads `EmployeeId`. A missing leave remains a no-op. Under the lock it re-reads the leave, keeps the existing already-closed no-op, revalidates authorization, then applies `Close`.

If a check fails, the transaction is disposed without commit and the gate is released. No leave row is written by the failed caller.

### `Update` and `End` coordination

All three mutation methods now enter `LeaveEmployeeCoordinator.ExecuteAsync` for the owning employee. That prevents:

- `Register` inserting a range that a concurrent `Update` is moving onto
- `Register` inserting a replacement while `End` is still closing the open leave, or the reverse ordering leaving two covering leaves
- Two `Update` calls persisting overlapping ranges for the same employee

Reads used to discover `EmployeeId` happen before the lock. The mutation then re-reads under the lock, so a concurrent close or delete is observed before write.

### What this does not claim

- Direct `LeaveRecords.Add` that bypasses `LeaveService` is not serialized. No such production write path was found.
- The in-process dictionary retains one semaphore per employee id seen by the process. That is per-employee state, not a global lock.
- Employee-row `UPDLOCK` can wait behind another transaction that already holds that same employee row, for example an employee update. That is per-employee contention, not cross-employee blocking.

## 4. Tests

### Offline behavioral concurrency tests

`HR.Tests/LeaveConcurrencyTests.cs` uses the existing EF Core InMemory `OfflinePersonnelDbContext` / `OfflineLeaveFactory` helpers. Each concurrent call goes through `LeaveService(factory)`, so each call gets its own context against a shared named InMemory database.

| Test | What it verifies |
|---|---|
| `ConcurrentRegister_SameEmployeeOverlappingRanges_PersistsExactlyOneLeave` | Two overlapping concurrent registers for one employee: exactly one success, one rejection, one persisted row |
| `ConcurrentRegister_SameEmployeeSecondOpenLeave_PersistsExactlyOneLeave` | Two concurrent today-covering registers for one employee: exactly one persisted covering leave |
| `ConcurrentRegister_TwoEmployees_BothSucceed` | Two employees registered concurrently: both succeed, one row each |
| `ConcurrentRegister_DifferentEmployees_AreNotBlockedByAGlobalLock` | Holds employee A after its per-employee lock; employee B still completes; then A completes |
| `ConcurrentRegisterAndUpdate_SameEmployee_DoNotPersistOverlappingLeaves` | Concurrent `Register` and `Update` leave no overlapping active rows |
| `ConcurrentRegisterAndEnd_SameEmployee_DoNotLeaveTwoCoveringLeaves` | Concurrent `Register` and `End` leave at most one leave covering today |
| `ConcurrentUpdates_SameEmployee_DoNotPersistOverlappingLeaves` | Two concurrent updates that would overlap: one success, one overlap rejection |
| `IsolatedSqlDatabaseName_FailsClosedForPersonnelHrSmokeAndUnsafeNames` | Unique SQL test database names reject `Personnel`, `HRSmoke`, and unsafe names; this test does not open SQL |

The hold probe (`LeaveEmployeeCoordinator.AfterLockProbe`) is internal, null in production, and cleared in the test `finally` block.

Existing overlap, lifecycle, UI, factory-lifetime, and leave unit tests were kept.

### Isolated SQL Server tests — added, NOT RUN

`HR.Tests/LeaveConcurrencySqlTests.cs` and `HR.Tests/IsolatedLeaveSqlDatabase.cs`:

- Opt-in on `HR_TEST_SQL`, same skip pattern as other SQL tests.
- Collection is `LeaveConcurrencySql`, **not** `AuthSession`. The existing `SqlServerFixture` on `AuthSession` drops and recreates `Personnel`. These tests must not join that collection.
- Creates a unique database named `HRLeaveConc_` plus 32 hex digits.
- Fail-closed name check refuses `Personnel`, `HRSmoke`, empty names, and any name that does not match that unique pattern.
- Connects with `InitialCatalog` set to the unique name. Cleanup drops only that unique database.
- Two `[SkippableFact]` cases: same-employee concurrent register, and two-employee concurrent register.

`HR_TEST_SQL` was unset for every command in this task. Both SQL facts skipped. No SQL connection was opened. The tests were **NOT RUN**.

## 5. SQLite / offline versus SQL Server proof limitations

Offline proof in this repository is EF Core **InMemory**, not SQLite and not SQL Server.

| Topic | Offline InMemory tests | SQL Server production path |
|---|---|---|
| Provider | Shared named InMemory store | SQL Server row locks and transactions |
| Transaction | Not supported; coordinator skips `BeginTransaction` | Explicit transaction holds `UPDLOCK, HOLDLOCK` until commit |
| Same-employee serialization in tests | Per-employee `SemaphoreSlim` in this process | In-process gate **plus** employee-row lock |
| Isolation / phantoms | InMemory has no lock manager and no isolation levels | Row lock plus re-check inside the transaction |
| Multi-process | Not applicable; tests are in-process | Second process waits on the SQL row lock |
| SQLite | Not used by current `HR.Tests` | SQLite would be relational and could take a transaction, but `UPDLOCK` is SQL Server syntax; SQLite `BEGIN IMMEDIATE` would be database-wide and was not used |
| What offline tests prove | Service-level behavior: one winner for the same employee, both employees succeed, no global in-process gate, `Update`/`End` coordination | They do **not** prove SQL Server lock compatibility, blocking, deadlock behavior, or multi-process races |

The isolated SQL Server tests are the intended proof for `UPDLOCK, HOLDLOCK` on a real engine. They were added and **NOT RUN**. Until those tests, or an equivalent SQL Server run, execute against a unique non-`Personnel` / non-`HRSmoke` database, SQL Server concurrency remains unproven by execution.

InMemory can also hide races that a real database would show if a caller bypassed the in-process gate. The production SQL Server path does not rely on InMemory behavior.

## 6. Validation commands and results

Host: Linux. .NET SDK 10.0.405. `HR_TEST_SQL` unset.

### Release build, warnings as errors

```bash
dotnet build HR.slnx -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

`EnableWindowsTargeting=true` was required because the WPF project targets `net10.0-windows` and this agent host is Linux.

Result: **Build succeeded. 0 Warning(s), 0 Error(s).**

### Full offline test suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --nologo
```

Result: **Total 225, Passed 207, Failed 0, Skipped 18.**

Skipped tests are the 16 existing SQL-backed `[SkippableFact]` cases plus the 2 new isolated SQL Server leave-concurrency facts, because `HR_TEST_SQL` was unset.

Parent baseline from the previous leave-lifecycle report was Total 215, Passed 199, Failed 0, Skipped 16. This change adds 8 passing offline tests and 2 skipped SQL tests.

### Focused leave concurrency tests

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~LeaveConcurrencyTests"
```

Result: **Total 8, Passed 8, Failed 0, Skipped 0.**

The isolated SQL class is excluded by that filter. Running `FullyQualifiedName~LeaveConcurrency` skipped the 2 SQL facts and passed the 8 offline facts.

### Broader leave suite

```bash
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --nologo --filter "FullyQualifiedName~Leave"
```

Result: **Total 74, Passed 71, Failed 0, Skipped 3.**  
Skipped: 2 isolated SQL concurrency facts and `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`.

## 7. What remains NOT TESTED

- **Isolated SQL Server concurrency tests: ADDED, NOT RUN.** `HR_TEST_SQL` was unset. Both `[SkippableFact]` cases skipped. No unique test database was created.
- **SQL Server / LocalDB / `HRSmoke` / `Personnel`: NOT TESTED.** No SQL connection was opened. Existing SQL-backed tests stayed skipped. `SqlServerFixture` did not run.
- **WPF interactive runtime: NOT TESTED.** `LeaveWindow` was not opened or clicked. This change did not alter WPF layout or submit-guard wiring.

## 8. Files changed

- `HR.Core/Services/Data/LeaveEmployeeCoordinator.cs` — per-employee in-process gate, relational transaction, SQL Server `UPDLOCK, HOLDLOCK, ROWLOCK` on `Employee`
- `HR.Core/Services/Data/LeaveService.cs` — `Register`, `Update`, and `End` run inside that coordinator and re-check under the lock
- `HR.Tests/LeaveConcurrencyTests.cs` — offline concurrency and fail-closed database-name tests
- `HR.Tests/IsolatedLeaveSqlDatabase.cs` — unique-database SQL helper; no-op when `HR_TEST_SQL` is unset
- `HR.Tests/LeaveConcurrencySqlTests.cs` — isolated SQL Server concurrency facts, not executed
- `docs/p0/p0-4-concurrent-registration-hardening-004/IMPLEMENTATION-REPORT.md` — this report

Not changed: inclusive date helpers, overlap predicates, open-leave rule, `LeaveWindow`, Recovery, P0-6, `PersonnelDbContext`, `DbScript.sql`, and schema.

## 9. Constraints confirmation

- Started from exact parent `f16edc02c21d20a6df8c224842549ca0fb6df92e`
- Worked on `p0/p0-4-concurrent-registration-hardening-004`
- Inclusive date logic and existing leave business rules were not changed
- No migrations or schema changes
- No SQL Server, LocalDB, `HRSmoke`, or `Personnel` execution
- `HR_TEST_SQL` unset
- Isolated SQL Server tests added and **NOT RUN**
- No UI redesign, Recovery, or P0-6 changes
- No pull request and no merge
