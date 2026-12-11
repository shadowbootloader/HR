# Final recovery architecture

Baseline: `b1f83b36cd8ac456728066505955cfd3c11d612d`. Option C is the selected architecture. Options A and B are closed.

Stage the new bytes without touching the committed file. The primary SQL transaction writes the business change and a durable journal row together. Commit. Promote the staged file. A second SQL transaction switches the active reference and records the old path as pending deletion. Commit. Delete the old file only after no committed row stores that path. Mark the journal complete.

SQL Server and the filesystem are not one transaction. This design does not use a distributed transaction. A crash between any two steps is recovered from the journal, not from a claim that the move and the commit happened together.

## Components

| Component | Role |
| --- | --- |
| `FileStorageService` | `Stage` (`FileStorageService.cs:81–84`) copies into `_staging/{guid}` via `CopyInto` (`:220–223`). `Promote` (`:88–117`) moves or copies to `{owner}/{guid}{ext}` (`:107`). `TryDelete` (`:138–158`) deletes a file and its `.meta.json` only when the path is under the store root. `FullPath` (`:120`) is read-only. |
| `DocumentLinkService` | Today promotes and deletes before the caller commits. `SyncEmployeeAsync` (`:27`), `SyncDepartmentLogoAsync` (`:63`), `LinkAsync` (`:103`), `RetireMissing` (`:163`), `RemoveRows` (`:167`). The new design splits those side effects around the journal. |
| `DocumentOperationGroup` | One save or delete for one owner. Holds the idempotency key, the lease, and the per-owner lock. No foreign key to `Employee` or `Department`. |
| `DocumentOperationItem` | One file inside that save. Holds the state machine, the staged path, the final path, the pending-delete path, and the content hash. |
| In-process processor | After the primary commit returns, and again at WPF startup, claims a due group and advances its items. |
| Startup report | Lists store paths and committed paths that do not match. Does not delete and does not change journal state. |

`EmployeeService.CreateAsync` and `UpdateAsync` keep one context and one primary transaction for the employee row and self-assessment (`EmployeeService.cs:241–246` and `:388–392`). `AssessmentService.SaveAttemptAsync` still joins that transaction when `CurrentTransaction` is set (`AssessmentService.cs:265–271`). The journal rows are inserted inside that same transaction, before `CommitAsync`. Promotion stays outside it.

`Employee` and `Department` have no concurrency token today. This design does not add one. Two saves of the same owner are serialized by the journal lock below, not by a new column on the business row.

## Concurrency

WPF is one process. Overlap still happens between a save and the startup processor, and between two saves started before either commits.

- A group is claimed with `UPDATE ... WHERE RowVersion = @version AND (LeaseUntil IS NULL OR LeaseUntil < SYSUTCDATETIME())`. The update sets `LeaseOwner` and `LeaseUntil` (30 seconds). A lost race changes zero rows. The loser leaves the group alone.
- The unique filtered index on `(OwnerKind, OwnerId)` where the group is not `Completed` allows one open group per owner. A second save's primary transaction inserts the group in the same transaction as the business change. The index violation rolls that transaction back. The first group's files are unchanged. The second save's staged file stays in `_staging/` and is only reported, not deleted.
- Items inside one group are processed one at a time, oldest `ItemId` first. The next item starts only after the current item is `Completed` or `NeedsManualAttention`.
- Groups are claimed oldest `CreatedAt` first.
- `NeedsManualAttention` keeps the owner lock. Whether an operator may abandon that group and unlock the owner without deleting a file is **PENDING ARCHITECT APPROVAL**.

## Idempotency

The UI generates one `IdempotencyKey` per save click and passes it into create, update, department save, interview replace, or delete. A repeated call with the same key returns the existing group and does not insert another. A new click while that group is open fails on the owner index, as above.

