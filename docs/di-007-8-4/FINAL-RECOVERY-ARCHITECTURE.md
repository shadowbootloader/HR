# Final recovery architecture

Baseline code: `b1f83b36cd8ac456728066505955cfd3c11d612d`. Option C is the selected architecture: stage, durable journal in the primary SQL transaction, commit, promote, second SQL transaction to switch the reference, commit, delete the old file only after no committed row names it, then mark the operation complete. Options A and B are closed.

The filesystem does not join a SQL Server transaction. No step below is a cross-resource atomic commit. No distributed transaction is used.

## Components

| Component | Role |
| --- | --- |
| `FileStorageService` | `Stage` (`FileStorageService.cs:81–84`, `:220`) copies into `_staging/{guid}`. `Promote` (`:88–117`) moves or copies to the owner folder. `TryDelete` (`:138–158`) deletes a file and its `.meta.json`. |
| `DocumentLinkService` | Today promotes and deletes inside `SyncEmployeeAsync` (`DocumentLinkService.cs:27–60`), `SyncDepartmentLogoAsync` (`:63–86`), `RemoveEmployeeAsync` (`:91–94`), and `RemoveDepartmentAsync` (`:97–100`) before the caller commits. The new design splits those side effects around the journal. |
| `DocumentOperation` | New journal table. Inserted in the same SQL transaction as the business save. Not deleted by employee or department cascade. |
| In-process processor | After the primary commit, and again at WPF startup, claims due journal rows and runs promote, reference switch, and deferred delete. |
| Startup report | Read-only comparison of store vs referenced paths. Does not delete. |

`EmployeeService` create and update keep one context and one primary transaction for the employee row and self-assessment (`EmployeeService.cs:237–246` and `:384–392`). `AssessmentService.SaveAttemptAsync` still joins that transaction when `CurrentTransaction` is set (`AssessmentService.cs:265–271`). The journal insert is added inside that same transaction, before `CommitAsync`. File promotion stays outside it.

## Replacement sequence

The previous file stays in place until the new file is at its final path and a committed row names that final path.

1. **Stage.** `Stage` copies the user's file to `_staging/{guid}{ext}` (`FileStorageService.cs:220–223`). The committed `PersonFile.FileAddress`, `Department.LogoPath`, or interview path is not modified. If `Stage` throws (`:208–218`), there is no journal row.
2. **Primary SQL transaction.** Business changes commit together with one `DocumentOperation` in state `AwaitingPromotion`. For employee create/update this is the existing transaction that also saves self-assessment (`EmployeeService.cs:241–246` or `:388–392`). The active file reference still names the previous file. A brand-new file has no previous path. Its `PersonFile` row may be inserted with `FileAddress` still equal to the staged relative path, which exists on disk. The journal stores staged path, owner ids, content hash, and idempotency key.
3. **Commit** that transaction.
4. **Promote.** The processor calls `Promote` (`FileStorageService.cs:88–117`) to `{owner}/{newGuid}{ext}`. If that relative path already exists and its SHA-256 equals the journal hash, promotion is treated as already done. The old file is not deleted here.
5. **Second SQL transaction.** Update the active reference (`PersonFile.FileAddress`, `Department.LogoPath`, or `InterviewRecord.TranscriptPath` / `AudioPath`) and the `Document` row to the final path. Set the journal's previous path as pending deletion. State becomes `ReferenceSwitched`.
6. **Commit** that transaction.
7. **Delete the old file** only if a query shows no committed `Document`, `PersonFile`, `LogoPath`, or interview path still stores it. `TryDelete` (`FileStorageService.cs:138–158`) runs only then.
8. **Mark** the journal `Completed` in its own short SQL transaction.

## Removal and hard delete

Intent is recorded in the same SQL transaction that removes the business references. Physical delete happens after that commit.

Employee hard delete today calls `RemoveEmployeeAsync` at `EmployeeService.cs:555` and `SaveChangesAsync` at `:589`. Department delete calls `RemoveDepartmentAsync` at `DepartmentService.cs:292` and `SaveChangesAsync` at `:294`. `RemoveRows` deletes files at `DocumentLinkService.cs:177` before either save.

