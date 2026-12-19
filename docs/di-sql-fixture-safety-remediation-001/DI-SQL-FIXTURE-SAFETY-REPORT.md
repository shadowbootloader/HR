# DI SQL fixture safety remediation — TASK-DI-SQL-FIXTURE-SAFETY-REMEDIATION-001

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `di/sql-fixture-safety-remediation-001` |
| Exact parent | `b601c840901cad4c00b9f70b95b6a2e0de787db8` |
| Implementation commit | `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2` |
| Independent review source | `93afb5b8ca66bf724ba53c997ad1f04e4bbe068d:docs/di-grok-c-review-001/DI-INDEPENDENT-REVIEW.md` |
| Hardened implementation referenced by the review | `efce1222099447df2d2efaa723c230e63fc041a8` |
| SQL / LocalDB / migrations / `Personnel` access | None |
| PR / merge | None |

This report is the second commit on the branch. The implementation commit contains only `HR.Tests/` fixture and safety-test source.

## 1. Scope confirmation

`git diff --stat b601c840901cad4c00b9f70b95b6a2e0de787db8` after the implementation commit:

```
 HR.Tests/DiLifetimeSqlFixture.cs            |  614 +++-------------
 HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs |   36 +-
 HR.Tests/DiLifetimeSqlServerTests.cs        |   41 +-
 HR.Tests/DisposableSqlCatalog.cs            |  289 ++++++++
 HR.Tests/SqlFixtureSafety.cs                | 1036 +++++++++++++++++++++++++++
 HR.Tests/SqlFixtureSafetyTests.cs           |  260 +++++++
 HR.Tests/SqlServerFixture.cs                |  143 ++--
 7 files changed, 1770 insertions(+), 649 deletions(-)
```

Confirmed unchanged:

- No Recovery files
- No `FeatureEnabled` settings
- No application DI architecture under `HR/` or `HR.Core/`
- No schema scripts under `HR/DB/`
- No existing branch or commit rewritten

## 2. Changed files

Implementation commit `ade90e9d007c3a48ad1e919ee18ca297de0e3fe2`:

- `HR.Tests/SqlServerFixture.cs`
- `HR.Tests/DiLifetimeSqlFixture.cs`
- `HR.Tests/DiLifetimeSqlFixtureSafetyTests.cs`
- `HR.Tests/DiLifetimeSqlServerTests.cs`
- `HR.Tests/DisposableSqlCatalog.cs` (new)
- `HR.Tests/SqlFixtureSafety.cs` (new)
- `HR.Tests/SqlFixtureSafetyTests.cs` (new)

Report commit adds:

- `docs/di-sql-fixture-safety-remediation-001/DI-SQL-FIXTURE-SAFETY-REPORT.md`

## 3. Independent review findings addressed

| ID | Finding | Remediation |
| --- | --- | --- |
| B-2 | Legacy `SqlServerFixture` dropped and recreated `Personnel` when `HR_TEST_SQL` was set, then looked for missing `LastPersonnel.sql` | Fixture now requires a separate opt-in token, creates a unique `HR_TEST_*` catalog, applies `HR/DB/DbScript.sql`, and never drops/alters/creates `Personnel` |
| I-1 | Rewritten DI fixture had no loopback/LocalDB allowlist | Shared `ValidateLocalDataSource` rejects remote hosts and unrecognized aliases before any connection |
| I-2 | DI fixture cleanup was ProcessExit-based, not xUnit-owned | `DiLifetimeSqlFixture` is registered as `ICollectionFixture<DiLifetimeSqlFixture>` on collection `DiLifetimeSql`; ProcessExit teardown was removed |
| I-3 | Create-without-marker left an isolated database and refused drop | Behavior retained and documented: cleanup refuses drop unless this instance wrote the ownership marker |
| I-4 | Schema filters missed unquoted `Personnel.dbo`, `DROP DATABASE`, and dynamic SQL | Shared batch checker strips comments/strings, tokenizes quoted/unquoted identifiers, and rejects database mutation, `USE`, dynamic SQL, and 2/3/4-part `Personnel` references |
| I-10 | Safety tests did not cover identity, loopback, drop guards, or tautological name-message oracle | Focused offline tests now cover those decisions; production-name rejection still asserts the required prefix in the error text and also asserts `Personnel` itself is rejected |
| I-12 | Tautological `Assert.True(first.Count >= 0)` and shared catalog contamination | SQL success test now creates a unique employee and asserts both independent reads return that id; mutating SQL tests already use unique national codes |

