# Recovery Phase 2 implementation plan

Status: `READY FOR ARCHITECT TASK APPROVAL`

This plan does not approve a binary change by itself. The first implementation task starts only after the architect accepts `TASK-RECOVERY-P2.1`. No task in this plan branches from a review-package commit. The code parent of `TASK-RECOVERY-P2.1` is `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. Each later task branches from the commit that completed the previous task.

Approved decisions are not reopened. In particular: Modular Monolith, W30 publication, W31 cutover, same-hash reuse, the single atomic `AwaitingPromotion -> ReferenceSwitched` transition under the seven conditions below, no delete or overwrite of a live file before the replacement commit, SHA-256 of the physical file before any active reference commit, previous references kept on failure, startup reconciliation report-only, `FeatureEnabled` default `0`, no automatic journal purge, and no migration against the operational database.

## 1. Baseline and source verification

Code baseline, inspected without changing the checkout:

- Branch `recovery-p1-1-2/sql-isolation-hardening`
- Commit `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- That commit's parent is `f55814a47e7b69062436f22b6aa5939716eb766d`

Design documents, read with `git show` and `git diff`. The main checkout was not switched.

| Branch | Commit | What was read |
| --- | --- | --- |
| `di-007-8-4-6/same-hash-state-transition` | `7ebade3108a28ff94fc15e000ac083eb034f5d72` | Read in full: `docs/di-007-8-4/DOCUMENT-OPERATION-STATE-MACHINE.md`, `IMPLEMENTATION-PHASES.md`, `RECOVERY-ARCHITECTURE-DECISIONS.md`, and `FINAL-RECOVERY-ARCHITECTURE.md` from the replacement sequence through preserved behavior. The diff below also covers `W30-SAFE-PUBLICATION-PROTOCOL.md`, `RECOVERY-FAILURE-TEST-PLAN.md`, and `RECOVERY-CRASH-WINDOW-REVIEW.md` |
| `di-007-8-4-5/same-hash-reuse-consistency` | `3e71f9d3a06b6e060e48d5a201f775de435f85b6` | Parent of `7ebade3`. The full diff `3e71f9d..7ebade3` was read. It is only the same-hash state jump |
| `di-007-8-4-4/reference-integrity-clarification` | `dd3941fe24b86beac41dbf67f194bf135863f7cf` | Hash-before-commit is already in the `7ebade3` architecture text |
| `di-007-8-4-3/w30-w31-final-addendum` | `2baa3249c542bbd96381805642f35c34c8853d0d` | `docs/di-007-8-4/W30-W31-FINAL-CLOSURE-ADDENDUM.md` is in the `7ebade3` tree |
| `di-007-8-4-2/close-w30-w31` | `fb3e017c318a4a8a4d2c26c2c196bde2bdeea28b` | `W30-SAFE-PUBLICATION-PROTOCOL.md` and `W31-COMPATIBILITY-AND-CUTOVER.md` are in the `7ebade3` tree |
| `di-007-8-4-1/recovery-corrective-review` | `45b3a2ef0582e3ee1f1eb68b0d66ca64bdf813fa` | Decisions D1–D6 are carried forward in `7ebade3` |
| `di-007-8-4/recovery-architecture-design` | `6819c9f3473e12d36129bcaec800ddb4fa769188` | Original phase list. Later commits amend it. The plan follows `7ebade3`, not `6819c9f`, where they differ |

`7ebade3` changes five files relative to `3e71f9d`: the state machine, the architecture replacement step, the W30 reuse steps, the crash-window wording, and four state-transition rows in the failure test plan. The legal exception is one transaction that starts at `AwaitingPromotion`, takes the exclusive applock, finds the file, matches `ContentHash`, sets `FinalRelativePath` to that path, updates the active reference, inserts no second live `Document`, and commits `ReferenceSwitched`. `Promoted` is not written. A failed check rolls the reuse transaction back and leaves the item at `AwaitingPromotion` with `{owner}/{ItemId:N}{ext}`. The ordinary path stays `AwaitingPromotion -> Promoted -> ReferenceSwitched`.

The seven conditions of that one transition, taken from `DOCUMENT-OPERATION-STATE-MACHINE.md` at `7ebade3`:

