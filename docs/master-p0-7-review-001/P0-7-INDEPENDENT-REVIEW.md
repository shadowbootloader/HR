# P0-7 Independent Code Review

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-7-INDEPENDENT-CODE-REVIEW-001` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Review type | Independent, read-only, evidence-based |
| Implementation commit | `21cc9c5e33644150648715cb498057b9af03ea13` |
| Follow-up test commit | `c7d4362d214dd34d0b04911383b5a8bd44823349` |
| Docs-only review branch | `docs/master-p0-7-review-001` |
| Review branch parent | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| SQL Server / LocalDB / Production `Personnel` | Not connected. Not executed. |
| Source or test modifications | None |
| Pull request / merge | Not opened. Not merged. |

This review inspects Morgan's P0-7 employee/interview atomicity work. Production sources are identical at `21cc9c5e33644150648715cb498057b9af03ea13` and `c7d4362d214dd34d0b04911383b5a8bd44823349`. Line numbers below are from those commits. Test line numbers are from `c7d4362d214dd34d0b04911383b5a8bd44823349` unless noted.

---

## 1. Inspected SHAs and parent chain

Fetched from `origin` so both target commits and their parents are available locally.

```
ade90e9d007c3a48ad1e919ee18ca297de0e3fe2  test(sql): make SQL fixtures fail closed on disposable local catalogs
51fa53915960ad35662b3e3fcabe7ed0da919d87  fix(di): put employee document-link SQL inside the write transaction
21cc9c5e33644150648715cb498057b9af03ea13  fix(p0): persist employee create/update and interviews in one SQL transaction
d2b05e2024b568e0468fb89be6972304e7572c3f  docs(p0): add employee-interview atomicity implementation report
c7d4362d214dd34d0b04911383b5a8bd44823349  test(p0): prove DocumentLink and Assessment failures roll back employee SQL
```

Verified identities:

| Query | Result |
| --- | --- |
| `git rev-parse 21cc9c5e33644150648715cb498057b9af03ea13^` | `51fa53915960ad35662b3e3fcabe7ed0da919d87` |
| `git rev-parse c7d4362d214dd34d0b04911383b5a8bd44823349^` | `d2b05e2024b568e0468fb89be6972304e7572c3f` |
| `git merge-base --is-ancestor 21cc9c5… c7d4362…` | true |
| Branch containing both commits | `origin/p0/p0-7-employee-interview-atomicity-001` |

`git diff --stat 21cc9c5e33644150648715cb498057b9af03ea13 c7d4362d214dd34d0b04911383b5a8bd44823349` shows only:

- `HR.Tests/EmployeeInterviewAtomicityTests.cs` (+256)
- `docs/p0/p0-7-employee-interview-atomicity-001/IMPLEMENTATION-REPORT.md` (+188)

Implementation commit `21cc9c5` changed seven files:

- `HR.Core/Services/Data/EmployeeInterviewAtomicService.cs` (new, 133 lines)
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR/Pages/AddEmployeePage.xaml.cs`
- `HR/Controls/AddEmployees/InterviewInfo.xaml.cs`
- `HR.Tests/EmployeeInterviewAtomicityTests.cs` (new)
- `HR.Tests/HR.Tests.csproj` (adds SQLite provider)

This review branch was created directly from baseline parent `51fa53915960ad35662b3e3fcabe7ed0da919d87`, so it carries none of the implementation commits.

Inspection method: `git show`, `git diff`, `git grep`, and full-file reads of the services, page, document/assessment/file helpers, model indexes, and both generations of P0-7 tests. No SQL Server, LocalDB, SQLite, or other database connection was opened. Tests were not executed.

---

## 2. What the change actually does

On the parent, `AddEmployeePage.SaveBtn_Click` committed employee SQL through `EmployeeService.CreateAsync` / `UpdateAsync`, then called `InterviewInfo.PersistAsync`. That persist listed interviews on one factory context and replaced them on another, after the employee transaction had already committed.

P0-7 introduces `EmployeeInterviewAtomicService` and rewires the page:

1. Factory `Enter()` creates one `PersonnelDbContext` (`EmployeeInterviewAtomicService.cs` lines 96-104).
2. `ExecuteAsync` begins a transaction when `CurrentTransaction` is null (lines 61-64).
3. Borrowed `EmployeeService.CreateAsync` / `UpdateAsync` join that transaction (`EmployeeService.cs` lines 242-245 and 392-395).
4. Borrowed `InterviewService.AppendAsync` lists existing interviews and replace-writes the combined set on the same context (`EmployeeInterviewAtomicService.cs` lines 81-87; `InterviewService.cs` lines 60-79).
5. The atomic service commits only after both stages succeed, otherwise rolls back an owned transaction (lines 66-77).
6. Factory `OperationScope` disposes the owned context (lines 123-129).

`EmployeeService` and `InterviewService` now join an ambient transaction instead of always beginning and committing their own (`EmployeeService.cs` lines 240-252 and 391-401; `InterviewService.cs` lines 105-137). Standalone employee saves without interviews still own begin/commit when no ambient transaction exists.

