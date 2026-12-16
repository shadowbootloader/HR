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
| Flag off, no open group, old schema (Phase A) | A new employee file save | Legacy sync still runs. The probe refuses to set the flag | Today's promote-before-commit behavior. This is the pre-cutover window. |
| Flag off, no open group, after the rename | A new employee file save | Supported build publishes with the W30 protocol | No pre-commit `TryDelete`. Final name is never a `.partial` file. |
| Schema version newer than the build | Startup | File saves refused. Journal not processed by this build | No legacy delete. |
| Soft delete | `SoftDeleteAsync` (`EmployeeService.cs:498`) | `Employee.IsDeleted` only | Documents and files unchanged. |
| Restore | `RestoreAsync` (`EmployeeService.cs:600`) | `Employee.IsDeleted` false | Documents and files unchanged. |
| Duplicate live path | Second step-5 insert of the same relative path | Filtered unique index rejects the second live `Document` | The first file stays. |
| Same hash, same owner | Two uploads of the same bytes | One live `Document` for that path. Two `PersonFile` rows if both slots remain | The second staged file is removed only after it is unreferenced. |

## W30 publication

| Case | Inject | Database | Files |
| --- | --- | --- | --- |
| Attempt write crashes | Kill the writer before close | `AwaitingPromotion` | Partial `.partial` only. `FinalRelativePath` absent. Previous file unchanged. |
| Publish after a valid final file | Second process calls `File.Move(..., overwrite: false)` | Stays off `Promoted` until the lease holder updates it | `ERROR_ALREADY_EXISTS`. Existing bytes unchanged. Hash match continues. |
| Wrong bytes already at the final name | Hash differs | `NeedsManualAttention` | No replace. Alert row. |
| Two attempt files | Two `LeaseVersion` values | One group | Each version has its own `.partial`. Only one final name. |
| Stale cleanup | Old `.partial` opened with `FileShare.None` | Current lease is the newer version | Delete of the old name returns a sharing violation. File remains. Newer `.partial` is not a delete target. |
| Stale delete of the published file | Call the delete routine with `FinalRelativePath` | Unchanged | Routine refuses because the path equals the final name. |
| Delete of a path that gained a reference | Hold would-be delete, insert a live reference under the same applock first | Reference row present | Exclusive check sees the reference. File remains. |
| Staging removed after a good final file | Delete staged path through the protocol | `Promoted` | Final file remains. A later attempt treats the missing staged file as success. |
| Cross-volume move | Attempt file not in the destination directory | `AwaitingPromotion` | `ERROR_NOT_SAME_DEVICE`. No `File.Copy` onto the final name. |

These file cases can use a temporary directory. They do not need `SqlServerFixture`. Cases that also commit journal rows use `HR_TEST_SQL_RECOVERY`.

## W31 cutover

| Case | Inject | Database | Files |
| --- | --- | --- | --- |
| Old binary, Phase A | Run today's `SyncEmployeeAsync` against the old table names | Save can commit | Legacy promote and delete can run. Flag cannot be enabled. |
| Old binary, `Document` renamed | `SyncEmployeeAsync` (`DocumentLinkService.cs:29`) | Query throws. Employee transaction not started | No `Promote`, no `TryDelete`. |
| Old binary, `InterviewRecord` renamed | `ReplaceAsync` (`InterviewService.cs:47`) | Query throws before the loop | No `Promote` at `:73`. |
| Old binary, `LogoPath` renamed | `DepartmentService.CreateAsync` (`:130`) | Insert throws. Caught as `DbUpdateException` at `:135` | No logo file moved. No staged path stored. |
| Old binary offline, then Phase B, then it connects | Same three entry points | Same query or insert failures | No file mutation from those paths. |
| Flag on before the probe passes | Set `FeatureEnabled` while `dbo.Document` still exists | App refuses file saves and does not process journals | No journal promote. |
| Flag off after Phase B, group open | New employee file save | Save rolls back. Group stays open | Drain uses W30. Old binary still cannot run the legacy delete. |
| Direct share delete | Outside either executable | Not a journal event | Residual. v1 does not block NTFS writers that are not the app. |

SQL-backed rows use `HR_TEST_SQL_RECOVERY` only. The fixture that drops `Personnel` is not used.

