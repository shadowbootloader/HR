# DI fixture identity fix report — TASK-MORGAN-DI-FIXTURE-IDENTITY-FIX-003

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/sql-fixture-safety-hardening-003` |
| Exact parent | `46e46f88c46c28d9622bd3df1debf78825737347` |
| Implementation commit | `1dd90c9a1a8f585ab58f9578b6d6589e360f6497` |
| Independent review read first | `893152b2ce57c19cf97d432114400bbde79e14cf:docs/di-grok-c-review-003/DI-FIXTURE-HARDENING-INDEPENDENT-REVIEW.md` |
| Assigned finding | Residual **I-1** machine-identity short-circuit |
| SQL execution | None. No SQL Server, no LocalDB, no migrations, no schema scripts, no `Personnel` access. |
| Pull request / merge | None. |

## Scope

This change closes residual IMPORTANT finding **I-1** from the independent review of `46e46f88`: the unsafe machine-identity short-circuit in `SqlFixtureSafety.AssertServerIdentity`.

The implementation commit contains only `HR.Tests/` fixture and test sources. Recovery, `FeatureEnabled`, application DI architecture, `HR/`, `HR.Core/`, `HR/DB/`, and migrations were not modified.

Verified:

- `git rev-parse 1dd90c9a1a8f585ab58f9578b6d6589e360f6497^` = `46e46f88c46c28d9622bd3df1debf78825737347`
- `git diff --name-only 46e46f88c46c28d9622bd3df1debf78825737347` lists only `HR.Tests/` paths

## Changed files

Implementation commit `1dd90c9a1a8f585ab58f9578b6d6589e360f6497` (parent `46e46f88c46c28d9622bd3df1debf78825737347`):

- `HR.Tests/SqlFixtureSafety.cs`
- `HR.Tests/DisposableSqlCatalog.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/SqlFixtureSafetyTests.cs`
- `HR.Tests/SqlFixtureIdentityTests.cs`

This report commit adds only:

- `docs/di-fixture-safety-hardening-003/DI-FIXTURE-IDENTITY-FIX-REPORT.md`

## Removed short-circuit

On parent `46e46f88`, `AssertServerIdentity` (`HR.Tests/SqlFixtureSafety.cs`) ignored a machine mismatch when **either** the reported `MachineName` **or** the machine part of the expected identity was an allowlisted local host (`localhost`, `127.0.0.1`, `::1`, `(local)`, `.`). That disjunction was:

```
!MachineNameEqualsExpected &&
!MachineNameEqualsServerNameMachine &&
!IsAllowlistedLocalHost(actualMachine) &&
!IsAllowlistedLocalHost(expectedMachine)
```

The last two terms were the short-circuit. They are removed. A machine mismatch now always fails closed. Local aliases are never accepted as proof of machine identity.

`ValidateExpectedServerIdentity` previously required only a non-empty string of length ≥ 2. It now rejects local-alias identities before any connection is opened, including through `EvaluateSetup` for both the legacy and DI lifetime fixtures.

## Tightened identity rules

The same rules apply to initialization and cleanup.

### Before connect — `ValidateExpectedServerIdentity`

Rejected expected identities:

- missing, empty, whitespace, or length &lt; 2
- protocol, port, or pipe forms (`tcp:`, `lpc:`, `np:`, `admin:`, comma ports, `/`)
- machine portion that is a local alias: `localhost`, `.`, `(local)`, `127.0.0.1`, `::1`, `[::1]`, `0:0:0:0:0:0:0:1`, other loopback/unspecified IP addresses, and `(localdb)`
- named-instance suffixes that fail the existing instance-name pattern
- `LOCALDB#...` values that also carry a separate `\instance` suffix

Accepted expected identities are the real SQL Server names, for example `DEVBOX`, `DEVBOX\SQLEXPRESS`, `DEVBOX\MSSQLLocalDB`, or LocalDB automatic `LOCALDB#A1B2C3D4`. Connection strings may still use allowlisted loopback or `(localdb)\InstanceName` data sources. Those aliases remain connection hosts only; they are not identity proof.

### After connect — `AssertServerIdentity`

Required reported fields:

- `@@SERVERNAME`
- `SERVERPROPERTY('ServerName')`
- `SERVERPROPERTY('MachineName')`

Rejected as incomplete or unverifiable:

- any of those three fields missing, empty, or whitespace
- whitespace-only `SERVERPROPERTY('InstanceName')`

Consistency checks:

- `@@SERVERNAME` must equal `SERVERPROPERTY('ServerName')`. A rewritten or spoofed `@@SERVERNAME` is rejected.
- The expected identity must equal that agreed `ServerName`. Matching only one of the two reported names is no longer enough.
- Reported `MachineName`, the machine part of `@@SERVERNAME`, the machine part of `ServerName`, and the machine part of the expected identity must not be local aliases.
- For ordinary default and named instances, `MachineName` must equal the machine part of both the expected identity and `ServerName`.
- Default-instance expected identity requires empty `InstanceName`. Named-instance expected identity requires `InstanceName` to be present and equal to the expected instance.
- LocalDB automatic identity `LOCALDB#...`: `@@SERVERNAME`, `ServerName`, and the expected identity must all be that same `LOCALDB#...` value; `MachineName` must be a real non-alias machine name and must not itself be `LOCALDB#...`; a reported `InstanceName`, when present, must match the instance-name pattern. `(localdb)\InstanceName` remains a connection data source only.

### Connected initialize/cleanup gate — `AssertConnectedServerIdentity`

`DisposableSqlCatalog.ReadAndAssertServerAsync` is the shared identity reader for both `InitializeAsync` and `DisposeAsync`. It now calls `AssertConnectedServerIdentity`, which:

1. Runs the strict `AssertServerIdentity` rules above.
2. Re-validates that the open connection data source is still an allowlisted local host.
3. Requires reported `MachineName` to equal this computer's machine name.

That last check makes loopback tunnel, port-forward, and hosts-file redirect scenarios fail closed even when the operator copies the remote server's real `@@SERVERNAME`. A connection that arrives through `localhost,1433` or `127.0.0.1,1433` but is answered by a different machine is rejected.

`AssertInitializationServerIdentity` and `AssertCleanupServerIdentity` are wrappers around the same `AssertConnectedServerIdentity` path.

Cleanup additionally:

- re-validates the expected identity captured at creation time
- re-reads identity through `ReadAndAssertServerAsync`
- still requires the cleanup fingerprint to match the fingerprint captured at creation (`AssertServerFingerprint`)

## Regression test coverage

All new identity tests are offline and never open a SQL connection.

| Required category | Coverage |
| --- | --- |
| Local aliases rejected as expected identity | `SqlFixtureIdentityTests.LocalAliases_AreRejectedAsExpectedServerIdentity` and `SqlFixtureSafetyTests.LocalAliasExpectedIdentity_FailsClosedBeforeConnect` cover `localhost`, `.`, `(local)`, `127.0.0.1`, `::1`, `[::1]`, `0:0:0:0:0:0:0:1`, `localhost\SQLEXPRESS`, `.\SQLEXPRESS`, `(localdb)\MSSQLLocalDB`, and protocol/port forms. Rejection is asserted in `ValidateExpectedServerIdentity`, both `EvaluateSetup` entry points, `AssertServerIdentity`, and the initialize/cleanup wrappers. |
| Rewritten / mismatched `@@SERVERNAME` vs `SERVERPROPERTY('ServerName')` | `RewrittenOrMismatchedServerNameFields_AreRejected` covers rewritten `@@SERVERNAME`, rewritten `ServerName`, local-alias reported names, and named-instance disagreement. |
| Loopback tunnel / port-forwarding | `LoopbackTunnelOrPortForward_FailsClosed` covers `localhost`, `localhost,1433`, `127.0.0.1`, `127.0.0.1,1433`, `[::1],1433`, and `localhost\SQLEXPRESS` when the caller supplies a local alias or the answering server reports a different machine. |
| Matching vs mismatching machine identities | `RealMachineIdentity_IsAcceptedWhenReportedFieldsAgree`, `MismatchingMachineOrServerIdentity_IsRejected`, and `LocalDbNamedAndAutomaticIdentities_AreMatchedStrictly` cover default instances, named instances, LocalDB `Machine\MSSQLLocalDB`, and LocalDB automatic `LOCALDB#...`. |
| Missing, whitespace, or ambiguous fields | `MissingOrWhitespaceIdentityFields_AreRejected` and `AmbiguousInstanceIdentity_IsRejected` cover null/empty/whitespace `@@SERVERNAME`, `ServerName`, `MachineName`, and `InstanceName`, plus default/named instance disagreement. |
| Identical initialize and cleanup validation | `InitializationAndCleanup_EnforceIdenticalIdentityRules` runs the same success and failure inputs through both wrappers and asserts `DisposableSqlCatalog` still uses one `ReadAndAssertServerAsync` path for initialize and cleanup. |