| Kind | Re-entry |
| --- | --- |
| Replace or new file | If `FinalRelativePath` is already on disk and its SHA-256 equals `ContentHash`, the item moves to `Promoted` and does not move again. If the file exists and the hash differs, the item goes to `NeedsManualAttention` and the old file is not deleted. The reference-switch update is conditional: it writes the final path when the column still holds the previous path, and it is a no-op when the column already holds the final path. |
| Same-hash reuse | Today's `LinkAsync` (`DocumentLinkService.cs:122–127`) returns the existing live `Document` and deletes the new staged file. This design keeps that reuse. The primary transaction points `FileAddress` or `LogoPath` at the existing relative path and records the staged path as a delete item. The staged file is deleted only after that commit, and only when no committed row stores it. The schema does not add a unique `(EmployeeId, Sha256)`. Whether reuse should stop, so two uploads of the same bytes remain two files, is **PENDING ARCHITECT APPROVAL**. |
| Physical delete | `TryDelete` on a path that is already absent returns without error (`FileStorageService.cs:145–158`; `:141` is only the outside-root case). A second run of a `DeletionCommitted` item marks it `Completed` when the file and its `.meta.json` are already gone. |
| Hard delete of an owner that is already gone | The group key is `delete:{OwnerKind}:{OwnerId}`. A retry finds the group and continues file deletion. It does not try to delete the business row again. |

## Replacement sequence

The previous file stays in place until the new file is at its final path and a committed row names that final path.

1. **Stage.** `Stage` copies the user's file (`FileStorageService.cs:81–84`, `:220–223`). The committed `PersonFile.FileAddress`, `Department.LogoPath`, or interview path is not modified. `CopyInto` throws at `:208–218` when the source is missing, the extension is refused, or the size is outside the limit. No journal row exists in that case.
2. **Primary SQL transaction.** Business changes commit together with one group and one item per file, each item in `AwaitingPromotion`. The active reference still names the previous file. A brand-new file has no previous path. Its column may store the staged relative path, because that file is already on disk. For an update, if the caller already overwrote `LogoPath` (`DepartmentService.cs:180`) or `FileAddress` with the staged path, the service writes the previous database value back for this commit and keeps the staged path only on the item.
3. **Commit.**
4. **Promote.** `Promote` (`FileStorageService.cs:88–117`). The old file is not deleted here.
5. **Second SQL transaction.** Update the active reference and the `Document` row to `FinalRelativePath`. Set the item's previous path as pending deletion. State becomes `ReferenceSwitched`. `RequireTypeIdAsync` (`DocumentLinkService.cs:193–204`) runs in this transaction, before the insert. Today it runs after `Promote` (`:130–131`). If the document type title is missing, this transaction rolls back, the item stays `Promoted`, and the old reference stays. The final file remains on disk for the retry.
6. **Commit.**
7. **Delete the old file** only if a query shows no committed `Document.StoredRelativePath`, `PersonFile.FileAddress`, `Department.LogoPath`, `InterviewRecord.TranscriptPath`, or `InterviewRecord.AudioPath` still stores it. The item is set to `DeletionCommitted` in that check's transaction, then `TryDelete` runs.
8. **Mark** the item `Completed` in its own short transaction. When every item is `Completed`, `DocumentOperationGroup.Open` is set to false and the owner lock opens.

## Removal and hard delete

Intent is recorded in the same SQL transaction that removes the business references. Physical delete happens after that commit.

Employee hard delete calls `RemoveEmployeeAsync` at `EmployeeService.cs:555` and `SaveChangesAsync` at `:589`. There is no `BeginTransactionAsync` today. The new code opens one transaction around the journal insert, the existing removals, and that `SaveChangesAsync`. Department delete does the same around `DepartmentService.cs:292–294`.

Before `SaveChangesAsync`, the transaction copies every path it is about to drop:

- `Document.StoredRelativePath` for that owner (`RemoveRows` at `DocumentLinkService.cs:169–175`)
- `PersonFile.FileAddress` (`EmployeeService.cs:570` removes the rows)
- `InterviewRecord.TranscriptPath` and `AudioPath`. Those rows cascade with the employee (`PersonnelDbContext.cs:748`). `HardDeleteAsync` does not load them today, so the new code reads them in this transaction before the employee row is removed. After commit the interview rows are gone and the journal still has the paths.
- `Department.LogoPath` (`Department.cs:16`) on department delete, including when no `Document` row exists

