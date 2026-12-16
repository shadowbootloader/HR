# Final recovery architecture

Baseline code: `b1f83b36cd8ac456728066505955cfd3c11d612d`. Design under correction: `6819c9f3473e12d36129bcaec800ddb4fa769188`. Option C stays the selected architecture. This document is not approval to implement.

Stage the new bytes without touching the committed file. The primary SQL transaction writes the business change, the journal, and the already chosen final relative path. Commit. Copy or move the staged file to that path. A second SQL transaction switches the active reference and records the old path as pending deletion. Commit. Delete the old file only after no committed row stores that path. Mark the journal item complete.

SQL Server and the filesystem are not one transaction. No distributed transaction is used. Crash windows are listed in `RECOVERY-CRASH-WINDOW-REVIEW.md`.

## Components

| Component | Role |
| --- | --- |
| `FileStorageService` | `Stage` (`FileStorageService.cs:81–84`) copies into `_staging/{guid}` via `CopyInto` (`:220–223`). `Promote` (`:88–117`) today chooses a new name at `:107`. Journal promotion does not call that name generator. `TryDelete` (`:138–158`) deletes a file and its `.meta.json` only when the path is under the store root. `FullPath` (`:120`) is read-only. |
| `DocumentLinkService` | Today promotes and deletes before the caller commits. `SyncEmployeeAsync` (`:27`), `SyncDepartmentLogoAsync` (`:63`), `LinkAsync` (`:103`), `RetireMissing` (`:163`), `RemoveRows` (`:167`). Those side effects move to the journal processor. |
| `DocumentOperationGroup` | One save or delete. Holds the idempotency key, the lease, the fencing token, and the aggregate lock. No foreign key to `Employee` or `Department`. |
| `DocumentOperationItem` | One file. Holds the state, the staged path, the final path allocated before any move, and the pending-delete path. |
| `DocumentStorageControl` | One row. Schema version and the feature flag. Read at startup. |
| `DocumentOperationAlert` | One unresolved row per item in `NeedsManualAttention`. Visible to an administrator. |
| `DocumentOperationAudit` | Append-only record of processor attention and of controlled recovery actions. |
| In-process processor | After the primary commit, and again at startup, claims a due group, renews the lease, and advances its items. |
| Startup report | Lists store paths and committed paths that do not match, and lists unresolved alerts. Does not delete and does not change journal state. |

`EmployeeService.CreateAsync` and `UpdateAsync` keep one context and one primary transaction for the employee row and self-assessment (`EmployeeService.cs:241–246` and `:388–392`). `AssessmentService.SaveAttemptAsync` joins that transaction when `CurrentTransaction` is set (`AssessmentService.cs:265–271`). The journal rows are inserted inside that same transaction, before `CommitAsync`. Promotion stays outside it.

`Employee` and `Department` gain no concurrency token. File saves are serialized by the journal lock.

## Final path before the move

For a promote item, `FinalRelativePath` is `{ownerFolder}/{ItemId:N}{extension}`.

- Employee files: `employees/{employeeId:N}`.
- Department logo: `departments/{departmentId}`.
- Interview transcript or audio: `employees/{employeeId:N}/interviews`.

`ItemId` is assigned when the item is inserted. The path is written on the item in the primary transaction and committed before `File.Move` or `File.Copy`. A retry uses that stored path. It does not call `Guid.NewGuid()` and it does not use `FileStorageService.Promote` at `FileStorageService.cs:107`, which would choose a different destination.

The primary commit always allocates `{ownerFolder}/{ItemId:N}{ext}`. Same-hash reuse does not replace that value unless a later transaction has verified the existing file and commits the active reference to it in the same commit. The new bytes are not moved onto the existing path. A rolled-back reuse check leaves the item path and the journal row.

Sub-windows, also tabulated in the crash review:

| After | Database | Disk | Recovery |
| --- | --- | --- | --- |
| Primary commit, before any copy or move | Item `AwaitingPromotion`. `FinalRelativePath` stored | Staged file present. Destination absent | Move or copy to the stored path. |
| Crash inside `File.Move` or `File.Copy` | Still `AwaitingPromotion` | Destination missing and staged file present | Repeat the copy to the same path. |
| Crash inside the copy | Still `AwaitingPromotion` | Destination present and hash equals `ContentHash` | Mark `Promoted`. Leave the staged file until the later unreferenced delete. |
| Crash inside the copy | Still `AwaitingPromotion` | Destination present and hash differs | `NeedsManualAttention`. The stored destination does not change. The previous committed file stays. |
| Copy finished, state update not committed | Still `AwaitingPromotion` | Destination present and hash matches | The next claim marks `Promoted`. |

## Active reference before promotion

A committed column must not store a `_staging/` path.

Verified model:

| Column | Null allowed | Evidence |
| --- | --- | --- |
| `PersonFile.FileAddress` | No. The property is a non-null string and the mapping is required | `ChildEntities.cs:278`, `PersonnelDbContext.cs:593` |
| `Department.LogoPath` | Yes | `Department.cs:16`, `PersonnelDbContext.cs:258` |
| `InterviewRecord.TranscriptPath`, `AudioPath` | Yes | `InterviewRecord.cs:12–13`, `PersonnelDbContext.cs:746–747` |
| `Document.StoredRelativePath` | No | `Document.cs:21`, `PersonnelDbContext.cs:609` |
| `Education.CertificateFileId` and the other certificate ids | Yes | `ChildEntities.cs:20`, `:36`, `:113`, `:131` |

Because `FileAddress` cannot be null, a new employee file is omitted from the primary insert. The item stores the preallocated `PersonFileId`, file type, original name, and size. Step 5 inserts the `PersonFile` with `FileAddress` equal to `FinalRelativePath`, inserts the `Document` for that path, and sets a waiting `CertificateFileId` in that same transaction. A replacement leaves the existing `FileAddress` unchanged until step 5.

`LogoPath`, `TranscriptPath`, and `AudioPath` stay null for a new file. A replacement keeps the previous value until step 5. `AddDepartmentPage` currently puts the staged path on the entity (`AddDepartmentPage.xaml.cs:219`). `DepartmentService.UpdateAsync` copies it at `DepartmentService.cs:180`. The service keeps that value on the journal item and commits null (create) or the previous logo (update).

`Document` is inserted only in step 5, with the final path. A missing document type (`DocumentLinkService.cs:200–202`) rolls that transaction back. The item stays `Promoted`. The active reference stays the previous file, or stays absent for a new file.

The save method runs one processor pass before it returns. When that pass reaches `Completed`, the caller reloads a final path. When the pass stops short, the method throws `InvalidOperationException` after the primary commit. The message states that the record was saved and that the new file is not active. Existing pages already show `ex.Message`. Further attempts run on the processor timer and do not block the screen. Until step 5 commits, a reload shows the previous file, or no file when there was none.

Readers, and what they show while the new reference is absent:

| Reader | File:line | While the new file is not switched |
| --- | --- | --- |
| `EmployeePhotos.PortraitPath` | `EmployeePhotos.cs:20–22` | Skips a blank address. A missing row yields no portrait. |
| `EmployeeMapper` profile paths | `EmployeeMapper.cs:417–428`, `:553–556` | Copies only rows that exist. |
| `PersonFileChildMapper.AddIfAny` | `PersonFileChildMapper.cs:46–58` | Writes the UI path onto the entity before save. The service removes a staged address before the primary commit. |
| `DashboardService.GetAsync` | `DashboardService.cs:41–44` | Portrait query sees no new row, so the photo is empty. |
| `OrgChartPage.LoadPeopleAsync` | `OrgChartPage.xaml.cs:69–72` | Same. |
| `EmployeeListPage` | `EmployeeListPage.xaml.cs:183` | Uses `EmployeePhotos`. |
| `EmployeOverview` photo | `EmployeOverview.xaml.cs:70` | Uses `EmployeePhotos`, then `ImagePicker.Load`. |
| `ProfileHeaderControl.BindPhoto` | `ProfileHeaderControl.xaml.cs:36–38` | `ImagePicker.Load` (`ImagePicker.cs:28–32`) returns null when the path is empty or the file is missing. |
| `ProfileCompletenessReader` | `ProfileCompleteness.cs:136`, `:144–145` | Photo, resume, and national-card signals stay false until the `PersonFile` row exists. |
| `OverviewFacts` | `OverviewFacts.cs:26` | Certificate count uses `CertificateFileId != null`, so it stays unchanged until step 5. |
| `EmployeOverview` interview text | `EmployeOverview.xaml.cs:117–120` | A null path is shown as no transcript and no audio. |
| `DepartmentDetailPage` | `DepartmentDetailPage.xaml.cs:74`, `:195` | Null logo loads no image and shows the existing "no logo" risk. |
| `DepartmentsPage` | `DepartmentsPage.xaml.cs:80` | Binds a null logo. |
| `DepartmentCardControl.ShowLogo` | `DepartmentCardControl.xaml.cs:63–72` | Null becomes the placeholder icon. |
| `OrgChartPage` / `OrgChartBoard` | `OrgChartPage.xaml.cs:52`, `OrgChartBoard.cs:92` | Null logo loads no image. |
| `EmployeeRowControl` | `EmployeeRowControl.xaml.cs:62` | Loads the department logo through `ImagePicker`. |
| `DocumentLinkService` missing-file branch | `DocumentLinkService.cs:36–42` | Blank and "—" are already skipped. A staged address is removed before this runs. |

## Lease and two processes

A 30-second lease with no renewal is not the design. Claim and renewal use `SYSUTCDATETIME()` in SQL.

- Claim sets `LeaseOwner`, sets `LeaseUntil` to two minutes ahead, and increments `LeaseVersion` by one. The update matches `RowVersion` and an empty or expired lease. Zero rows means another process won.
- Renewal, by the same owner and the same `LeaseVersion`, sets `LeaseUntil` two minutes ahead. It does not increment `LeaseVersion`. The processor renews every 30 seconds while it holds the group, and again before each filesystem call when less than 60 seconds remain.
- Every state-changing `UPDATE` includes `LeaseVersion`, `LeaseOwner`, and `LeaseUntil > SYSUTCDATETIME()`. Zero rows means this process has lost the group. It stops updating SQL.

The lease does not make a filesystem call safe. A process can pass a lease read and then stall. Publication and delete follow `W30-SAFE-PUBLICATION-PROTOCOL.md`. Each attempt writes `{ItemId}.{LeaseVersion}.partial` in the destination directory, flushes, hashes, and publishes with `File.Move(..., overwrite: false)`. That call does not replace an existing final file. A stale process deletes only `PendingDeletePath` or `StagedRelativePath`. It holds `sp_getapplock` and an exclusive handle, sets delete-on-close only after the live-reference check, and releases the applock only after that handle closes. The primary commit's `FinalRelativePath` stays `{owner}/{ItemId:N}{ext}` unless a reuse transaction commits a verified existing path with the active reference.

Two WPF processes, including two machines on the same database, both run the processor. Only the claim winner advances a group's SQL state. The loser leaves that group and may claim another. After the lease expires, the other process claims and gets a new `LeaseVersion`. The expired process's next update matches no row. If it still reaches the disk, it writes only its own attempt file and cannot replace a final file that already matches `ContentHash`.

## Aggregate lock