Existing protections remain in place and were re-executed offline: `Personnel` catalog rejection, Failover Partner / attach / alias destination checks, parallel-collection isolation, ownership-marker fail-closed behavior, and SQL scanner checks.

## Validation

SQL environment variables and opt-in tokens were unset for every command: `HR_TEST_SQL`, `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL_SERVER_IDENTITY`, `HR_DI_LIFETIME_SQL`, `HR_DI_LIFETIME_SQL_OPT_IN`, `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`, `PERSONNEL_CONNECTION`, `HR_PERSONNEL_CONNECTION`.

### Builds

```
dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
```

Result: **Build succeeded. 0 Warning(s), 0 Error(s).**

```
dotnet build -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

Result: **Build succeeded. 0 Warning(s), 0 Error(s).**

### Complete offline suite

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build
```

| Result | Count |
| --- | --- |
| Passed | 387 |
| Failed | 0 |
| Skipped | 26 |
| Total | 413 |

The 26 skipped tests are the SQL collection facts. **SQL tests: NOT RUN.** No SQL Server or LocalDB connection was opened.

### Focused identity / safety classes

| Class | Passed | Failed | Skipped | Total |
| --- | --- | --- | --- | --- |
| `SqlFixtureIdentityTests` | 47 | 0 | 0 | 47 |
| `SqlFixtureSafetyTests` | 79 | 0 | 0 | 79 |
| `SqlFixtureHardeningTests` | 62 | 0 | 0 | 62 |
| `DiLifetimeSqlFixtureSafetyTests` | 13 | 0 | 0 | 13 |
| Combined filter of the four classes | 188 | 0 | 0 | 188 |

## Remaining findings from `893152b2ce57c19cf97d432114400bbde79e14cf`

Residual **I-1** machine-identity short-circuit is closed by this implementation. Failover Partner / alias rejection from the same I-1 family was already closed on `46e46f88` and remains closed.

Still open or deferred, unchanged by this task:

| ID | Class | Status |
| --- | --- | --- |
| I-3 residual | IMPORTANT | Create-without-marker still leaves a unique catalog and refuses drop. Manual recovery remains required. |
| I-4 residual | IMPORTANT | Schema safety remains a scanner, not a T-SQL parser. |
| I-5 | IMPORTANT | Offline lifetime tests still prove disposal mainly on the HierarchyId failure path. |
| I-6 | IMPORTANT | Offline cross-service tests still do not reach document/assessment collaborators. |
| I-7 | IMPORTANT | Nested factory coverage is still EmployeeService-heavy. |
| I-8 | IMPORTANT | UI creation-site audit remains a narrow source scan. |
| I-10 | IMPORTANT | Safety tests still do not run live fixture initialize/dispose. |
| I-11 | IMPORTANT | Parameterless production constructors still fall back to `Personnel`. |
| I-12 | IMPORTANT | SQL collections still share one catalog for the process. |
| D-1 | DEFERRED | 26 SQL tests and live fixture initialize/dispose were not executed. |
| D-2 | DEFERRED | Abrupt testhost termination cannot guarantee drop. |
| D-3 | DEFERRED | Historical destructive commit `8c99691` remains on `origin/di/lifetime-tests-001`. |
| D-4 | DEFERRED | `GO n` and comment-on-GO-line cases are approximated. |

N-1 remains closed. This task did not execute LocalDB, did not authorize a live SQL run, and did not change the review's first-run conditions except that operators must now supply a real server identity and the fixture itself rejects local-alias identity values.

## Attestation

- No SQL Server or LocalDB connection was opened.
- `Personnel` was not accessed.
- No migration or schema change was made.
- `FeatureEnabled` was not changed.
- Recovery and application DI architecture were not changed.
- No pull request was created.
- No merge was performed.
- No existing branch or commit was modified.
- Only branch `di/sql-fixture-safety-hardening-003` is intended for push.
