# Recovery crash-window review

Rechecked against `b1f83b36cd8ac456728066505955cfd3c11d612d`. Option C is unchanged. No window was executed. The recovery action is what the processor does from the committed journal.

Risk is **RESOLVED** when the corrected design names one database state, one file state, and one recovery action that keeps the previous file until the new reference is committed. Risk is **REMAINING** when a process outside this design, or a crash inside a single filesystem call, can still overlap a later claimant.

## State transitions

Legal item transitions are in `DOCUMENT-OPERATION-STATE-MACHINE.md`. Each one is an `UPDATE` that matches `LeaseVersion`. Losing the lease updates zero rows. That closes the window where an expired processor commits a later state. **RESOLVED.**

## Windows

| Id | Where it stops | Database | Files | Recovery | Risk |
| --- | --- | --- | --- | --- | --- |
| W1 | `CopyInto` throws (`FileStorageService.cs:208–223`) | No group | Source unchanged. Staged file absent if the copy did not finish | The user retries the pick. Nothing is deleted | RESOLVED |
| W2 | Staged file exists, primary transaction not committed | No group. Employee, department, and self-assessment uncommitted | Staged file present. Previous file untouched | Report the staged file. Do not delete it | RESOLVED |
| W3 | Primary commit of a promote item (`EmployeeService.cs:246` or the department and interview equivalents) | `AwaitingPromotion`. `FinalRelativePath` stored. Active reference is the previous file, or absent | Staged file present. Destination absent | Copy to the stored path. Do not allocate another name | RESOLVED |
| W4 | Crash inside the copy, destination missing | Still `AwaitingPromotion` | Staged file present | Repeat the copy to the same `FinalRelativePath` | RESOLVED |
| W5 | Crash inside the copy, destination present, hash matches | Still `AwaitingPromotion` | Destination matches `ContentHash`. Staged file may also remain | Mark `Promoted`. Do not copy again. Delete the staged file only after it is unreferenced | RESOLVED |
| W6 | Crash inside the copy, destination present, hash differs | Still `AwaitingPromotion`, then `NeedsManualAttention` after the rules fire | Partial or foreign bytes at the stored path. Previous file untouched | Do not choose a new destination. Do not delete the previous file. Alert | RESOLVED for the destination. REMAINING for the overlap below |
| W7 | Copy finished, `Promoted` update not committed | Still `AwaitingPromotion` | Destination hash matches | Next claim marks `Promoted` | RESOLVED |
| W8 | `Promoted`, step 5 not committed. Includes `RequireTypeIdAsync` throwing at `DocumentLinkService.cs:200–202` | `Promoted` | Final file present. Active column still the old path, or null, or the new `PersonFile` absent | Retry step 5. Do not point the column at a missing file | RESOLVED |
| W9 | Step 5 committed, old delete not started | `ReferenceSwitched`. Previous path stored on the item | Both files exist | Delete the old path only after the unreferenced check and a passing lease check | RESOLVED |
| W10 | Crash inside `TryDelete` (`FileStorageService.cs:147`) | `DeletionCommitted` or `ReferenceSwitched` | Some paths already absent | Retry. An absent file completes. A path still named by a committed row is not deleted | RESOLVED |
| W11 | File delete finished, `Completed` update not committed | Previous state | Target file already absent | Next claim marks `Completed` when the absence check passes | RESOLVED |
| W12 | New employee, no previous file, stop after W3 | Employee and self-assessment committed. No new `PersonFile`. Certificate id still null (`ChildEntities.cs:20`) | Staged file present | Readers in the architecture document show no new file. Recovery continues at the stored path, then step 5 inserts the row | RESOLVED |
| W13 | New department, no previous logo, stop after the primary commit (`DepartmentService.cs:130`) | Department exists. `LogoPath` null (`Department.cs:16`) | Staged logo present | `DepartmentDetailPage.xaml.cs:74` and `:195` show no logo. Recovery sets `LogoPath` only in step 5 | RESOLVED |
| W14 | New interview, stop after `ReplaceAsync` would have committed | Interview row exists. `TranscriptPath` and `AudioPath` null (`InterviewRecord.cs:12–13`) | Staged file present | `EmployeOverview.xaml.cs:117–120` shows no media. Step 5 writes the path | RESOLVED |
| W15 | Employee hard delete, throw before `EmployeeService.cs:589` | No group. Employee and interview rows remain | Files remain. `RemoveRows` has not deleted them | User retries. No file was removed | RESOLVED |
| W16 | Employee hard delete committed, stop before `TryDelete` | Employee row gone. Interview rows gone by the cascade at `PersonnelDbContext.cs:748`. Items hold every copied path. Owner is the employee | Files remain | Processor deletes only those journal paths, after the lease check | RESOLVED |
| W17 | Department delete, throw before `DepartmentService.cs:294` | Department and logo reference remain | Logo remains | No file delete | RESOLVED |
| W18 | Department delete committed, stop before `TryDelete` | Department row gone. Item holds `LogoPath` and any `Document` path | Logo file remains | Processor deletes it. No owner foreign key can remove the item | RESOLVED |
| W19 | Several files in one group, stop between items | Earlier items `Completed`. Later item `AwaitingPromotion` with its own `FinalRelativePath`. Group `Open` | Finished files are the active references. The later file's previous reference remains | Continue at the later item. Do not redo a `Completed` item | RESOLVED |
| W20 | Second save of the same employee or department while a group is open | Second transaction rolls back on the filtered unique index, including its business change | First group's files unchanged. Second staged file remains | User sees the save fail and can retry after the open group finishes. The extra staged file is reported, not deleted | RESOLVED |
| W21 | Same click retried | Same `IdempotencyKey` returns the same group and the same `FinalRelativePath` | No second destination | Processor continues the existing items | RESOLVED |
| W22 | Interview save while employee hard delete is open, or the reverse | The later primary insert rolls back. Lock identity is `(Employee, employeeId)` for both | The open operation's files are unchanged | The user retries the rejected operation | RESOLVED |
| W23 | Same hash, same owner (`DocumentLinkService.cs:122–127`) | Primary journal already committed at `AwaitingPromotion` with `{owner}/{ItemId:N}{ext}`. A matching locked hash commits `ReferenceSwitched` in that same reuse transaction, without `Promoted`. A miss or a crash rolls that transaction back and leaves `AwaitingPromotion` | Existing file stays on a match. No partial `ReferenceSwitched` row. A delete that wins does not commit the state. Valid staged bytes are published later on the ordinary `Promoted` path | No second `Document`. No second group. The old path is not rewritten | RESOLVED |
| W24 | Second live `Document` for one relative path | Filtered unique index rejects the insert. Step 5 rolls back. Item stays `Promoted` | Final file from the first row stays | Retry finds the existing live row and continues | RESOLVED |
| W25 | Startup report | No journal update from the report | Unreferenced `_staging/` and owner files stay. Missing referenced files stay missing | List them, and list unresolved alerts. Do not call `DeleteUnreferenced` (`FileStorageService.cs:161`) | RESOLVED |
| W26 | Eight failed attempts | `NeedsManualAttention`. Alert and audit inserted. `Open` stays true | Previous file not deleted | Only `RetryPromotion`, `ConfirmPromoted`, or `RetryPhysicalDelete` | RESOLVED |
| W27 | Flag turned off while a group is open | New file save rolls back. Processor keeps the open group | Files stay at the last committed reference | Legacy `TryDelete` does not run | RESOLVED |
| W28 | Journal-aware build, `SchemaVersion` newer than the build | File saves refused. This build does not process those rows | No legacy delete | Forward fix is a build that supports the version | RESOLVED |
| W29 | Two processes, lease still valid | One claim wins. `LeaseVersion` incremented once | Loser does not copy or delete | Loser waits or takes a different group | RESOLVED |
| W30 | Lease expires while a process is still on the disk | Stale SQL update matches zero rows. `FinalRelativePath` unchanged | See W30a–W30h in `W30-SAFE-PUBLICATION-PROTOCOL.md`. The final name is never a partial attempt file | No-overwrite rename after a verified attempt file. Deletes use the path applock and an exclusive handle | RESOLVED |
| W31 | A pre-journal binary is running or reconnects | It does not read `DocumentStorageControl` | After Phase B, its `Document`, `InterviewRecord`, and `LogoPath` SQL fails before `Promote` or `TryDelete` (`DocumentLinkService.cs:29`, `InterviewService.cs:47`, `DepartmentService.cs:130`) | Cutover script in `W31-COMPATIBILITY-AND-CUTOVER.md`. The marker row is not the gate | RESOLVED after Phase B. W31a remains until that script runs |