1. A transaction has begun.
2. That transaction holds the exclusive applock on the candidate path.
3. The candidate file exists.
4. Its SHA-256 equals `ContentHash`.
5. `FinalRelativePath` is set to that existing path in the same transaction.
6. The active reference is updated to that path in the same transaction.
7. No second live `Document` is inserted.

All seven commit together, or none of them do.

Design line numbers such as `EmployeeService.cs:237` were checked against `ecbbe6d`. The service call sites cited below still match that commit. Two model lines have moved: `InterviewRecord` cascade is `PersonnelDbContext.cs:753`, and `Document` uses `DeleteBehavior.NoAction` at `:620-622`. `Department.LogoPath` is `:263`.

## 2. Gap analysis at `ecbbe6d`

### Already implemented (Phase 1 only)

The five journal types exist in `HR.Core/Data/Entities/DocumentRecovery.cs:7-84`: `DocumentStorageControl`, `DocumentOperationGroup`, `DocumentOperationItem`, `DocumentOperationAlert`, `DocumentOperationAudit`. `FeatureEnabled` has no initializer that turns it on (`:11`).

`PersonnelDbContext` registers the sets at `:99-102` and configures them in `ConfigureRecoveryJournal` (`:773-893`).

- Singleton control, `SchemaVersion` default 1, `FeatureEnabled` default false, seed `Id = 1`, `SchemaVersion = 1`, `FeatureEnabled = false` (`:775-791`).
- Owner kind check is only `Employee` or `Department` (`:798-800`). There is no `Interview` owner.
- Filtered unique index `UX_DocumentOperationGroup_Owner_Open` on `(OwnerKind, OwnerId)` where `[Open] = 1` (`:813-816`).
- `LeaseVersion` default 0, `RowVersion` is `rowversion`, claim index `IX_DocumentOperationGroup_Claim` (`:807-818`).
- Item states include `AwaitingPromotion`, `Promoted`, `ReferenceSwitched`, `DeletionCommitted`, `Completed`, `NeedsManualAttention` (`:828-830`). Kinds are `Promote` and `PhysicalDelete` (`:825-827`).
- Audit actions are only `EnteredNeedsManualAttention`, `RetryPromotion`, `ConfirmPromoted`, `RetryPhysicalDelete` (`:874-876`).
- No foreign key from the journal to `Employee`, `Department`, `InterviewRecord`, or `Document` (`:770-771`). Item cascade is only to its group (`:846-849`).

Migration `HR.Core/Data/Migrations/20261216222427_JournalSchema.cs` creates those five tables and inserts the seed at `:145-148`. `Down` drops only those five tables (`:206-211`). The snapshot matches. `PersonnelDesignTimeDbContextFactory.cs:11-18` builds a design-time context against `Database=PersonnelDesignTime`. The application does not call it. It must not be pointed at the operational `Personnel` database.

`HR.Tests/RecoverySqlGuard.cs` is the isolation gate for `HR_TEST_SQL_RECOVERY`. It is test code. It does not run in the WPF app. `AppComposition.cs:12-31` registers only `IDbContextFactory<PersonnelDbContext>`. `App.xaml.cs:30-37` builds that factory and shows login. It does not read `DocumentStorageControl` and it does not migrate.

### Missing for Phase 2

No production type reads `DocumentStorageControl`, inserts a group, claims a lease, publishes a file, or changes an item state. Grep of `HR.Core/Services` and `HR/` finds the journal names only on the context and the migration.

Today's file path is unchanged and is unsafe relative to the approved design:

| Behavior today at `ecbbe6d` | Approved rule it does not yet meet |
| --- | --- |
| `EmployeeService.CreateAsync` calls `SyncEmployeeAsync` at `:237`, then opens the transaction at `:241-246` | The journal insert belongs inside that transaction. `PersonFile` for a new file belongs in the reference commit, not before promotion |
| `EmployeeService.UpdateAsync` calls `SyncEmployeeAsync` at `:384`, then the transaction at `:388-392` | The previous `FileAddress` must stay until the reference commit. Self-assessment at `:390-391` stays in that same transaction |
| `DocumentLinkService.SyncEmployeeAsync` (`:27-60`) calls `LinkAsync`, which `Promote`s at `:130` and assigns `FileAddress` at `:55` before the caller commits | Promotion and the reference write are split across the primary commit and a later commit |
| `LinkAsync` (`:122-127`) deletes the staged file on a hash match before the caller commits | Same-hash reuse deletes the staged file only after the reuse transaction commits and the path is unreferenced |
| `RetireMissing` (`:152-164`) sets `IsDeleted` and calls `TryDelete` at `:163` during sync | Pending delete is recorded. `TryDelete` runs only after the reference commit and the live-reference check |
| `RemoveRows` (`:167-177`) deletes files before `SaveChanges` | `HardDeleteAsync` (`:555`, save `:589`) and `DepartmentService.DeleteAsync` (`:292-294`) have no transaction around the journal and the row removal |
| `DepartmentService.CreateAsync` saves, syncs, and saves again (`:129-132`). `UpdateAsync` syncs then saves (`:231-232`) | Create commits `LogoPath` null. Update keeps the previous logo through the primary commit |
| `InterviewService.ReplaceAsync` (`:44-65`) promotes at `:60-61` before `SaveChangesAsync` (`:65`). `Promote` is `:68-73` | Owner is the employee. New paths stay null until the reference commit. Replaced paths keep their previous values until then |
| `FileStorageService.Promote` (`:88-114`) allocates `Guid.NewGuid()` at `:107` and `File.Move`s onto that new name (`:112`) | The destination is the precommitted `{owner}/{ItemId:N}{ext}`. The attempt file is `{ItemId:N}.{LeaseVersion}.partial`. Rename uses `overwrite: false` onto that stored path. `Promote` is not the journal destination |
| `TryDelete` (`:138-158`) calls `File.Delete` with no applock and no exclusive handle | Delete uses the session applock and an exclusive handle, and only when no committed reference stores the path |
| `File.Copy` at `:114` uses `overwrite: false`, which is safe for that one call, but `:112` `File.Move` can replace the destination on Windows | No phase may `File.Copy` or `File.Move` with replace onto `FinalRelativePath` |
| `App.OnStartup` (`App.xaml.cs:30-37`) does not read the control row | Startup reads `SchemaVersion` and lists unresolved alerts. It does not delete files and does not call `DeleteUnreferenced` (`FileStorageService.cs:161`) |
| `UsersPage.xaml.cs:25` loads users only. `MainWindow.xaml.cs:32` already hides `UsersBtn` for a non-administrator | Unresolved alerts are listed on that load. No new navigation |

The filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0` is explicitly not in Phase 1 (`PersonnelDbContext.cs:771`). It is Phase 4 of the design and task P2.6 below.

`SoftDeleteAsync` (`EmployeeService.cs:491-500`) and `RestoreAsync` (`:593-601`) do not touch files. That stays as it is. No journal.

## 3. Roadmap

Each task is one review. A later task is not started inside an earlier branch. The feature flag seed stays `0`. No task enables it in the seed, in `appsettings.json`, or at startup. SQL tests, when a task has them, use `HR_TEST_SQL_RECOVERY` through `RecoverySqlGuard`, including `HR_TEST_SQL_RECOVERY_ALLOWED_SERVERS` and `HR_TEST_SQL_RECOVERY_ALLOWED_SERVER_IDENTITIES`. They do not set `HR_TEST_SQL` and do not construct `SqlServerFixture`.

Services stay constructed with `new`, as `DocumentLinkService` is today. `AppComposition` is not turned into a general service registry.

### TASK-RECOVERY-P2.1 — Journal gate and legal transitions

- Branch: `recovery-p2-1/journal-gate`
- Parent: `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- Depends on: Phase 1 only
- Files: new `HR.Core/Services/Files/DocumentRecoveryGate.cs`, new `HR.Core/Services/Files/DocumentOperationTransitions.cs`, new `HR.Tests/DocumentOperationTransitionTests.cs`. No edits to `EmployeeService`, `DepartmentService`, `DocumentLinkService`, `FileStorageService`, `InterviewService`, `AppComposition`, or the migration.
- Database: none. No new migration. The gate is a pure decision over an already-loaded `DocumentStorageControl` and a count of open groups. It does not connect by itself.
- States: the type encodes the legal table from `7ebade3`, including the seven-condition `AwaitingPromotion -> ReferenceSwitched` transition and the ordinary `AwaitingPromotion -> Promoted -> ReferenceSwitched` path. It does not perform either transition against SQL.
- Failure: an illegal transition returns a failed result. It does not throw away a caller's transaction because no caller is wired.
- Tests: offline unit tests only. No SQL.
- Out of scope: filesystem, leases, service call sites, UI, flag seed, schema.

