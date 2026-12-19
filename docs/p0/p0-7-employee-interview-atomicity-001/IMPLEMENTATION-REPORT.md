# P0-7 Employee / Interview atomicity implementation

| Field | Value |
| --- | --- |
| Task | `TASK-MORGAN-P0-7-EMPLOYEE-INTERVIEW-ATOMICITY-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-7-employee-interview-atomicity-001` |
| Exact parent | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Implementation commit | `21cc9c5e33644150648715cb498057b9af03ea13` |
| SQL Server / LocalDB / Production `Personnel` | Not connected. Not executed. |
| Pull request / merge | Not opened. Not merged. |

`git rev-parse HEAD^` on the implementation commit is exactly `51fa53915960ad35662b3e3fcabe7ed0da919d87`.

This report is the second commit on the branch, directly on top of the implementation commit.

---

## 1. Changed files

Implementation commit (`21cc9c5e33644150648715cb498057b9af03ea13`):

- `HR.Core/Services/Data/EmployeeInterviewAtomicService.cs` (new)
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
- `HR.Tests/EmployeeInterviewAtomicityTests.cs` (new)
- `HR.Tests/HR.Tests.csproj` (adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 for offline relational tests)

Report commit:

- `docs/p0/p0-7-employee-interview-atomicity-001/IMPLEMENTATION-REPORT.md` (this file)

Not changed: `AuthService`, `UsersPage`, P0-6 files/tests, leave module, Recovery journal, `FeatureEnabled`, migrations, schema scripts.

The checkout has no type named `PersonnelDbContextOperationScope`. Existing per-service nested `OperationScope` types on `EmployeeService`, `InterviewService`, and `AssessmentService` were left in place. The new atomic service uses the same factory `Enter()` / `AsyncLocal` / dispose pattern.

---

## 2. Audit: previous partial-commit scenarios

Traced path:

1. `AddEmployeePage.SaveBtn_Click` mapped the form, then called `EmployeeService.CreateAsync` / `UpdateAsync`.
2. Those methods committed employee SQL (including document-link rows and optional self-assessment) on their own factory `OperationScope` context.
3. The page then called `InterviewInfo.PersistAsync`.
4. `PersistAsync` constructed a factory `InterviewService`, called `ListAsync` (context A, disposed), then `ReplaceAsync` (context B).
5. `ReplaceAsync` deleted and inserted interview rows with a single `SaveChanges`, without joining the already-committed employee transaction.
6. `EmployeOverview` only reads interviews. `Supplementary` does not persist interviews. `DocumentLinkService` and `AssessmentService` already ran inside the employee create/update transaction after the Option B change on the parent commit.

Partial-commit / split-context cases that existed on the parent:

| Scenario | Parent behavior |
| --- | --- |
| Employee create succeeds, interview persist fails | Employee row committed. Interview rows missing. |
| Employee update succeeds, interview persist fails | Employee edits committed. Interview rows unchanged or only partly rewritten. |
| `InterviewInfo.PersistAsync` list then replace | Two factory contexts / two implicit transactions. |
| `InterviewService.ReplaceAsync` delete then insert | One `SaveChanges`, so SQL Server would usually keep delete+insert together, but this still ran **after** employee commit and on a different context. |
| Interview validation error after employee save | Employee remained committed. |
| Factory `OperationScope` disposal | Each service disposed its own context. Combined employee+interview work never shared one context. |

`CreateAsync` / `UpdateAsync` already owned an employee transaction. They always began a new transaction and committed it before returning, so a later interview write could not join that boundary.

---

## 3. New atomic SQL boundary

`AddEmployeePage` now collects pending interview drafts and calls `EmployeeInterviewAtomicService.CreateAsync` / `UpdateAsync`.

Standalone factory call:

1. `Enter()` creates **one** `PersonnelDbContext`.
2. Begin one database transaction if none is active.
3. Borrowed `EmployeeService` writes the employee graph, document links, and optional self-assessment on that same context. Because `CurrentTransaction` is already set, create/update **join** and do not commit or dispose the caller transaction/context.
4. Borrowed `InterviewService.AppendAsync` lists existing interviews and replaces the combined set on the same context and transaction.
5. Commit only after both stages succeed. Any exception rolls the owned transaction back.
6. `OperationScope` disposes the owned context on success and failure.

Borrowed / ambient call:

- If the caller context already has a transaction, the atomic service, `EmployeeService`, and `InterviewService` join it and leave commit/rollback/disposal to the caller.
- If the borrowed context has no transaction, the callee owns begin/commit/rollback and still does not dispose a borrowed context.

`InterviewService.ReplaceAsync` now:

- Validates interviewer names before mutating rows.
- Begins a transaction when standalone; joins when ambient.
- Flushes interview deletes, then inserts replacement rows, then commits only if it owns the transaction.
- Rolls back an owned transaction on failure.

`InterviewInfo.PersistAsync` still constructs `new InterviewService(_dbContextFactory)` (UI factory audit string preserved) and now calls `AppendAsync`, so list + replace share one context and one transaction.

Standalone `EmployeeService.CreateAsync` / `UpdateAsync` still begin and commit their own transaction when no ambient transaction exists. Existing callers that save an employee without interviews keep that behavior.

Failure outcomes required by the task:

- Employee stage failure: nothing committed; no interview rows written.
- Interview stage failure after employee insert/update: owned transaction rolls back; a fresh context sees zero leftover employee or interview rows from that attempt.
- Failure after interview deletes and before interview inserts: owned transaction rolls back; original employee fields and original interview rows remain.

`ChangeTracker` poison: factory operations dispose the failed context, so the next save gets a new context. A borrowed caller must clear or dispose its own context; the atomic service does not dispose a borrowed context.

---

## 4. Filesystem compensation gap (not SQL-atomic)

SQL atomicity does **not** include physical files.

- `InterviewService.Promote` can move staged transcript/audio files into `employees/{id}/interviews` before the SQL transaction commits.
- `DocumentLinkService.SyncEmployeeAsync` can still promote or rewrite employee document files while the SQL transaction is open.
- If SQL later rolls back, those promoted files can remain on disk. Staged source files may already have been moved.
- This task does **not** delete physical files and does **not** claim filesystem promotion/deletion is part of the SQL transaction.
- Compensation for orphaned promoted files remains a separate filesystem concern.

---

## 5. Offline validation

Environment: SQL opt-in tokens and connection variables were unset (`HR_TEST_SQL*`, `HR_DI_LIFETIME_SQL*`). No SQL Server, LocalDB, or Production `Personnel` connection was opened.

### Builds

```
dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
```

Result: **0 warnings, 0 errors**.

```
dotnet build -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

Result: **0 warnings, 0 errors**.

### Full offline test run

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build
```

| Passed | Failed | Skipped | Total |
| --- | --- | --- | --- |
| 294 | 0 | 35 | 329 |

SQL Server / LocalDB tests: **NOT RUN** (35 skipped because SQL opt-in was unset).

### Focused behavioral suite

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~EmployeeInterviewAtomicityTests
```

| Passed | Failed | Skipped | Total |
| --- | --- | --- | --- |
| 14 | 0 | 0 | 14 |

The suite uses SQLite in-memory with shared cache, real `BEGIN` / `COMMIT` / `ROLLBACK`, and a second connection for post-commit / post-rollback reads. It covers:

- atomic create + interview success
- atomic update + interview append/replace success
- employee-stage validation failure leaves zero rows
- interview failure after employee insert rolls back employee and interview rows
- interview failure after employee update restores original employee and interviews
- failure after interview DELETE and before INSERT restores original employee and interviews
- inner services join an ambient transaction without committing or disposing the caller context
- outer rollback undoes joined uncommitted writes
- standalone factory calls own commit and dispose the context on success and failure
- standalone employee create still commits without interview rows
- `AppendAsync` uses one context and rolls back a failed replace
- a failed borrowed write is not visible to a fresh context; retry after `ChangeTracker.Clear` succeeds

SQLite tests ignore SQL Server `HierarchyId` columns and the Geo computed column in a test-only `PersonnelDbContext` subclass. Production model mapping was not changed.

### Diff guard

`git diff --stat 51fa53915960ad35662b3e3fcabe7ed0da919d87` on the implementation commit shows only the seven implementation/test files listed above. `AuthService`, `UsersPage`, P0-6 files, leave module, Recovery journal, `FeatureEnabled`, and migrations were not touched.

---

## 6. Remaining risks

- **SQL Server runtime validation was not run.** SQLite proves relational commit/rollback, not SQL Server locking, FK, or `HierarchyId` behavior.
- **WPF UI runtime validation was not run.** `AddEmployeePage` coordination was compiled with Windows targeting only.
- **Filesystem compensation gap remains.** Interview and document promotion can leave files on disk after SQL rollback. No physical files were deleted.
- **Uniqueness pre-checks** on `AddEmployeePage` still run on a separate read context before the write transaction. A concurrent insert can still race; the write transaction then fails closed.
- **Borrowed-context callers** that catch a failure must clear or dispose their own `ChangeTracker`. The atomic service does not dispose a borrowed context.
- **Interview append semantics** are unchanged: update adds new drafts to existing interview rows rather than replacing the whole set from the form alone.