## W30 sub-windows

| Id | Stop | Final name | Recovery | Risk |
| --- | --- | --- | --- | --- |
| W30a | During the attempt write | Absent | A new lease uses a new `.partial`. The same lease follows W30i. The partial is not published | RESOLVED |
| W30b | Attempt file hashed, rename not called | Absent | Current holder renames without replace | RESOLVED |
| W30c | Rename done, `Promoted` not stored | Present, hash matches | Mark `Promoted`. Do not write again | RESOLVED |
| W30d | Two attempts rename | One winner | Loser gets `ERROR_ALREADY_EXISTS`, hashes, stops | RESOLVED |
| W30e | Final name has a different hash | Present, hash differs | `NeedsManualAttention`. No replace | RESOLVED |
| W30f | Stale delete after publication | Present | Delete path is `PendingDeletePath` or the staged path, under the applock | RESOLVED |
| W30g | Cleanup of an old `.partial` that is still open | Unchanged | Sharing violation. File kept | RESOLVED |
| W30h | Staged file gone, final hash matches | Present | Idempotent success | RESOLVED |
| W30i | Same lease, attempt file already present | Matching file reused. Wrong bytes of this version only replaced after exclusive open | Other versions kept. Not a `CreateNew` failure | RESOLVED |
| W30j | Data file published, sidecar missing or conflicting | Data file kept | Missing sidecar is published without replace. A conflict is `NeedsManualAttention` | RESOLVED |
| W30k | Delete disposition set, process dies before close | File unlinked by Windows on process exit | Next pass sees it absent and unreferenced | RESOLVED |
| W30l | Deleter holds the lock first | File unlinked before the writer runs | Reuse transaction rolls back. Primary journal item remains. Previous reference stays. Old path is not recreated. Valid staged bytes are published to the item path automatically | RESOLVED |
| W30m | Writer holds the lock first and the hash matches | Reference commits. Deleter then sees the row | File kept | RESOLVED |
| W30n | Locked file hash differs from `ContentHash` | File kept. Previous reference kept | `NeedsManualAttention`. No replace | RESOLVED |