That SQL join is the core of P0-7, and on the factory production path it is largely coherent. The findings below are the remaining defects, hazards, and unproven claims.

---

## 3. Mandatory inspection areas

### 3.1 EmployeeInterviewAtomicService transaction ownership

Factory constructor (`EmployeeInterviewAtomicService.cs` lines 32-35) stores only the factory. Borrowed constructor (lines 25-30) stores the caller context and `ownsContext`.

`ExecuteAsync` (lines 56-79):

- Owns begin/commit/rollback when `Db.Database.CurrentTransaction == null`.
- Joins when a transaction is already present (`tx` is null; commit/rollback left to the caller).
- On exception, rolls back only an owned transaction, then rethrows.

`Dispose` (lines 90-94) disposes `_owned` only when `_ownsContext` is true. Factory instances leave context disposal to `OperationScope`. Borrowed instances do not dispose the caller context.

`EmployeeService.CreateAsync` / `UpdateAsync` use the same join test (`EmployeeService.cs` lines 242-245, 392-395). When they join, they neither commit nor dispose the ambient transaction. When they own the transaction, `await using` disposal rolls back if commit did not run. Their `catch` blocks still wrap only `DbUpdateException` (lines 255-258, 403-406); other exceptions propagate to the atomic `catch`.

`InterviewService.ReplaceCoreAsync` uses the same join pattern (`InterviewService.cs` lines 105-137).

`AssessmentService.SaveAttemptAsync` also joins (`AssessmentService.cs` lines 286-297). `DocumentLinkService.SyncEmployeeAsync` takes the caller `PersonnelDbContext` and does not open a context or transaction (`DocumentLinkService.cs` lines 27-60).

**SqlServerRetryingExecutionStrategy:** `PersonnelDbContext.OnConfiguring` (`PersonnelDbContext.cs` lines 17-25) and `AppComposition.Configure` (`HR/Composition/AppComposition.cs` lines 28-33) call `UseSqlServer` + `UseHierarchyId` and do **not** call `EnableRetryOnFailure`. A repository-wide search found no `EnableRetryOnFailure` or `CreateExecutionStrategy`. User-initiated `BeginTransactionAsync` is therefore compatible with the current SQL Server configuration. If retry-on-failure is enabled later, EF Core will reject these user transactions unless the whole unit of work is wrapped in `CreateExecutionStrategy().ExecuteAsync(...)`. That is recorded as Deferred, not as a current runtime break.

**Ownership gap:** the atomic service never clears a borrowed context after failure. See finding I-2.

### 3.2 CreateAsync and UpdateAsync behavior

Atomic `CreateAsync` / `UpdateAsync` (`EmployeeInterviewAtomicService.cs` lines 38-54) enter a scope, persist the employee, then persist interviews using `employee.EmployeeId`.

`EmployeeService.CreateAsync` (lines 223-259):

- Requires people-management, assigns `EmployeeId` if empty, normalizes children, then `ValidateAsync`.
- On the atomic path, validation runs **after** the outer transaction has begun. A validation failure still rolls back because no durable commit has occurred. The P0-7 test `Create_EmployeeValidationFailure_PersistsNeitherEmployeeNorInterview` covers the empty-name case (`EmployeeInterviewAtomicityTests.cs` lines 98-111).
- Adds the employee graph, runs `DocumentLinkService.SyncEmployeeAsync`, `SaveChanges`, then optional `AssessmentService.RecordSelfAssessmentAsync`.
- Unique-index collisions become `InvalidOperationException` via `FormatDbError` (lines 898-916).

`EmployeeService.UpdateAsync` (lines 261-409):

- Loads the tracked graph, validates, detaches lookups, copies scalars, `ReplaceChildren` for collections including `PersonFiles` (line 338), then writes self-assessment.
- Document link, `SaveChanges`, and assessment recording run inside the joined transaction (lines 390-401).
- `ReplaceChildren` deletes every existing child and re-adds incoming instances as `Added` (lines 479-498). That is pre-existing, but it means every update rewrites `PersonFiles` and then re-runs document linking.

Error handling on the atomic path is fail-closed for SQL: any exception after `BeginTransactionAsync` hits `ExecuteAsync`'s `catch` and rolls back an owned transaction. Partial SQL state is not committed on the factory path, based on static inspection and the SQLite tests. Filesystem state is not fail-closed; see Blocker B-1.

`CreateAsync` still constructs `new DocumentLinkService()` with no injected storage (`EmployeeService.cs` line 247). Storage therefore comes from `FileStorageService.Load()`, not from the `FileStorageService` passed into `EmployeeInterviewAtomicService`. Production currently uses the same `Load()` root for interviews, so this is consistent today, but a caller that injects a non-default storage into the atomic service would split document files and interview files across roots.

### 3.3 Interview append/replace semantics

`PersistInterviewsAsync` returns immediately when drafts are null or empty (`EmployeeInterviewAtomicService.cs` lines 81-84). An update that adds no new interview drafts leaves existing interview rows untouched.

