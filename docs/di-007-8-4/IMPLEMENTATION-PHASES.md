# Implementation phases

Each phase is one review. Later phases are not started inside an earlier review. No phase is approved by this document.

Existing `Document` rows and existing files stay valid. A row with no journal is left untouched. Promotion still writes a new GUID name under the same owner folder (`FileStorageService.cs:107`). Existing `_staging/` files are not deleted.

## Phase 1. Journal tables only

Scope: add `DocumentOperationGroup` and `DocumentOperationItem` as described in `DOCUMENT-OPERATION-SCHEMA.md`. No service writes them yet.

Files likely touched: a new migration and `PersonnelDbContext.cs` configuration for the two tables. The filtered unique index on `Document.StoredRelativePath` waits until phase 4, so current retries do not start failing before `LinkAsync` is idempotent.

Tests: migration applies on an isolated database. **PENDING ARCHITECT APPROVAL** for that fixture, because `SqlServerFixture` drops `Personnel`.

Rollback: drop the unused tables.

Backward compatibility: no runtime path reads the tables yet. Existing `Document` rows and files are unchanged.

## Phase 2. Employee create and update

Scope: `EmployeeService.CreateAsync` and `UpdateAsync` insert the group and items inside the existing transaction (`EmployeeService.cs:241–246` and `:388–392`) and do not call `Promote` or `TryDelete` before commit. `DocumentLinkService.SyncEmployeeAsync` (`:27`) only records staged paths. The post-commit processor runs steps 4–8. Self-assessment still uses `AssessmentService` on that same context (`:245`, `:391`, join at `AssessmentService.cs:265`).

Files likely touched: `EmployeeService.cs`, `DocumentLinkService.cs`, a processor type, and the WPF save path that calls the processor after `CreateAsync` / `UpdateAsync` return. Call sites that already pass a factory stay as they are. No XAML layout change.

Tests: failure before commit leaves the previous file. Failure after commit retries promotion. A second save of the same employee rolls back while the group is open.

Rollback: a build that still calls today's `SyncEmployeeAsync` before the transaction. Shipping that build while open groups exist leaves those groups unprocessed until a later build runs the processor. Files stay at the last committed reference.

A feature flag for this split is **PENDING ARCHITECT APPROVAL**. This phase does not add one.

## Phase 3. Department logo

Scope: `DepartmentService.CreateAsync` (`:130–132`), `UpdateAsync` (`:180`, `:231–232`), and `SyncDepartmentLogoAsync` (`DocumentLinkService.cs:63`). Same eight steps. On update, the primary commit keeps the `LogoPath` already stored in the database. `DepartmentDetailPage` stays a caller only (`:232` is delete, phase 5).

Rollback: the logo methods call today's sync again. Same leftover-group note as phase 2.

Backward compatibility: a department whose `LogoPath` already points at a real file keeps that path until the next logo save.

## Phase 4. Idempotent link and unique live path

Scope: `LinkAsync` (`DocumentLinkService.cs:147`) returns the existing live row when `StoredRelativePath` matches, and still reuses the same hash the way `:122–127` does today. Then add the filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0`. Do not add `(EmployeeId, Sha256)`.

Tests: two commits of the same final path. The second does not add a row. Two different paths with the same hash are still allowed if the reuse branch is not taken.

Rollback: drop the index. Keep the idempotent lookup.

Whether same-hash reuse should be removed is **PENDING ARCHITECT APPROVAL**. This phase does not remove it.

## Phase 5. Hard delete and department delete

Scope: `HardDeleteAsync` (`EmployeeService.cs:555`, `:589`), `RemoveRows` (`DocumentLinkService.cs:177`), `DeleteAsync` (`DepartmentService.cs:292–294`), `RemoveDepartmentAsync` (`DocumentLinkService.cs:97`). The transaction copies document paths, `PersonFile.FileAddress`, interview paths, and `LogoPath` onto items that have no foreign key to the owner. `TryDelete` runs only after commit.

Tests: throw from `File.Delete` after commit. Rows are already gone. Retry removes the file. Throw before commit. Files remain. After an employee commit, interview rows are gone and the items still name the files.

Rollback: revert to delete-then-save. That restores today's window where a file can be removed before the row commit fails. It is a code revert, not a data repair.

## Phase 6. Interview files

Scope: `InterviewService.ReplaceAsync` and `Promote` (`InterviewService.cs:47–73`). Same journal. Final folder remains `employees/{id}/interviews`. A replaced path keeps the previous column value until step 5. A removed interview with no new file uses the removal sequence. Hard delete does not gain a new document type. Phase 5 already copied interview paths, so the cascade at `PersonnelDbContext.cs:748` does not erase them from the journal.

Rollback: interview save promotes during `ReplaceAsync` again.

Backward compatibility: existing transcript and audio files stay where they are. Rows that already store a final path are not rewritten.

## Phase 7. Startup report and in-process processor

Scope: on WPF startup, report unreferenced `_staging/` files, unreferenced owner-folder files, and committed paths with no file. Do not delete them. Do not call `DeleteUnreferenced`. Then claim groups with `RowVersion` and `LeaseUntil`.

Processor order: oldest open group, then items in that group one at a time. For one promote item the order is promote, switch reference, delete old path, complete. Retry delay doubles from 1 second up to 5 minutes. At 8 failures the item becomes `NeedsManualAttention` and the group stays open.

The processor runs on the WPF process after commit and at startup. It does not run while the application is closed.

Tests: a report over a temp directory does not delete. An expired lease lets a second claim proceed. A live lease does not.

Rollback: the report can stay. Disabling the processor leaves groups open. Files stay at the last committed reference.

## What stays pending

**PENDING ARCHITECT APPROVAL:**

- Any SQL test that uses the shared `Personnel` database. An isolated connection string is required first, because the fixture drops that database.
- Whether an operator may close a `NeedsManualAttention` group and unlock the owner without deleting a file.
- Whether `LinkAsync` should stop collapsing two uploads of the same bytes into one `Document`.
- A feature flag around phase 2, if one is wanted.
- Who is told when an item reaches `NeedsManualAttention`, and how long a `Completed` group is kept. This design does not add a notification screen or a retention job.