## W31 sub-windows

| Id | Stop | What the old binary can do | Risk |
| --- | --- | --- | --- |
| W31a | Phase A, old schema, flag off | Today's `Promote` and `TryDelete`, because the probe refuses the flag and the old SQL still works | REMAINING until Phase B. This window is the deploy period, not a silent hole after cutover |
| W31b | Phase B applied, old binary starts a new save | Queries throw before file mutation | RESOLVED |
| W31f | Old process already passed its query, then the rename runs | The rename does not cancel `Promote` or `TryDelete` in that process | RESOLVED only because the maintenance procedure stops every process and sees zero sessions before the rename. The rename alone does not cover this |
| W31c | Phase B applied, old binary was offline and connects later | Same query failure on employee save, department save, department delete, or interview replace | RESOLVED |
| W31d | Flag turned off after Phase B, groups open | Supported build drains with W30. New save rolls back. Old binary still fails the renamed SQL | RESOLVED |
| W31e | Flag turned off after Phase B, no open group | Supported build uses W30 publication, not pre-commit delete | RESOLVED |

## Residual risks that are not W30 or W31

A frozen process can hold `sp_getapplock` and the exclusive file handle until its SQL connection drops. Other work on that one path waits. The final name is not replaced.

A storage root that is not local NTFS and not a Windows-hosted NTFS share is unsupported. The protocol has no copy onto `FinalRelativePath`, so it still will not publish a short file through a fallback. Rename atomicity on other servers is not claimed.

An account with write permission on the store can delete files without running either executable. A central store that is the only writer is deferred.

Phase A, before the rename, does not block an old executable. Phase B's maintenance stop does. The rename by itself does not. W30 and W31 acceptance cases have not been run.

## Startup reconciliation

The report is read-only on every window above. It does not delete an unreferenced file, a staged file, or a file whose journal item is open. It does not mark an item `Completed`. **RESOLVED.**