When drafts exist, `AppendAsync` (`InterviewService.cs` lines 60-79):

1. Lists current rows ordered by `HeldOn` descending (`ListCoreAsync`, lines 89-94).
2. Rebuilds drafts that preserve `InterviewId`, paths, notes, and interviewer.
3. Concatenates the new drafts.
4. Calls `ReplaceCoreAsync`.

`ReplaceCoreAsync` (lines 97-138):

- Validates every interviewer **before** mutating rows (lines 99-103). This is an improvement over the parent, which removed rows in the tracker and then validated mid-loop.
- Deletes all current interview rows and flushes (lines 111-113).
- Inserts the replacement set, promoting transcript/audio paths (lines 115-129).
- Commits only if it owns the transaction.

Create with interviews: the employee row is already `SaveChanges`'d in the same transaction, `ListCoreAsync` sees no interview rows, and the new drafts are inserted. FK `InterviewRecord.EmployeeId` cascades from `Employee` (`PersonnelDbContext.cs` lines 740-748).

Update with interviews: existing IDs are preserved, new drafts get `Guid.NewGuid()` when `InterviewId` is empty (line 119). The form remains append-only: empty pending drafts do not delete stored interviews. That matches parent `PersistAsync` behavior.

Orphan SQL rows: replace deletes by `EmployeeId`, so leftover interviews for that employee are removed inside the transaction. Duplicate `InterviewId` values in one payload would fail on the primary key and roll back.

Standalone `AppendAsync` still lists **before** `ReplaceCoreAsync` begins its transaction (lines 68-79 vs 105-108). See finding I-4.

`InterviewInfo.PersistAsync` still exists and now calls `AppendAsync` on a factory `InterviewService` (`InterviewInfo.xaml.cs` lines 44-49). The save page no longer calls `PersistAsync`; it passes `PendingDrafts` into the atomic service (`AddEmployeePage.xaml.cs` lines 273-292). `UiCreationSiteAuditTests` still requires the `new InterviewService(_dbContextFactory)` string in `InterviewInfo.xaml.cs`.

### 3.4 DocumentLink and Assessment transaction participation

On the atomic path, `EmployeeService` is constructed with the atomic context (`EmployeeInterviewAtomicService.cs` lines 42 and 51). Inner `Enter()` returns `OperationScope.None` because `_factory` is null (`EmployeeService.cs` lines 923-926). Document linking receives that same `Db` (`EmployeeService.cs` lines 247 and 396). Assessment is constructed as `new AssessmentService(Db)` (lines 250 and 399). `AssessmentService(PersonnelDbContext)` stores the borrowed context and does not own it (`AssessmentService.cs` lines 19-29). `RecordSelfAssessmentAsync` / `EnsureSelfAssessmentAsync` / `SaveAttemptAsync` all `Enter()` into `None` when `_factory` is null (`AssessmentService.cs` lines 530-533).

They therefore share the atomic context and the ambient transaction. They do not silently open a second SQL Server context on this path.

`AssessmentService.SaveAttemptAsync` first requires the employee to exist and not be deleted (`AssessmentService.cs` lines 247-248). That query runs on the same context after the employee `SaveChanges`, so the uncommitted insert is visible inside the transaction.

`EnsureSelfAssessmentAsync` may insert the self-assessment catalog and `SaveChanges` (`AssessmentService.cs` lines 80-90) inside the employee transaction. The follow-up test `Create_AssessmentFailureAfterEmployeeInsert_RollsBackEmployeeAssessmentAndInterviewRows` asserts `Assessments.Count == 0` after rollback (`EmployeeInterviewAtomicityTests.cs` lines 155-173), which is the correct SQL outcome.

Rollback of DocumentLink/Assessment SQL is not the same as rollback of files. `SyncEmployeeAsync` promotes and deletes files before `SaveChanges` and before commit. See Blocker B-1.

The default `AssessmentService()` constructor still creates `new PersonnelDbContext()` (`AssessmentService.cs` lines 21-24). The P0-7 employee path does not use that constructor.

### 3.5 Nested OperationScope behavior

Each of `EmployeeInterviewAtomicService`, `EmployeeService`, `InterviewService`, and `AssessmentService` has its own `AsyncLocal<PersonnelDbContext?>` and nested `OperationScope`.

Atomic factory `Enter()` (`EmployeeInterviewAtomicService.cs` lines 96-104):

- If `_operation.Value != null` or `_factory == null`, returns the singleton `None`.
- Otherwise creates one context, stores it in `AsyncLocal`, and returns a scope that nulls the local and disposes the context.

Because the atomic service constructs inner services with the borrowed context, inner factory scopes do not create extra contexts. Nested `Enter()` on the same atomic instance returns `None`, so inner dispose does not clear the outer context. `None.DisposeAsync` is a no-op (`EmployeeInterviewAtomicService.cs` lines 123-126).

`InterviewService.AppendAsync` calls `Enter()` once, then `ListCoreAsync` and `ReplaceCoreAsync` without a second factory context. The P0-7 test `InterviewAppend_UsesOneContext_AndRollsBackWhenReplaceFails` asserts one create/dispose per standalone append (`EmployeeInterviewAtomicityTests.cs` lines 415-438).