Each path is a `PhysicalDelete` item in `DeletionCommitted`. The group uses the same no-foreign-key owner columns. After commit, `TryDelete` each path. Mark `Completed` only when the file is absent. Retry while the item exists.

The journal must not disappear when the employee or department row disappears. `Document` already uses `OnDelete(DeleteBehavior.NoAction)` (`PersonnelDbContext.cs:615–616`). A foreign key from the journal to `Employee` or `Department` with cascade, or with `SET NULL` if that were the only copy of the id, would drop or blank the only record of which files to remove. The journal therefore has **no foreign key** to `Employee`, `Department`, `InterviewRecord`, or `Document`. `OwnerKind` and `OwnerId` are ordinary columns. That is the justification.

## Operations

| Operation | Current code | New sequence |
| --- | --- | --- |
| Employee create with files | `CreateAsync` calls `SyncEmployeeAsync` at `EmployeeService.cs:237`, which promotes inside `LinkAsync` (`DocumentLinkService.cs:130`) before the transaction at `:241` | Stage is already done in the UI. Primary transaction inserts the employee, self-assessment, and journal. No `Promote` or `TryDelete` before commit. Then steps 4–8. |
| Employee replace file | `UpdateAsync` syncs at `:384` before `:388`. `RetireMissing` can delete at `DocumentLinkService.cs:163` | Eight steps. Old `FileAddress` stays the committed value until step 5. |
| Employee file absent | `SyncEmployeeAsync` keeps a missing path live (`:39–42`) and can still retire a different old path | Do not retire the previous file when the staged file is missing. The item goes to `NeedsManualAttention`. |
| Same hash, same owner | `LinkAsync` `:122–127` deletes the new staged file and returns the existing document | Reuse is kept. Staged-file delete moves to after the commit that stores the existing path. |
| Soft delete / restore | `SoftDeleteAsync` `:498` and `RestoreAsync` `:600` change only `Employee.IsDeleted` | No file operation and no journal. `Document.IsDeleted` (`Document.cs:27`) is unchanged. |
| Department logo create | `CreateAsync` saves at `DepartmentService.cs:130`, syncs at `:131`, saves at `:132`. No explicit transaction | One primary transaction for the department row and the journal. The first committed `LogoPath` may be the staged path. Promote, then the second transaction switches `LogoPath` and `Document`. |
| Department logo replace | `UpdateAsync` assigns `LogoPath` at `:180`, syncs at `:231`, saves at `:232` | Primary commit keeps the previous `LogoPath`. The value assigned at `:180` is stored on the journal as the staged path, not committed as the live logo, until step 5. |
| Department delete | `DepartmentDetailPage.xaml.cs:232` calls `DeleteAsync` `:292–294` | Journal plus row removal, commit, then files. |
| Interview replace | `ReplaceAsync` removes every current row (`InterviewService.cs:47–48`), promotes inside the save (`:60–61`, `:68–73`), then `SaveChangesAsync` at `:65`. It does not delete the previous files | A replaced path follows the eight steps: the primary transaction updates interviewer, date, and notes but leaves `TranscriptPath` / `AudioPath` on the previous value, and writes the journal. Promote into `employees/{id}/interviews` (`:73`) after commit. Step 5 writes the final path. An interview the user removed, with no new file, follows removal: the row delete and a `PhysicalDelete` item commit together, and the file is deleted after commit. A brand-new interview may store the staged path on insert, then switch it at step 5. |

## Failure at each step

No step deletes the previous file unless step 7's unreferenced check has passed.

