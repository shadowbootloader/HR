# TASK-RECOVERY-P2.1 review

Final status: `READY FOR ARCHITECT REVIEW`

## Git

- Code branch: `recovery-p2-1/journal-gate` (local only, not pushed)
- Code commit: `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- Code parent: `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- `recovery-p1-1-2/sql-isolation-hardening` remains `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- `git diff --check ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa..2be762a8f0626c5a5afd0f41e307b7aba4c270b6` is clean
- `git status --short` on the code branch is empty

```
 HR.Core/Services/Files/DocumentOperationTransitions.cs | 209 ++++++++++
 HR.Core/Services/Files/DocumentRecoveryGate.cs         |  81 ++++
 HR.Tests/DocumentOperationTransitionTests.cs           | 458 +++++++++++++++++++++
 3 files changed, 748 insertions(+)
```

## What the code does

`DocumentRecoveryGate.Decide` takes the schema, the flag, one owner, and the set of owners that have an open group. It does not use a global count.

- `Refuse` when `SchemaVersion` is not exactly `1`, including null, `0`, negative, and `2` or higher.
- `Refuse` when the owner kind is not exactly `Employee` or `Department`, or the id is missing. That path cannot return `Legacy`.
- `Refuse` when the open-group set is null, or when schema is `1`, the owner is valid, no group is open, and the flag is null.
- `Drain` when schema is `1` and this owner is in the open set, whether the flag is true, false, or null.
- `Journal` when schema is `1`, the flag is true, and this owner has no open group.
- `Legacy` only when schema is `1`, the flag is false, and this owner has no open group.

An open group for employee A does not drain employee B, and it does not drain a department that happens to use the same id text.

`DocumentOperationTransitions` uses the state, kind, and action strings from the Phase 1 check constraints. `Promote` begins at `AwaitingPromotion`. `PhysicalDelete` begins at `DeletionCommitted` and cannot begin at `AwaitingPromotion`. Ordinary publication is `AwaitingPromotion -> Promoted -> ReferenceSwitched`. `AwaitingPromotion -> ReferenceSwitched` is accepted only when all seven same-hash conditions hold, and it is rejected when any one of them is false. A `_staging/` active reference is also rejected. Other processor transitions require `LeaseVersionMatches`. The only operator exits from `NeedsManualAttention` are `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`. A group closes only when it has at least one item and every item is `Completed`.

No service, entity, context, migration, or startup file was changed. The flag seed is untouched. Nothing connects to SQL.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 350 passed, 17 skipped, 0 failed, 367 total.
- The new class is 63 tests, all passed, none skipped.
- `SqlServerFixture` did not open a connection. The recovery migration test skipped.

## Findings

No blocker. No important defect.

Deferred, by scope: the gate and the transitions are not called by `EmployeeService`, `DepartmentService`, `DocumentLinkService`, or startup. Publication, leases, and SQL writes are later tasks. Processor transitions other than the same-hash jump still require `LeaseVersionMatches`. The same-hash jump itself is gated only by the seven conditions, plus the separate refusal of a `_staging/` reference.

## Safety

No SQL connection. No migration. `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were not set. `SqlServerFixture` was not run. The code branch was not pushed. No pull request and no merge. The review package is the only branch pushed, and its parent is `19d34c005fe3c76df2b0d0dd775ecd356c87a449`.
