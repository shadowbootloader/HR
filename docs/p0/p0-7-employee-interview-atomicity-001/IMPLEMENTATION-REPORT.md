# P0-7 Employee / Interview atomicity implementation

| Field | Value |
| --- | --- |
| Task | `TASK-MORGAN-P0-7-EMPLOYEE-INTERVIEW-ATOMICITY-001` |
| Follow-up | Acceptance check for DocumentLink / Assessment rollback proofs |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-7-employee-interview-atomicity-001` |
| Exact parent | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| Original implementation commit | `21cc9c5e33644150648715cb498057b9af03ea13` |
| Follow-up test commit | `c7d4362d214dd34d0b04911383b5a8bd44823349` |
| SQL Server / LocalDB / Production `Personnel` | Not connected. Not executed. |
| Pull request / merge | Not opened. Not merged. |

`git rev-parse 21cc9c5e33644150648715cb498057b9af03ea13^` is exactly `51fa53915960ad35662b3e3fcabe7ed0da919d87`.

This report is updated on top of the follow-up test commit.

---

## 1. Changed files

Original implementation commit (`21cc9c5e33644150648715cb498057b9af03ea13`):

- `HR.Core/Services/Data/EmployeeInterviewAtomicService.cs` (new)
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
- `HR.Tests/EmployeeInterviewAtomicityTests.cs` (new)
- `HR.Tests/HR.Tests.csproj` (adds `Microsoft.EntityFrameworkCore.Sqlite` 10.0.15 for offline relational tests)

Follow-up test commit (`c7d4362d214dd34d0b04911383b5a8bd44823349`):

- `HR.Tests/EmployeeInterviewAtomicityTests.cs`

Report commits:

- `docs/p0/p0-7-employee-interview-atomicity-001/IMPLEMENTATION-REPORT.md` (this file)

Not changed: `AuthService`, `UsersPage`, P0-6 files/tests, leave module, Recovery journal, `FeatureEnabled`, migrations, schema scripts.

The checkout has no type named `PersonnelDbContextOperationScope`. Existing per-service nested `OperationScope` types on `EmployeeService`, `InterviewService`, and `AssessmentService` were left in place. The atomic service uses the same factory `Enter()` / `AsyncLocal` / dispose pattern.

---

## 2. Full CreateAsync / UpdateAsync trace

`AddEmployeePage.SaveBtn_Click` now collects pending interview drafts and calls `EmployeeInterviewAtomicService.CreateAsync` / `UpdateAsync`.

### Create path

1. Atomic service `Enter()` creates one `PersonnelDbContext`.
2. Begin one database transaction if none is active.
3. Borrowed `EmployeeService.CreateAsync` joins that transaction:
   - normalize / validate
   - `Db.Employees.Add`
   - `DocumentLinkService.SyncEmployeeAsync(Db, employee)` on the same context
   - `SaveChanges` writes Employee, Supplement, PersonFile, and Document rows
   - if `SelfAssessment` is present, `new AssessmentService(Db).RecordSelfAssessmentAsync` seeds/updates the self-assessment catalog and writes `AssessmentAttempt` / `AssessmentAnswer` on the same context; `SaveAttemptAsync` joins because `CurrentTransaction` is already set
4. Borrowed `InterviewService.AppendAsync` lists existing interviews and replaces the combined set on the same context and transaction.
5. Atomic service commits only after employee, document-link, assessment, and interview stages succeed.
6. Any exception rolls the owned transaction back. `OperationScope` disposes the owned context.

### Update path

1. Same atomic `Enter()` / transaction ownership.
2. Borrowed `EmployeeService.UpdateAsync` joins:
   - load existing graph, validate, mutate tracker
   - `DocumentLinkService.SyncEmployeeAsync(Db, employee)` inside the transaction
   - `SaveChanges` writes employee, child, PersonFile, and Document changes
   - if self-assessment remains, `RecordSelfAssessmentAsync` on the borrowed assessment service
3. Interview append/replace on the same context and transaction.
4. Commit only after every SQL stage succeeds.

Standalone `EmployeeService.CreateAsync` / `UpdateAsync` still begin and commit their own transaction when no ambient transaction exists. Document-link and assessment writes remain inside that employee transaction. They do not open a second context.

`DocumentLinkService` never creates or disposes a context. `AssessmentService(Db)` is borrowed, so its `Enter()` is a no-op and it cannot start an independent factory context during employee save.

---

## 3. Audit: previous partial-commit scenarios

On the parent `51fa53915960ad35662b3e3fcabe7ed0da919d87`:

1. `AddEmployeePage` called `EmployeeService.CreateAsync` / `UpdateAsync`, which committed employee SQL, including document-link rows and optional self-assessment.
2. The page then called `InterviewInfo.PersistAsync`.
3. `PersistAsync` listed interviews on one factory context and replaced them on another.
4. Interview failure therefore left a committed employee, including any Document and Assessment rows already written by the employee transaction.

| Scenario | Parent behavior |
| --- | --- |
| Employee create succeeds, interview persist fails | Employee / Document / Assessment rows committed. Interview rows missing. |
| Employee update succeeds, interview persist fails | Employee edits committed. Interview rows unchanged or only partly rewritten. |
| `InterviewInfo.PersistAsync` list then replace | Two factory contexts / two implicit transactions. |
| Interview validation error after employee save | Employee remained committed. |
| DocumentLink or Assessment failure inside employee create/update | Employee transaction rolled those SQL writes back, but interview persistence had not started yet. After a later interview failure, those employee-owned rows stayed committed. |

---

## 4. New atomic SQL boundary

Standalone factory call:

1. One `PersonnelDbContext`.
2. One database transaction.
3. Employee create/update joins and does not commit or dispose the caller transaction/context.
4. DocumentLink and Assessment writes stay inside that same employee stage and therefore inside the outer transaction.
5. Interview persistence joins the same transaction.
6. Commit only after all SQL stages succeed.

Borrowed / ambient call:

- If the caller context already has a transaction, the atomic service, `EmployeeService`, `InterviewService`, and borrowed `AssessmentService` join it.
- If the borrowed context has no transaction, the callee owns begin/commit/rollback and still does not dispose a borrowed context.

Follow-up acceptance check: no remaining SQL transaction-boundary defect was found for DocumentLink or Assessment writes during employee create/update or `AddEmployeePage` save. Those writes already used the employee `Db` and the employee transaction. The missing piece was executable rollback proof, which is now in `EmployeeInterviewAtomicityTests`.

`ChangeTracker` poison: factory operations dispose the failed context. A borrowed caller must clear or dispose its own context.

---

## 5. Mandatory executable rollback proofs

These tests execute real `EmployeeInterviewAtomicService` / `EmployeeService` / `InterviewService` / `DocumentLinkService` / `AssessmentService` behavior against SQLite relational transactions. They are not source-text assertions.

| Required proof | Test | Result checked on a fresh SQLite connection |
| --- | --- | --- |
| Failure after saving Employee | `Create_InterviewFailureAfterEmployeeInsert_RollsBackEmployeeAndInterviewRows` | No Employee, Supplement, or Interview rows remain. |
| Failure during Interview save | `Create_InterviewFailureAfterEmployeeInsert_RollsBackEmployeeAndInterviewRows`, `Update_InterviewFailureAfterEmployeeMutation_RollsBackEmployeeAndInterviewRows`, `Update_FailureAfterInterviewDeleteBeforeInsert_RestoresOriginalEmployeeAndInterviews` | Create leaves zero rows. Update restores original employee fields and original interview rows. |
| Failure during DocumentLink persistence | `Create_DocumentLinkFailureAfterEmployeeInsert_RollsBackEmployeeDocumentAndInterviewRows` | Interceptor observes Employee `INSERT`, then fails Document `INSERT`. Fresh read finds no Employee, PersonFile, Document, or Interview rows. |
| Failure during Assessment persistence | `Create_AssessmentFailureAfterEmployeeInsert_RollsBackEmployeeAssessmentAndInterviewRows` | Interceptor fails `AssessmentAttempt` `INSERT` after employee save and catalog seed. Fresh read finds no Employee, EmployeeSelfAssessment, Assessment, AssessmentAttempt, or Interview rows. |

Update counterparts also execute:

- `Update_DocumentLinkFailure_RestoresOriginalEmployeeDocumentAndInterviewRows`
- `Update_AssessmentFailure_RestoresOriginalEmployeeAssessmentAndInterviewRows`

Success counterpart:

- `Create_WithDocumentAssessmentAndInterview_CommitsAllSqlRowsTogether` reads Employee, PersonFile, Document, EmployeeSelfAssessment, AssessmentAttempt, and Interview rows from a fresh context.

---

## 6. Filesystem compensation gap (not SQL-atomic)

SQL atomicity does **not** include physical files.

- `InterviewService.Promote` can move staged transcript/audio files into `employees/{id}/interviews` before the SQL transaction commits.
- `DocumentLinkService.SyncEmployeeAsync` can promote or rewrite employee document files while the SQL transaction is open. The DocumentLink failure test stages a real file and lets `Promote` run before the Document `INSERT` is failed.
- If SQL later rolls back, those promoted files can remain on disk. Staged source files may already have been moved.
- This task does **not** delete physical files and does **not** claim filesystem promotion/deletion is part of the SQL transaction.
- Compensation for orphaned promoted files remains a separate filesystem concern.

---

## 7. Offline validation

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
| 299 | 0 | 35 | 334 |

SQL Server / LocalDB tests: **NOT RUN** (35 skipped because SQL opt-in was unset).

### Focused behavioral suite

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~EmployeeInterviewAtomicityTests
```

