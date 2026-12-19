# MASTER-FINDING-STATUS-MATRIX-001

Finding-by-finding delta of `MASTER-FULL-SYSTEM-AUDIT-001` against later implementation commits.

| Field | Value |
|---|---|
| Task | TASK-MASTER-FULL-SYSTEM-AUDIT-DELTA-001 |
| Repository | shadowbootloader/HR |
| Previous audit commit | `477fb2497249ff1c37e502fc3fd9fce81d122a88` |
| Integrated baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Method | Read-only `git show` / `git diff` / `git grep` of exact commits |
| SQL / LocalDB / migrations executed | No |
| Application source or tests modified | No |
| Windows runtime executed | No |
| Live SQL Server inspected | No |

This delta does **not** repeat the previous full audit. It re-reads the 51 confirmed findings and 4 unconfirmed findings from `docs/master-full-system-audit-001/` and classifies each one from source and tests in the inspected commits. Implementation reports were treated as claims, not proof.

---

## 1. Commits inspected

All four additional SHAs were fetched from `origin`. None were missing.

| Role | SHA | Parent | In integrated baseline `e36eeb95`? |
|---|---|---|---|
| Previous audit (docs only) | `477fb2497249ff1c37e502fc3fd9fce81d122a88` | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | No (docs branch) |
| Original source baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | merge | Yes |
| DI finalization | `2f031841853162b4e13c39d3e7db4cbcbf66ee60` | `e36eeb95` | **No** |
| DI hardening | `efce1222099447df2d2efaa723c230e63fc041a8` | `2f031841` | **No** |
| DI lifetime fixture/tests | `413bb9ad54e50e6442de7f7c9f4d2e085eb9e448` | `2f031841` (does **not** include hardening) | **No** |
| Recovery R2.1 | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` | `ee02e7610f7aaf8994bf4d998bf0c6f5ed6717a5` | **No** |

Later branch tips exist (`0df7541` docs on DI finalization, `1df6bee` docs on hardening, `4e7fe12` docs on Recovery R2.1). This delta inspected the **exact** SHAs named in the task, not those later docs commits.

None of the four implementation commits is an ancestor of `e36eeb95` or of `origin/master`. Candidate work is unmerged.

Status vocabulary (strict):

| Status | Meaning in this delta |
|---|---|
| `OPEN` | Defect still present in baseline source and still present in every inspected candidate tree that contains the relevant files |
| `PARTIALLY FIXED` | A candidate commit changes part of the defect; the original failure scenario still holds on the default or remaining path |
| `FIXED IN CANDIDATE BRANCH` | Source on a named unmerged candidate addresses the original correction; not merged; not runtime-validated here |
| `FIXED AND VALIDATED` | Fix is on the integrated baseline **and** validated. Requires merge plus evidence this audit could not obtain for unmerged work |
| `SUPERSEDED` | Finding replaced by a different accepted defect with a new ID |
| `NOT VERIFIED` | Evidence required to confirm or close the item was unavailable (Windows runtime, live SQL, password plaintext, production file paths) |

`FIXED AND VALIDATED` count is **0**. Unmerged candidate source is never treated as validated integrated behavior.

---

## 2. Status counts (canonical)

These counts are identical in all three delta reports.

| Status | Count | Finding IDs |
|---|---|---|
| OPEN | 48 | MFSA-001–011, MFSA-013–017, MFSA-019–030, MFSA-032–051 |
| PARTIALLY FIXED | 2 | MFSA-018, MFSA-031 |
| FIXED IN CANDIDATE BRANCH | 1 | MFSA-012 |
| FIXED AND VALIDATED | 0 | — |
| SUPERSEDED | 0 | — |
| NOT VERIFIED | 4 | MFSA-U01, MFSA-U02, MFSA-U03, MFSA-U04 |
| **Total** | **55** | 51 confirmed + 4 unconfirmed |

Previous severity is unchanged: BLOCKER 10, IMPORTANT 32, DEFERRED 9, UNCONFIRMED 4.

---

## 3. Complete matrix (all 55 findings)

Line numbers below are from the tree that still contains the defect, or from the candidate tree that changes it. “Unchanged in all four candidates” means `git diff --quiet e36eeb95 <sha> -- <file>` succeeded for the cited files on `2f031841`, `efce1222`, `413bb9ad`, and `f594ad13`.

### 3.1 BLOCKER

| Finding ID | Previous severity | Current status | Exact source evidence | Relevant commit | Test evidence | Remaining work | Recommended owner |
|---|---|---|---|---|---|---|---|
| MFSA-001 | BLOCKER | OPEN | `HR.Tests/SqlServerFixture.cs` `FindScript` lines 111–121 still requires `HR/DB/LastPersonnel.sql` and throws `LastPersonnel.sql پیدا نشد.` Tree still has only `HR/DB/DbScript.sql` and `HR/DB/Alter-AssessmentLevelSemantics.sql`. `README.md` lines 19–40, `HR/Pages/LoginWindow.xaml.cs` line 30, and `DocumentLinkService` error (baseline line 202; Recovery R2.1 line 214) still name `LastPersonnel.sql`. Isolated DI fixture `DiLifetimeSqlFixture.FindScript` (`413bb9ad` lines 452–462) looks for `DbScript.sql`, which does not repair the legacy fixture or operator docs. | Unchanged: `e36eeb95`, `2f031841`, `efce1222`, `413bb9ad`, `f594ad13`. Isolated lookup only: `413bb9ad` | Legacy fixture tests still depend on `SqlServerFixture`. This audit did not execute SQL. | Point `SqlServerFixture`, README, login, and document-type errors at one committed script. Keep isolated DI fixture as a separate test path. | Backend / data |
| MFSA-002 | BLOCKER | OPEN | `HR/DB/DbScript.sql` is byte-identical on all four candidates. UTF-16 dump still hardcodes `D:\Program Files\Microsoft SQL Server\MSSQL17.MSSQLSERVER\MSSQL\DATA\` (lines 7–9) and inserts `admin` with hash/salt (line 1595) plus sample assessment/employee seed. | Unchanged in all four candidates | No installer test. Live apply not executed (MFSA-U03). | Replace dump with portable schema + lookup seed; empty `AppUser`; first-run bootstrap. | Backend / data |
| MFSA-003 | BLOCKER | OPEN | `EmployeeService.GetAllAsync` / `GetByIdAsync` / `SearchAsync` still have no `AccessGuard` (baseline and Recovery R2.1 `GetAllAsync` lines 48–70, `GetByIdAsync` lines 72–157). `EmployeeListPage.MapToModel` line 171 still maps `NationalCode`. DI commits change construction (`new EmployeeService(_dbContextFactory)`) and do not add a read guard. | DI construction only: `2f031841`, `efce1222`. Auth unchanged: `f594ad13` | No Viewer read-authorization test added in the four commits. | Require a session on reads; redact Viewer fields. | Security / backend |
| MFSA-004 | BLOCKER | OPEN | `AssessmentService.SaveAttemptAsync` still has no `AccessGuard`. Baseline lines 222–227; DI hardening lines 241–248 add `Enter()` lifetime only. `CreateAsync` / `AssignAsync` remain the guarded writes (`efce1222` `AssignAsync` line 152). | Lifetime only: `2f031841` / `efce1222`. Recovery tree still has baseline `SaveAttemptAsync` lines 222–279 | No Viewer `SaveAttemptAsync` throw test in the four commits. | `RequirePeopleManagement()` (or dedicated assessor role) inside `SaveAttemptAsync`. | Security / assessments |
| MFSA-005 | BLOCKER | OPEN | `HR/Controls/EmployeeRowControl.xaml` line 95 still comments out `LeaveBtn`. Code-behind still comments visibility (lines 88, 93) and keeps `LeaveBtn_Click` (line 112). XAML identical on all four candidates. DI finalization only changed overview navigation in the code-behind. | Unchanged leave markup in all four candidates | No Windows leave smoke in this audit (MFSA-U02). | Restore leave action; keep Viewer hidden. | Leave / UI |
| MFSA-006 | BLOCKER | OPEN | `LeaveService.cs` identical on all four candidates. `RegisterCoreAsync` lines 76–78 still reject only leave covering `DateTime.Today` via `FindOpenAsync` lines 106–111 and `Covers` lines 34–35. | Unchanged in all four candidates | `LeaveTests.cs` unchanged. SQL overlap tests not executed. | Reject intersecting non-cancelled ranges. | Leave |
| MFSA-007 | BLOCKER | OPEN | `DepartmentService.EnsureHeadquartersAsync` still inserts with no `AccessGuard` (`efce1222` lines 47–61). `OrgChartPage.ReloadAsync` line 31 still calls it on load. `AssessmentService.ListAsync` still seeds (`efce1222` lines 129–134); `EnsurePersonalityAsync` / `EnsureSelfAssessmentAsync` still write with no guard (`efce1222` lines 58–95). | Lifetime only: `2f031841` / `efce1222`. Recovery `DepartmentService` is baseline. | No Viewer org-chart insert test in the four commits. | Guard or move seed off read paths. | Backend |
| MFSA-008 | BLOCKER | OPEN | `AuthService.cs` identical on all four candidates. `AssignRolesAsync` lines 121–136 still replace roles with no last-admin check. `DeleteUserAsync` lines 105–113 still protect last admin on delete only. | Unchanged in all four candidates | `AuthFlowTests.cs` unchanged. | Last-active-admin rule on role change and deactivation. | Security |
| MFSA-009 | BLOCKER | OPEN | Hard delete still removes attempts, leave, and related rows. Baseline `HardDeleteAsync` starts line 503; Recovery R2.1 `HardDeleteAsync` lines 607–680 still `RemoveRange` attempts and `employee.Leaves`. `DbScript.sql` CASCADE unchanged (AssessmentAttempt lines 2847–2849; Interview/Leave lines 3244–3254). `EmployeeDeleteTests.cs` lines 137–139 still assert leave and attempts are gone. Recovery R2 report states hard delete is Phase 3 / later, out of R2. | Recovery `EmployeeService` changed for journal save only: `f594ad13` | Delete tests unchanged; SQL delete tests not executed here. | Forbid production hard delete or archive history first. | Data integrity |
| MFSA-010 | BLOCKER | OPEN | `AddEmployeePage.SaveBtn_Click` still commits employee then `PersistAsync` (baseline and Recovery lines 272–286). Hardening only injects factory into `InterviewInfo` (`efce1222` `AddEmployeePage` line 162; `InterviewInfo.PersistAsync` lines 36–43). Two commits remain. | Factory inject: `efce1222`. Page persist order unchanged on `f594ad13` | No atomic employee+interview test in the four commits. | One unit of work, or explicit partial-save with no duplicate create. | Employee lifecycle |

### 3.2 IMPORTANT

| Finding ID | Previous severity | Current status | Exact source evidence | Relevant commit | Test evidence | Remaining work | Recommended owner |
|---|---|---|---|---|---|---|---|
| MFSA-011 | IMPORTANT | OPEN | `HR/Composition/AppComposition.cs` `Build` lines 12–21 is identical on all four candidates: only `AddDbContextFactory<PersonnelDbContext>` is registered. Comment still says no page service is replaced. UI still `new`s services (`efce1222` e.g. `DepartmentsPage` line 42 `new DepartmentService(_dbContextFactory)`). Factory constructors were added on Assessment/Department/Interview services; that is lifetime plumbing, not composition of application services. | `2f031841`, `efce1222` add factory constructors; composition root unchanged | No host test resolving application services from the provider. | Register application services after DI call-site work lands; do not treat factory injection as composition. | DI |
| MFSA-012 | IMPORTANT | FIXED IN CANDIDATE BRANCH | Hardening `efce1222` routes remaining UI consumers through the factory: `DepartmentsPage` line 42, `AddDepartmentPage` lines 52/104/172, `DepartmentDetailPage` lines 175/351, `AssessmentEditorPage` line 97, `InterviewInfo.PersistAsync` line 39, `EmployeeAssessmentCenterPage` / `EmployeOverview` already factory-injected in `2f031841`. `git grep` of `new DepartmentService()` / `new AssessmentService()` / `new InterviewService()` / `new EmployeeService()` under `HR/` on `efce1222` returns no hits. `OrgChartPage` line 31 uses `new DepartmentService(db)` with a factory-created context. Parameterless service constructors remain as API (`DepartmentService()` line 38) but UI no longer calls them. **Not on baseline. Not on `413bb9ad`**, which still has `new InterviewService()` line 32, `new DepartmentService()` on department pages, and `new AssessmentService()` on `AssessmentEditorPage` line 93. Recovery `f594ad13` still has the baseline parameterless UI sites. | `efce1222` (depends on `2f031841`) | `HR.Tests/UiCreationSiteAuditTests.cs` added on `efce1222` (forbids parameterless UI construction). This audit did not execute those tests. Lifetime SQL tests on `413bb9ad` were reported unexecuted and sit on a tree without hardening. | Merge `efce1222` (not only `2f031841` / `413bb9ad`). Run creation-site tests. Windows smoke of department, interview, assessment editor, overview. Then consider removing unused parameterless constructors. | DI |
| MFSA-013 | IMPORTANT | OPEN | No employee change-history entity or log. `EmployeeService.UpdateAsync` still overwrites current values (Recovery update path still `SetValues` / `ReplaceChildren`). | Unchanged history gap in all four candidates | No history test. | Append-only employment change log. | Employee lifecycle |
| MFSA-014 | IMPORTANT | OPEN | `GetByIdAsync` still filters only `EmployeeId` (Recovery lines 72–157: `FirstOrDefaultAsync(e => e.EmployeeId == employeeId)` with no `IsDeleted`). | Unchanged read filter in all four candidates | No deleted-id test added. | Default exclude deleted. | Employee lifecycle |
| MFSA-015 | IMPORTANT | OPEN | `ExistsNationalCodeAsync` still filters `!e.IsDeleted` (baseline lines 607–614; Recovery lines 711–718). `AddEmployeePage` still uses that helper (lines 259–263). `ValidateAsync` still considers deleted owners (baseline lines 781–789). | Unchanged in all four candidates | No UI/service alignment test added. | Align UI helper with `ValidateAsync`. | Employee lifecycle |
| MFSA-016 | IMPORTANT | OPEN | `ValidateAsync` still requires first and last name only (baseline lines 765–769). `EmployeeValidator.Validate` still only length-checks `FatherName` (`HR.Core/Services/Data/EmployeeValidator.cs` lines 30–31). EF still `IsRequired` (`PersonnelDbContext` line 195). | `EmployeeValidator.cs` unchanged; Recovery `EmployeeService` did not add a father-name required check | Validator tests unchanged. | Require non-empty father name in service validation. | Employee lifecycle |
| MFSA-017 | IMPORTANT | OPEN | Recovery `UpdateAsync` still calls `ReplaceChildren` (lines 383–387). Child PK churn remains. | `f594ad13` journal path does not change child identity policy | No “save twice keeps PKs” test added. | Update children in place. | Employee lifecycle |
| MFSA-018 | IMPORTANT | PARTIALLY FIXED | **Baseline / DI trees:** `CreateAsync` still `SyncEmployeeAsync` then `BeginTransactionAsync` (baseline lines 237–241). **Recovery R2.1 `f594ad13`:** `EmployeeJournalGate.Decide` uses journal only when `FeatureEnabled == true` (lines 32–35). Seed and EF default keep `FeatureEnabled = false` (`JournalSchema` migration line 47; `PersonnelDbContext` lines 791–796; `RecoveryR21CorrectionTests.Feature_flag_seed_stays_false_without_opening_a_connection`). Default/`Legacy` create still promotes first (`CreateAsync` lines 245–247 then 250). Journal create commits then publishes (`CommitCreateAsync` lines 277–285; `EmployeeJournalSave.RunAsync` lines 270–273). Offline SQLite test `Save_that_throws_before_commit_keeps_the_previous_file_and_address` (lines 996–1040) seeds `featureEnabled: true`. This audit did not execute that test, SQL Server journal tests, or Windows/NTFS publication. Default product path still matches the original defect. | `f594ad13` (R1/R2 ancestry). DI commits do not change promote order. | Offline journal tests exist on `f594ad13`. Recovery R2 report: SQL skipped; W30 exercised on Linux temp dir only. This audit executed neither. | Keep `FeatureEnabled` unchanged until isolated SQL + Windows validation. Legacy path still needs promote-inside-transaction or compensation if the flag stays false. Do not treat R2.1 as validated MFSA-018 closure. | Files / Recovery |
| MFSA-019 | IMPORTANT | OPEN | `AuthService.LoginAsync` lines 181–187 identical: inactive message «این حساب غیرفعال است.» vs generic credential error. | Unchanged in all four candidates | `AuthTests` not extended in these commits. | Generic message for inactive accounts. | Security |
| MFSA-020 | IMPORTANT | OPEN | `AuthSession` (`AppRoles.cs` lines 40–47) identical. No revalidation, no timeout. `MainWindow` DI change only injects factory into assessment center. | Unchanged session model | No deactivation-without-restart test added. | Revalidate on guarded calls; idle timeout. | Security |
| MFSA-021 | IMPORTANT | OPEN | `UsersPage.Create_Click` line 139 still passes `employeeId: null` (`CreateUserAsync(..., null)`). File identical on all four candidates. | Unchanged in all four candidates | No employee-link test added. | Optional employee picker. | Security / UI |
| MFSA-022 | IMPORTANT | OPEN | Baseline `DepartmentService.UpdateAsync` lines 181–183 still assign officer GUIDs. `ValidateFields` lines 316–321 only reject duplicate roles. DI hardening rewrote lifetime (`Enter()`), not officer existence/membership checks. Recovery `DepartmentService` is baseline. | Lifetime only: `2f031841` / `efce1222` | No deleted-manager rejection test added. | Require active employees; optionally same department. | Data |
| MFSA-023 | IMPORTANT | OPEN | `EnsurePersonalityAsync` / `EnsureSelfAssessmentAsync` / `ApplyStoredLevels` still mutate definitions on read (`efce1222` lines 58–95). No definition version id on attempts. | Lifetime only | No versioning test added. | Version definitions; stamp attempts. | Assessments |
| MFSA-024 | IMPORTANT | OPEN | Dual engines unchanged: `AssessmentAttemptScorer` and `HR/Models/AssessmentScoringEngine.cs`. Assessment center still computes UI result then saves (`efce1222` `NewRow_RowClick` lines 377–381). | UI scoring path unchanged except factory inject | Scoring integrity tests unchanged. | Display persisted server score only. | Assessments |
| MFSA-025 | IMPORTANT | OPEN | `NewRow_RowClick` `Submitted` handler still awaits `SaveAttemptAsync` with no try/catch (`efce1222` lines 377–398). | Factory inject only | No forced-save-failure UI test. | Catch, Persian error, keep session. | Assessments |
| MFSA-026 | IMPORTANT | OPEN | `InterviewService.ReplaceAsync` still `RemoveRange` then insert (`efce1222` lines 58–80). | Lifetime only: `2f031841` / `efce1222` | Interview tests unchanged. | Append/update/delete explicitly. | Employee lifecycle |
| MFSA-027 | IMPORTANT | OPEN | `LeaveService.RegisterAsync` still writes already-effective leave. No request/approval states. File identical on all four candidates. | Unchanged in all four candidates | No workflow test. | Document HR-direct model or add states. | Leave |
| MFSA-028 | IMPORTANT | OPEN | Soft delete still only sets `IsDeleted` (baseline lines 491–500; Recovery lines 595–604). Dashboard still computes `OnLeave` from leave dates (`DashboardService.GetAsync` lines 53–57). | Unchanged in all four candidates | No soft-delete-closes-leave test added. | End or cancel covering leave on soft delete. | Leave |
| MFSA-029 | IMPORTANT | OPEN | Employee / Department / AppUser still have no concurrency token. Recovery adds `RowVersion` on journal `DocumentOperationGroup` only (`PersonnelDbContext` line 816 area; journal entity). That is not employee/department/user optimistic concurrency. | Journal rowversion only: `f594ad13` | No two-context employee concurrency test added. | Add rowversion on Employee, Department, AppUser. | Data |
| MFSA-030 | IMPORTANT | OPEN | Recovery `PersonnelDbContext` BankAccount map lines 345–356 still unique-index account+bank and Sheba only; `CardNumber` has length, no unique index. `DbScript.sql` unchanged. | `f594ad13` context change does not add card unique index | No duplicate-card test added. | Add unique filtered index to EF model. | Data |
| MFSA-031 | IMPORTANT | PARTIALLY FIXED | Baseline still has dump + review-only ALTER and no `HR.Core/Data/Migrations`. Recovery R2.1 adds `HR.Core/Data/Migrations/20261218122859_JournalSchema.cs`, designer, and snapshot. Migration comment: Phase 1 journal tables only; does not create operational tables. R2 report: no startup `Migrate` / `EnsureCreated`. `DbScript.sql` remains the personnel installer and is unchanged. No ordered upgrade of an existing personnel schema to current app+journal. | `f594ad13` (via R1 `1da42bd`) | `RecoveryJournalModelTests` / `RecoveryJournalSqlMigrationTests` exist. SQL migration tests were not executed in this audit. R2 report recorded SQL skips. | Full personnel upgrade path still missing. Journal migration is not a complete pipeline. Isolated SQL apply required before calling this validated. | Data / Recovery |
| MFSA-032 | IMPORTANT | OPEN | `DepartmentDetailPage.BindDepartmentCoreAsync` still sets leadership scores and `FinanceCard.Spent = 0` (`efce1222` lines 229–245). DI change is factory inject only. | Factory inject: `2f031841` / `efce1222` | No visual assertion. Windows not run. | Show unimplemented metrics as unavailable. | UI |
| MFSA-033 | IMPORTANT | OPEN | `SqlServerFixture.InitializeAsync` lines 30–37 still drop and recreate database `Personnel` when `HR_TEST_SQL` is set. File identical on all four candidates. Isolated `DiLifetimeSqlFixture` (`413bb9ad`) refuses `Personnel`, uses `HR_DI_LIFETIME_` names, and requires opt-in. That fixture does not replace `SqlServerFixture` and was not executed against SQL in its own report. | Legacy fixture unchanged. Isolated fixture: `413bb9ad` only | `DiLifetimeSqlFixtureSafetyTests` are offline name/opt-in checks. Lifetime report: 10 SQL tests not executed. This audit did not connect to SQL. | Dedicated test DB name and refuse-to-drop flag on `SqlServerFixture`. Keep isolated DI fixture separate. | Test infrastructure |
| MFSA-034 | IMPORTANT | OPEN | `App.xaml.cs` lines 86 and 100 still `Debug.WriteLine`. File identical on all four candidates. | Unchanged in all four candidates | No logger test. | File logger without secrets. | Operations |
| MFSA-035 | IMPORTANT | OPEN | `OnDispatcherUnhandledException` lines 88–92 still show `e.Exception.Message`. | Unchanged in all four candidates | No sanitizer test. | Generic UI message; log detail. | Operations |
| MFSA-036 | IMPORTANT | OPEN | `FileStorageService.FullPath` lines 124–125 still return rooted paths unchanged. File identical on all four candidates. | Unchanged in all four candidates | `FileStorageTests.cs` unchanged. | Reject rooted paths outside `Root`. | Files |
| MFSA-037 | IMPORTANT | OPEN | `CreateInitialAdminAsync` lines 37–45 still check `AnyAsync` then insert without a serializable lock. `AuthService.cs` identical. | Unchanged in all four candidates | No parallel bootstrap test added. | Serialize first-run admin create. | Security |
| MFSA-038 | IMPORTANT | OPEN | `ValidateAsync` lines 798–813 still key gender/military rules to IDs 1 and 2. Recovery `EmployeeService` did not change those branches. | Unchanged rules | No seed-contract test added. | Drive rules from titles or stable codes. | Domain |
| MFSA-039 | IMPORTANT | OPEN | Assessment center still hides only New Test and Assign for non-managers (`efce1222` lines 49–53). `NewRow_RowClick` lines 347–400 still opens the test shell and saves with no Viewer block. | Factory inject only | No Viewer navigation test added. | Hide take-test for Viewer; enforce MFSA-004. | Security / assessments |
| MFSA-040 | IMPORTANT | OPEN | `AssessmentEditorPage` constructor (`efce1222` lines 15–21) injects factory and still has no load-time role gate. Save still depends on `CreateAsync` guard. | Factory inject: `efce1222` | No Viewer-constructed editor test added. | Unauthorized on load if not people-manager. | Security / assessments |
| MFSA-041 | IMPORTANT | OPEN | `GetByIdAsync` still loads the large include graph (Recovery lines 77–157). | Unchanged graph | No SQL load-budget test. | Split reads. | Performance |
| MFSA-042 | IMPORTANT | OPEN | `ValidateAsync` still validates supplement only when non-null (baseline line 815). `EmployeeValidatorTests.EmployeeWithoutSupplement_IsStillValid` unchanged. | Unchanged in all four candidates | Validator tests unchanged. | Require supplement on create. | Employee lifecycle |

### 3.3 DEFERRED

| Finding ID | Previous severity | Current status | Exact source evidence | Relevant commit | Test evidence | Remaining work | Recommended owner |
|---|---|---|---|---|---|---|---|
| MFSA-043 | DEFERRED | OPEN | No attendance entity, table, service, or page on baseline or any of the four candidates. | None of the four commits add attendance | n/a | Add only if product scope requires it. | Product |
| MFSA-044 | DEFERRED | OPEN | Interviews still hang off employees. No candidate/ATS record. | None | n/a | New domain if required. | Product |
| MFSA-045 | DEFERRED | OPEN | `HR/Models/Lookups.cs` unchanged. Position remains UI strings + `PositionTitle` text. | Unchanged in all four candidates | n/a | Lookup table if required. | Domain |
| MFSA-046 | DEFERRED | OPEN | `AuthService.ValidatePassword` lines 283–287 still length-only. | Unchanged in all four candidates | n/a | Complexity/history if required. | Security |
| MFSA-047 | DEFERRED | OPEN | `MainWindow.SideMenu_Click` still falls through to «به‌زودی» (baseline line 216). Settings placeholder remains lines 222–223. DI diff only changed assessment-center construction. | Unchanged placeholder behavior | n/a | Hide or implement. | UI |
| MFSA-048 | DEFERRED | OPEN | No WPF UI automation tests added. New tests are xUnit Core/source scans (`UiCreationSiteAuditTests`, DI lifetime, Recovery journal). | Test projects only | Source-scan tests are not WPF runtime tests. | Smoke automation on Windows. | Test infrastructure |
| MFSA-049 | DEFERRED | OPEN | `HR.Core/Services/Data/LookupCache.cs` still process-wide. File not in any of the four candidate diffs. | Unchanged in all four candidates | Existing lifetime tests remain. | Compose after DI settles. | DI |
| MFSA-050 | DEFERRED | OPEN | Default `Trusted_Connection` unchanged (`PersonnelConnection` / appsettings not in candidate diffs). | Unchanged in all four candidates | n/a | Document trust model. | Operations |
| MFSA-051 | DEFERRED | OPEN | No `.github/workflows` on baseline or any of the four candidates. | Unchanged in all four candidates | n/a | Offline `dotnet test` workflow. | Operations |

### 3.4 UNCONFIRMED

| Finding ID | Previous severity | Current status | Exact source evidence | Relevant commit | Test evidence | Remaining work | Recommended owner |
|---|---|---|---|---|---|---|---|
| MFSA-U01 | UNCONFIRMED | NOT VERIFIED | Dump still stores hash/salt at `DbScript.sql` line 1595. This audit did not crack or guess the password. Hash remains sensitive. | Unchanged dump | None | Treat hash as secret; remove seed user (MFSA-002). | Security |
| MFSA-U02 | UNCONFIRMED | NOT VERIFIED | This environment is Linux. WPF runtime of baseline and of candidate branches was not executed. Source-level UI findings stand. | n/a | No Windows smoke in this delta. | Windows interactive smoke after candidate merge decisions. | Windows validation |
| MFSA-U03 | UNCONFIRMED | NOT VERIFIED | SQL was not executed. EF vs dump comparison remains source-only. Recovery journal migration was not applied. Isolated DI fixture was not initialized against SQL Server. | n/a | Recovery and DI lifetime SQL tests remain unexecuted in this audit. | Isolated disposable SQL Server apply and compare. | SQL validation |
| MFSA-U04 | UNCONFIRMED | NOT VERIFIED | `FileStorageService.FullPath` still returns rooted paths. Whether production `PersonFile.FileAddress` values are rooted was not inspected (no database access). | Unchanged `FullPath` | No production data inspection. | Inspect stored paths on a disposable copy, not production `Personnel`. | Files / SQL validation |

---

## 4. Dedicated lists

### 4.1 Verified fixes (`FIXED AND VALIDATED`)

None. Count: **0**.

No inspected implementation commit is merged into `e36eeb95`. This audit did not run Windows or SQL validation. Candidate reports that mention builds or offline tests are not treated as integrated validation.

### 4.2 Candidate-only fixes (`FIXED IN CANDIDATE BRANCH` and `PARTIALLY FIXED`)

| Finding ID | Status | Candidate | What source shows | What is still missing |
|---|---|---|---|---|
| MFSA-012 | FIXED IN CANDIDATE BRANCH | `efce1222099447df2d2efaa723c230e63fc041a8` (includes `2f031841`) | UI pages/controls pass `IDbContextFactory` or a factory-created context. Creation-site audit tests added. | Not merged. `413bb9ad` does not contain hardening. Recovery tree still has parameterless UI construction. Tests not executed in this audit. Windows smoke not run. |
| MFSA-018 | PARTIALLY FIXED | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` | Journal save commits employee/document rows before publication when `FeatureEnabled` is true. Offline SQLite test covers throw-before-commit with the flag forced on. | Default `FeatureEnabled` is false. Legacy path still promotes before the employee transaction. SQL Server and Windows publication not validated. Flag must not be flipped by this audit. |
| MFSA-031 | PARTIALLY FIXED | `f594ad1334f33a884acd6b88ce92f63776f7a8a6` | EF journal migration exists for document-operation tables. | Personnel schema is still the dump. No startup migrate. No full upgrade pipeline. SQL apply not executed here. |

