# TASK-RECOVERY-P2.2.2-REVIEW-001

Verdict: `APPROVE`

Findings: Blocker 0, Important 0, Deferred 0

Final status: `READY FOR CHIEF ARCHITECT DECISION`

This is an independent read of `recovery-p2-2-2/idempotency-isolation` at `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`, parent `f5d514e62de3ca150b553e0dea7fa8475c4deff6`. The diff is two files: `HR.Core/Services/Files/DocumentJournalProcessor.cs` and `HR.Tests/DocumentJournalProcessorTests.cs`. The review package was not used as proof. No source file was edited. No build, test, or SQL Server command was run.

## Owner isolation

The `IdempotencyExists` branch now uses the same comparison as the pre-insert replay.

- Pre-insert: `DocumentJournalProcessor.cs:43-45` calls `Replay`.
- Unique-index result: `:75-76` calls `Replay` only when `written.Value` is not null.
- `Replay` (`:322-331`) calls `SameRequest` (`:333-335`).
- `SameRequest` is the previous `SameOwner` body: ordinal equality of `OwnerKind` and `OwnerId` against the trimmed request.

A match returns `Idempotent` through `FromGroup` (`:438-449`), which copies `GroupId`, `LeaseVersion`, and `RowVersion`. A mismatch returns `JournalCommandResult.Of` (`:329`, `:435-436`). `Of` sets status and decision only. It does not set `GroupId`, `LeaseVersion`, `RowVersion`, or `ItemState`. A mismatched owner cannot receive the winning group's id, rowversion, lease version, or item state from this method.

## Normalization

`SameRequest` trims only the request. It does not trim the stored owner. It uses `StringComparison.Ordinal`. It does not call `DocumentRecoveryGate.TryCanonicalOwner`.

That matches the pre-insert contract this patch replaced. `TryCanonicalOwner` (`DocumentRecoveryGate.cs:57-71`) trims both sides, rejects blank values, and accepts only `Employee` or `Department`. `BeginAsync` already returns `Refused` when `Decide` is `Refuse` (`DocumentJournalProcessor.cs:39-40`), so `Replay` is not reached for a blank or non-canonical request. A stored owner that is null, blank, padded, or differently cased fails `SameRequest` and becomes `IdempotencyConflict` with no group payload. `string.Equals` does not throw on a null stored value.

## Null winner

`IdempotencyExists` with a null value does not call `Replay` (`:75`). The next line returns `Refused` (`:77-78`). No winner field is copied.

## Item kind

Keeping `Idempotent` when the item kind differs is the existing contract. It is not a new rule.

`DocumentOperationGroup` (`DocumentRecovery.cs:15-28`) has `IdempotencyKey`, `OwnerKind`, and `OwnerId`. It has no operation-kind column. `Kind` is on `DocumentOperationItem` (`:36`). The unique index is on `IdempotencyKey` alone (`20261216222427_JournalSchema.cs:180-184`). The pre-insert path at parent `f5d514e` compared owner kind and owner id and then returned the stored group. It did not compare item kind, slot, or paths. This patch puts that same comparison in `SameRequest` and uses it for both paths (`DocumentJournalProcessor.cs:317-335`). A same-key, same-owner request with a different item kind still receives the original group.

## Tests

`IdempotencyRaceStore` (`DocumentJournalProcessorTests.cs:469-494`) returns null from `FindGroupByIdempotencyAsync` and `IdempotencyExists` plus the preset winner from `InsertGroupAsync`. Each new test asserts one read and one insert (`:337-338`, `:350-351`, `:363-364`, `:376-377`). A pre-insert hit would return before insert, so `Inserts` would stay 0. These tests do exercise the `IdempotencyExists` branch.

- Same owner, including a padded request (`:331-341`): `Idempotent`, winner `GroupId`.
- Other `OwnerKind` (`:344-354`): `IdempotencyConflict`, `GroupId` null.
- Other `OwnerId` (`:357-367`): `IdempotencyConflict`, `GroupId` null.
- Other item kind, same owner (`:370-381`): `Idempotent`, winner `GroupId`.

The conflict tests do not assert `RowVersion` and `LeaseVersion`. `Of` leaves both null, so the code does not leak them. The store comment at `:465-468` says this is not two SQL sessions. That statement is accurate. Nothing in this patch executes or claims a unique-index race on SQL Server.

## Regressions

The pre-insert result for a match is still `Idempotent` with the stored group. The pre-insert result for a different owner is still `IdempotencyConflict` without that group. `DuplicateOpenOwner` is still `Drain` (`:73-74`). A null insert value is still `Refused` (`:77-78`). The gate, schema, and feature flag are untouched. The diff does not change item-kind behavior.

## SQL Server

Still unverified, and unchanged by this patch: two sessions hitting `IX_DocumentOperationGroup_IdempotencyKey`, detach of the failed insert, and the reread that produces `IdempotencyExists`. The new tests force that status from a fake store.

## Confirmation

No source file was modified. No `dotnet build` or `dotnet test` was run. No SQL Server connection, migration, or `SqlServerFixture` was used. `recovery-p2-2-2/idempotency-isolation` remains `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`. `recovery-p2-2-1/processor-hardening` remains `f5d514e62de3ca150b553e0dea7fa8475c4deff6`. `recovery-p2-2/sql-journal-processor` remains `a7b55f7aee28ddd27f53ca70b31c07cd81728937`. `recovery-p2-1-1/audit-corrections` remains `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`. `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`.

## Verdict

`APPROVE`

## Final status

`READY FOR CHIEF ARCHITECT DECISION`