New order: in that same transaction, copy each path into a `DocumentOperation` of kind `PhysicalDelete` in state `DeletionCommitted`, with owner ids stored on the journal row itself, then remove the business rows as today, then commit. After commit, delete files. Retry deletion while the journal row exists. Mark `Completed` only after `TryDelete` has removed the file or the file is already absent.

The journal must not disappear when the employee or department row disappears. `Document` uses `OnDelete(DeleteBehavior.NoAction)` (`PersonnelDbContext.cs:615–616`), but interview rows cascade (`:748`). A foreign key from the journal to `Employee` or `Department` with cascade would delete the only record of which files to remove. The journal therefore has **no foreign key** to `Employee` or `Department`. `OwnerKind` plus `OwnerId` are ordinary columns. That is the justification: the post-commit processor must still see the paths after the owner row is gone.

## Other operations

| Operation | Current code | New sequence |
| --- | --- | --- |
| Employee create with files | `CreateAsync` syncs files at `:237` before the transaction at `:241` | Stage already done in the UI. Primary transaction inserts the employee, self-assessment, and journal. No `Promote` or `TryDelete` before commit. Then steps 4–8. |
| Employee replace file | `UpdateAsync` syncs at `:384` before `:388`. `RetireMissing` can delete at `DocumentLinkService.cs:163` | Same eight steps. Old `FileAddress` stays committed until step 5. |
| Employee file absent | `SyncEmployeeAsync` keeps a missing path live (`DocumentLinkService.cs:39–42`) and can still retire a different old path | Do not retire the previous file when the staged file is missing. Journal goes to `NeedsManualAttention` if promotion cannot find the staged bytes. |
| Soft delete / restore | `SoftDeleteAsync` `:498` and `RestoreAsync` `:600` change only `Employee.IsDeleted` | No file operation and no journal. `Document.IsDeleted` (`Document.cs:27`) is unchanged. |
| Department logo create | `DepartmentService.CreateAsync` saves at `:130`, syncs at `:131`, saves at `:132` | Primary transaction: department row plus journal, logo path not switched yet. Then promote, then second transaction switches `LogoPath` and `Document`, then deferred delete of the previous logo if any. |
| Department logo replace | `UpdateAsync` `:180` assigns `LogoPath`, syncs at `:231`, saves at `:232` | Same eight steps. |
| Department delete | `DepartmentDetailPage.xaml.cs:232` to `DeleteAsync` `:292–294` | Deletion-intent journal in that transaction, commit, then `TryDelete`. |
| Interview replace | `InterviewService.ReplaceAsync` promotes inside the save (`InterviewService.cs:60–65` and `:68–73`) | Stage first. Primary transaction writes interview rows still pointing at the previous paths, plus journal. Promote into `employees/{id}/interviews` after commit. Second transaction updates `TranscriptPath` / `AudioPath`. Old file deleted only after that commit. |

## Invariants

- A committed path is not passed to `File.Delete` until a later committed row no longer stores it and, for a replacement, the new final file exists.
- The previous valid file remains readable until step 5 has committed.
- Recovery does not point a committed row at a final path that is not on disk. If the new file is missing and the old file is still present, the reference stays on the old file.
- The journal row is not removed by deleting the employee or department.
- Startup reconciliation does not delete unreferenced or `_staging/` files.
- Employee save and self-assessment remain one SQL transaction. The journal insert joins that transaction. Promotion does not.

## Crash recovery

No crash was executed. The action is what the processor does from the committed journal state.