`2f031841` alone is **not** enough for MFSA-012: parameterless `new DepartmentService()`, `new AssessmentService()`, and `new InterviewService()` remain on that commit.

### 4.3 Still-open blockers

All 10 previous BLOCKER findings remain **OPEN** on the integrated baseline and on every inspected candidate that still contains the defective files:

1. MFSA-001 missing `LastPersonnel.sql` vs committed `DbScript.sql`
2. MFSA-002 machine-specific dump, admin hash, sample PII
3. MFSA-003 unrestricted employee reads
4. MFSA-004 unguarded `SaveAttemptAsync`
5. MFSA-005 leave UI unreachable
6. MFSA-006 leave overlap only against today
7. MFSA-007 seed/ensure writes on read
8. MFSA-008 last admin demotion
9. MFSA-009 hard delete destroys history
10. MFSA-010 employee save and interview persist split

Open IMPORTANT items that remain release-relevant after blockers: MFSA-011, MFSA-013–017, MFSA-019–030, MFSA-032–042. Deferred MFSA-043–051 remain OPEN and are not current release blockers.

### 4.4 Findings requiring Windows validation

Windows runtime was not executed. **MFSA-U02 stays NOT VERIFIED.**

These items need a Windows WPF session before any readiness upgrade, even after source fixes:

| Finding ID | Why Windows is required |
|---|---|
| MFSA-U02 | Baseline and candidate UI runtime |
| MFSA-003 | Viewer can open list/overview |
| MFSA-004 / MFSA-039 / MFSA-040 | Viewer take-test and editor |
| MFSA-005 | Leave button restored and usable |
| MFSA-007 | Org chart load as Viewer |
| MFSA-008 | Users page last-admin demotion |
| MFSA-010 | Employee save + interview persist UX |
| MFSA-012 | Candidate factory wiring on real pages |
| MFSA-018 | Journal publication on NTFS (candidate; flag currently false) |
| MFSA-025 / MFSA-032 / MFSA-035 | UI error and metric display |
| MFSA-047 | Placeholder navigation |

### 4.5 Findings requiring isolated SQL Server validation

Live SQL was not used. **MFSA-U03 stays NOT VERIFIED.** Do not use production or shared `Personnel`. Do not use LocalDB for this product’s hierarchyid path unless a later authorized plan says so. Isolated means a disposable database that is not `Personnel`.

| Finding ID | Why isolated SQL is required |
|---|---|
| MFSA-U03 | Live schema vs EF after apply |
| MFSA-001 / MFSA-002 | Fixture finds script; dump applies; `AppUser` empty after clean install |
| MFSA-006 / MFSA-009 / MFSA-010 | Overlap, hard delete, interview atomicity |
| MFSA-003 / MFSA-004 / MFSA-007 / MFSA-008 | Authorization and last-admin SQL tests |
| MFSA-018 | Journal path on SQL Server with `FeatureEnabled` still controlled by owners; this audit does not change the flag |
| MFSA-031 | Apply journal migration on a disposable copy; personnel upgrade still absent |
| MFSA-033 | Legacy fixture drop behavior vs isolated DI fixture |
| MFSA-029 / MFSA-030 | Concurrency and card unique index |
| MFSA-U04 | Stored path inspection on a disposable copy |

