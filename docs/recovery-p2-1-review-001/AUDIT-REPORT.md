# TASK-RECOVERY-P2.1-REVIEW-001

Verdict: `APPROVE WITH NON-BLOCKING FINDINGS`

Counts: Blocker 0, Important 2, Deferred 3.

Reviewed read-only at `recovery-p2-1/journal-gate` `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`, parent `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`. The state machine compared is `7ebade3108a28ff94fc15e000ac083eb034f5d72` `docs/di-007-8-4/DOCUMENT-OPERATION-STATE-MACHINE.md`. No source file was edited.

## Git and scope

- Branch `recovery-p2-1/journal-gate`
- HEAD `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`
- HEAD^ `ecbbe6d63fe06ac55d5f9c40f87f69dc46f518fa`
- `recovery-p1-1-2/sql-isolation-hardening` is still that parent
- `git diff --check` is clean
- `git status --short` was empty before and after the build and the offline tests

```
 HR.Core/Services/Files/DocumentOperationTransitions.cs | 209 ++++++++++
 HR.Core/Services/Files/DocumentRecoveryGate.cs         |  81 ++++
 HR.Tests/DocumentOperationTransitionTests.cs           | 458 +++++++++++++++++++++
 3 files changed, 748 insertions(+)
```

Those are the only three paths. No DI, startup, entity, `DbContext`, migration, `.csproj`, package, UI, or `RecoverySqlGuard` change.

## Gate

`DocumentRecoveryGate.Decide` (`DocumentRecoveryGate.cs:14-39`) matches the four-outcome table for canonical inputs.

- `schemaVersion != 1` returns `Refuse` at `:21-22`, before the flag or the open set is read. That includes `0`, negatives, `2`, `int.MinValue`, and `int.MaxValue`. A null schema is `Refuse` (`:68` of the tests calls it).
- Schema `1` and this owner present in the open set returns `Drain` at `:30-31`, before `FeatureEnabled` is read. True, false, and null all drain. `DocumentOperationTransitionTests.cs:24-31` and `:99-107`.
- Schema `1`, flag true, owner absent returns `Journal` (`:33-34`).
- Schema `1`, flag false, owner absent returns `Legacy` (`:36-37`).
- A null flag with no open group, a null open set, a blank owner, a lowercase `employee`, and `Interview` return `Refuse` (`:27-28`, `:63-64`, tests `:72-95`). None of those return `Legacy`.

The open-group check is the membership of this `(Kind, Id)` (`:42-50`). Employee A in the set drains A and does not drain B (`DocumentOperationTransitionTests.cs:34-39`). The same id text with kind `Department` is not the employee (`:42-51`). There is no integer count of all open groups.

## Transitions

Strings match the Phase 1 checks: states `:13-18`, kinds `:10-11`, operator actions `:20-23`.

`TryBegin` (`:25-33`) accepts `Promote` only at `AwaitingPromotion` and `PhysicalDelete` only at `DeletionCommitted`. A promote item cannot start at `DeletionCommitted`. A delete item cannot start at `AwaitingPromotion` or `Promoted`. Tests `:215-240`.

Ordinary publication is `AwaitingPromotion -> Promoted` (`:111-118`) and then `Promoted -> ReferenceSwitched` (`:132-141`). The second step requires a begun transaction, the exclusive lock, the file, a matching hash, and an updated reference, and it rejects a changed final path or a `_staging/` reference. Tests `:169-202`.

The same-hash jump is a separate edge (`:41-42`, `:123-128`). `SameHashReuseEvidence.Satisfied` (`:169-176`) is the conjunction of the seven conditions: transaction begun, exclusive path lock, file exists, hash matches, `FinalPathSetToCandidate`, `ActiveReferenceUpdated`, and `NoSecondLiveDocument`. Each flag is its own field. Setting any one false makes `Satisfied` false and `TryApply` reject (`DocumentOperationTransitionTests.cs:121-145`). All seven true accepts, including when `LeaseVersionMatches` is false (`:149-155`). A `_staging/` reference rejects the jump (`:159-165`). The function returns `Reject()` with a null state, so a failed check does not report a new path. It does not run a transaction, so rollback is the caller's job.

`ReferenceSwitched -> DeletionCommitted` requires `OldPathRecorded` (`:56-57`). `ReferenceSwitched -> Completed` requires `NoPreviousPath` and not `OldPathRecorded` (`:59-62`). `DeletionCommitted -> Completed` requires `DeleteTargetClear` and not `CommittedRowStillStoresPath` (`:64-66`). Tests `:242-275`.

