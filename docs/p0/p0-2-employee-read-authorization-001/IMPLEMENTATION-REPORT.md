# P0-2 Employee Read Authorization — Implementation Report

Task: `TASK-SAMI-P0-2-EMPLOYEE-READ-AUTHORIZATION-IMPLEMENTATION-001`

## Parent and branch

| Item | Value |
|---|---|
| Exact parent SHA | `1a38235b29738fa121c8c8b7429a92c6f9d932ca` |
| Branch | `p0/p0-2-employee-read-authorization-001` |
| Architecture reference | Master Full System Audit — P0-2 / MFSA-003 |

`docs/master-full-system-audit-001/` is not present on the parent commit. The findings were inspected read-only with `git show` from `origin/audit/master-full-system-001` (`477fb2497249ff1c37e502fc3fd9fce81d122a88`). No other branch was merged or cherry-picked.

## Exact findings addressed

From `MASTER-PRIORITIZED-IMPLEMENTATION-ROADMAP.md` **P0-2**:

- Require a signed-in session on employee reads.
- Viewer receives a reduced field set (no national code, bank, background, salary, documents).
- HR/Admin keep the full file.

From `MASTER-FULL-SYSTEM-AUDIT.md` **MFSA-003 BLOCKER**:

- `GetAllAsync` / `GetByIdAsync` / `SearchAsync` had no read guard.
- Returned national codes, bank accounts, family, background records, salary, and documents.
- Employee list mapped `NationalCode`.
- Viewer UI hid edit buttons but still opened overview and assessment center.
- Correction: service-level read authorization and Viewer redaction.
- Test: Viewer `GetByIdAsync` returns a redacted file without bank/national-code/background; HR still receives the full file.

From `MASTER-SECURITY-AND-DATA-INTEGRITY-AUDIT.md`:

- Dashboard, overview, and assessment center loaded employee PII with no read guard.
- Sensitive file contents named in the same audit: national code, insurance number, bank account/Sheba/card, family, background/criminal, foreign relatives, salary, documents, interview audio.

This change implements MFSA-003 / P0-2 only. It does not close MFSA-014 (`GetByIdAsync` returns deleted employees), MFSA-041 (include graph size), or later employee-self scoping.

## Files changed

- `HR.Core/Services/Auth/EmployeeReadAccess.cs` (new)
- `HR.Core/Services/Auth/AppRoles.cs`
- `HR.Core/Services/Data/EmployeeService.cs`
- `HR.Core/Services/Data/DepartmentService.cs`
- `HR.Core/Services/Data/DashboardService.cs`
- `HR.Core/Services/Data/ProfileCompleteness.cs`
- `HR.Core/Services/Files/InterviewService.cs`
- `HR/Pages/EmployeeListPage.xaml.cs`
- `HR/Pages/EmployeOverview.xaml.cs`
- `HR.Tests/EmployeeReadAuthorizationTests.cs` (new)
- `HR.Tests/OfflinePersonnelDbContext.cs` (new)
- `HR.Tests/HR.Tests.csproj`
- `HR.Tests/EmployeeServiceFactoryLifetimeTests.cs`
- `HR.Tests/DiLifetimeConcurrencyTests.cs`
- `HR.Tests/DiLifetimeContextOwnershipTests.cs`
- `HR.Tests/DiLifetimeFailurePathTests.cs`
- `HR.Tests/DiLifetimeNestedOperationTests.cs`
- `HR.Tests/DiFinalizationFactoryLifetimeTests.cs`
- `HR.Tests/DashboardServiceFactoryLifetimeTests.cs`
- `HR.Tests/DashboardTests.cs`
- `HR.Tests/UiCreationSiteAuditTests.cs`
- `docs/p0/p0-2-employee-read-authorization-001/IMPLEMENTATION-REPORT.md` (this report)

## Authorization model

`EmployeeReadAccess` is the shared read seam.

- Signed-out callers are rejected with `UnauthorizedAccessException` (`برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.`) before a `DbContext` is created on the guarded employee/department/dashboard/interview/completeness reads.
- `Admin` or `HR` (`AppRoles.CanManagePeople`) keep the full employee file.
- `Viewer` (and any other signed-in role that cannot manage people) receives a redacted file.
- Writes remain on the existing `AccessGuard.RequirePeopleManagement()` / `RequireAdmin()` path.

