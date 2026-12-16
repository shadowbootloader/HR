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

For the same owner, `DocumentLinkService.LinkAsync` (`DocumentLinkService.cs:122–127`) still returns the existing live `Document` and does not store a second copy of those bytes. The schema does not add a unique `(EmployeeId, Sha256)`. Two `PersonFile` rows are not merged into one identity. Two owners are not merged.

The filtered unique index on `Document.StoredRelativePath` where `IsDeleted = 0` allows that reuse: the second upload does not insert a second live `Document` for the path it reuses. Uploads with different paths remain different documents even when the hash matches. Applied in `DOCUMENT-OPERATION-SCHEMA.md` and the same-hash section of `FINAL-RECOVERY-ARCHITECTURE.md`.

## D4. Feature flag

`DocumentStorageControl.FeatureEnabled` defaults to off at schema version 1.

| Flag | Open groups | What a file save does |
| --- | --- | --- |
| Off | None | Today's promote-and-delete path. |
| Off | One or more | The legacy path does not run. The processor drains groups this build understands. The new save rolls back. |
| On | Any | The save uses the journal. |

Turning the flag off with an open group does not discard the group and does not delete its files through the legacy path. Completed groups stay in place. Applied in the version section of `FINAL-RECOVERY-ARCHITECTURE.md` and in `IMPLEMENTATION-PHASES.md`.

## D5. Administrator alert

`NeedsManualAttention` inserts `DocumentOperationAlert` in the same transaction. The row stays after it is resolved. Startup lists unresolved alerts and does not delete files. `UsersPage` lists them on load (`UsersPage.xaml.cs:25`). The navigation button is shown only to an administrator (`MainWindow.xaml.cs:32`, `AccessGuard.RequireAdmin` at `AppRoles.cs:67–70`). A transient toast is not the record.

## D6. No purge in the first release

Completed groups, items, audit rows, and resolved alerts are not deleted by a retention job. Archival is deferred. No duration is chosen here.

## Corrections this review applied

The five mandatory corrections are specified in the design documents and checked window by window in `RECOVERY-CRASH-WINDOW-REVIEW.md`.

1. `FinalRelativePath` is committed before the copy, and a retry uses that path.
2. The lease is renewed, and `LeaseVersion` is matched before every state change and every destructive filesystem call. Two processes are fenced.
3. Interview file work and employee hard delete share the employee aggregate lock.
4. A committed active reference is never a `_staging/` path. New employee files omit `PersonFile` until step 5 because `FileAddress` cannot be null.
5. A journal-aware build reads `SchemaVersion` at startup and will not run the legacy file workflow while an open group exists or while the schema is newer than the build.