Interview files and employee hard delete share one lock. The lock identity is `(OwnerKind, OwnerId) = (Employee, employeeId)`. `InterviewService.ReplaceAsync` (`InterviewService.cs:44`) and `EmployeeService.HardDeleteAsync` (`EmployeeService.cs:503`) both insert a group with that identity. Department logo and department delete use `(Department, departmentId)`. There is no `Interview` owner kind.

The unique filtered index on `(OwnerKind, OwnerId)` where `Open = 1` rejects the second insert. That insert is in the same transaction as the business change, so the business change rolls back. The open group is unchanged. The rejected attempt's staged file stays in `_staging/` and is only reported. The user sees the save fail through the existing exception display. The message states that a file operation for this person or department is still open, that this save was not applied, and that it can be retried after the open operation finishes.

`NeedsManualAttention` leaves `Open` true. An operator cannot clear `Open` while any item is short of `Completed`.

## Controlled recovery

The only operator actions are:

| Action | From | To | Allowed when |
| --- | --- | --- | --- |
| `RetryPromotion` | `NeedsManualAttention` | `AwaitingPromotion` | The staged file exists, or the stored final path exists and its hash equals `ContentHash`. `FinalRelativePath` is unchanged. |
| `ConfirmPromoted` | `NeedsManualAttention` | `Promoted` | The stored final path exists and its hash equals `ContentHash`. |
| `RetryPhysicalDelete` | `NeedsManualAttention` | `DeletionCommitted` | No committed live reference still stores the pending path. The action does not itself delete the file. |

Each action requires a non-empty reason and inserts one `DocumentOperationAudit` row: action, actor (`AuthSession.ActorName`, `AppRoles.cs:48–55`), time, prior state, new state, and `LeaseVersion`. When the item leaves `NeedsManualAttention`, that same transaction sets `DocumentOperationAlert.ResolvedAt`. The alert row remains. Crossing into `NeedsManualAttention` also writes an audit row and an alert row, with the processor id as the actor.

Closing a group, forcing `Completed`, releasing the lock, deleting journal rows, and changing `FinalRelativePath` are not actions. Anything beyond the three actions is **PENDING ARCHITECT APPROVAL**.

## Version and the feature flag

`DocumentStorageControl` has `SchemaVersion` and `FeatureEnabled`. This design is schema version 1. The first migration inserts version 1 with `FeatureEnabled = 0`.

Startup reads the row before any file save or journal processing.

- `SchemaVersion` above the build's supported version: file create, replace, interview replace, and hard delete are refused. The legacy promote-and-delete path does not run. Journal rows are not processed. An administrator alert is raised.
- Before the W31 rename, flag off is the only legal setting. The probe in `W31-COMPATIBILITY-AND-CUTOVER.md` refuses to turn the flag on while table `Document` still has its current name. An old exe can still run today's file flow in that window.
- After the rename, flag off and no open group: the supported build publishes with the W30 protocol. It does not call pre-commit `TryDelete`.
- Flag off while any group is `Open`: the processor drains that group with W30 publication. A new file-changing save rolls back.
- Flag on, and only after the probe passes: new saves use the journal.

Turning the flag off does not restore the old table names and does not make a pre-journal exe safe. Completed groups stay. The forward fix for an open group is a build at schema version 1. The cutover itself is the operator script that renames `Document`, `InterviewRecord`, and `Department.LogoPath`. Startup does not run it (`App.xaml.cs:30–37`).

## Replacement sequence

