# Recovery failure test plan

No test in this task is executed. `SqlServerFixture` drops and recreates the `Personnel` database when `HR_TEST_SQL` is set. Any test that opens that database needs an approved isolated fixture. **PENDING ARCHITECT APPROVAL** before such a test is written or run. Tests that only use a temporary directory and a fake `DbContext` transaction do not need that fixture.

Fault injection for file steps is a test double of `FileStorageService` that throws on `Stage`, `Promote`, or `TryDelete` at a chosen call, or a real temporary directory with a read-only destination. Fault injection for SQL is a context whose `SaveChangesAsync` or `CommitAsync` throws once. The assertions below are the expected end state, not results from a run.

| Case | Inject | Database | Files |
| --- | --- | --- | --- |
| Stage fails | `CopyInto` throws (`FileStorageService.cs:223`) | No journal row | Source file unchanged. No new `_staging` file if the copy throws before completion. |
| Primary commit fails | Throw from the employee transaction after the journal `Add`, before `CommitAsync` (`EmployeeService.cs:246`) | No committed journal. Employee and self-assessment uncommitted. | Staged file remains. Previous file untouched. |
| Promote throws, disk full | `Promote` throws (`FileStorageService.cs:112`) | Stays `AwaitingPromotion`. `AttemptCount` increases. | Previous file remains. Staged file remains if the move did not finish. |
| Promote finds final path, same hash | Second call after a crash | Moves to `Promoted` without another move | One final file. |
| Promote finds final path, different hash | Existing different bytes | `NeedsManualAttention` | Previous file not deleted. |
| Staged file missing | Delete the staged file before promote | `NeedsManualAttention` if the final file is also missing | Previous file not deleted. |
| Second transaction fails | Throw on the reference-switch commit | Stays `Promoted` | Final file present. Active reference still the old path. |
| Crash after reference switch, before old delete | Stop before `TryDelete` | `ReferenceSwitched`. Old path pending. | Both files exist. Restart deletes the old path only after the unreferenced check. |
| Final file missing after switch | Remove the final file | `NeedsManualAttention`. Do not point the row at a path that is not on disk by inventing bytes. If the old file is still present, leave the delete undone. | Old file kept. |
| Hard delete, `TryDelete` throws | Throw from `File.Delete` (`FileStorageService.cs:147`) | `DeletionCommitted` after the business commit | Retry deletes the remaining paths. Already deleted paths stay absent. |
| Hard delete, file already gone | `TryDelete` returns false (`:141`) | Transitions to `Completed` | No error. |
| Hard delete commit fails | Throw before `EmployeeService.cs:589` | Journal not committed. Rows remain. | Files not deleted, because delete is after commit. |
| Department delete | Same injections around `DepartmentService.cs:292–294` | Same as hard delete | Logo file deleted only after commit. |
| Interview promote | Throw from `InterviewService.cs:73` | Interview row still has the old path. Journal `AwaitingPromotion`. | Old audio or transcript remains. |
| Duplicate live path | Second step-5 insert of the same relative path | Unique filtered index rejects the second live row | No second file is required. |
| Two saves, same employee | Overlapping operations | Second insert hits the one-active-operation index | First operation's files are unchanged by the rejected insert. |
| Startup report | Unreferenced `_staging` file and a missing referenced path | No deletes. No journal state change from the report itself. | Both conditions listed. Files left in place. |
| Soft delete | `SoftDeleteAsync` (`EmployeeService.cs:498`) | `Employee.IsDeleted` only | Documents and files unchanged. |

SQL-backed cases in the table above are the ones that commit real `Document` and `DocumentOperation` rows. They wait on an isolated fixture. **PENDING ARCHITECT APPROVAL**.