B-1 (`8c99691` predecessor fixture) is not present on this parent. The current tree keeps only the successor DI lifetime fixture.

## 4. Old vs new fixture lifecycle

### 4.1 `SqlServerFixture`

Old lifecycle:

1. Any non-empty `HR_TEST_SQL` proceeded.
2. The configured string was rewritten to `master`.
3. If `Personnel` existed it was altered to `SINGLE_USER` and dropped.
4. `CREATE DATABASE Personnel` ran.
5. `LastPersonnel.sql` was required and is absent from the tree.
6. Failures were swallowed into skip reasons after drop/create could already have happened.
7. `DisposeAsync` was a no-op; recreated `Personnel` was left in place.

New lifecycle:

1. Missing/whitespace `HR_TEST_SQL_OPT_IN` skips. `HR_TEST_SQL` alone cannot start setup.
2. Wrong opt-in, missing connection/identity, remote host, or `Personnel` catalog fails closed by throwing.
3. Local-instance allowlist runs before any `SqlConnection` is constructed for setup.
4. After connecting to `master`, server identity is verified and `DB_ID(N'Personnel')` must be null. This is a metadata probe from `master`; the fixture never opens `Personnel`.
5. A unique `HR_TEST_` + 32 hex name is generated. Collision aborts without drop or reuse.
6. `CREATE DATABASE` uses the quoted validated name only.
7. Ownership table `dbo.__HR_TEST_SQL_OWNER` is written immediately after create.
8. `HR/DB/DbScript.sql` is applied on the disposable catalog after skip/reject guards.
9. Existing collection tests continue to use `_sql.PersonnelConnection`, which now holds the disposable catalog connection string. The property name is retained so existing tests did not need a mechanical rename; the catalog is never `Personnel`.
10. `DisposeAsync` re-checks server fingerprint and ownership marker, then drops only that owned catalog.
11. After explicit opt-in, setup/validation failures throw. They are not converted into skipped tests.

### 4.2 `DiLifetimeSqlFixture`

Old lifecycle on the parent:

1. Explicit `HR_DI_LIFETIME_SQL_OPT_IN` already existed.
2. Unique `HR_DI_LIFETIME_*` names, ownership table, and fail-closed cleanup already existed.
3. No local-instance allowlist.
4. Identity matched only `@@SERVERNAME` or `ServerName`; machine name was presence-checked.
5. Schema filters missed unquoted `Personnel` references, `DROP DATABASE`, and dynamic SQL.
6. Static helper constructed the fixture; cleanup was registered on `ProcessExit`.
7. Tests lived on collection `AuthSession`.

New lifecycle:

1. Same dedicated opt-in token, now sharing the local-instance and identity validators.
2. Collection `DiLifetimeSql` owns `ICollectionFixture<DiLifetimeSqlFixture>`.
3. `DiLifetimeSqlServerTests` moved to that collection.
4. Static `DiLifetimeSql` helpers attach to the xUnit-owned instance; ProcessExit teardown is gone.
5. Pre-create and pre-drop identity/fingerprint checks are required.
6. Schema application uses the shared batch splitter and safety checker.
7. Create-without-marker still refuses drop.

## 5. Schema and seed selection

`LastPersonnel.sql` is absent. The tree contains `HR/DB/DbScript.sql` and `HR/DB/Alter-AssessmentLevelSemantics.sql`.

Inspection result:

- Legacy SQL collection tests need lookup seeds with stable ids/titles: `Gender`, `MilitaryStatus`, `MaritalStatus`, `EducationDegree`, `Bank`, `Language`, `InsuranceType`, `Denomination`, `CooperationType`, `FileType`.
- `AuthFlowTests.CreateInitialAdminAsync` requires an empty `AppUser` table.
- DI lifetime `ValidEmployee` uses `GenderId = 2`, `MaritalStatusId = 1`, `InsuranceTypeId = 1`, `CooperationTypeId = 1`.
- `DbScript.sql` contains those lookup seeds.
- `DbScript.sql` also contains production-like operational rows (`AppUser`, `Employee`, `Department`, assessment attempts, documents). Applying the `AppUser` seed would make `AuthFlowTests` fail because the users table would not be empty.

Selected script: `HR/DB/DbScript.sql`.

Application policy:

- Skip standalone `USE [master]` / `USE [Personnel]`, `CREATE DATABASE [Personnel]`, `ALTER DATABASE [Personnel]`, full-text, vardecimal, and `QUERY_STORE` batches.
- Skip operational seed tables that the collection tests do not need and that would break empty-user assumptions: `AppUser`, `UserRole`, `Employee`, `EmployeeSupplement`, `EmployeeSelfAssessment`, `Department`, `Document`, `PersonFile`, `AssessmentAttempt`, `AssessmentAnswer`, `AssessmentAssignment`.
- Apply remaining schema and lookup/catalog batches on the already-open disposable catalog.
- After schema apply, seed `self-sliders` levels if the assessment exists and has no levels. `EnsureSelfAssessmentAsync` can also repair stored levels.

This dependency is resolvable inside fixture code. No production or unrelated test rewrite was required.

## 6. Local-instance validation policy

Validation runs in `SqlFixtureSafety.ValidateLocalDataSource` / `ValidateConfiguredConnection` before any SQL connection is opened.

Allowlisted hosts, case-insensitive:

- `localhost`
- `127.0.0.1`
- `::1` and `[::1]`
- `(local)`
- `.`
- `(localdb)` only when an instance name is present

Allowlisted forms:

- Optional protocol prefixes `tcp:` and `lpc:`
- Optional port `,1`–`,65535`
- Optional named instance `\Instance` matching `^[A-Za-z0-9][A-Za-z0-9_-]{0,127}$`
- LocalDB `(localdb)\InstanceName`
- Named pipes only: `np:\\.\pipe\...`, `np:\\localhost\pipe\...`, `np:\\127.0.0.1\pipe\...`

Rejected, fail closed:

- Remote host names and DNS aliases (`prod-sql`, `sql.example.com`, `isolated-di-lifetime`, `SERVER01\SQLEXPRESS`)
- Non-loopback IPv4 addresses
- `(localdb)` without an instance
- `admin:` protocol aliases
- Remote named pipes
- Empty `DataSource`
- `AttachDbFilename`
- Catalog `Personnel` / `personnel` / `[Personnel]`, quoted or unquoted
- Any catalog other than empty or `master` on the configured string

The configured catalog is then overwritten to `master` for setup and to the generated disposable name for tests. Both rewritten strings are re-checked.

## 7. Explicit opt-in

| Fixture | Opt-in variable | Required value | Connection | Identity |
| --- | --- | --- | --- | --- |
| Legacy collection | `HR_TEST_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_TEST_DATABASE` | `HR_TEST_SQL` | `HR_TEST_SQL_SERVER_IDENTITY` |
| DI lifetime | `HR_DI_LIFETIME_SQL_OPT_IN` | `CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE` | `HR_DI_LIFETIME_SQL` | `HR_DI_LIFETIME_SQL_SERVER_IDENTITY` |

Rules:

- Missing/whitespace opt-in → skip, even if a connection string is present.
- `HR_TEST_SQL` alone → skip.
- Wrong opt-in value → fail closed.
- Opt-in present but connection, identity, local-instance, or catalog checks fail → fail closed / throw.
- `HR_TEST_SQL_RECOVERY` is unused by these fixtures and was left unset.