1. **Stage.** `Stage` (`FileStorageService.cs:81–84`, `:220–223`). `CopyInto` throws at `:208–218` when the source is missing, the extension is refused, or the size is outside the limit. No journal row exists.
2. **Primary SQL transaction.** Business changes, one group, and one item per file. Each promote item is `AwaitingPromotion` and `FinalRelativePath` is already `{owner}/{ItemId:N}{ext}`. The committed active reference is the previous file, or is absent for a new file. `LinkAsync` (`DocumentLinkService.cs:122–127`) does not switch that reference and does not delete the staged file here. The callers are `SyncEmployeeAsync` (`:45`) from `EmployeeService.CreateAsync` (`EmployeeService.cs:237`) and `UpdateAsync` (`:384`), and `SyncDepartmentLogoAsync` (`DocumentLinkService.cs:72`) from `DepartmentService.CreateAsync` (`DepartmentService.cs:131`) and `UpdateAsync` (`:231`).
3. **Commit.**
4. **Promote.** Write an attempt file in the destination directory, flush and hash it, then `File.Move` it onto the stored `FinalRelativePath` with `overwrite: false`. The previous file is not deleted here. A final file that already matches `ContentHash` is left in place.
5. **Second SQL transaction.** This is not the primary commit. Begin it, take the exclusive canonical applock, and hash the file at the path about to be stored. The hash must equal `ContentHash` before the column write. The columns are `PersonFile.FileAddress`, `Document.StoredRelativePath`, `Department.LogoPath` (after cutover, `LogoStoredPath`), `InterviewRecord.TranscriptPath`, and `InterviewRecord.AudioPath`. For a hash match on an existing owner document (`DocumentLinkService.cs:122–127`), this transaction points the column at that path, sets `FinalRelativePath` to it, and does not insert a second `Document`. Otherwise it stores the item path after publication and `RequireTypeIdAsync` (`:193–204`) runs before the insert. A missing file or a different hash rolls back only this transaction. The journal item from step 2 remains. The previous reference stays. Bytes are not written back onto a deleted path. When the staged bytes still match, the in-process processor publishes the item path from step 2 without a new save click. When they do not, or the candidate hash differs, the item becomes `NeedsManualAttention`.
6. **Commit.** That releases the transaction applock. A successful same-hash reuse commit moves `AwaitingPromotion` to `ReferenceSwitched` in this transaction and does not write `Promoted`. An ordinary publication still goes `AwaitingPromotion` to `Promoted` to `ReferenceSwitched`. A failed reuse check does not commit `ReferenceSwitched`.
7. **Delete the old file** only if no committed `Document.StoredRelativePath`, `PersonFile.FileAddress`, `Department.LogoPath`, `InterviewRecord.TranscriptPath`, or `InterviewRecord.AudioPath` still stores it. The delete holds the session applock and the exclusive handle until the handle closes. A non-canonical legacy path is not deleted by this step.
8. **Mark** the item `Completed`. When every item is `Completed`, `Open` becomes false.

## Removal and hard delete

Employee hard delete calls `RemoveEmployeeAsync` at `EmployeeService.cs:555` and `SaveChangesAsync` at `:589`, with no transaction today. The new code opens one transaction around the journal insert, the existing removals, and that save. Department delete does the same around `DepartmentService.cs:292–294`. The group owner is `Employee` or `Department`, so an open interview operation blocks the employee hard delete and the hard delete blocks a new interview save.

Before save, the transaction copies `Document` paths (`DocumentLinkService.cs:169–175`), `PersonFile.FileAddress` (`EmployeeService.cs:570`), interview paths (read here, because `PersonnelDbContext.cs:748` cascades them), and `Department.LogoPath` (`Department.cs:16`). Each path is a `PhysicalDelete` item in `DeletionCommitted`. `TryDelete` runs after commit.

The journal has no foreign key to `Employee`, `Department`, `InterviewRecord`, or `Document`. `Document` already uses `OnDelete(DeleteBehavior.NoAction)` (`PersonnelDbContext.cs:615–616`). A cascade or `SET NULL` from the owner would remove or blank the only copy of the paths.

## Operations

