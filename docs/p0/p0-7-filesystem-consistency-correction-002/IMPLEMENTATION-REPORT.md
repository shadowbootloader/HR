# P0-7 filesystem consistency correction

| Field | Value |
| --- | --- |
| Task | `TASK-MORGAN-P0-7-FILESYSTEM-CONSISTENCY-CORRECTION-002` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `p0/p0-7-filesystem-consistency-correction-002` |
| Exact parent | `c7d4362d214dd34d0b04911383b5a8bd44823349` |
| Implementation commit | `8a98805cb94eabf6a3cb8425aeccc6e6916fc409` |
| Independent review inspected | `8d3dbb4eecd6a72c487a718187d83e1913ac8ddb` (`docs/master-p0-7-review-001`) |
| SQL Server / LocalDB / Production `Personnel` | Not connected. Not executed. |
| Recovery / `FeatureEnabled` | Not enabled. Unchanged. |
| Schema / migrations | Not created. Not run. |
| Pull request / merge | Not opened. Not merged. |

`git rev-parse HEAD^` on the implementation commit is exactly `c7d4362d214dd34d0b04911383b5a8bd44823349`.

The review branch was fetched and read only. It was not merged.

This report is the second commit on the branch, directly on top of the implementation commit.

---

## 1. Changed files

Implementation commit (`8a98805cb94eabf6a3cb8425aeccc6e6916fc409`):

- `HR.Core/Services/Files/FileConsistencyScope.cs` (new)
- `HR.Core/Services/Files/FileStorageService.cs`
- `HR.Core/Services/Files/DocumentLinkService.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR.Core/Services/Data/BorrowedContextTracker.cs` (new)
- `HR.Core/Services/Data/EmployeeInterviewAtomicService.cs`
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Data/DepartmentService.cs`
- `HR.Tests/FilesystemConsistencyTests.cs` (new)
- `HR.Tests/EmployeeInterviewAtomicityTests.cs`

Report commit:

- `docs/p0/p0-7-filesystem-consistency-correction-002/IMPLEMENTATION-REPORT.md` (this file)

Not changed: Recovery journal, `FeatureEnabled`, migrations, schema scripts, `AuthService`, leave module, SQL fixtures.

---

## 2. What B-1 was

The independent review rejected P0-7 because SQL rollback could restore document rows after live files had already been deleted, and because staged uploads were moved before commit.

On `c7d4362`:

1. `DocumentLinkService.RetireMissing` called `TryDelete` on a live employee file before `SaveChanges` and before commit.
2. `LinkAsync` deleted a duplicate staged file immediately.
3. `FileStorageService.Promote` moved in-root staging files with `File.Move`.
4. `InterviewService.Promote` moved transcript/audio into `employees/{id}/interviews` before interview insert and before the outer commit.
5. `EmployeeInterviewAtomicService` rolled back SQL only.
6. A missing staging path was skipped, so retry could save an employee without the document row.

P0-7 widened that window: interview, assessment, or later document failure now rolls employee SQL back after those file mutations.

---

## 3. Fix

Filesystem work now follows one unit-of-work journal, `FileConsistencyScope`.

**Promotion.** Employee documents, photos, department logos, and interview transcript/audio files are copied into the owner folder with `PromotePreservingSource`. Staging bytes stay in `_staging/` until SQL commit succeeds. If the SQL unit of work fails, compensation deletes only the copies created by that attempt.

**Durable deletion.** Retiring a document, removing an employee or department document set, and cleaning a duplicate staged upload are journaled and executed only after commit. A cleanup exception after commit is swallowed so the committed rows and destination files remain.

**Retry.** Because staging files are not moved, a failed create/update can be retried with the same staged paths. A missing staging path now fails closed instead of being skipped.

**Same rules for interviews.** `InterviewService.ReplaceAsync` / `AppendAsync` use the same copy, compensate, and post-commit staging cleanup path as employee documents.

**Borrowed `PersonnelDbContext`.** `BorrowedContextTracker` follows the existing park/snapshot/restore pattern used for borrowed writes: caller pending Added/Modified/Deleted entities are parked so the operation `SaveChanges` cannot flush them; success restores those parked entities; failure restores the pre-call tracker and drops only the failed operation's mutations. The caller context is not disposed and is not wiped with `ChangeTracker.Clear()`.

Standalone factory operations still dispose their owned context.

Department logo writes use the same filesystem journal because they share `DocumentLinkService`.

---

## 4. Before / after matrix

| Requirement | Before (`c7d4362`) | After (`8a98805`) |
| --- | --- | --- |
| No existing valid file irreversibly deleted before SQL commit | `RetireMissing` and hard-delete paths called `TryDelete` before commit. | Live files stay on disk until commit. Deletion is post-commit only. |
| Employee documents/photos preserved on SQL rollback | Update that retired a file, then failed interviews, restored SQL rows pointing at a deleted file. | Original resume/photo bytes remain readable; restored `PersonFile` paths resolve on disk. |
| Interview transcript/audio preserved on SQL rollback | Replace/append moved staged files before commit; rollback left orphans and could lose staging. | Existing interview files stay readable. Failed promotion copies are compensated. Staging remains for retry. |
| Explicit rollback/compensation for newly promoted files | `File.Move` removed staging; rollback had no compensation. | Copy + journal. Failure deletes the new owner-folder copies and leaves staging usable. |
| Staging files usable for retry | Retry could skip a missing staging path and save without the document. | Staging remains. Missing staging fails closed. Retry after failure commits documents and interview files. |
| Old-file deletion and duplicate cleanup only after commit | Both ran during `SyncEmployeeAsync`, before commit. | Both are journaled and run only after successful commit. |
| Post-commit cleanup failure must not lose committed data | Cleanup was pre-commit, so failure and rollback could diverge. | Cleanup errors after commit are swallowed. Committed rows and destination files remain readable. |
| Retry after failure must not lose staging/destination files or leave partial records | Staging could already be gone; SQL rollback tests did not check files. | Failed attempts leave no employee/interview rows. Staging and previous destination files remain. Retry succeeds. |
| Borrowed context failure must not pollute `ChangeTracker` | Failed borrowed create left Added/Deleted entities. Retry needed `ChangeTracker.Clear()`. | Failed operation entries are reverted. Retry succeeds without `Clear()`. |
| Unrelated caller pending changes must survive borrowed failure | A blanket clear would drop them; the service did neither isolate nor restore. | Unrelated pending `Employee` remains `Added` and uncommitted after failure and after a later successful retry. |
| Recovery / schema / SQL Server | N/A | Recovery remains off. No schema change. SQL Server not executed. |

---

## 5. Tests

New offline suite: `HR.Tests/FilesystemConsistencyTests.cs`. Each test uses a SQLite in-memory database and a real directory under `Path.GetTempPath()`, cleaned up in `DisposeAsync`. Assertions read file bytes, not only SQL counts.

Covered behaviors:

- Update that removes a resume, then fails interview insert: original resume remains readable and the restored `PersonFile` path matches.
- Update that removes a personnel photo, then fails interview validation: original photo remains readable.
- Create with resume, photo, transcript, and audio, then interview insert failure: promoted copies are gone, staging files remain readable, retry with the same staging paths succeeds.
- Update that replaces a resume and adds interview files, then interview insert failure: original destination file and new staging files remain; retry succeeds and post-commit cleanup removes the old file.
- Successful replace deletes the old file only after commit.
- Duplicate staged upload is kept on rollback and deleted only after a later successful commit; the live file stays readable.
- Forced post-commit cleanup failure still leaves the committed employee row and replacement file readable.
- Standalone interview replace failure keeps existing transcript/audio and new staging files; retry succeeds.
- Borrowed atomic failure leaves an unrelated pending employee `Added`, drops the failed employee graph from the tracker, and retry succeeds without `ChangeTracker.Clear()`.

`FailedBorrowedWrite_DoesNotLeaveTrackedStateVisibleToAFreshContext` now retries without `ChangeTracker.Clear()`. `Update_DocumentLinkFailure_RestoresOriginalEmployeeDocumentAndInterviewRows` reloads committed `PersonFile` paths after create so the update no longer depends on a deleted staging path.

---

## 6. Build and test results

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
| 308 | 0 | 35 | 343 |

SQL Server / LocalDB tests: **NOT RUN** (35 skipped because SQL opt-in was unset).

### Focused suites

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~FilesystemConsistencyTests
```

