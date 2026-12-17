# TASK-RECOVERY-P2.2.2 review

Final status: `READY FOR CHIEF ARCHITECT REVIEW`

This package does not claim architect approval.

## Git

- Code branch: `recovery-p2-2-2/idempotency-isolation` (local only, not pushed)
- Code commit: `32d4fe0554e4ed1d13d1c0bef02c0f9ef9316e7a`
- Code parent: `f5d514e62de3ca150b553e0dea7fa8475c4deff6`
- `recovery-p2-2-1/processor-hardening` remains `f5d514e62de3ca150b553e0dea7fa8475c4deff6`
- `recovery-p2-2/sql-journal-processor` remains `a7b55f7aee28ddd27f53ca70b31c07cd81728937`
- `recovery-p2-1-1/audit-corrections` remains `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`
- `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- `git diff --check` on the commit is clean

## Changed files

- `HR.Core/Services/Files/DocumentJournalProcessor.cs`
- `HR.Tests/DocumentJournalProcessorTests.cs`

No schema, migration, DI, UI, or feature-flag change.

## Finding N1

The pre-insert read already refused another owner (`DocumentJournalProcessor.cs` before this commit, `SameOwner`). The unique-index path returned `Idempotent` for any `IdempotencyExists` winner and handed back that group id.

`DocumentOperationGroup` identity columns are `IdempotencyKey`, `OwnerKind`, and `OwnerId`. The key is already how the winner was found. The existing comparison trims the request and compares `OwnerKind` and `OwnerId` with ordinal equality. It does not compare lease, rowversion, open flag, or timestamps. Those change during a real replay and are not identity.

There is no operation-kind column on the group. `JournalBeginItem.Kind` is stored on each item. The pre-insert path did not compare item kind, slot, or paths. A same-key, same-owner retry with a different payload still returns the original group. This fix does not add that comparison.

## Fix

Both paths call `Replay` (`DocumentJournalProcessor.cs:45` and `:76`). `Replay` (`:322-331`) calls `SameRequest` (`:333-335`). A match returns `Idempotent` with the winner. A mismatch returns `IdempotencyConflict` and does not copy the winner's group id. `SameRequest` is the previous `SameOwner` check, unchanged:

- `OwnerKind` equals the trimmed request, ordinal
- `OwnerId` equals the trimmed request, ordinal

Item kind, slot, and paths stay out of the check, matching the pre-insert contract. The comment at `:317-321` records that inspection.

## Tests

`IdempotencyRaceStore` (`DocumentJournalProcessorTests.cs:469`) returns null from `FindGroupByIdempotencyAsync` and `IdempotencyExists` from `InsertGroupAsync`. Each test asserts one read and one insert, so the result comes from the unique-index branch. This store is not SQL Server and does not run two sessions.

- `IdempotencyExists_with_the_same_owner_returns_that_group` (`:331`): padded `Employee` / `emp-a` matches the stored owner. Status `Idempotent`. `GroupId` is the winner.
- `IdempotencyExists_for_another_owner_kind_does_not_return_that_group` (`:344`): winner is `Department`. Status `IdempotencyConflict`. `GroupId` is null.
- `IdempotencyExists_for_another_owner_id_does_not_return_that_group` (`:357`): winner is `emp-b`. Status `IdempotencyConflict`. `GroupId` is null.
- `IdempotencyExists_with_a_different_item_kind_keeps_the_original_group` (`:370`): winner item is `PhysicalDelete`, request item is `Promote`, same owner. Status `Idempotent`. `GroupId` is the winner. This records that item kind is not an identity field.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL connection, no migration, and `SqlServerFixture` was not run. `FeatureEnabled` is still seeded false and this commit does not write it.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 391 passed, 17 skipped, 0 failed, 408 total.

The 17 skips are the existing `HR_TEST_SQL` fixture tests and `RecoveryJournalSqlMigrationTests`, which returns before connecting when `HR_TEST_SQL_RECOVERY` is unset.

## Not verified on SQL Server

The race store forces the `IdempotencyExists` branch. It does not insert two sessions against `IX_DocumentOperationGroup_IdempotencyKey`. A real unique-index collision, the detach, and the reread of the winning row remain unverified on SQL Server.

## Final status

`READY FOR CHIEF ARCHITECT REVIEW`