None of the W30 or W31 cases below have been executed. They are acceptance specifications.

| Case | Expected |
| --- | --- |
| Same-volume NTFS, attempt file already complete for this `LeaseVersion` | Reused. `CreateNew` is not the reason for failure |
| Same-volume NTFS, attempt file short or wrong hash, this version only | Exclusive open, delete that name, rewrite. Other `LeaseVersion` files remain |
| Same-volume NTFS, second rename | `ERROR_ALREADY_EXISTS`. Existing final bytes unchanged |
| Same-volume NTFS, data file present, sidecar absent | Sidecar published with `overwrite: false` |
| Same-volume NTFS, sidecar hash differs | `NeedsManualAttention`. Sidecar and data file not replaced |
| Same-volume NTFS, reference insert waits on the deleter's applock | Insert runs only after unlink, sees the file missing, does not commit that path |
| Windows NTFS SMB (only if the root is a UNC path) | The same six cases, plus a sharing violation that leaves the final name unchanged |
| Rename transaction aborted | Old names remain. Probe is not treated as success |
| Probe fails | Access stays restricted. Flag stays off |
| Old `SyncEmployeeAsync` after rename | Exception at `DocumentLinkService.cs:29`. No call at `:130` or `:163` |

The five rows below are design test cases. They have not been executed.

| Case | Expected |
| --- | --- |
| Delete obtains the applock first. The reference writer waits. The file is deleted. The writer then runs | Writer rolls back. The previous `FileAddress`, `StoredRelativePath`, `LogoPath` / `LogoStoredPath`, `TranscriptPath`, or `AudioPath` is unchanged. No row points at the deleted path. The deleted path is not recreated |
| Reference writer obtains the applock first. The delete waits. The writer hashes a match and commits | Delete re-checks under the lock and leaves the file in place |
| File at the target path has a different SHA-256 | Reference transaction rolls back. Previous reference unchanged. Item `NeedsManualAttention`. File not replaced |
The five rows below are the same-hash reuse design tests. They have not been executed. `LinkAsync` is `DocumentLinkService.cs:122–127`.

| Case | Expected |
| --- | --- |
| Delete wins the applock. Staged bytes still match `ContentHash` | Reuse transaction rolls back. The primary journal item remains `AwaitingPromotion` with `FinalRelativePath` `{owner}/{ItemId:N}{ext}`. The processor publishes that path. No user save. The deleted path is not recreated. The previous reference stays until that new file is verified and the next reference transaction commits |
| Delete wins the applock. Staged bytes are missing | Reuse transaction rolls back. The journal item remains and becomes `NeedsManualAttention`. No publication. No file created at the old path. Previous reference unchanged |
| Writer wins the applock and the hash matches | Reference commits to the existing path. `FinalRelativePath` becomes that path in the same commit. No second `Document`. The waiting delete sees the row and leaves the file |
| Rollback of the reuse transaction | The employee or department row and the journal item from the primary commit are still present. No active column points at the missing file. There is no second journal item created to represent the failure |
| Same idempotency key retried | One group and one item id. The destination stays the path stored on that item. A successful reuse does not allocate another `{ItemId}` |

These four rows are design tests for the state transition. They have not been executed.

| Case | Expected |
| --- | --- |
| Successful same-hash reuse | One transaction starts at `AwaitingPromotion`, locks the candidate, finds the file, matches `ContentHash`, sets `FinalRelativePath` to that path, updates the active reference, inserts no `Document`, and commits `ReferenceSwitched`. `Promoted` is not stored |
| Hash verification fails | Reuse transaction rolls back. The item is still `AwaitingPromotion`. `FinalRelativePath` is still `{owner}/{ItemId:N}{ext}` |
| Crash or rollback during the reuse transaction | No committed `ReferenceSwitched`. The active column is unchanged. Restart sees `AwaitingPromotion` |
| Second live `Document` for the reused path | The reuse transaction does not insert one. The filtered unique index is not given a second live row for that path |
| Stored path cannot be canonicalized into `[a-z0-9/_.-]` with the v1 rules | Not folded into another lock key. Not auto-deleted and not reused. Scan routes it to `NeedsManualAttention`. File and current reference stay |