| Operation | Current code | New sequence |
| --- | --- | --- |
| Employee create with files | `CreateAsync` syncs at `EmployeeService.cs:237` before the transaction at `:241`. `LinkAsync` promotes at `DocumentLinkService.cs:130` | Journal and `FinalRelativePath` inside `:241–246`. The new `PersonFile` is inserted in step 5. Promote after `:246`. |
| Employee replace file | `UpdateAsync` syncs at `:384` before `:388`. `RetireMissing` deletes at `DocumentLinkService.cs:163` | Old `FileAddress` stays until step 5. |
| Employee file absent | `SyncEmployeeAsync` keeps a missing path live (`:39–42`) | The previous file stays. The item goes to `NeedsManualAttention` when the staged bytes and the final bytes are both missing. |
| Same hash, same owner | `LinkAsync` `:122–127`, before the caller's save today | Reuse stays when the existing file still matches under the lock. The staged file is deleted only after that commit, and only if unreferenced. A miss does not roll back the journal item. The processor publishes `{owner}/{ItemId:N}{ext}` when the staged bytes still match. A second live `Document` is not inserted. |
| Soft delete / restore | `SoftDeleteAsync` `:498`, `RestoreAsync` `:600` | Employee flag only. No journal. |
| Department logo create | `DepartmentService.cs:130–132` | Primary commit leaves `LogoPath` null. Step 5 sets it. |
| Department logo replace | `:180`, `:231–232` | Primary commit keeps the previous `LogoPath`. |
| Department delete | `DepartmentDetailPage.xaml.cs:232`, `DepartmentService.cs:292–294` | Journal and row removal, commit, then the logo file. |
| Interview replace | `InterviewService.cs:47–48`, `:60–65`, `:68–73` | Lock owner is the employee. Replaced paths keep their previous values until step 5. New paths stay null until step 5. A removed interview with no new file is a `PhysicalDelete` in the primary commit. |

## Same-hash reuse and the path index

Reuse is per owner, which is what `LinkAsync` does with the documents loaded for that employee or department (`DocumentLinkService.cs:118–127`). It does not merge two owners, and it does not merge two `PersonFile` identities into one row. The filtered unique index is one live `Document` per `StoredRelativePath`. Reuse returns that row instead of inserting a second one, so the index and the reuse agree. Two live documents may still share a SHA-256 when their paths differ. No unique `(EmployeeId, Sha256)` is added.

## Alerts

The transaction that sets `NeedsManualAttention` inserts `DocumentOperationAlert`. Startup lists unresolved alerts and does not delete files. `UsersBtn` is visible only for an administrator (`MainWindow.xaml.cs:32`). `UsersPage` (`MainWindow.xaml.cs:206`, load at `UsersPage.xaml.cs:25`) lists unresolved alerts when it loads. A toast is not the record. Completed groups, audit rows, and resolved alerts are not purged in the first release.

## Caller mapping

| Caller | File:line | Today | New design |
| --- | --- | --- | --- |
| `EmployeeService.CreateAsync` | `EmployeeService.cs:237` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:241–246`. Promote after `:246`. |
| `EmployeeService.UpdateAsync` | `EmployeeService.cs:384` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:388–392`. Promote after `:392`. |
| `EmployeeService.HardDeleteAsync` | `EmployeeService.cs:555`, save `:589` | `RemoveRows` deletes files before save | Journal plus row removal in one transaction. `TryDelete` after `:589`. |
| `DepartmentService.CreateAsync` | `DepartmentService.cs:131` | Save, sync, save (`:130–132`) | Primary save includes the journal and a null `LogoPath`. Second commit sets the logo. |
| `DepartmentService.UpdateAsync` | `DepartmentService.cs:231` | Sync then save (`:232`) | Primary commit keeps the old logo. Then promote and switch. |
| `DepartmentService.DeleteAsync` | `DepartmentService.cs:292` | Remove files, then save (`:294`) | Journal and row removal, commit, then files. |