Full acceptance criteria are in section 4.

### TASK-RECOVERY-P2.2 — W30 publication and delete primitives

- Branch: `recovery-p2-2/w30-publication`
- Parent: the commit that completes P2.1
- Depends on: P2.1
- Files: new `HR.Core/Services/Files/RecoveryPublication.cs`, new `HR.Tests/RecoveryPublicationTests.cs`. `FileStorageService.Promote`, `TryDelete`, and `DeleteUnreferenced` stay. The new type does not call them.
- Database: none.
- States: none written. The type reports whether a destination exists and matches a hash, so a later processor can choose `Promoted` or the reuse transition.
- Failure: a crash leaves `{ItemId:N}.{LeaseVersion}.partial` or nothing. It never leaves a short file at `FinalRelativePath`. Rename uses `File.Move(..., overwrite: false)`. Delete is not in this task; the exclusive-handle delete waits until the processor task has a reference query to call.
- Tests: temp-directory tests. Missing source, hash mismatch, existing matching destination left in place, existing different destination not replaced, older `.partial` not deleted by a newer lease, current lease may delete an unlocked older `.partial`.
- Out of scope: SQL, applock, `EmployeeService`, changing `Promote`.

### TASK-RECOVERY-P2.3 — Claim, renewal, and the processor

- Branch: `recovery-p2-3/operation-processor`
- Parent: the commit that completes P2.2
- Depends on: P2.1 and P2.2
- Files: new `HR.Core/Services/Files/DocumentOperationProcessor.cs`, new `HR.Tests/DocumentOperationProcessorTests.cs`. Reference updates go through a narrow callback the employee and department tasks will implement. This task's callback is a test double.
- Database: none. Processor SQL is written but not executed in the default test run. An optional test method, skipped unless `HR_TEST_SQL_RECOVERY` is set and `RecoverySqlGuard` accepts it, may claim a row on the isolated database. It does not create a database and it does not touch `Personnel`.
- States: claim increments `LeaseVersion` and sets a two-minute `LeaseUntil`. Renewal by the same owner and version extends `LeaseUntil` and does not increment the version. Ordinary publish moves `AwaitingPromotion -> Promoted` only after the W30 rename and a matching hash, then the callback's commit moves `Promoted -> ReferenceSwitched`. The reuse callback may move `AwaitingPromotion -> ReferenceSwitched` only when all seven conditions are true. Eight failures, or bytes that do not match, move the item to `NeedsManualAttention` and write the audit action `EnteredNeedsManualAttention` plus an alert. Retry delay doubles from 1 second to 5 minutes. The processor does not set `Open` false while any item is not `Completed`.
- Failure: an expired lease updates zero rows. A failed reference callback rolls back only that transaction. The item stays where the primary commit left it. The previous reference is not changed by a failed callback.
- Tests: offline tests with a fake clock and a fake store for claim, renewal, fencing, the ordinary path, the seven-condition reuse success, reuse rollback, and the eighth-failure alert. No live SQL in the default run.
- Out of scope: wiring `EmployeeService` or `DepartmentService`, the unique index, UI, startup.

### TASK-RECOVERY-P2.4 — Employee create and update behind the flag