## 8. Database ownership and cleanup proof

Create path:

1. Validate local instance and expected identity offline.
2. Open `master` only.
3. Read `@@SERVERNAME`, `SERVERPROPERTY('ServerName')`, `SERVERPROPERTY('MachineName')`, `SERVERPROPERTY('InstanceName')`.
4. Require expected identity to match server name or server property after trim/case/protocol normalization.
5. Require machine/instance consistency.
6. Abort if `Personnel` exists on the instance.
7. Generate unique name and abort on collision.
8. `CREATE DATABASE` the quoted validated name.
9. Write exactly one ownership row containing this fixture instance GUID and database name.

Cleanup path:

1. Refuse unless this instance created the database and wrote the marker.
2. Re-open `master`.
3. Re-read identity and require the stored fingerprint to match.
4. Re-read the ownership marker; missing, extra, or mismatched rows refuse drop.
5. `ALTER DATABASE [owned] SET SINGLE_USER WITH ROLLBACK IMMEDIATE` then `DROP DATABASE [owned]`.
6. Confirm `DB_ID` is gone.

Partial initialization:

- If `CREATE DATABASE` succeeds and marker write fails, `_createdByThisFixture` is true and the marker flag is false.
- Cleanup throws and does not drop.
- The leftover catalog keeps the unique prefix and is isolated from `Personnel`.
- Manual cleanup on the disposable test instance is required.

Crash / testhost termination:

- xUnit calls `DisposeAsync` only on orderly collection teardown.
- Process kill, testhost crash, or power loss cannot guarantee drop.
- This remediation does **not** claim crash-safe cleanup.
- Residual leftover catalogs, if any, are uniquely prefixed `HR_TEST_*` or `HR_DI_LIFETIME_*` and are never `Personnel`.

## 9. Schema batch safety

The shared checker:

- Splits `GO` / `GO n` only when the separator is outside comments and string literals.
- Strips `--` and `/* */` comments and `'...'` strings before catalog/mutation scans.
- Skips only standalone database-setup batches and the operational seed tables listed above.
- Rejects remaining `DROP DATABASE`, `ALTER DATABASE`, `CREATE DATABASE`, `SINGLE_USER`, and `USE`.
- Rejects `sp_executesql`, `EXEC(`, `EXECUTE(`, `EXEC @`, and `EXEC '...'`.
- Allowlists only `EXEC sys.sp_addextendedproperty` / `EXEC [sys].[sp_addextendedproperty]`, which `DbScript.sql` uses for column descriptions.
- Detects `Personnel.dbo.X`, `[Personnel].[dbo].[X]`, `"Personnel".dbo.X`, `Personnel..X`, and four-part references.
- Does not treat the column name `PersonnelCode` as a catalog reference.

Offline simulation of the current `DbScript.sql` is covered by `CurrentDbScript_HasNoSurvivingUnsafeBatches`.

## 10. Static scan of `HR.Tests/`

### 10.1 Destructive database operations

| Occurrence | Classification |
| --- | --- |
| `DisposableSqlCatalog.cs` `CREATE DATABASE` + quoted validated name | Guarded fixture helper |
| `DisposableSqlCatalog.cs` `ALTER DATABASE ... SINGLE_USER` + `DROP DATABASE` of quoted owned name | Guarded fixture helper, only after identity + marker proof |
| `SqlFixtureSafety.cs` regexes for `SINGLE_USER`, `sp_executesql`, `EXEC` | Rejected-pattern detectors |
| `SqlFixtureSafetyTests.cs` / `DiLifetimeSqlFixtureSafetyTests.cs` `DROP`/`ALTER`/`CREATE DATABASE`, `EXEC`, `sp_executesql` | Negative test cases or skip samples |
| `SqlFixtureSafetyTests.cs` `EXEC sys.sp_addextendedproperty` | Allowlisted safe batch sample |
| C# `ExecuteAsync` / `ExecuteReaderAsync` / `ExecuteNonQueryAsync` | ADO.NET method names, not T-SQL `EXEC` |