## Service and data-access paths covered

### EmployeeService

| Method | Guard | Viewer result |
|---|---|---|
| `GetAllAsync` | signed-in session | redacted list |
| `GetByIdAsync` | signed-in session | redacted file, including nested `DirectManager` |
| `SearchAsync` | signed-in session | redacted list; national-code matching disabled for Viewer |
| `GetByPersonnelCodeAsync` | signed-in session | redacted employee |
| `GetByNationalCodeAsync` | full-file role required | Viewer is denied; the API itself is a national-code oracle |
| `ListDirectManagerOptionsAsync` | signed-in session | names and personnel codes only (no restricted fields in the projection) |
| `ExistsNationalCodeAsync` | people-management required | Viewer cannot probe national-code existence |
| `ExistsPersonnelCodeAsync` | signed-in session | boolean only |

Create/update/delete/restore keep the existing write guards.

### Secondary read paths

| Path | Change |
|---|---|
| `DepartmentService.GetAllAsync` / `GetByIdAsync` | Session required. Viewer redaction applied to `Manager`, `Deputy`, and `CashCustodian` employee navigations so a department read cannot leak a manager national code. |
| `DepartmentService.GetTreeAsync` / `ExistsTitleAsync` / `ListMembersAsync` / `CountMembersAsync` | Session required. Member rows already project name, personnel code, position, and start date. |
| `DashboardService.GetAsync` | Session required. Snapshot already projects name, photo, department, birth date, and leave — not national code, bank, salary, or documents. |
| `ProfileCompletenessReader.ReadAllAsync` | Session required. Returns completeness scores only. |
| `InterviewService.ListAsync` | Session required. Viewer rows keep date and interviewer; `Notes`, `AudioPath`, and `TranscriptPath` are cleared. |

## Fields redacted or denied for Viewer

Denied entirely:

- `GetByNationalCodeAsync`
- `ExistsNationalCodeAsync`
- national-code matching in `SearchAsync`

Cleared or emptied on returned employee graphs, including nested managers:

- `NationalCode`
- `BirthCertificateNumber`
- `InsuranceNumber`
- `BankAccounts` (account number, Sheba, card)
- `BackgroundRecords`
- `RelatedPersons` (family)
- `ForeignRelatives`
- `Supplement.Salary`
- `Supplement.BankAccountId` / `BankAccount`
- `Supplement.ResumeFileId` / `ResumeFile`
- non-portrait `PersonFiles` (resume, national-card scan, and other documents)
- course / education / language certificate file ids
- interview notes, audio path, and transcript path

Preserved for permitted Viewer workflows:

- name, email, personnel code, position, department, gender, marital status, hire date, leave status
- portrait photos (`FileType` title contains `عکس`) so list, overview, dashboard, and org-chart avatars keep working
- phones, addresses, education, courses, languages, software, self-assessment, and assessment history reads
- dashboard headcount and completeness percentages

## Indirect leak prevention

- Nested `Supplement.DirectManager` is redacted with the same field set, with a visited-id guard against cycles.
- Department manager/deputy/cashier navigations are redacted after load.
- Viewer search cannot match `NationalCode`, so a hit cannot confirm that a national code exists.
- Viewer list mapping also blanks `NationalCode` and the client-side list filter ignores national code.
- Overview completeness now reads `ProfileCompletenessReader` instead of scoring the redacted entity, so hiding national code and resume files does not silently drop the Viewer completeness card.
- Interview audio is not offered to Viewer because `AudioPath` is cleared before overview binds playback.

## UI

Appearance is unchanged. The list still shows name, email, position, department, status, performance, completeness, and portrait. Overview still shows directory identity, performance, facts, and interviews. Viewer interview rows no longer include notes or “صدا دارد” / “متن دارد” because those fields are cleared at the service.

## Regression tests

`HR.Tests/EmployeeReadAuthorizationTests.cs` signs in Viewer, HR, and Admin against `AuthSession` and calls the real services.

Because SQL Server / LocalDB execution is forbidden for this task, the tests use EF Core InMemory through `OfflinePersonnelDbContext`. That subclass converts `hierarchyid` to text only inside the test store. Production `PersonnelDbContext` is unchanged and still uses SQL Server.

Runtime checks:

- Full-file access is false for Viewer and a signed-out session, and true for HR and Admin.
- Signed-out `GetAllAsync`, `GetByIdAsync`, `SearchAsync`, `GetByPersonnelCodeAsync`, and `GetByNationalCodeAsync` throw unauthorized and create **zero** contexts.
- Viewer `GetByIdAsync` returns directory fields and hides national code, identity numbers, salary, bank, background, family, and resume documents. Nested manager national code is also cleared. Portrait files remain.
- HR and Admin `GetByIdAsync` keep national code, bank card, salary, background, family, resume, and manager national code.
- Viewer `GetAllAsync`, `SearchAsync("آوا")`, and `GetByPersonnelCodeAsync` hide restricted fields. Viewer `SearchAsync` of the national code does not find the employee.
- HR and Admin can still search and look up by national code.
- Viewer `GetByNationalCodeAsync` and `ExistsNationalCodeAsync` throw unauthorized.
- Viewer department `GetByIdAsync` returns the manager name and hides the manager national code. HR and Admin keep it.
- Viewer interview list hides notes and document paths. HR and Admin keep them.
- Viewer dashboard and completeness reads still succeed.
- Signed-out dashboard, interview, completeness, and department reads throw unauthorized.

Supplementary source check:

- `EmployeeUiPages_KeepServiceReadsAndDoNotReintroduceNationalCodeForViewer` confirms the list page uses `EmployeeReadAccess` and overview still loads through `GetByIdAsync` plus the completeness reader. This is not the proof of redaction; the service tests execute at runtime.

Existing lifetime tests that call employee, department, dashboard, interview, or completeness reads now sign in as HR so they still exercise context lifetime rather than the new session guard.

### Tested vs untested paths

Tested offline, without SQL Server:

- Service authorization and Viewer/HR/Admin redaction against the in-memory employee graph
- Signed-out rejection before context creation
- Existing offline lifetime, auth-role, and UI-creation tests

Not tested in this run:

- SQL Server / LocalDB (`HR_TEST_SQL` unset; `Personnel` not touched). SQL fixture tests skipped.
- WPF runtime: list, overview, dashboard, department detail, org chart, and interview playback were not hosted.
- Org chart still reads `PersonnelDbContext` directly. That projection already selects only name, position, department, deleted flag, and portrait path, so it does not return the P0-2 restricted fields. It was not given a new service wrapper in this change.
- Assessment history/pending/score reads remain available to Viewer, matching P0-3. Those APIs return assessment results, not the restricted employee-file fields.

## Validation

Release build:

```text
dotnet build HR.slnx -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true
```

Result: succeeded, 0 warnings, 0 errors.

Complete offline suite (`HR_TEST_SQL` unset; SQL Server / LocalDB not used):

```text
dotnet test HR.slnx -c Release --no-build
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 354 | 319 | 0 | 35 |

Focused P0-2 tests:

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~EmployeeReadAuthorizationTests
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 21 | 21 | 0 | 0 |

## Remaining security gaps

P0-2 / MFSA-003 is **partially closed**.

Closed in code and offline service tests:

- Unsigned employee-file reads are rejected at the service boundary.
- Viewer cannot retrieve national code, bank, background, salary, family, or non-portrait documents through the supported employee, department-manager, and interview service APIs covered above.
- HR and Admin keep the full file on those same APIs.

Still open:

- SQL Server execution of these reads was not run.
- WPF Viewer/HR/Admin smoke was not run.
- Org chart and any future UI code that queries `PersonnelDbContext` directly can still bypass `EmployeeService`. The current org-chart projection does not select restricted fields, but the bypass remains.
- Viewer still sees phones, addresses, birth date, email, portrait photos, leave, and assessment scores. Those items are outside the P0-2 reduced-field list, except portraits, which were kept so existing Viewer screens continue to work.
- Employee-self scoping is still unimplemented (`MFSA-021` / later roadmap).
- `GetByIdAsync` still returns soft-deleted employees (`MFSA-014`).
- Session remains a static in-process object with no timeout or role re-read after login.

## Restrictions confirmed

- No database migrations or schema changes.
- No SQL Server / LocalDB execution. `HR_TEST_SQL` and related SQL opt-in variables were not set. The `Personnel` database was not touched.
- Recovery was not modified.
- No broad UI redesign.
- No pull request and no merge.