- Branch: `recovery-p2-4/employee-journal`
- Parent: the commit that completes P2.3
- Depends on: P2.3
- Files: `HR.Core/Services/Data/EmployeeService.cs`, `HR.Core/Services/Files/DocumentLinkService.cs`, new `HR.Tests/EmployeeJournalTests.cs`.
- Database: none. Writes use the Phase 1 tables. The flag seed stays false.
- States: when the gate says the flag is off and no group is open, `CreateAsync` and `UpdateAsync` keep today's calls at `:237` and `:384`. When the flag is on, the group and `AwaitingPromotion` items are inserted inside the existing transactions at `:241-246` and `:388-392`, with `FinalRelativePath` already `{employees/{id}}/{ItemId:N}{ext}`. `SyncEmployeeAsync` does not call `Promote` or `TryDelete` on that path. A new `PersonFile` is not given a staged address in the primary commit. Self-assessment stays in the same transaction (`:244-245`, `:390-391`). After commit, one processor pass runs before the method returns. Flag off while a group is open rolls the new save back and leaves the processor to drain.
- Failure: exception before commit leaves the previous file and writes no group. Exception after commit retries the stored item path. A second save of the same employee while the group is open rolls back. A committed `FileAddress` does not start with `_staging/`.
- Tests: flag-off tests prove `Promote` is still the path used today and that no journal row is required for that proof (the test can assert the service did not add a `DocumentOperationGroup` when the control row is the default). Flag-on behavior is specified and covered by an isolated SQL test that skips when `HR_TEST_SQL_RECOVERY` is unset. The default `dotnet test` run does not connect.
- Out of scope: department logo, hard delete, interviews, unique index, startup, XAML.

### TASK-RECOVERY-P2.5 — Department logo

- Branch: `recovery-p2-5/department-logo`
- Parent: the commit that completes P2.4
- Depends on: P2.4
- Files: `HR.Core/Services/Data/DepartmentService.cs`, `DocumentLinkService.SyncDepartmentLogoAsync`, tests.
- Database: none.
- States: create's primary commit leaves `LogoPath` null (`DepartmentService.cs:129-132` today saves, syncs, and saves). Update's primary commit keeps the previous `LogoPath` (`:231-232`). Owner is `(Department, departmentId)`. The reference commit sets `LogoPath`. `DepartmentDetailPage` stays a caller and is not redesigned.
- Failure: same flag rule as P2.4. A department whose logo already points at a real file keeps that path until the next logo save.
- Tests: flag off matches today. Flag on, isolated and skipped by default: null logo on create commit, previous logo on update commit, no `_staging/` value committed.
- Out of scope: department delete, unique index, UI layout.

### TASK-RECOVERY-P2.6 — Idempotent link and the live-path index