No remaining fixture path drops, alters, or creates `Personnel`.

### 10.2 `Personnel` targets and connection strings

| Occurrence | Classification |
| --- | --- |
| Safety tests with `Database=Personnel` / `Initial Catalog=personnel` | Negative rejection cases |
| `SqlServerFixture.PersonnelConnection` | Property name retained for existing tests; value is the disposable catalog connection |
| Collection tests using `_sql.PersonnelConnection` | Fixture-provided disposable connection, not a hardcoded catalog |
| `DashboardTests` sets `PERSONNEL_CONNECTION` to `_sql.PersonnelConnection` | Points the parameterless dashboard/completeness constructors at the disposable catalog for that test only |
| Offline dummy strings `Server=127.0.0.1,1;Database=unused` | Closed unused endpoint; no SQL Server is contacted |
| `PersonnelDbContext`, `PersonnelCode`, `PersonnelConnection` type names | Application type/column names, not database targets |
| `LastPersonnel.sql` | No longer referenced by fixture code |

No hardcoded `Database=Personnel` connection remains as a fixture target.

## 11. Build and test results

Environment: Linux cloud VM. All SQL env vars and opt-in tokens were unset:

- `HR_TEST_SQL`
- `HR_TEST_SQL_RECOVERY`
- `HR_TEST_SQL_OPT_IN`
- `HR_TEST_SQL_SERVER_IDENTITY`
- `HR_DI_LIFETIME_SQL`
- `HR_DI_LIFETIME_SQL_OPT_IN`
- `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`

### 11.1 Build

Exact requested command:

```
dotnet build -c Release -p:TreatWarningsAsErrors=true
```

Result on this Linux host: **failed** with `NETSDK1100` because `HR/HR.csproj` targets `net10.0-windows`. Warnings: 0. This is an OS targeting limitation, not a fixture compile error.

Equivalent Release / warnings-as-errors builds that can run here:

```
dotnet build HR.Tests/HR.Tests.csproj -c Release -p:TreatWarningsAsErrors=true
```

Result: **succeeded, 0 warnings, 0 errors**.

```
dotnet build -c Release -p:TreatWarningsAsErrors=true -p:EnableWindowsTargeting=true
```

Result: **succeeded, 0 warnings, 0 errors**. Projects built: `HR.Core`, `HR.Tests`, `HR`.

### 11.2 Complete offline suite

```
dotnet test -c Release --no-build
```

after the EnableWindowsTargeting Release build, SQL env vars unset:

| Failed | Passed | Skipped | Total |
| --- | --- | --- | --- |
| 0 | 271 | 26 | 297 |

### 11.3 Focused SQL fixture safety tests

```
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~SqlFixtureSafetyTests|FullyQualifiedName~DiLifetimeSqlFixtureSafetyTests"
```

| Failed | Passed | Skipped | Total |
| --- | --- | --- | --- |
| 0 | 72 | 0 | 72 |

These 72 tests open no SQL connection.

## 12. Tests not executed

26 tests were skipped because SQL opt-in was not enabled. They were not executed, and no SQL connection was opened.

Legacy `SqlServerFixture` collection tests (16), skipped because `HR_TEST_SQL_OPT_IN` was unset:

1. `AssignmentTests.AssignedTest_StaysPending_UntilItIsSubmitted`
2. `AssignmentTests.SecondPendingAssignment_OfTheSameTest_IsRejected`
3. `AssignmentTests.DeletedEmployee_DropsOutOfAssessmentLists`
4. `AuthFlowTests.InitialAdmin_Login_Lockout_AndViewerCannotMutate`
5. `DashboardFlowTests.DatabaseSnapshot_CountsARealHire_AndIsEmptyWithoutPeople`
6. `DashboardFlowTests.MaterializedSnapshot_StaysReadable_AfterTheOwningContextIsDisposed`
7. `DepartmentRulesTests.Edit_SavesRolesAndSecurity_AndDelete_BlocksChildrenAndEmployees`
8. `DirectManagerTests.DepartmentIsOptional_AndDirectManagerComesFromThatDepartment`
9. `EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows`
10. `EmployeeDepartmentFlowTests.ListAddSaveEditDeleteRestoreHardDelete_AndDepartmentDelete`
11. `EmployeeFileFlowTests.Create_StoresResumeAndIdCard_ReplaceAndRemove_DoNotDuplicate`
12. `EmployeeFormFieldFlowTests.CreateAndEdit_RoundTripPostalCodeAndPosition`
13. `InterviewTests.SaveInterview_StoresTranscriptAndAudio_AndReadsThemBack`
14. `LeaveFlowTests.RegisterAndEndLeave_ChangesRosterStatus_AndViewerCannotRegister`
15. `LookupSeedTests.ClosedLookups_AreSeededWithStableIds`
16. `PhotoSelfAssessmentUpdateTests.Update_WithExistingSelfAssessment_AndANewPhoto_Saves`

DI lifetime SQL tests (10), skipped because `HR_DI_LIFETIME_SQL_OPT_IN` was unset:

1. `DiLifetimeSqlServerTests.SuccessfulIndependentReads_UseAndDisposeSeparateContexts`
2. `DiLifetimeSqlServerTests.NestedSearch_ReusesContext_AndDoesNotStartATransaction`
3. `DiLifetimeSqlServerTests.ConcurrentReads_DoNotShareTrackedEntities`
4. `DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices`
5. `DiLifetimeSqlServerTests.HardDelete_PassesTheOperationContextToDocumentLinkService`
6. `DiLifetimeSqlServerTests.AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext`
7. `DiLifetimeSqlServerTests.SaveChangesFailure_OnSoftDelete_DisposesTheContext_AndLeavesTheRowUnchanged`
8. `DiLifetimeSqlServerTests.TransactionCommitFailure_RollsBack_AndDisposesTheContext`
9. `DiLifetimeSqlServerTests.TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`
10. `DiLifetimeSqlServerTests.IndependentCreates_RemainIsolated_WhenOneTransactionFails`

## 13. Remaining risks

- Live SQL fixture initialize/dispose was not executed in this task. Successful create, schema apply, marker write, and owned drop remain unproven on a real local instance.
- The schema checker is a fail-closed scanner, not a full T-SQL parser. A future script that hides catalog switches in unusual syntax could still need a stronger parser.
- `GO` splitting now ignores comments and strings, but SQL Server batch rules around `GO n` are only approximated.
- Create-without-marker leaves a uniquely prefixed catalog and refuses drop.
- Abrupt testhost termination cannot guarantee cleanup. Leftover `HR_TEST_*` or `HR_DI_LIFETIME_*` databases may remain on the disposable instance.
- The fixtures refuse to run on an instance that already contains `Personnel`. That is intentional isolation, and it also means a developer machine whose local SQL Server hosts `Personnel` cannot run these fixtures until a separate instance is used.
- Parameterless production constructors can still resolve `PersonnelConnection.Resolve()` fallback `Database=Personnel`. That production path was out of scope and was not changed.
- Offline lifetime tests still prove many disposal paths through the HierarchyId failure of the dummy closed endpoint. Successful persistence remains in the 10 unexecuted SQL tests.

## 14. Attestation

- No SQL Server connection was opened.
- No LocalDB instance was created or contacted.
- No SQL script or migration was executed.
- `Personnel` was not accessed.
- Recovery files were not modified.
- `FeatureEnabled` was not modified.
- Application DI architecture was not modified.
- No pull request was created.
- No merge was performed.
- Only branch `di/sql-fixture-safety-remediation-001` is intended for push.
