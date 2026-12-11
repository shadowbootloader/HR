# Recovery failure test plan

No test in this task is executed. `SqlServerFixture` drops and recreates the `Personnel` database when `HR_TEST_SQL` is set. Any test that opens that database needs an approved isolated fixture. **PENDING ARCHITECT APPROVAL** before such a test is written or run. Tests that only use a temporary directory and an in-memory stand-in for the transaction do not need that fixture.

Fault injection for file steps is a test double of `FileStorageService` that throws on `Stage`, `Promote`, or `TryDelete` at a chosen call, or a real temporary directory whose destination is read-only or full. Fault injection for SQL is a context whose `SaveChangesAsync` or `CommitAsync` throws once. The assertions below are the expected end state, not results from a run.

| Case | Inject | Database | Files |
| --- | --- | --- | --- |
| Stage fails | `CopyInto` throws (`FileStorageService.cs:208–218` or `:223`) | No group | Source file unchanged. No new `_staging` file if the copy did not finish. |
| Primary commit fails | Throw from the employee transaction after the journal `Add`, before `CommitAsync` (`EmployeeService.cs:246`) | No committed group. Employee and self-assessment uncommitted | Staged file remains. Previous file untouched. |
| Promote throws, disk full or access denied | `Promote` throws at `File.Move` (`FileStorageService.cs:112`) | Stays `AwaitingPromotion`. `AttemptCount` increases | Previous file remains. Staged file remains if the move did not finish. |
| Promote finds final path, same hash | Second call after a crash | Moves to `Promoted` without another move | One final file. |
| Promote finds final path, different hash | Existing different bytes | `NeedsManualAttention` | Previous file not deleted. |
| Staged file missing | Delete the staged file before promote | `NeedsManualAttention` if the final file is also missing | Previous file not deleted. |
| Document type missing | `RequireTypeIdAsync` throws (`DocumentLinkService.cs:200–202`) during step 5 | Stays `Promoted` | Final file present. Active reference still the old path. |
| Second transaction fails | Throw on the reference-switch commit | Stays `Promoted` | Final file present. Active reference still the old path. |
| Crash after reference switch, before old delete | Stop before `TryDelete` | `ReferenceSwitched`. Old path pending | Both files exist. Restart deletes the old path only after the unreferenced check. |
| Final file missing after switch | Remove the final file | `NeedsManualAttention` | Old file kept. |
| Old path still referenced | A committed row still stores the old path | Stays short of `Completed` for that delete | `TryDelete` is not called. |
| Hard delete, `TryDelete` throws | Throw from `File.Delete` (`FileStorageService.cs:147`) | `DeletionCommitted` after the business commit | Retry deletes the remaining paths. Already deleted paths stay absent. |
| Hard delete, file already gone | File and `.meta.json` absent. `TryDelete` returns false at `:158`, not at `:141` | Item becomes `Completed` | No error. `:141` is only the path-outside-root case. |
| Hard delete commit fails | Throw before `EmployeeService.cs:589` | Group not committed. Rows remain | Files not deleted. |
| Interview paths on employee hard delete | Commit succeeds, then stop before `TryDelete` | Interview rows are gone because of the cascade at `PersonnelDbContext.cs:748`. Items still hold `TranscriptPath` and `AudioPath` | Files remain until the processor runs. |
| Department delete | Same injections around `DepartmentService.cs:292–294` | Same as hard delete | Logo file deleted only after commit. |
| Interview promote | Throw from `InterviewService.cs:73` | Interview row still has the old path. Item `AwaitingPromotion` | Old audio or transcript remains. |
| Interview row removed by the user | Primary commit of `ReplaceAsync` | Row removed and a `DeletionCommitted` item committed together | File deleted only after that commit. |
| Duplicate live path | Second step-5 insert of the same relative path | Unique filtered index rejects the second live row | The first file stays. |
| Two saves, same employee | Overlapping operations | Second insert hits the one-open-group index and that transaction rolls back | First operation's files are unchanged. Second staged file is not deleted by recovery. |
| Same click retried | Same `IdempotencyKey` | No second group | Processor continues the existing items. |
| Attempt budget | Fail the same step 8 times | Item `NeedsManualAttention`. Group stays `Open` | Previous file not deleted. |
| Startup report | Unreferenced `_staging` file and a missing referenced path | No deletes. No journal state change from the report | Both conditions listed. Files left in place. |
| Soft delete | `SoftDeleteAsync` (`EmployeeService.cs:498`) | `Employee.IsDeleted` only | Documents and files unchanged. |
| Restore | `RestoreAsync` (`EmployeeService.cs:600`) | `Employee.IsDeleted` false | Documents and files unchanged. |

SQL-backed cases in the table above are the ones that commit real `Document` and journal rows, or that need the filtered unique index. They wait on an isolated fixture. **PENDING ARCHITECT APPROVAL**.