- Branch: `recovery-p2-6/live-path-index`
- Parent: the commit that completes P2.5
- Depends on: P2.5
- Files: `DocumentLinkService.LinkAsync`, `PersonnelDbContext` document configuration, one new migration that adds only the filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0`, the model snapshot, tests.
- Database: that one index. No column rename. No data rewrite. The migration is not applied to the operational database by this task. Up and down are tested only when `HR_TEST_SQL_RECOVERY` is set, through `RecoverySqlGuard`.
- States: the reference commit returns the existing live `Document` when `StoredRelativePath` matches. Same-hash reuse (`:122-127`) still does not insert a second live row. Two `PersonFile` rows may share that path. Two different paths may share a hash. No unique `(EmployeeId, Sha256)`.
- Failure: a duplicate live path fails the insert and rolls back the reference transaction. The journal item remains. The previous reference remains.
- Tests: two commits of the same final path; the second adds no `Document`. Two paths with one hash both insert. Down drops only the new index.
- Out of scope: hard delete, interviews, purge.

### TASK-RECOVERY-P2.7 — Hard delete and department delete

- Branch: `recovery-p2-7/physical-delete`
- Parent: the commit that completes P2.6
- Depends on: P2.6
- Files: `EmployeeService.HardDeleteAsync`, `DepartmentService.DeleteAsync`, `DocumentLinkService.RemoveEmployeeAsync`, `RemoveDepartmentAsync`, `RemoveRows`, processor delete path, tests.
- Database: none.
- States: one transaction copies paths, including interview paths read before the cascade at `PersonnelDbContext.cs:753`, inserts one `PhysicalDelete` item per path in `DeletionCommitted`, removes the rows, and commits. `TryDelete` runs only after that commit, and only after the lease check, the path applock, the exclusive handle, and the live-reference query. The employee group owner is the employee, so an open interview group and a hard delete cannot both commit.
- Failure: throw before commit leaves the files. Throw from delete after commit leaves the item `DeletionCommitted` for retry. Eight failures become `NeedsManualAttention`. A path still stored by a committed row is not deleted.
- Tests: as in design Phase 5. Default run is offline. Isolated SQL is skipped when the recovery variable is unset.
- Out of scope: soft delete, restore, interview replace, W31 rename.

### TASK-RECOVERY-P2.8 — Interview files

- Branch: `recovery-p2-8/interview-journal`
- Parent: the commit that completes P2.7
- Depends on: P2.7
- Files: `HR.Core/Services/Files/InterviewService.cs`, tests.
- Database: none. Owner kind stays `Employee`.
- States: `ReplaceAsync` (`:44-65`) puts the group and items in the same transaction as the interview rows. New `TranscriptPath` and `AudioPath` stay null until the reference commit. Replaced paths keep their previous values until then. The folder remains `employees/{id}/interviews` (`:73`). An interview removed with no replacement is a `PhysicalDelete` item. `Promote` at `:73` is not called on the journal path. An open group blocks that legacy `Promote`.
- Failure: the flag-off rule. Existing transcript and audio files stay where they are until a later save.
- Tests: flag off matches today. Flag on proves null-until-reference for a new path and the employee aggregate lock against hard delete.
- Out of scope: startup, W31 rename, UI layout of `InterviewInfo`.

### TASK-RECOVERY-P2.9 — Startup report and the administrator list

- Branch: `recovery-p2-9/startup-report`
- Parent: the commit that completes P2.8
- Depends on: P2.8
- Files: `HR/App.xaml.cs` startup only, new report type under `HR.Core/Services/Files/`, `HR/Pages/UsersPage.xaml.cs` load, tests. `MainWindow.xaml.cs:32` stays the administrator gate.
- Database: none. Startup does not call `Database.Migrate` and does not rename tables (`App.xaml.cs:30-37` remains free of migrations).
- States: none. A newer `SchemaVersion` refuses file mutations and does not run legacy sync or the processor. The report lists unreferenced `_staging/` files, unreferenced owner-folder files, committed paths with no file, and unresolved alerts. It does not delete them and does not call `DeleteUnreferenced`.
- Failure: a report error does not delete files and does not block login beyond a visible administrator alert. File mutations stay refused when the schema is newer than the build.
- Tests: a temp directory report deletes nothing. `UsersPage` load includes unresolved alerts when the control row exists. No SQL in the default run.
- Out of scope: W31 rename, turning the flag on, purge, new navigation.

### TASK-RECOVERY-P2.10 — Schema probe, still flag off

- Branch: `recovery-p2-10/schema-probe`
- Parent: the commit that completes P2.9
- Depends on: P2.9, and on phases P2.4 through P2.9 being in that binary
- Files: probe type, tests, and the operator script as a document under `docs/` on that implementation branch. The script is not executed by the app and is not an EF migration.
- Database: none applied by the app. The probe reads catalog metadata. It refuses `FeatureEnabled = 1` while table `Document` still has that name. After an operator, outside this task, renames `Document` to `DocumentFile`, `InterviewRecord` to `InterviewRecordFile`, and `Department.LogoPath` to `LogoStoredPath`, the probe can pass. This task does not perform that rename and does not turn the flag on.
- States: none.
- Failure: a failed probe leaves the flag off. Flag off after the rename, once that binary is the one operators launch, uses W30 and does not call pre-commit `TryDelete`. Reversing the rename is not a v1 action.
- Tests: old-schema probe blocks the flag. A renamed-catalog fixture, expressed as an in-memory catalog map rather than a live server, makes `SyncEmployeeAsync` throw before a file call when the journal path is selected. No connection to `Personnel`.
- Out of scope: executing the rename, enabling the flag in production, NTFS and SMB acceptance runs, purge, extra operator actions.

## 4. TASK-RECOVERY-P2.1 specification

Branch `recovery-p2-1/journal-gate`. Parent commit `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. No other parent.

### File scope

Create:

- `HR.Core/Services/Files/DocumentRecoveryGate.cs`
- `HR.Core/Services/Files/DocumentOperationTransitions.cs`
- `HR.Tests/DocumentOperationTransitionTests.cs`

Do not modify `HR.Core/Data/**`, `HR.Core/Services/Data/EmployeeService.cs`, `DepartmentService.cs`, `DocumentLinkService.cs`, `FileStorageService.cs`, `InterviewService.cs`, `HR/Composition/AppComposition.cs`, `HR/App.xaml.cs`, or any migration. Do not add a package. Do not register a new DI service. The types are plain classes the later tasks call.

`DocumentRecoveryGate.Decide` takes `SchemaVersion`, `FeatureEnabled`, the build's supported schema version (`1`), and whether any group is open. It returns one of:

- `Legacy` — schema is 1, flag is off, no group is open. Callers keep today's file path. This is the production result of the seeded row.
- `Drain` — schema is 1, flag is off, a group is open. The processor may drain. A new file-changing save rolls back.
- `Journal` — schema is 1 and the flag is on. Saves use the journal. P2.1 does not perform those saves.
- `Refuse` — `SchemaVersion` is greater than 1. No legacy sync, no processor, no file mutation.

The gate does not turn the flag on and does not write the control row.

`DocumentOperationTransitions.TryApply` takes the current state, the requested state, and a small evidence record. It returns the new state or a refusal. Evidence for `AwaitingPromotion -> ReferenceSwitched` is the seven conditions. Missing any one refuses the transition and does not change `FinalRelativePath`. `AwaitingPromotion -> Promoted` requires a published file whose hash matches and is not the reuse shortcut. `Promoted -> ReferenceSwitched` is the ordinary reference commit. `NeedsManualAttention` may go only to `AwaitingPromotion` (`RetryPromotion`), `Promoted` (`ConfirmPromoted`), or `DeletionCommitted` (`RetryPhysicalDelete`). Any other operator move is refused. `DeletionCommitted -> Completed` is refused when the evidence says a committed row still stores the path. Setting a group's `Open` to false is refused while any item is not `Completed`.

### Acceptance criteria