DI lifetime SQL tests on `413bb9ad` and Recovery SQL tests on `f594ad13` remain unexecuted in this delta.

---

## 5. Special-attention reassessments

### 5.1 MFSA-011 and MFSA-012 after DI commits

Inspected `2f031841`, `efce1222`, and `413bb9ad`.

- Composition root unchanged → **MFSA-011 OPEN**.
- `2f031841` scopes overview, assessment center, and supplementary, and adds factory lifetimes on Assessment/Department/Interview services. Remaining parameterless UI sites stay → MFSA-012 still open on that commit.
- `efce1222` routes the remaining UI consumers and adds `UiCreationSiteAuditTests` → **MFSA-012 FIXED IN CANDIDATE BRANCH**.
- `413bb9ad` ports lifetime tests onto `2f031841` only. It does not include hardening. SQL tests reported unexecuted.
- None of this is on `e36eeb95`.

### 5.2 MFSA-001, MFSA-002, MFSA-031, MFSA-033

Inspected separately:

| Path | MFSA-001 | MFSA-002 | MFSA-031 | MFSA-033 |
|---|---|---|---|---|
| Integrated baseline `SqlServerFixture` + README + `DbScript.sql` | OPEN | OPEN | OPEN on baseline | OPEN |
| DI / hardening candidates | Unchanged legacy fixture and dump | Unchanged | Unchanged | Unchanged |
| Isolated DI fixture `413bb9ad` | Finds `DbScript.sql`; skips dump `CREATE DATABASE` batches | Still applies dump table/seed batches, including admin hash, onto `HR_DI_LIFETIME_*` | No personnel migration pipeline | Does not drop `Personnel`; does not fix `SqlServerFixture` |
| Recovery R2.1 | Legacy fixture and `LastPersonnel.sql` messages remain | Dump unchanged | Journal-only EF migration → PARTIALLY FIXED | Legacy fixture unchanged |