| After crash, journal state | Disk | Processor |
| --- | --- | --- |
| No row (crash before primary commit) | `_staging/` file may exist | Report only. Do not delete it. |
| `AwaitingPromotion` | Staged file present | Promote, then step 5. |
| `AwaitingPromotion` | Final path exists and hash matches | Skip move. Continue at step 5. |
| `AwaitingPromotion` | Staged file missing and final file missing | `NeedsManualAttention`. Do not delete the old file. |
| `ReferenceSwitched` | Final file present | Delete old path only if unreferenced, then complete. |
| `ReferenceSwitched` | Final file missing, old file present | Do not delete the old file. `NeedsManualAttention`. |
| `DeletionCommitted` | File present | Retry `TryDelete`, then complete. |
| `DeletionCommitted` | File already absent | Mark complete. Idempotent. |
| `Completed` | Any | No file action. |

## Caller mapping

| Caller | File:line | Today | New design |
| --- | --- | --- | --- |
| `ImagePicker.Choose` | `ImagePicker.cs:60` | `Stage` only | Unchanged. No journal yet. |
| `InterviewInfo` pickers | `InterviewInfo.xaml.cs:51`, `:58` | `Stage` only | Unchanged until interview save. |
| `EmployeeService.CreateAsync` | `EmployeeService.cs:237` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:241–246`. Promote after `:246`. |
| `EmployeeService.UpdateAsync` | `EmployeeService.cs:384` | `SyncEmployeeAsync` before the transaction | Journal insert inside `:388–392`. Promote after `:392`. |
| `EmployeeService.HardDeleteAsync` | `EmployeeService.cs:555`, `:589` | `RemoveRows` deletes files before save | Journal plus row removal in one transaction. `TryDelete` after `:589`. |
| `EmployeeService.SoftDeleteAsync` / `RestoreAsync` | `:498`, `:600` | Employee flag only | Unchanged. |
| `DocumentLinkService.SyncEmployeeAsync` | `DocumentLinkService.cs:27` | Promote and maybe delete | Split into journal write vs post-commit promote and deferred delete. |
| `DocumentLinkService.LinkAsync` | `:130`, `:147` | Move, then `Add` | Move only in step 4. `Add` or update only in step 5. Do not `Add` when a live row already has that path. |
| `DocumentLinkService.RetireMissing` | `:163` | `TryDelete` immediately | Record pending deletion. Delete only after step 5 commits and the path is unreferenced. |
| `DocumentLinkService.RemoveRows` | `:177` | `TryDelete` immediately | Delete only after the removal transaction commits. |
| `DocumentLinkService.SyncDepartmentLogoAsync` | `:63` | Same as employee sync | Same eight steps for `departments/{id}`. |
| `DocumentLinkService.RemoveDepartmentAsync` | `:97` | Same as employee remove | Same as hard delete. |
| `DepartmentService.CreateAsync` | `DepartmentService.cs:130–132` | Save, sync, save | Primary save includes journal. Promote between the two commits. Second commit switches `LogoPath`. |
| `DepartmentService.UpdateAsync` | `:231–232` | Sync then save | Primary commit keeps old logo path plus journal. Then promote and switch. |
| `DepartmentService.DeleteAsync` | `:292–294` | Remove files, then save | Journal and row removal, commit, then files. |
| `DepartmentDetailPage` delete | `DepartmentDetailPage.xaml.cs:232` | Calls `DeleteAsync` | No UI change. Service order changes. |
| `InterviewService.Promote` | `InterviewService.cs:68–73` | Promote during `ReplaceAsync`, then `SaveChangesAsync` at `:65` | Promote after the interview transaction commits. |
| `FileStorageService.DeleteUnreferenced` | `FileStorageService.cs:161` | Test only | Not called on startup. |
| `EmployeOverview` audio | `EmployeOverview.xaml.cs:130` | `FullPath` read | Unchanged. |

## Preserved behavior

- Self-assessment stays inside the employee transaction (`EmployeeService.cs:245` and `:391`, `AssessmentService.cs:265`).
- Soft delete does not touch files or `Document` rows.
- `Document.IsDeleted` remains the history flag for a retired document (`Document.cs:27`) until a hard delete removes the row, which is today's hard-delete end state.
- Existing files stay readable at their current relative paths. Promotion still uses a new GUID name (`FileStorageService.cs:107`).
- Two live documents may share one SHA-256. No unique `(EmployeeId, Sha256)` constraint.