| Passed | Failed | Skipped | Total |
| --- | --- | --- | --- |
| 9 | 0 | 0 | 9 |

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~EmployeeInterviewAtomicityTests
```

| Passed | Failed | Skipped | Total |
| --- | --- | --- | --- |
| 19 | 0 | 0 | 19 |

---

## 7. Remaining risks and honest limitations

- **Crash between SQL commit and post-commit cleanup.** Commit can succeed and the process can die before old-file deletion or staging cleanup. That leaves extra files, not missing committed files. There is no durable filesystem journal and no schema change, by task restriction.
- **No claim of full OS-crash filesystem atomicity.** Copy, compensation, and cleanup are ordinary filesystem operations. A crash during copy can leave a partial destination file; compensation/retry still have the staging source if the crash happened before commit.
- **Compensation or cleanup can fail.** Failures are best-effort. Staging and previously committed files are preserved; leftover copies or undeleted retired files are possible.
- **Joined ambient transactions.** If a caller begins a transaction, the inner services copy files and defer deletes, but they do not own commit. If that caller later rolls back without a filesystem scope of its own, destination copies can remain as orphans. Staging and previously committed files remain. The production `AddEmployeePage` path owns the transaction and runs compensation/cleanup.
- **SQL Server runtime was not exercised.** Tests used SQLite. SQL Server locking, `HierarchyId`, and Windows file semantics were not run.
- **WPF runtime was not exercised.** The save page was compiled with Windows targeting only.
- **Historical missing non-staging paths** are still treated as live-but-unlinkable so an unrelated employee edit is not blocked by an already-missing stored file. Missing `_staging/` paths fail closed.
- **`FileStorageService.Promote` still moves** for direct callers and `FileStorageTests`. Production document and interview writes use `PromotePreservingSource`.