### 5.3 MFSA-003, MFSA-004, MFSA-007, MFSA-008

Authorization source is unchanged in effect. DI commits add `Enter()` / factory constructors. `SaveAttemptAsync`, employee reads, `EnsureHeadquartersAsync`, assessment seed-on-read, and `AssignRolesAsync` still match the original defects. All four remain **OPEN**.

### 5.4 MFSA-009 and MFSA-010

Hard delete still destroys attempts and leave on Recovery R2.1. Interview persist still runs after employee commit; hardening only passes the factory into `InterviewService`. Both remain **OPEN**.

### 5.5 MFSA-018 and Recovery

Approved Recovery design (journal publication after durable employee commit) is implemented on candidate `f594ad13` behind `FeatureEnabled`, which seeds false. R2.1 corrects journal paths (sidecar reuse, omitted PersonFile, hash mismatch, lease renew, shared Document insert). That is candidate implementation. Default save path still matches MFSA-018. Offline SQLite tests are not SQL Server or Windows validation. Status: **PARTIALLY FIXED**. Not FIXED AND VALIDATED.

### 5.6 MFSA-U02 and MFSA-U03

Windows runtime evidence is unavailable. Live SQL evidence is unavailable. Both remain **NOT VERIFIED**.

---

## 6. Readiness pointer

Overall product readiness remains **NOT READY**. Per-domain classifications are unchanged from the previous audit. Detail is in `MASTER-UPDATED-PRODUCT-READINESS.md`. P0 sequencing is in `MASTER-P0-IMPLEMENTATION-PLAN.md`.

**Canonical counts:** OPEN 48. PARTIALLY FIXED 2. FIXED IN CANDIDATE BRANCH 1. FIXED AND VALIDATED 0. SUPERSEDED 0. NOT VERIFIED 4. Total 55.

**Canonical readiness:** Overall NOT READY. Core HR PARTIALLY READY. Security NOT READY. Data integrity NOT READY. Maintainability PARTIALLY READY. Operational NOT READY. Testability NOT READY. Deployment NOT READY.