| Failure | Journal | Files and references |
| --- | --- | --- |
| `Stage` / `CopyInto` throws (`:208–218`), including a full disk on the copy | No row | Source file unchanged. No new staged file if the copy did not finish. |
| Primary commit fails | No committed group. Employee and self-assessment roll back together | Staged file remains. Previous file untouched. |
| Promote throws: disk full, access denied, or `File.Move` at `:112` | Stays `AwaitingPromotion`. `AttemptCount` increases | Previous file remains. Staged file remains if the move did not finish. |
| Staged file missing, final file missing | `NeedsManualAttention` after the attempt budget | Previous file not deleted. |
| Staged file missing, final file present, hash matches | Treat as `Promoted` | Continue at step 5. |
| Final path exists, hash differs | `NeedsManualAttention` | Previous file not deleted. |
| Step 5 throws, including a missing document type (`DocumentLinkService.cs:200–202`) or a SQL error | Stays `Promoted` | Final file present. Active reference still the old path, or the staged path for a new file. |
| Crash after step 5 commits, before `TryDelete` | `ReferenceSwitched` | Both files exist. Restart deletes the old path only after the unreferenced check. |
| Final file missing after the switch | `NeedsManualAttention` | Old file is not deleted. The reference is not pointed at a path that is not on disk by writing a new file. |
| `TryDelete` throws (access denied, file in use) | Stays `DeletionCommitted` or `ReferenceSwitched` | Retry. Paths already absent stay absent. |
| Mark-complete commit fails | Previous state | Files already match that state. The next claim retries the update. |
| Hard-delete commit fails before `EmployeeService.cs:589` | No group | Files are not deleted, because delete is after commit. |

Retry: `AttemptCount` increases, the next claim waits, delay doubles from 1 second up to 5 minutes, and the item stops at 8 attempts. The item then becomes `NeedsManualAttention`. Those numbers are the specified defaults. The processor does not run while the WPF process is closed. Startup is the first claim after a crash.

Startup reconciliation is report-only. It lists `_staging/` files with no journal row, owner-folder files with no committed reference, and committed paths with no file. It does not call `DeleteUnreferenced` (`FileStorageService.cs:161`). It does not delete unreferenced files or staging files.

## Caller mapping

Production `DocumentLinkService` call sites:

| Caller | File:line | Today | New design |
| --- | --- | --- | --- |
| `EmployeeService.CreateAsync` | `EmployeeService.cs:237` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:241–246`. Promote after `:246`. |
| `EmployeeService.UpdateAsync` | `EmployeeService.cs:384` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:388–392`. Promote after `:392`. |
| `EmployeeService.HardDeleteAsync` | `EmployeeService.cs:555`, save `:589` | `RemoveRows` deletes files before save | Journal plus row removal in one transaction. `TryDelete` after `:589`. |
| `DepartmentService.CreateAsync` | `DepartmentService.cs:131` | Save, sync, save (`:130–132`) | Primary save includes the journal. Promote between the two commits. Second commit switches `LogoPath`. |
| `DepartmentService.UpdateAsync` | `DepartmentService.cs:231` | Sync then save (`:232`) | Primary commit keeps the old logo path plus the journal. Then promote and switch. |
| `DepartmentService.DeleteAsync` | `DepartmentService.cs:292` | Remove files, then save (`:294`) | Journal and row removal, commit, then files. |

`DocumentLinkService` methods, all reached from the six call sites above:

| Method | File:line | Today | New design |
| --- | --- | --- | --- |
| `SyncEmployeeAsync` | `:27` | Promote and maybe delete | Records the journal in the caller transaction. Does not promote or delete. |
| `SyncDepartmentLogoAsync` | `:63` | Same for `departments/{id}` | Same split. |
| `LinkAsync` | `:130`, `:147` | `Promote`, then `RequireTypeIdAsync`, then `Add` | `Promote` only in step 4. `Add` or update only in step 5. Does not `Add` when a live row already has that relative path. |
| Duplicate-hash branch | `:122–127` | `TryDelete` the staged file immediately | Delete that staged file only after commit, and only if unreferenced. |
| `RetireMissing` | `:163` | `TryDelete` immediately | Records pending deletion. Deletes only after step 5 commits and the path is unreferenced. |
| `RemoveEmployeeAsync` / `RemoveDepartmentAsync` | `:91`, `:97` | Call `RemoveRows` | Copy paths into the journal, then remove rows. |
| `RemoveRows` | `:175`, `:177` | `RemoveRange`, then `TryDelete` | `RemoveRange` in the removal transaction. `TryDelete` after commit. |