No production re-entrancy (atomic save calling itself) was found. Concurrent overlapping calls on one service instance would be unsafe because `AsyncLocal` is per async flow, not a lock; the WPF page constructs a new atomic service per save (`AddEmployeePage.xaml.cs` line 278).

`EmployeeService.Dispose` still does `Db.Dispose()` when `_ownsContext` (`EmployeeService.cs` lines 918-921). Factory `EmployeeService` has `_ownsContext == false`, so this is unused on the page uniqueness-check path. After a factory operation ends, `Db` would be null; that is pre-existing.

### 3.6 Borrowed DbContext failure cleanup

Factory production path: failure disposes the operation context, so the next save gets a clean tracker. Tests `StandaloneAtomicCreate_DisposesFactoryContextAndLeavesZeroRows_OnFailure` and the success counterpart cover disposal (`EmployeeInterviewAtomicityTests.cs` lines 367-400).

Borrowed path: `FailedBorrowedWrite_DoesNotLeaveTrackedStateVisibleToAFreshContext` proves a fresh context sees no rows after a failed borrowed create (`EmployeeInterviewAtomicityTests.cs` lines 441-461). It then calls `db.ChangeTracker.Clear()` **itself** before retrying (line 454). The atomic service does not clear the tracker, detach `Added`/`Modified`/`Deleted` entries, or reject reuse.

After a failed borrowed `CreateAsync`:

- The employee graph remains `Added`.
- Interview replace may have marked rows `Deleted`/`Added`.
- Document entities may be `Added` or `Modified` (`IsDeleted = true`).
- A retry without `Clear()` can throw identity conflicts or write a poisoned graph.

A borrowed context that already tracks unrelated pending entities will flush those entities on the first `SaveChanges` inside the employee or interview stage (`InterviewService.cs` line 113 is an extra flush). The atomic service does not snapshot or isolate the tracker.

The current page uses the factory constructor, so this is not the live WPF path. It is still a real API hazard for the borrowed constructor the tests themselves exercise. See I-2 and I-5.

### 3.7 Separate read-context uniqueness checks and race conditions

`AddEmployeePage.SaveBtn_Click` still:

1. Opens a lookup context (`AddEmployeePage.xaml.cs` lines 229-233).
2. Constructs a **separate** factory `EmployeeService` (line 258).
3. Calls `ExistsNationalCodeAsync` and `ExistsPersonnelCodeAsync` (lines 260-271). Each call creates and disposes its own factory context (`EmployeeService.cs` lines 623-643).
4. Then constructs `EmployeeInterviewAtomicService` and writes on a third context (line 278).

Those page checks are outside the write transaction. `ExistsNationalCodeAsync` also ignores soft-deleted rows (`!e.IsDeleted`, line 626), while the unique index on `Employee.NationalCode` includes deleted rows (`PersonnelDbContext.cs` line 208; `ValidateAsync` comment at `EmployeeService.cs` lines 794-805). The page can therefore pass a code that `ValidateAsync` later rejects. That is a UX inconsistency; the write still fails closed.

`ValidateAsync` re-checks national code and personnel code on the write context (`EmployeeService.cs` lines 797-806 and 865-868). On the atomic path those reads run inside the write transaction, which is better than the page checks, but they remain check-then-act under default Read Committed. Two concurrent creates can both observe "free" and then collide.

Backstop:

- Unique index `Employee.NationalCode` (`PersonnelDbContext.cs` line 208).
- Unique index `EmployeeSupplement.PersonnelCode` (line 242).
- `FormatDbError` maps unique failures to a user-facing message (`EmployeeService.cs` lines 902-907).

Email is required (`PersonnelDbContext.cs` line 198) and is **not** unique. There is no `ExistsEmail` check and no unique email index. Mandatory area 7 asked about email; the schema does not enforce it.

The TOCTOU window is real. It is not a silent duplicate-write hole for national/personnel codes, because the unique indexes fail the second writer. It is still untested under concurrency. See I-1.

### 3.8 Filesystem side effects after SQL rollback

The atomic service comment states that filesystem promotion is not atomic (`EmployeeInterviewAtomicService.cs` line 12). The implementation report also discloses orphan files. Disclosure does not make the failure mode safe.

`FileStorageService.Promote` **moves** a staged file under the storage root (`FileStorageService.cs` lines 88-117, `File.Move` at line 112). `TryDelete` permanently deletes the file and sidecar metadata (lines 138-158).

`DocumentLinkService.LinkAsync` promotes, then `Documents.Add`, before any commit (`DocumentLinkService.cs` lines 130-148). If a live document hash already exists, it `TryDelete`s the staged duplicate (lines 123-127). `RetireMissing` marks missing documents deleted and `TryDelete`s the stored path when unused (lines 152-164). `SyncEmployeeAsync` calls `RetireMissing` before returning to `EmployeeService` (line 60), which then `SaveChanges` and later interviews run, and only then does the atomic service commit.