| Passed | Failed | Skipped | Total |
| --- | --- | --- | --- |
| 19 | 0 | 0 | 19 |

The suite uses SQLite in-memory with shared cache, real `BEGIN` / `COMMIT` / `ROLLBACK`, and a second connection for post-commit / post-rollback reads. It covers:

- atomic create + interview success
- atomic create + document + assessment + interview success
- atomic update + interview append/replace success
- employee-stage validation failure leaves zero rows
- interview failure after employee insert rolls back employee and interview rows
- interview failure after employee update restores original employee and interviews
- failure after interview DELETE and before INSERT restores original employee and interviews
- DocumentLink INSERT failure after employee INSERT rolls back Employee / PersonFile / Document / Interview rows
- AssessmentAttempt INSERT failure after employee INSERT rolls back Employee / Assessment / Interview rows
- DocumentLink failure on update restores original employee, document, and interview rows
- Assessment failure on update restores original employee, self-assessment, attempt, and interview rows
- inner services join an ambient transaction without committing or disposing the caller context
- outer rollback undoes joined uncommitted writes
- standalone factory calls own commit and dispose the context on success and failure
- standalone employee create still commits without interview rows
- `AppendAsync` uses one context and rolls back a failed replace
- a failed borrowed write is not visible to a fresh context; retry after `ChangeTracker.Clear` succeeds

SQLite tests ignore SQL Server `HierarchyId` columns and the Geo computed column in a test-only `PersonnelDbContext` subclass. Production model mapping was not changed.

### Diff guard

Against `51fa53915960ad35662b3e3fcabe7ed0da919d87`, `AuthService`, `UsersPage`, P0-6 files, leave module, Recovery journal, `FeatureEnabled`, and migrations were not touched.

---

## 8. Remaining risks

- **SQL Server runtime validation was not run.** SQLite proves relational commit/rollback, not SQL Server locking, FK, or `HierarchyId` behavior.
- **WPF UI runtime validation was not run.** `AddEmployeePage` coordination was compiled with Windows targeting only.
- **Filesystem compensation gap remains.** Interview and document promotion can leave files on disk after SQL rollback. No physical files were deleted.
- **Uniqueness pre-checks** on `AddEmployeePage` still run on a separate read context before the write transaction. A concurrent insert can still race; the write transaction then fails closed.
- **Borrowed-context callers** that catch a failure must clear or dispose their own `ChangeTracker`. The atomic service does not dispose a borrowed context.
- **Interview append semantics** are unchanged: update adds new drafts to existing interview rows rather than replacing the whole set from the form alone.
