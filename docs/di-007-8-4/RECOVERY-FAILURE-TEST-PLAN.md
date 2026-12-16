# Recovery failure test plan

No test in this task is executed. `HR_TEST_SQL` stays unset. `SqlServerFixture` drops and recreates the shared `Personnel` database when that variable is set, so recovery tests must not use it.

SQL-backed cases use an isolated database and the dedicated connection string in `HR_TEST_SQL_RECOVERY`. That database is not `Personnel`. The test creates and drops only that isolated database. This is a decided rule, recorded in `RECOVERY-ARCHITECTURE-DECISIONS.md`.

Fault injection for file steps is a test double that throws on `Stage`, the journal copy, or `TryDelete`, or a temporary directory that is read-only or full. Fault injection for SQL is a context whose `SaveChangesAsync` or `CommitAsync` throws once. The assertions below are the expected end state.

The copy destination in every promote case is the `FinalRelativePath` committed with the item. A retry that chooses a different path fails the test.

| Case | Inject | Database | Files |
| --- | --- | --- | --- |
| Stage fails | `CopyInto` throws (`FileStorageService.cs:208–218` or `:223`) | No group | Source unchanged. No new staged file if the copy did not finish. |
| Primary commit fails | Throw before `EmployeeService.cs:246` | No group. Employee and self-assessment uncommitted | Staged file remains. Previous file untouched. `FinalRelativePath` is not committed. |
| After commit, before copy | Stop the process | `AwaitingPromotion`. `FinalRelativePath` stored. Active reference is the old path, or absent | Staged file present. Destination absent. Recovery copies to the stored path. |
| Copy throws, disk full or access denied | Throw on the move (`FileStorageService.cs:112` is today's move) | Stays `AwaitingPromotion`. `AttemptCount` increases | Previous file remains. Destination is not a second new name. |
| Copy finds the stored path, same hash | Second call after a crash | Moves to `Promoted` without another destination | One final file. |
| Stored path exists, different hash | Different bytes at that path | `NeedsManualAttention`. Alert row inserted | Previous file not deleted. Destination string unchanged. |
| Staged file missing, destination missing | Delete the staged file before copy | `NeedsManualAttention` | Previous file not deleted. |
| Document type missing | `RequireTypeIdAsync` throws (`DocumentLinkService.cs:200–202`) | Stays `Promoted` | Final file present. Active reference still the old path, or still absent for a new file. |
| Second transaction fails | Throw on the reference-switch commit | Stays `Promoted` | Final file present. No `_staging/` value in the active column. |
| Crash after reference switch, before old delete | Stop before `TryDelete` | `ReferenceSwitched` | Both files exist. Restart deletes the old path only after the unreferenced check and a lease check. |
| Final file missing after the switch | Remove the final file | `NeedsManualAttention` | Old file kept. |
| Old path still referenced | A committed row still stores the old path | Stays short of `Completed` | `TryDelete` is not called. |
| Lease expired before delete | Advance `LeaseUntil`, then a second process claims | The first process updates zero rows | The first process does not delete. The second process continues under the new `LeaseVersion`. |
| Renewal during a long copy | Copy takes longer than two minutes | `LeaseVersion` unchanged by renewal. `LeaseUntil` moves forward | The same process still owns the group. |
| Two processes claim together | Overlapping claims | One update wins | The loser does not copy or delete. |
| Hard delete, `TryDelete` throws | Throw from `File.Delete` (`FileStorageService.cs:147`) | `DeletionCommitted` after the business commit | Retry deletes the remaining paths. |
| Hard delete, file already gone | File and `.meta.json` absent. `TryDelete` returns false at `:158` | Item becomes `Completed` | `:141` is only the path-outside-root case. |
| Hard delete commit fails | Throw before `EmployeeService.cs:589` | Group not committed. Rows remain | Files not deleted. |
| Interview paths on employee hard delete | Commit succeeds, then stop before `TryDelete` | Interview rows are gone (`PersonnelDbContext.cs:748`). Items still hold both paths. Group owner is the employee | Files remain until the processor runs. |
| Interview save while hard delete is open | Second primary insert | Unique owner index rolls the interview save back | Hard-delete files are unchanged. |
| Hard delete while interview save is open | Second primary insert | Hard-delete transaction rolls back | Interview files stay. Employee row stays. |
| Department delete | Injections around `DepartmentService.cs:292–294` | Same as hard delete, owner `Department` | Logo file deleted only after commit. |
| New department, crash before step 5 | Stop after the primary commit | Department exists. `LogoPath` null | Staged logo remains. Detail page shows no logo (`DepartmentDetailPage.xaml.cs:195`). |
| New interview, crash before step 5 | Stop after the primary commit | Interview row exists. Both paths null | `EmployeOverview.xaml.cs:117–120` shows no transcript and no audio. |
| New employee file, crash before step 5 | Stop after the primary commit | Employee exists. No new `PersonFile`. Item holds `FinalRelativePath` | Portrait and completeness readers do not show the new file. |
| Several files, crash between items | First item `Completed`, second `AwaitingPromotion` | Group stays `Open` | First file is live. Second file's previous reference remains. Recovery continues at the second item's stored path. |
| Two saves, same employee | Overlapping operations | Second insert hits the open-group index and rolls back | First operation's files are unchanged. Second staged file is not deleted. |
| Same click retried | Same `IdempotencyKey` | No second group. Same `FinalRelativePath` | Processor continues the existing items. |
| Attempt budget | Fail the same step 8 times | Item `NeedsManualAttention`. Alert unresolved. Group stays `Open` | Previous file not deleted. |
| Operator closes the group | Direct update of `Open` | Rejected by the allowed-action set | Lock remains. |
| `RetryPromotion` with the staged file present | Controlled action | State `AwaitingPromotion`. Audit row written. `FinalRelativePath` unchanged | No delete. |
| Startup report | Unreferenced `_staging` file and a missing referenced path | No deletes. No journal state change | Both conditions listed. Unresolved alerts listed. |
| Flag off, group open | A new employee file save | Save rolls back. Processor still drains the open group | Legacy `TryDelete` is not used. |
| Flag off, no open group | A new employee file save | Legacy sync runs | Today's promote-before-commit behavior. |
| Schema version newer than the build | Startup | File saves refused. Journal not processed by this build | No legacy delete. |
| Soft delete | `SoftDeleteAsync` (`EmployeeService.cs:498`) | `Employee.IsDeleted` only | Documents and files unchanged. |
| Restore | `RestoreAsync` (`EmployeeService.cs:600`) | `Employee.IsDeleted` false | Documents and files unchanged. |
| Duplicate live path | Second step-5 insert of the same relative path | Filtered unique index rejects the second live `Document` | The first file stays. |
| Same hash, same owner | Two uploads of the same bytes | One live `Document` for that path. Two `PersonFile` rows if both slots remain | The second staged file is removed only after it is unreferenced. |

Cases that commit real journal rows use `HR_TEST_SQL_RECOVERY` only.