`InterviewService.Promote` moves transcript/audio into `employees/{id}/interviews` while building insert entities (`InterviewService.cs` lines 124-125 and 141-147), before the interview `SaveChanges` and before the outer commit.

P0-7 **widens** the rollback window. On the parent, interview failure happened **after** employee+document SQL and files had already committed, so SQL rows and files stayed aligned. Now interview failure, assessment failure, or any later exception rolls SQL back **after** those file mutations.

Concrete production sequences:

1. **Update removes or replaces a document, then interview insert fails.** `RetireMissing` deletes the live file. SQL rollback restores `Document.IsDeleted = false` and the original `PersonFile` row. The file is gone. This is data loss of an already-committed employee document.
2. **Create promotes a resume, then interview validation fails.** SQL employee/document rows roll back. The staged source has been moved. The in-memory/form `FileAddress` still points at `_staging/...`. `SyncEmployeeAsync` treats a missing path as live-but-unlinkable (`DocumentLinkService.cs` lines 39-42) and continues without creating a `Document`. Retry can persist the employee without the document row, while the bytes sit orphaned under `employees/{id}/`.
3. **Interview files promoted, then SQL rolls back.** Transcript/audio files remain under the employee interview folder with no `InterviewRecord`.

The follow-up tests assert SQL restoration only. `Update_DocumentLinkFailure_RestoresOriginalEmployeeDocumentAndInterviewRows` (`EmployeeInterviewAtomicityTests.cs` lines 176-199) never checks `File.Exists` on the original stored path. No P0-7 test asserts filesystem compensation.

This is Blocker B-1.

### 3.9 Test coverage and missing cases

At `21cc9c5` the suite had 14 facts. At `c7d4362` it has 19 facts. The follow-up commit adds real SQLite behavioral coverage for document-link and assessment failure after employee insert, plus a combined success path. Those tests open a second connection and assert leftover row counts. That is stronger than disposal-only or "did not throw" checks.

What the suite does prove, on SQLite in-memory shared cache:

- Create/update with interviews commit employee + interview rows together.
- Update with a new draft **appends**; the original interview remains (`Update_WithInterviewReplace_...`, lines 72-96).
- Employee validation failure and blank-interviewer failure leave zero employee/interview rows.
- Interview insert failure after delete restores original employee and interview rows, and the interceptor observed a `DELETE` (`Update_FailureAfterInterviewDeleteBeforeInsert_...`, lines 268-296).
- Inner services and the atomic service join an ambient transaction, leave it open, and do not dispose the caller context (lines 299-364).
- Factory standalone create disposes the context on success and failure (lines 367-400).
- Standalone `EmployeeService.CreateAsync` still commits without interviews (lines 403-412).
- Follow-up: document and assessment insert failures roll back employee, document, assessment, and interview SQL (lines 114-226).

Weak or incomplete assertions:

- `Create_DocumentLinkFailureAfterEmployeeInsert_...` treats any `INSERT` whose text contains `Employee` but not `EmployeeSupplement` / `EmployeeSelfAssessment` as proof the employee insert ran (lines 145-149). That match is loose.
- `Create_AssessmentFailureAfterEmployeeInsert_...` does not assert that the employee insert was observed before the assessment failure (lines 155-173).
- `Update_DocumentLinkFailure_...` does not assert that the replacement document insert was the failing command, and does not assert original document file survival (lines 176-199).
- `Update_AssessmentFailure_...` checks self-assessment score 40 and one attempt, but not document/file state (lines 202-226).
- `FailedBorrowedWrite_...` hides the missing cleanup API by clearing the tracker in the test (line 454).
- `FailOnTableInsertInterceptor` matches SQLite `INSERT INTO "Table"` text (`EmployeeInterviewAtomicityTests.cs` lines 805-818). SQL Server typically emits `INSERT INTO [Table]`. These interceptors would not prove the same failure points on SQL Server without changes.
- SQLite test contexts ignore `HierarchyId` columns and the Geo computed column (`SqlitePersonnelDbContext`, lines 650-676). Production mapping is unchanged, and SQL Server behavior is unproven.
- `InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack` remains SQL Server skippable and still calls `ReplaceAsync`, not atomic create/update or `AppendAsync`.
- `EmployeeFileFlowTests` remains SQL Server skippable and still uses standalone `EmployeeService`, not the atomic service.
- No test covers filesystem rollback, uniqueness races, nested unrelated tracker state, borrowed retry **without** `Clear()`, empty-draft update leaving interviews unchanged, interview file promotion, or `AddEmployeePage` wiring.

Missing offline cases:

- Interview failure after document promotion/retire, asserting original files still exist and staged files are restored or retryable.
- Update that removes a `PersonFile`, then fails interviews, asserting the original file is still on disk.
- Create with files + interview failure, then retry with the same staged paths.
- Borrowed-context failure followed by retry **without** `ChangeTracker.Clear`, and with unrelated pending `Added` entities.
- Concurrent national-code / personnel-code creates (can be simulated even on SQLite).
- Atomic update with empty drafts leaves existing interviews.
- Standalone `AppendAsync` list/replace race.
- Ambient transaction already completed / disposed.
- Injected atomic-service storage vs `DocumentLinkService` `Load()` mismatch.
- Page-level uniqueness vs `ValidateAsync` deleted-row mismatch.

