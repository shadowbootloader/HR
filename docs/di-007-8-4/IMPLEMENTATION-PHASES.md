# Implementation phases

Each phase is one review. Later phases are not started inside an earlier review. No phase is approved by this document.

Existing `Document` rows and existing files stay valid. A row with no journal is left untouched. Promotion still writes a new GUID name under the same owner folder (`FileStorageService.cs:107`).

## Phase 1. Journal table only

Scope: add `DocumentOperation` as described in `DOCUMENT-OPERATION-SCHEMA.md`, unused by services.

Files likely touched: a new migration and the `Document` configuration in `PersonnelDbContext.cs` only if the filtered unique index is included here. Prefer the index in phase 4 so current retries do not start failing before `LinkAsync` is idempotent.

Tests: migration applies on an isolated database. **PENDING ARCHITECT APPROVAL** for that fixture, because `SqlServerFixture` drops `Personnel`.

Rollback: drop the unused table.

Backward compatibility: no runtime path reads the table yet.

## Phase 2. Employee create and update

Scope: `EmployeeService.CreateAsync` and `UpdateAsync` insert the journal inside the existing transaction (`EmployeeService.cs:241–246` and `:388–392`) and do not call `Promote` or `TryDelete` before commit. `DocumentLinkService.SyncEmployeeAsync` is split so pre-commit work only records the staged path. Post-commit processor runs steps 4–8. Self-assessment still uses `AssessmentService` on that same context (`:245`, `:391`).

Files likely touched: `EmployeeService.cs`, `DocumentLinkService.cs`, a small processor type, and the WPF save path that invokes the processor after `CreateAsync` / `UpdateAsync` return. No XAML layout change.

Tests: failure before commit leaves the previous file. Failure after commit retries promotion. Duplicate path does not insert a second live row once phase 4 is in, or the test uses the idempotency key before the index exists.

Rollback: feature flag skips the processor and uses the old `SyncEmployeeAsync`. The flag is **PENDING ARCHITECT APPROVAL** if a flag is not wanted. Without a flag, rollback is reverting the commit.

## Phase 3. Department logo

Scope: `DepartmentService.CreateAsync` (`:130–132`), `UpdateAsync` (`:231–232`), and `SyncDepartmentLogoAsync` (`DocumentLinkService.cs:63`). Same eight steps. `DepartmentDetailPage` stays a caller only.

Rollback: same as phase 2 for the logo methods only.

## Phase 4. Idempotent link and unique live path

Scope: `LinkAsync` (`DocumentLinkService.cs:147`) returns the existing live row when `StoredRelativePath` matches. Then add the filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0`. Do not add `(EmployeeId, Sha256)`.

Tests: two commits of the same final path. The second does not add a row.

Rollback: drop the index. Keep the idempotent lookup.

## Phase 5. Hard delete and department delete

Scope: `HardDeleteAsync` (`EmployeeService.cs:555`, `:589`), `RemoveRows` (`DocumentLinkService.cs:177`), `DeleteAsync` (`DepartmentService.cs:292–294`), `RemoveDepartmentAsync` (`DocumentLinkService.cs:97`). Journal row with no foreign key to the owner. `TryDelete` only after commit.

Tests: throw from `File.Delete` after commit. Rows are already gone. Retry removes the file. Throw before commit. Files remain.

Rollback: revert to delete-then-save. That restores today's data-loss window, so it is a code revert, not a data repair.

## Phase 6. Interview files

Scope: `InterviewService.ReplaceAsync` and `Promote` (`InterviewService.cs:60–73`). Same journal. Final folder remains `employees/{id}/interviews`. Hard delete does not gain a new document type. The journal from phase 5 lists interview paths copied before the employee row is removed, so the cascade at `PersonnelDbContext.cs:748` does not erase the paths.

Rollback: interview save promotes during `ReplaceAsync` again.

## Phase 7. Startup report and in-process processor

Scope: on WPF startup, report unreferenced `_staging/` files, unreferenced owner-folder files, and committed paths with no file. Do not delete them. Do not call `DeleteUnreferenced`. Then claim journal rows with `RowVersion` and `LeaseUntil`.

Processor order for one row: promote, switch reference, delete old path, complete. One incomplete operation per owner because of the filtered unique index. Retry: attempt count increases, delay doubles from 1 second up to 5 minutes, stop at 8 attempts, then `NeedsManualAttention`. Those numbers are the design defaults. Changing them is operational tuning, not a new business rule.

The processor runs on the WPF process after commit and at startup. It does not run while the application is closed.

Tests: report fixture with a temp directory does not delete. Lease expiry lets a second claim proceed.

Rollback: startup report can stay. Disabling the processor leaves journal rows unprocessed. Files stay at the last committed reference.

## What stays pending

**PENDING ARCHITECT APPROVAL:** any SQL test that uses the shared `Personnel` database, because the fixture drops it. An isolated connection string is required first. Notification UI for `NeedsManualAttention` is not designed here. How long completed journal rows are kept is not designed here.