`FileStorageService` call sites:

| Caller | File:line | Today | New design |
| --- | --- | --- | --- |
| `ImagePicker.Choose` | `ImagePicker.cs:60` | `Stage` only | Unchanged. No journal yet. |
| `ImagePicker.Load` | `ImagePicker.cs:30` | `FullPath` read | Unchanged. |
| `InterviewInfo` pickers | `InterviewInfo.xaml.cs:51`, `:58` | `Stage` only | Unchanged until interview save. |
| `EmployeOverview` audio | `EmployeOverview.xaml.cs:130` | `FullPath` read | Unchanged. |
| `InterviewService.Promote` | `InterviewService.cs:71`, `:73` | `FullPath`, then `Promote`, before `SaveChangesAsync` (`:65`) | `Promote` after the interview transaction commits. |
| `FileStorageService.DeleteUnreferenced` | `FileStorageService.cs:161`, test `FileStorageTests.cs:49` | Test only | Not called on startup. |

These pages read `LogoPath` or a photo through `ImagePicker.Load`. They do not call `FileStorageService` and they do not delete files: `DepartmentDetailPage.xaml.cs:74`, `DepartmentsPage.xaml.cs:80`, `OrgChartPage.xaml.cs:52`, `DepartmentCardControl.xaml.cs:63`, `EmployeeRowControl.xaml.cs:62`, `OrgChartBoard.cs:92`. They stay read-only. `DepartmentDetailPage.xaml.cs:232` only calls `DeleteAsync`.

Test helpers that call `Stage`, `Promote`, `FullPath`, `ComputeHash`, `MatchingPath`, or `DeleteUnreferenced` stay on the current `FileStorageService` methods. They do not insert a journal row. The call sites are `EmployeeDeleteTests.cs:171`, `EmployeeDepartmentFlowTests.cs:169`, `EmployeeFileFlowTests.cs:70`, `:87`, `:110`, `FileStorageTests.cs:17`, `:22`, `:23`, `:32`, `:33`, `:40`, `:42`, `:45`, `:46`, `:49`, `:53`, `:59`, `InterviewTests.cs:75`, `:76`, `:91`, `PhotoSelfAssessmentUpdateTests.cs:148`, `:166`. Other tests only set `FileStorageService.EnvironmentVariable` and do not call those methods. They stay unchanged.

## Invariants

- A committed path is not passed to `File.Delete` until a later committed row no longer stores it and, for a replacement, the new final file exists.
- The previous valid file remains readable until step 5 has committed.
- Recovery does not point a committed row at a final path that is not on disk. If the new file is missing and the old file is still present, the reference stays on the old file.
- The journal row is not removed by deleting the employee, department, or interview.
- Startup reconciliation does not delete unreferenced or `_staging/` files.
- Employee save and self-assessment remain one SQL transaction. The journal insert joins that transaction. Promotion does not.
- At most one live `Document` row stores a given `StoredRelativePath`. The filtered unique index is described in the schema. Two live documents may share one SHA-256.

## Preserved behavior

- Self-assessment stays inside the employee transaction (`EmployeeService.cs:245` and `:391`, `AssessmentService.cs:265`).
- Soft delete and restore do not touch files or `Document` rows.
- `Document.IsDeleted` remains the history flag for a retired document (`Document.cs:27`) until a hard delete removes the row, which is today's hard-delete end state (`DocumentLinkService.cs:175`).
- Existing files stay at their current relative paths. A later promotion still uses a new GUID name (`FileStorageService.cs:107`).
- Interview files stay under `employees/{id}/interviews` and stay on `InterviewRecord`, not on `Document`.