Missing SQL Server integration cases (none were added; existing SQL tests skip unless opted in):

- Same rollback proofs as the SQLite suite against SQL Server, including `HierarchyId` columns.
- Unique-index collision after both writers pass `ValidateAsync`.
- FK/cascade behavior for `InterviewRecord` during replace.
- Locking/isolation during append list+replace.
- Document-link + interview failure with real file storage.
- WPF `AddEmployeePage` save path, which was not runtime-tested.

The implementation report's "14 passed" focused run is stale relative to `c7d4362` (19 facts). This review did not re-run tests.

---

## 4. Findings

Classification is strict: **Blocker**, **Important**, **Deferred**.

### Blocker

#### B-1. SQL rollback can restore document rows after live files were already deleted, and can orphan or lose staged uploads

**Evidence**

- `DocumentLinkService.RetireMissing` deletes files before commit: `HR.Core/Services/Files/DocumentLinkService.cs` lines 152-164, called from `SyncEmployeeAsync` line 60.
- `DocumentLinkService.LinkAsync` moves staged files via `Promote` at lines 130-148, and deletes duplicate staged files at lines 123-127.
- `FileStorageService.Promote` uses `File.Move` for in-root staging files: `HR.Core/Services/Files/FileStorageService.cs` lines 111-112.
- `FileStorageService.TryDelete` deletes the stored file: lines 138-158.
- `InterviewService.ReplaceCoreAsync` promotes transcript/audio before insert `SaveChanges`: `HR.Core/Services/Files/InterviewService.cs` lines 124-129 and 141-147.
- `EmployeeInterviewAtomicService.ExecuteAsync` rolls back SQL only: `HR.Core/Services/Data/EmployeeInterviewAtomicService.cs` lines 66-77. Comment at line 12 admits filesystem promotion is not atomic.
- Employee create/update invoke document sync **before** interviews: `EmployeeService.cs` lines 247-250 and 396-399, then `EmployeeInterviewAtomicService.cs` lines 67-68.
- Missing files are skipped rather than failing the save: `DocumentLinkService.cs` lines 39-42.
- Follow-up rollback tests assert SQL rows only: `HR.Tests/EmployeeInterviewAtomicityTests.cs` lines 176-199 and 494-502. No `File.Exists` assertion exists in that file.

**Why this is a Blocker**

P0-7 makes interview failure roll back employee SQL. Document and interview file mutations still happen before that rollback. An update that retires a document, followed by interview failure, restores SQL metadata for a file that `TryDelete` already removed. A create that promotes files, followed by interview failure, can retry into a successful employee save that silently drops the document link because the staged path no longer exists. That is durable employee-file data loss / silent document loss on a path this change newly rolls back.

**Remediation**

1. Do not `Move` or `Delete` durable employee files until after the SQL transaction commits. Promote into a pending area, or copy instead of move, and delete retired files only after commit.
2. On rollback, restore moved staging files or fail the retry if the staged source is gone; do not treat a missing path as a successful skip (`DocumentLinkService.cs` lines 39-42).
3. Add offline tests that fail interviews after document retire/promote and assert original files still exist and a fresh context's `Document`/`PersonFile` paths resolve on disk.
4. Keep SQL atomicity; extend the unit of work with explicit filesystem compensation rather than documenting the gap as acceptable.

### Important

#### I-1. National-code and personnel-code uniqueness is still checked on separate read contexts before the write transaction

**Evidence**

- Page checks: `HR/Pages/AddEmployeePage.xaml.cs` lines 258-271.
- `ExistsNationalCodeAsync` / `ExistsPersonnelCodeAsync` each `Enter()` a factory context: `HR.Core/Services/Data/EmployeeService.cs` lines 623-643.
- Write happens later on `EmployeeInterviewAtomicService`: `AddEmployeePage.xaml.cs` line 278.
- `ValidateAsync` re-check: `EmployeeService.cs` lines 797-806 and 865-868.
- Unique indexes: `HR.Core/Data/PersonnelDbContext.cs` lines 208 and 242.
- Page national-code check ignores deleted rows (`EmployeeService.cs` line 626); `ValidateAsync` and the unique index do not.
- Email has no unique index: `PersonnelDbContext.cs` line 198.

**Remediation**

Keep the unique indexes as the fail-closed backstop. Move the user-facing duplicate check into the write transaction (already partly done by `ValidateAsync`) and stop treating the page pre-check as authoritative. Align `ExistsNationalCodeAsync` with the unique index, including deleted rows. Add a concurrency test that two writers pass the pre-check and only one commit survives. Decide explicitly whether email must be unique; today it is not.

#### I-2. Borrowed-context failure leaves a dirty ChangeTracker; the atomic service does not clean it

