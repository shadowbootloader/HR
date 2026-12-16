# Implementation phases

Each phase is one review. Later phases are not started inside an earlier review. This document is not approval to implement.

Existing `Document` rows and existing files stay valid. A row with no journal is left untouched. A journal destination uses the item id committed before the copy. `FileStorageService.Promote` at `FileStorageService.cs:107` is not the journal destination. Existing `_staging/` files are not deleted.

The feature flag starts off. Before the W31 rename, that is today's file path, and the flag cannot be turned on. After the rename, flag off still uses W30 publication rather than pre-commit delete. Rollback to a pre-journal executable is not available after the rename. Details are in `RECOVERY-ARCHITECTURE-DECISIONS.md` and `W31-COMPATIBILITY-AND-CUTOVER.md`.

W30 publication is part of every phase that moves or deletes a journal file. No phase may call `File.Copy` onto `FinalRelativePath` or `File.Move` with replace.

## Phase 1. Tables and the version row

Scope: add `DocumentStorageControl`, `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, and `DocumentOperationAudit` as described in `DOCUMENT-OPERATION-SCHEMA.md`. Insert the control row at schema version 1 with the flag off. No service writes journal items yet.

Files likely touched: a new migration and `PersonnelDbContext.cs`. The filtered unique index on `Document.StoredRelativePath` waits until phase 4.

Tests: migration applies on the isolated database named by `HR_TEST_SQL_RECOVERY`. The shared `Personnel` fixture is not used.

Rollback: drop the unused tables only while no group exists. With the flag off and no writers, that is true immediately after this phase.

Backward compatibility: today's saves do not read the journal. Existing files are unchanged. A journal-aware startup still reads the control row.

## Phase 2. Employee create and update

Scope: behind the flag, `EmployeeService.CreateAsync` and `UpdateAsync` insert the group and items inside the existing transaction (`EmployeeService.cs:241–246` and `:388–392`). Each promote item commits `FinalRelativePath` there. `SyncEmployeeAsync` (`DocumentLinkService.cs:27`) does not promote or delete. A new `PersonFile` is inserted in step 5, not with a staged address. Self-assessment still uses `AssessmentService` on that same context (`:245`, `:391`, join at `AssessmentService.cs:265`).

The processor fences SQL updates with `LeaseVersion` and renews the lease. Publication uses the W30 attempt file and no-overwrite rename, including when a caller stalled after a lease read.

Files likely touched: `EmployeeService.cs`, `DocumentLinkService.cs`, a processor type, and the save path that runs one processor pass before returning. No XAML layout change.

Tests: failure before commit leaves the previous file. Failure after commit retries the stored path. A second save of the same employee rolls back. A committed `FileAddress` does not start with `_staging/`.

Rollback: turn the flag off only when no group is open. An open group keeps the processor and refuses the legacy path.

## Phase 3. Department logo

Scope: `DepartmentService.CreateAsync` (`:130–132`), `UpdateAsync` (`:180`, `:231–232`), and `SyncDepartmentLogoAsync` (`DocumentLinkService.cs:63`). Create commits `LogoPath` null. Update commits the previous logo. `DepartmentDetailPage` stays a caller (`:74`, `:195`, and `:232`).

Rollback: same flag rule as phase 2.

Backward compatibility: a department whose logo already points at a real file keeps that path until the next logo save.

## Phase 4. Idempotent link and unique live path

Scope: `LinkAsync` (`DocumentLinkService.cs:147`) returns the existing live row when `StoredRelativePath` matches, and keeps same-hash reuse (`:122–127`). Then add the filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0`. Do not add `(EmployeeId, Sha256)`.

Tests: two commits of the same final path. The second does not add a `Document`. Two `PersonFile` rows may share that path. Two different paths may share a hash.

Rollback: drop the index. Keep the lookup.

## Phase 5. Hard delete and department delete

Scope: `HardDeleteAsync` (`EmployeeService.cs:555`, `:589`), `RemoveRows` (`DocumentLinkService.cs:177`), `DeleteAsync` (`DepartmentService.cs:292–294`), `RemoveDepartmentAsync` (`DocumentLinkService.cs:97`). The employee group also covers interview paths copied before `PersonnelDbContext.cs:748`. `TryDelete` runs only after commit, and only after the lease check.

Tests: throw from `File.Delete` after commit. Retry removes the file. Throw before commit. Files remain. An interview save and a hard delete cannot both commit.

Rollback: the flag-off rule. Re-enabling delete-before-commit while a `DeletionCommitted` item is open would delete a file the journal still has to delete, so it stays blocked.

## Phase 6. Interview files

Scope: `InterviewService.ReplaceAsync` and `Promote` (`InterviewService.cs:47–73`). The group owner is the employee. New paths stay null until step 5. Replaced paths keep their previous values until step 5. The folder remains `employees/{id}/interviews`.

Rollback: the flag-off rule. An open interview group blocks legacy `Promote` at `:73`.

Backward compatibility: existing transcript and audio files stay where they are.

## Phase 7. Startup, fencing, and the admin list

Scope: startup reads `DocumentStorageControl`. A newer schema version refuses file mutations and does not run legacy sync. The report lists unreferenced `_staging/` files, unreferenced owner-folder files, committed paths with no file, and unresolved alerts. It does not delete them and does not call `DeleteUnreferenced`.

`UsersPage` lists unresolved alerts when it loads (`UsersPage.xaml.cs:25`). The button is already administrator-only (`MainWindow.xaml.cs:32`).

Processor order: oldest open group whose lease is expired, then items one at a time. Claim increments `LeaseVersion`. Renewal does not. Retry delay doubles from 1 second up to 5 minutes. At 8 failures the item becomes `NeedsManualAttention`, with an alert and an audit row.

Tests: the report over a temp directory does not delete. An expired lease lets a second claim proceed and blocks the first process. A renewed lease does not.

Rollback: disabling the processor while groups are open is not a supported rollback. The forward fix is a build at the same schema version, which drains the groups.

## Phase 8. W31 cutover, after phases 2 through 7 are in the binary

Scope, in order:

1. **Phase A.** Ship that binary with the flag off and the old table names. The schema probe refuses `FeatureEnabled = 1`. An old executable can still run today's file flow. This phase does not claim otherwise.
2. **Phase B.** Operator script renames `Document` to `DocumentFile` (`PersonnelDbContext.cs:606`), `InterviewRecord` to `InterviewRecordFile` (`:742`), and `Department.LogoPath` to `LogoStoredPath` (`:258`). The app does not run this on startup (`App.xaml.cs:30–37`). Offline old clients fail those queries when they return, before `Promote` or `TryDelete`.
3. **Phase C.** An operator may turn the flag on only after the probe passes. Journal saves and the W30 processor start.

Tests: old-schema probe blocks the flag. Renamed `Document` makes `SyncEmployeeAsync` throw before a file call. Flag off after Phase B does not call pre-commit `TryDelete`.

Rollback: do not reverse the rename in v1. Emergency disable is the flag, on the journal-aware build, with open groups drained by W30.

Dependency: Phase C is after Phase B. Phase B is after the binary that understands the new names and W30 is what operators launch. W30 tests in `RECOVERY-FAILURE-TEST-PLAN.md` are required before Phase C.

## What stays pending

**PENDING ARCHITECT APPROVAL:** an operator action other than `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`.

Reversing the Phase B rename is not a v1 action. Asking for that reverse script would re-open the old executable's file deletes and needs a separate decision.