`NeedsManualAttention` is reached only from `AwaitingPromotion`, `Promoted`, `ReferenceSwitched`, or `DeletionCommitted`, and only when `ManualAttentionRequired` (`:145-153`). `Completed` does not move (`:292-299`). A raw `TryApply` out of `NeedsManualAttention` is rejected (`:379-385`).

`TryOperator` (`:72-90`) allows only `RetryPromotion`, `ConfirmPromoted`, and `RetryPhysicalDelete`, and only from `NeedsManualAttention`. `ForceCompleted`, `CloseGroup`, `Retry`, empty, and null are rejected (`:323-335`). `RetryPromotion` needs a staged file or a stored final file whose hash matches. `ConfirmPromoted` needs both the file and the hash. Tests `:302-375`.

`CanCloseGroup` (`:97-108`) rejects null, empty, `NeedsManualAttention`, `AwaitingPromotion`, and any value other than `Completed`. A list of only `Completed` returns true. Test `:389-407`.

## Test quality

The assertions check the decision or the resulting state, not merely that a call returned. The seven-condition theory constructs one false flag at a time and asserts both `Satisfied` and a rejected `TryApply`. Owner isolation uses one shared open set and three decisions. Invalid owners assert `Refuse`, not only "not Legacy".

Gaps that do not hide a wrong branch for the cases they do cover:

- Schema extremes `int.MinValue` and `int.MaxValue` are not in the theory at `:54-59`. The code path is the same `!= 1` check.
- Ordinary publish sets `PublishedWithoutReplace`, `PublishedFileExists`, and `PublishedHashMatches` together (`:443-445`). No test clears just one of them. The reference step does clear the hash (`:184-191`).
- A null element inside a non-empty item list is not asserted. `CanCloseGroup` treats it as not `Completed`.

## Findings

### Important

1. Open-group keys are not canonicalized. `TryCanonicalOwner` trims the subject (`DocumentRecoveryGate.cs:61-62`). `OwnerIsOpen` compares the open-set kind and id with `==` and does not trim (`:48`). `Decide(1, false, "Employee", "abc", [new DocumentRecoveryOwner("Employee", "abc ")])` does not match, then returns `Legacy` at `:36-37`. The same miss with the flag true returns `Journal` instead of `Drain`. Canonical equal keys are correct. The correction is to canonicalize both sides, or to compare the raw subject and not trim only one side.

2. `RetryPhysicalDelete` is fail-open on the zero value. `OperatorEvidence.LiveReferenceStoresPath` defaults to false (`:198-202`). `TryOperator` accepts the action when that flag is false (`:87-88`). `new OperatorEvidence()` from `NeedsManualAttention` therefore returns `DeletionCommitted` without a recorded live-reference check. `RetryPromotion` and `ConfirmPromoted` reject that same default. The explicit `true` case is rejected (`DocumentOperationTransitionTests.cs:368-375`). The correction is a separate "the query was run" flag that defaults to false and is required before the action is accepted.

### Deferred

1. The same-hash jump does not read `LeaseVersionMatches` (`DocumentOperationTransitions.cs:41-42` and `:123-128`). `The_seven_conditions_alone_allow_the_same_hash_jump` (`DocumentOperationTransitionTests.cs:149-155`) locks that in. The seven conditions themselves are not conflated. The state machine also says a state update whose `LeaseVersion` does not match updates zero rows. This pure function was authorized to treat the seven flags as sufficient. The processor in a later task must still refuse the SQL update when the lease does not match. `LeaseOwner` and an unexpired `LeaseUntil` are not evidence fields yet.

2. The seven flags do not compute a hash, take `sp_getapplock`, or commit. Atomicity and "a failed check leaves the journal item" are properties of the future transaction, not of this method. `Reject()` returns a null state and does not invent a new `FinalRelativePath`.

3. `TryApply` does not consult `Kind`. After `TryBegin`, a caller who passes `AwaitingPromotion` can publish even if the item was created as `PhysicalDelete`. No service calls this type yet.

## Build and tests

`HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` were unset.

- `dotnet build -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true`: 0 warnings, 0 errors.
- `dotnet test -p:EnableWindowsTargeting=true`: 350 passed, 17 skipped, 0 failed, 367 total.

No SQL connection, no migration, and `SqlServerFixture` did not open a connection. The recovery migration test skipped. After the run, `git status --short` was empty and HEAD was still `2be762a8f0626c5a5afd0f41e307b7aba4c270b6`.

## Verdict

`APPROVE WITH NON-BLOCKING FINDINGS`

No blocker. The two Important findings should be corrected before a service calls the gate or `TryOperator`. They do not justify rejecting the decision table for canonical owners and explicit evidence.