**Evidence**

- Borrowed constructor: `EmployeeInterviewAtomicService.cs` lines 25-30.
- Failure path rolls back SQL only: lines 73-77.
- `Dispose` does not touch a borrowed context: lines 90-94.
- Test retry succeeds only after the test calls `ChangeTracker.Clear()`: `EmployeeInterviewAtomicityTests.cs` lines 441-455.
- `ReplaceCoreAsync` flushes deletes with `SaveChanges` before inserts: `InterviewService.cs` lines 111-113, which also flushes any unrelated pending tracker state on a shared context.

**Remediation**

On borrowed failure, either reject further use until the caller clears/disposes, or clear/detach the operation's entities without disposing the caller context. Document that borrowed callers must not reuse a failed context. Add a test that retries without `Clear()` and a test with unrelated pending `Added` entities.

#### I-3. Staged document and interview files are moved before commit, so rollback leaves orphans and can break retry

**Evidence**

- Same promote/move sites as B-1.
- Create failure after promotion: employee SQL rolls back (`EmployeeInterviewAtomicService.cs` lines 73-77), staged path is gone (`FileStorageService.cs` lines 111-112).
- Retry skip: `DocumentLinkService.cs` lines 39-42.
- Implementation report section 4 acknowledges orphans and states compensation is out of scope.

**Remediation**

Covered by B-1 remediation. Even if deletion-before-commit is fixed first, promotion-before-commit still needs copy-or-compensate semantics and a retry test.

#### I-4. Standalone `InterviewService.AppendAsync` lists existing interviews before `ReplaceCoreAsync` begins a transaction

**Evidence**

- `AppendAsync` lists at `InterviewService.cs` lines 68-78, then calls `ReplaceCoreAsync`.
- `ReplaceCoreAsync` begins a transaction only at lines 105-108, then deletes **current** DB rows (lines 111-113) and inserts the earlier snapshot plus new drafts.

**Why it matters**

A concurrent append between the list and the replace can be deleted and not reinserted. The atomic employee path is safer because the outer transaction is already open (`EmployeeInterviewAtomicService.cs` lines 61-64), but standalone `InterviewInfo.PersistAsync` still uses factory `AppendAsync` (`InterviewInfo.xaml.cs` lines 44-49).

**Remediation**

Begin the transaction (or join the ambient one) before listing, and list inside that transaction. Prefer `UPDLOCK`/`SERIALIZABLE` or an employee-row lock if lost updates must be impossible. Add a concurrent append test.

#### I-5. P0-7 tests prove several SQLite SQL rollback cases and leave the highest-risk behaviors untested

**Evidence**

- 19 facts at `c7d4362`; useful rollback proofs listed in section 3.9.
- No filesystem assertions in `EmployeeInterviewAtomicityTests.cs`.
- Follow-up update document test restores SQL names/counts only: lines 191-198.
- Borrowed retry test clears the tracker itself: line 454.
- Interceptors are SQLite-quoted: lines 812-814.
- `InterviewTests.cs` and `EmployeeFileFlowTests.cs` remain SQL Server skippable and do not call `EmployeeInterviewAtomicService`.
- No uniqueness, concurrency, page-wiring, or SQL Server P0-7 tests.

**Remediation**

Add the missing offline cases in section 3.9. Port the interceptor failure tests to SQL Server bracket quoting before claiming SQL Server rollback. Add gated SQL Server facts for the same create/update failure matrix, including `HierarchyId`. Re-run and record counts at `c7d4362`, not the stale 14-test implementation report.

#### I-6. `DocumentLinkService` ignores the storage instance injected into `EmployeeInterviewAtomicService`

**Evidence**

- Atomic service stores `_storage` and passes it only to `InterviewService`: `EmployeeInterviewAtomicService.cs` lines 19, 29, 35, 86.
- Employee create/update construct `new DocumentLinkService()`: `EmployeeService.cs` lines 247 and 396.
- `DocumentLinkService` constructor uses `FileStorageService.Load()`: `DocumentLinkService.cs` lines 22-24.

**Remediation**

Thread the same `FileStorageService` through `EmployeeService` into `DocumentLinkService`. Tests currently hide this by setting `HR_FILE_STORAGE` to the same root (`EmployeeInterviewAtomicityTests.cs` lines 30-33).

### Deferred

#### D-1. SQL Server retry execution strategy is not enabled today, but the new user transactions are not strategy-safe

**Evidence**

- `PersonnelDbContext.cs` lines 17-25 and `HR/Composition/AppComposition.cs` lines 28-33 configure SQL Server without `EnableRetryOnFailure`.
- User transactions: `EmployeeInterviewAtomicService.cs` lines 61-64; `EmployeeService.cs` lines 242-245 and 392-395; `InterviewService.cs` lines 105-108; `AssessmentService.cs` lines 286-287.

**Remediation**

If retry-on-failure is introduced, wrap the entire atomic unit of work in the context execution strategy and make the operation retry-safe. Do not enable retry while leaving naked `BeginTransactionAsync` calls.

