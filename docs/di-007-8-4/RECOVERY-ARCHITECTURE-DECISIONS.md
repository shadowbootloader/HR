# Recovery architecture decisions

Option C stays approved in principle. The corrected design is not approval to implement. Each decision below was applied to the five design documents. None of them remains on the pending list.

## D1. Isolated SQL tests

Recovery tests that touch SQL use an isolated database and the connection string in `HR_TEST_SQL_RECOVERY`. That database is not `Personnel`. The tests do not set `HR_TEST_SQL` and do not construct `SqlServerFixture`, because that fixture drops the shared `Personnel` database.

Applied in `RECOVERY-FAILURE-TEST-PLAN.md` and phase 1 of `IMPLEMENTATION-PHASES.md`.

## D2. Operators cannot close an open group

An operator cannot set `Open` false, mark an item `Completed`, delete a journal row, or change `FinalRelativePath` in order to release the owner.

The allowed actions are only:

| Action | Effect |
| --- | --- |
| `RetryPromotion` | `NeedsManualAttention` returns to `AwaitingPromotion` when the staged file exists, or when the stored final file exists and the hash matches. The destination is unchanged. |
| `ConfirmPromoted` | `NeedsManualAttention` moves to `Promoted` when the stored final file exists and the hash matches. |
| `RetryPhysicalDelete` | `NeedsManualAttention` returns to `DeletionCommitted` when no committed live reference still stores the path. The action does not delete the file. |

Each action requires a non-empty reason and appends one `DocumentOperationAudit` row: `AuditId`, `GroupId`, `ItemId`, `Action`, `Actor`, `Reason`, `PriorState`, `NewState`, `LeaseVersion`, `At`. The actor for an operator action is `AuthSession.ActorName`. The transition into `NeedsManualAttention` writes the same kind of row with the processor id as the actor, plus a `DocumentOperationAlert` row.

An action outside this set is **PENDING ARCHITECT APPROVAL**.

## D3. Same-hash reuse stays

For the same owner, `DocumentLinkService.LinkAsync` (`DocumentLinkService.cs:122–127`) still returns the existing live `Document` when that file is present and the hash matches under the path lock. It does not store a second copy of those bytes. The journal item is committed with `{owner}/{ItemId:N}{ext}` in the primary save, before that check. A failed check rolls back only the reuse transaction. The in-process processor then publishes the stored item path when the staged bytes still match. The schema does not add a unique `(EmployeeId, Sha256)`. Two `PersonFile` rows are not merged into one identity. Two owners are not merged.

The filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0` allows that reuse: the second upload does not insert a second live `Document` for the path it reuses. Uploads with different paths remain different documents even when the hash matches. Applied in `DOCUMENT-OPERATION-SCHEMA.md` and the same-hash section of `FINAL-RECOVERY-ARCHITECTURE.md`.

## D4. Feature flag

`DocumentStorageControl.FeatureEnabled` defaults to off at schema version 1.

Before the W31 rename, the flag stays off and saves use today's path. The probe refuses to turn it on. After the rename:

| Flag | Open groups | What a file save does |
| --- | --- | --- |
| Off | None | W30 publication on the journal-aware build. Not pre-commit `TryDelete`. |
| Off | One or more | The processor drains with W30. The new save rolls back. |
| On | Any | The save uses the journal and W30 publication. |

Turning the flag off does not restore the old table names and does not make a pre-journal executable safe. Completed groups stay. The earlier wording that flag-off with no open group returns to today's path applies only before the rename.

## D5. Administrator alert

`NeedsManualAttention` inserts `DocumentOperationAlert` in the same transaction. The row stays after it is resolved. Startup lists unresolved alerts and does not delete files. `UsersPage` lists them on load (`UsersPage.xaml.cs:25`). The navigation button is shown only to an administrator (`MainWindow.xaml.cs:32`, `AccessGuard.RequireAdmin` at `AppRoles.cs:67–70`). A transient toast is not the record.

## D6. No purge in the first release

Completed groups, items, audit rows, and resolved alerts are not deleted by a retention job. Archival is deferred. No duration is chosen here.

## Corrections this review applied

The five mandatory corrections are specified in the design documents and checked window by window in `RECOVERY-CRASH-WINDOW-REVIEW.md`.

1. `FinalRelativePath` is committed before the copy, and a retry uses that path.
2. The lease is renewed, and `LeaseVersion` is matched on every state change. Two processes are fenced in SQL. Disk safety is the W30 protocol, because a stalled process can still reach a filesystem call.
3. Interview file work and employee hard delete share the employee aggregate lock.
4. A committed active reference is never a `_staging/` path. New employee files omit `PersonFile` until step 5 because `FileAddress` cannot be null.
5. A journal-aware build reads `SchemaVersion` at startup and will not run the legacy file workflow while an open group exists or while the schema is newer than the build. After the W31 rename it does not run that legacy workflow at all.

## Decision table

| Item | v1 | Later |
| --- | --- | --- |
| W30 attempt file, flush, hash, no-overwrite rename onto the precommitted item path. A verified reuse may commit that path over it with the reference | Mandatory | |
| Path applock plus exclusive handle for delete of `PendingDeletePath` and the staged file | Mandatory | |
| Cleanup only of an unlocked `.partial` whose version is older than the current lease | Mandatory | |
| W31 rename of `Document`, `InterviewRecord`, and `Department.LogoPath` as the old-binary gate | Mandatory | |
| Manual cutover script. Startup does not migrate (`App.xaml.cs:30–37`) | Mandatory | |
| Flag cannot turn on until the schema probe passes | Mandatory | |
| After the rename, flag off still uses W30 and does not restore the old executable | Mandatory | |
| Maintenance stop, zero sessions, and blocked access before the rename | Mandatory | The rename does not stop a process that has already passed its query |
| Same canonical applock on reference writes and deletes. The writer hashes the file after the lock and before the column write. The deleter releases the lock only after unlink | Mandatory | |
| v1 path alphabet `[a-z0-9/_.-]`, length 1–500, no silent fold of a non-canonical legacy path | Mandatory | Legacy hits are `NeedsManualAttention`. File and reference stay |
| Central file service that is the only writer of the store | | Deferred |
| Client heartbeat or assembly version as proof that no old executable remains | | Deferred. The old build has no version report |
| SQL login or `Application Name` as the only gate | Rejected | An old `appsettings.json` or the shared Windows login bypasses it |
| A trigger as the only gate | Rejected | `Promote` and `TryDelete` run before the trigger |

## Remaining risks

- Phase A, before the maintenance rename, an old executable can still promote and delete.
- A frozen deleter can hold one path's applock until its SQL connection drops. That path waits. The final file is not replaced.
- A non-Windows file server is unsupported. There is no copy onto the final name.
- Write permission on the store, outside either executable, can still delete files. The central store that would close this is deferred.
- A legacy path outside the v1 alphabet is not given a folded lock. It is left in place for inspection. Two such spellings are not treated as one file by the processor.
- The W30 and W31 acceptance cases have not been run.

## Implementation blockers

Architect acceptance of `W30-W31-FINAL-CLOSURE-ADDENDUM.md`. No binary contains the protocol. Rollout also waits on the NTFS tests, the SMB tests when a UNC root is used, and the isolated-database cutover tests. Those tests must not use `SqlServerFixture`.

## Pending

**PENDING ARCHITECT APPROVAL:** an operator action other than `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`.

This package is not approval to implement. W30 and W31, including `W30-W31-FINAL-CLOSURE-ADDENDUM.md`, are specified for the Architect to accept. The acceptance tests have not been run.
