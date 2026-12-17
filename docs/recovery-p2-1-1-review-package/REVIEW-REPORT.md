# TASK-RECOVERY-P2.1.1 review

Final status: `READY FOR INDEPENDENT RE-REVIEW`

This package does not claim architect approval.

## Git

- Code branch: `recovery-p2-1-1/audit-corrections` (local only, not pushed)
- Code commit: `c053827c7a0ffa7b550874ded2c2fe1db4f10a9d`
- Code parent: `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- `recovery-p2-1/journal-gate` remains `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- `git diff --check 2be762a8f0626c5a5afd0f41e307b7aba4c270b6..c053827c7a0ffa7b550874ded2c2fe1db4f10a9d` is clean

Changed files, and only these files:

```
 HR.Core/Services/Files/DocumentOperationTransitions.cs |  5 +-
 HR.Core/Services/Files/DocumentRecoveryGate.cs         |  4 +-
 HR.Tests/DocumentOperationTransitionTests.cs           | 84 +++++++++++++++++++++-
 3 files changed, 89 insertions(+), 4 deletions(-)
```

## Correction A

`OwnerIsOpen` now runs every open-group entry through the same `TryCanonicalOwner` used for the subject. Trimmed kind and id are compared on both sides. An entry that is null, blank, the wrong case, or not `Employee` or `Department` is skipped. It does not throw and it does not count as an open group. Accepted kinds are unchanged.

`Whitespace_around_an_open_owner_cannot_skip_drain` asserts `Drain` for both flag true and flag false, in both directions: a padded subject against a canonical open entry, and a canonical subject against a padded open entry (`"  Employee  "` / `"  emp-1  "` versus `"Employee"` / `"emp-1"`).

`A_malformed_open_entry_does_not_drain_and_does_not_throw` keeps a valid flag-off owner at `Legacy` when every open entry is unusable.

`Employee_a_does_not_drain_employee_b_or_the_same_department_id` asserts employee `emp-a` drains, employee `emp-b` stays `Legacy`, and department `emp-a` stays `Journal`.

## Correction B

`OperatorEvidence` now has `LiveReferenceCheckExecuted`, default `false`. `RetryPhysicalDelete` is accepted only when that flag is true and `LiveReferenceStoresPath` is false. The `NeedsManualAttention` source state and the three action names are unchanged.

Tests:

- `Retry_physical_delete_rejects_the_default_evidence` asserts not accepted and a null state.
- `Retry_physical_delete_accepts_when_the_check_ran_and_no_live_reference_stores_the_path` asserts `DeletionCommitted`.
- `Retry_physical_delete_is_rejected_while_a_live_reference_stores_the_path` passes `LiveReferenceCheckExecuted: true` and `LiveReferenceStoresPath: true`, and asserts rejection.
- The existing three-action success case now passes `LiveReferenceCheckExecuted: true`.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset. No SQL connection, no migration, and `SqlServerFixture` was not run.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 356 passed, 17 skipped, 0 failed, 373 total.

## Deferred, not implemented

- SQL `LeaseVersion` enforcement on the same-hash jump.
- `LeaseOwner` and `LeaseUntil` evidence.
- A real SQL transaction, hash, applock, or commit.
- The processor.
- A kind-aware `TryApply`.

P2.2 was not started.

## Final status

`READY FOR INDEPENDENT RE-REVIEW`