#### D-2. SQL Server, HierarchyId, and WPF runtime validation were not performed

**Evidence**

- P0-7 tests are SQLite-only and ignore HierarchyId (`EmployeeInterviewAtomicityTests.cs` lines 14-16 and 650-676).
- Existing SQL Server interview/file tests skip without opt-in and do not target the atomic service.
- `AddEmployeePage` coordination was not executed in a WPF process as part of this review; this review also did not run UI.

**Remediation**

Required before integration: gated SQL Server run of the P0-7 failure matrix, HierarchyId employee rows, unique-index races, and a manual or automated WPF save of create/update with interviews and documents, including a forced interview failure after a document change.

#### D-3. Update cannot remove stored interviews; empty drafts skip interview persistence

**Evidence**

- `PersistInterviewsAsync` returns on empty drafts: `EmployeeInterviewAtomicService.cs` lines 83-84.
- `InterviewInfo.Validate` always succeeds and `LoadFrom` is empty: `InterviewInfo.xaml.cs` lines 26-34.
- Append concatenates existing rows: `InterviewService.cs` lines 69-78.

**Remediation**

If the product needs interview deletion or full-form replace, load existing interviews into the form and send the full desired set to `ReplaceAsync`. Not required to keep parent append semantics.

#### D-4. Self-assessment catalog seeding shares the employee write transaction

**Evidence**

- `RecordSelfAssessmentAsync` calls `EnsureSelfAssessmentAsync`: `AssessmentService.cs` lines 100-104.
- `EnsureSelfAssessmentAsync` can `SaveChanges` catalog rows: lines 80-90.
- Follow-up test expects catalog rows rolled back with the employee: `EmployeeInterviewAtomicityTests.cs` lines 170-172.

**Remediation**

Acceptable for SQL atomicity. If catalog seed should survive a failed employee save, seed outside the employee transaction. Not a P0-7 merge blocker.

#### D-5. Standalone `EmployeeService.UpdateAsync` still mutates the tracked graph before it begins its own transaction

**Evidence**

- Load/validate/replace children: `EmployeeService.cs` lines 271-388.
- Transaction begins at lines 392-395.

**Remediation**

On the atomic path the outer transaction is already open, so this is safe for P0-7. For standalone updates, begin the transaction before tracker mutation so a later failure cannot leave a half-edited tracked graph. Pre-existing; not introduced by P0-7.

---

## 5. Finding counts

| Class | Count | IDs |
| --- | --- | --- |
| Blocker | 1 | B-1 |
| Important | 6 | I-1, I-2, I-3, I-4, I-5, I-6 |
| Deferred | 5 | D-1, D-2, D-3, D-4, D-5 |

---

## 6. Integration readiness

**Not ready for integration or merge.**

The factory SQL join for employee + document-link SQL + assessment SQL + interview SQL is the right shape, and the SQLite tests at `c7d4362` give useful evidence that those rows roll back together. That is not sufficient for integration:

1. Blocker B-1 is an end-to-end consistency failure on the new rollback window. SQL atomicity without filesystem compensation can destroy or detach employee documents.
2. SQL Server runtime validation was not run. SQLite tests ignore `HierarchyId` and use different SQL quoting. Production is SQL Server (`AppComposition.Configure`).
3. WPF save-path runtime validation was not run.
4. Uniqueness races, borrowed-context reuse, and standalone append races remain untested.
5. No P0-7 SQL Server tests were added.

Remaining runtime / SQL Server validation requirements, after B-1 is fixed:

- Opt-in SQL Server execution of create/update success and the interview, document-link, and assessment failure matrix, reading from a second connection.
- Confirm `HierarchyId` employee graphs save and roll back on the atomic path.
- Confirm unique-index collisions for `NationalCode` and `PersonnelCode` fail closed under concurrency.
- Confirm `InterviewRecord` replace delete+insert with preserved IDs under SQL Server PK/FK rules.
- Confirm document and interview files survive a forced SQL rollback, and that retry after failure still attaches the original uploads.
- Exercise `AddEmployeePage` create and edit, including interview drafts, document add/remove, and a failed save that leaves the form retryable.
- Re-run the offline suite at the follow-up commit and record current pass/fail/skip counts.

Until those are done, and until B-1 is closed, this work should not be treated as production-complete.

---

## 7. Verdict

**REJECT**

P0-7 does join employee create/update and interview writes onto one factory context and one SQL transaction, and the follow-up SQLite tests improve rollback evidence for document-link and assessment failures. The change is still not acceptable: rolling that SQL transaction back after `DocumentLinkService` has already deleted or moved files can restore database rows that point at missing files, or can drop document links on retry. That is a Blocker. Important gaps remain in uniqueness TOCTOU handling, borrowed-context cleanup, standalone interview append listing, storage injection, and test coverage. SQL Server and WPF validation are still outstanding.

Do not merge `21cc9c5e33644150648715cb498057b9af03ea13` / `c7d4362d214dd34d0b04911383b5a8bd44823349` until B-1 is fixed and the SQL Server / filesystem rollback matrix has been executed.