| Method | File:line | New design |
| --- | --- | --- |
| `SyncEmployeeAsync` | `DocumentLinkService.cs:27` | Records the journal. Does not promote or delete. |
| `SyncDepartmentLogoAsync` | `:63` | Same split. |
| `LinkAsync` | `:130`, `:147` | Step 4 copies to the stored path. Step 5 adds the `Document` when no live row has that path. |
| Duplicate-hash branch | `:122–127` | Staged-file delete waits until after commit and the unreferenced check. |
| `RetireMissing` | `:163` | Records pending deletion. |
| `RemoveEmployeeAsync` / `RemoveDepartmentAsync` | `:91`, `:97` | Copy paths, then remove rows. |
| `RemoveRows` | `:175`, `:177` | `RemoveRange` in the removal transaction. `TryDelete` after commit. |

| Caller | File:line | New design |
| --- | --- | --- |
| `ImagePicker.Choose` | `ImagePicker.cs:60` | `Stage` only. |
| `ImagePicker.Load` | `ImagePicker.cs:30` | Read-only. |
| `InterviewInfo` pickers | `InterviewInfo.xaml.cs:51`, `:58` | `Stage` only, until interview save. |
| `EmployeOverview` audio | `EmployeOverview.xaml.cs:130` | `FullPath` read. |
| `InterviewService.Promote` | `InterviewService.cs:71`, `:73` | Runs after the interview transaction commits, to the stored path. |
| `DeleteUnreferenced` | `FileStorageService.cs:161`, test `FileStorageTests.cs:49` | Not called on startup. |

Test helpers that call `Stage`, `Promote`, `FullPath`, `ComputeHash`, `MatchingPath`, or `DeleteUnreferenced` stay on today's methods and do not insert a journal row: `EmployeeDeleteTests.cs:171`, `EmployeeDepartmentFlowTests.cs:169`, `EmployeeFileFlowTests.cs:70`, `:87`, `:110`, `FileStorageTests.cs:17`, `:22`, `:23`, `:32`, `:33`, `:40`, `:42`, `:45`, `:46`, `:49`, `:53`, `:59`, `InterviewTests.cs:75`, `:76`, `:91`, `PhotoSelfAssessmentUpdateTests.cs:148`, `:166`.

## Invariants

- `FinalRelativePath` for a promote item is committed before any attempt file is written. It changes only when a reuse transaction commits that same verified path into the active reference. Publication of the item path is a no-overwrite rename of a hash-verified attempt file (`W30-SAFE-PUBLICATION-PROTOCOL.md`).
- After the W31 rename, a pre-journal binary fails its existing `Document`, `InterviewRecord`, or `LogoPath` SQL before `Promote` or `TryDelete` (`W31-COMPATIBILITY-AND-CUTOVER.md`).
- A committed active column does not contain a `_staging/` path.
- A committed path is not passed to `File.Delete` until a later committed row no longer stores it and, for a replacement, the new final file exists and its hash matches.
- The previous valid file remains readable until step 5 has committed.
- The processor checks `LeaseVersion` before every state change and every destructive filesystem call.
- Interview file work and employee hard delete cannot both commit while the other group is open.
- The journal is not removed by deleting the employee, department, or interview.
- Startup reconciliation does not delete unreferenced or `_staging/` files.
- An older journal-aware build does not run the legacy file workflow while an open group exists or while `SchemaVersion` is newer than that build.
- Employee save and self-assessment remain one SQL transaction. The journal insert joins it.
- At most one live `Document` row stores a given `StoredRelativePath`.

## Preserved behavior

- Self-assessment stays inside the employee transaction (`EmployeeService.cs:245`, `:391`, `AssessmentService.cs:265`).
- Soft delete and restore do not touch files or `Document` rows.
- `Document.IsDeleted` (`Document.cs:27`) remains the history flag until hard delete removes the row (`DocumentLinkService.cs:175`).
- Existing files stay at their current relative paths until a later save replaces them.
- Interview files stay under `employees/{id}/interviews` and stay on `InterviewRecord`.
- Same-owner, same-hash reuse stays as `DocumentLinkService.cs:122–127` implements it.