- The four gate results match the table above, including flag off with an open group (`Drain`) and schema 2 (`Refuse`).
- `FeatureEnabled = false` and schema 1 and no open group is `Legacy`. The test does not open a connection to prove that.
- Ordinary `AwaitingPromotion -> Promoted -> ReferenceSwitched` is accepted when the evidence says the file was published and then the reference commit ran.
- `AwaitingPromotion -> ReferenceSwitched` is accepted only when all seven conditions are true, and `Promoted` is not required on that path.
- Dropping any one of the seven conditions refuses the jump and leaves the state `AwaitingPromotion`.
- `AwaitingPromotion -> ReferenceSwitched` with a hash mismatch, a missing file, a missing applock, or a second `Document` insert is refused.
- A refused reuse does not report a new `FinalRelativePath`.
- `DeletionCommitted` as the insert state of a delete item is accepted without passing through `AwaitingPromotion`.
- Illegal pairs from the state machine's illegal list that are pure state checks are refused: completing a group early, deleting a journal row as a transition, and an operator action other than the three named ones.
- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true` is clean.
- `dotnet test` with `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` unset has 0 failed. The new tests are not skipped and do not connect.

### Out of scope for P2.1

Filesystem calls, `sp_getapplock`, lease updates, `EmployeeService` edits, department and interview edits, UI, startup, the unique index, W31 rename, changing the seed, and any live SQL.

## 5. Integration risks at `ecbbe6d`

`EmployeeService.CreateAsync` (`:237-246`) and `UpdateAsync` (`:384-392`) already wrap the business save and `AssessmentService.RecordSelfAssessmentAsync` in one transaction. The journal insert has to join that transaction, not open a second one. `SyncEmployeeAsync` currently runs before the transaction and mutates `PersonFile.FileAddress` (`DocumentLinkService.cs:55-56`) and deletes files (`:125`, `:163`). Moving only the call inside the transaction without stopping `Promote` and `TryDelete` would still delete the previous file before commit. P2.4 has to split record from promote. `ReplaceChildren` for `PersonFiles` at `EmployeeService.cs:332` runs before sync. A new file row created there must not be required to hold a final address until the reference commit, because `PersonFile.FileAddress` is required (`PersonnelDbContext.cs:598`). The design's answer is to omit the new `PersonFile` until step 5. P2.4 must not insert a placeholder `_staging/` address to satisfy that constraint.

`DepartmentService.CreateAsync` (`:129-132`) has no transaction. Two saves today mean a crash between them can leave a department with a staged logo path. P2.5 has to make the primary save and the journal one transaction, and leave `LogoPath` null rather than copying first. `UpdateAsync` (`:231-232`) will keep the old logo if sync is deferred. `DeleteAsync` (`:292-294`) deletes files before the department row is gone.

`DocumentLinkService` is constructed with `new` at every call site (`EmployeeService.cs:237`, `:384`, `:555`, `DepartmentService.cs:131`, `:231`, `:292`). There is no DI registration to update. A processor constructed the same way will not be reached unless those methods call it. Forgetting the post-commit pass would leave `Open = 1` and the next save would have to roll back once the gate is wired. P2.4 and P2.5 include that one pass.

`FileStorageService.Promote` (`:107-114`) generates a new GUID path and moves the staged file. Later tasks must not pass `FinalRelativePath` through `Promote`. The publication type owns the attempt file and the no-overwrite rename. `TryDelete` (`:145-154`) remains for the flag-off path until W31 says that path is gone. After the rename, flag off still must not call pre-commit `TryDelete`.

`InterviewService.ReplaceAsync` (`:48-65`) removes every existing interview and promotes before save. A crash after `Promote` and before `SaveChangesAsync` drops the old path from the new rows while the old rows are only deleted if save succeeds. On failure the database can still point at the old files, but the promoted bytes are already at a new GUID path. P2.8 has to stop calling `Promote` before commit. The cascade at `PersonnelDbContext.cs:753` deletes interview rows with the employee, so P2.7 must copy `TranscriptPath` and `AudioPath` before that cascade runs.

`AppComposition.cs:15-19` only registers the context factory. Pages construct services themselves. A startup report in P2.9 belongs next to `App.OnStartup` (`App.xaml.cs:30-37`) and must not call `Migrate`. `UsersPage.xaml.cs:25-36` is the load that will also list alerts. `MainWindow.xaml.cs:32` already limits that page to an administrator.

`RecoverySqlGuard` is not in the application. Production connection strings stay `PersonnelConnection` and `appsettings.json`. Design-time `PersonnelDesignTime` (`PersonnelDesignTimeDbContextFactory.cs:15`) must not be treated as the recovery database.

## 6. Known risks and decisions left as they are

These are not reopened:

- W30 attempt file, flush, hash, and no-overwrite rename.
- W31 manual rename, not an app startup migration. Reversing that rename is not a v1 action.
- Same-hash reuse and the seven-condition transition.
- Flag default off. Before the rename the probe refuses to turn it on.
- No purge. No extra operator action.

Still pending, exactly as written in `RECOVERY-ARCHITECTURE-DECISIONS.md` at `7ebade3`: an operator action other than `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`. This plan does not add one.

Execution risks the design already records, and this plan does not treat as new decisions:

- The W30 and W31 acceptance cases have not been run. NTFS tests, SMB tests when a UNC root is used, and the isolated cutover tests are still ahead of turning the flag on. They are not part of P2.1.
- Before the maintenance rename, an old executable can still promote and delete. Phase A of W31 says that plainly.
- A non-Windows file server is unsupported.
- A legacy path outside `[a-z0-9/_.-]`, length 1–500, is not folded. It becomes `NeedsManualAttention`. The file and the current reference stay.
- `FileStorageService.Promote` will remain reachable from tests and from the flag-off path until P2.4 through P2.8 stop the journal callers from using it. Leaving `Promote` in the assembly is required so flag off does not change today's behavior.

## 7. Final status

`READY FOR ARCHITECT TASK APPROVAL`

The approved next implementation task is `TASK-RECOVERY-P2.1` on branch `recovery-p2-1/journal-gate`, parent `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. It adds the gate and the transition rules only. It does not change a file save.
