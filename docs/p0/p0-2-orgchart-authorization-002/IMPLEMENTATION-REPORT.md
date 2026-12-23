# P0-2 OrgChart Read Authorization — Implementation Report

Task: `TASK-SAMI-P0-2-ORGCHART-AUTHORIZATION-002`

## Parent and branch

| Item | Value |
|---|---|
| Exact parent SHA | `1b4343de89d9b2d334a12177cd6f7a5dd2dbc427` |
| Branch | `p0/p0-2-orgchart-read-authorization-002` |
| Previous P0-2 change | `docs/p0/p0-2-employee-read-authorization-001/IMPLEMENTATION-REPORT.md` |

This change closes the remaining direct `PersonnelDbContext` employee read on the OrgChart data-loading path. It does not add employee-self scoping or change session expiration.

## Files changed

- `HR.Core/Services/Org/OrgChartService.cs` (new)
- `HR/Pages/OrgChartPage.xaml.cs`
- `HR/Pages/DepartmentDetailPage.xaml.cs`
- `HR.Tests/OrgChartAuthorizationTests.cs` (new)
- `HR.Tests/UiCreationSiteAuditTests.cs`
- `HR.Tests/OfflinePersonnelDbContext.cs`
- `docs/p0/p0-2-orgchart-authorization-002/IMPLEMENTATION-REPORT.md` (this report)

## Before: OrgChart data-loading path

`OrgChartPage.ReloadAsync` created a page-owned `PersonnelDbContext` from `IDbContextFactory<PersonnelDbContext>`, called `new DepartmentService(db).EnsureHeadquartersAsync()`, then ran two page-level queries:

- `LoadDepartmentsAsync(db)` projected department id, title, parent, logo, manager id, and manager name from `db.Departments` / `department.Manager`.
- `LoadPeopleAsync(db)` projected employee id, department, name, position, deleted flag, and portrait path from `db.EmployeeSupplements`.

`DepartmentDetailPage.LoadChartAsync` reused those same page-level static queries on its own context.

Those projections already selected only directory fields, so they did not return national code, bank, salary, or documents. The remaining defect was the bypass: a signed-out caller, or any future widening of the page query, could read employee rows without `EmployeeReadAccess`.

## After: OrgChart data-loading path

`OrgChartPage` no longer creates a context or queries employees. It constructs `OrgChartService(_dbContextFactory)` and calls `LoadAsync(ensureHeadquarters: true)`.

`DepartmentDetailPage.LoadChartAsync` uses the same service with `LoadAsync()` so the department chart cannot keep the old page-level employee query.

`OrgChartService` follows the `EmployeeService` / `DepartmentService` factory convention:

- The factory constructor stores `IDbContextFactory<PersonnelDbContext>` and does not create a context.
- Each public read calls `Enter()`, creates one context, and disposes it when the operation ends.
- A borrowed `PersonnelDbContext` constructor remains available for tests and does not take ownership.
- `EnsureHeadquartersAsync` still runs on the same operation context as the subsequent chart reads, matching the previous OrgChart reload.

`OrgChartPage` keeps `IDbContextFactory<PersonnelDbContext>` only for service construction and back-navigation to `DepartmentsPage`.

Confirmation: `OrgChartPage.xaml.cs` contains no `CreateDbContext()`, no `EmployeeSupplements`, no `LoadPeopleAsync` / `LoadDepartmentsAsync`, and no `new DepartmentService(...)`. The focused source test `OrgChartPages_DoNotQueryPersonnelDbContextForEmployees` asserts that, and the runtime tests call `OrgChartService` directly.

## Authentication and EmployeeReadAccess

`OrgChartService.LoadAsync` and `LoadRedactedGraphsAsync` call `EmployeeReadAccess.RequireAuthenticated()` before `Enter()`. A signed-out session throws `UnauthorizedAccessException` (`برای مشاهده اطلاعات کارکنان باید وارد سامانه شوید.`) and the factory is not asked to create a context.

After load, the service applies the existing Viewer policy:

- `EmployeeReadAccess.Apply(departments)` redacts nested `Manager`, `Deputy`, and `CashCustodian`.
- `EmployeeReadAccess.Apply(employees)` redacts chart employees, including salary and non-portrait files.
- Nested `DirectManager` records are redacted with the same policy.

The snapshot returned to the UI is still the existing OrgChart projection:

- Departments: id, title, parent, logo, manager id, manager name
- People: employee id, department id, name, position, deleted flag, portrait path

Viewer therefore keeps the fields the chart already showed: names, positions, hierarchy, department logos, and portrait avatars. Restricted values are cleared on the loaded employee and nested manager graphs before mapping, and they are absent from `OrgDepartmentInput` / `OrgPersonInput`. HR and Admin keep the full loaded graphs; the chart projection itself is unchanged for every signed-in role.

Deleted employees are still returned with `IsDeleted = true`. `OrgChartLayout` continues to omit them from the tree.

## Regression tests

`HR.Tests/OrgChartAuthorizationTests.cs` signs in through `AuthSession` and calls the real `OrgChartService` against EF Core InMemory (`OfflinePersonnelDbContext`). SQL Server was not used.

Runtime checks:

- Signed-out `LoadAsync`, `LoadAsync(ensureHeadquarters: true)`, and `LoadRedactedGraphsAsync` throw unauthorized and create **zero** contexts.
- Viewer `LoadAsync` returns department title, manager name, logo, employee name, position, and portrait path. The serialized snapshot does not contain national codes, salary, Sheba, card number, or the resume path. `OrgChartLayout` still places the live employee and manager, keeps the portrait path, and omits the deleted employee.
- Viewer graphs redact employee and nested manager national code, identity numbers, salary, bank, background, family, and resume files. Portrait files remain.
- HR and Admin `LoadAsync` keep the same chart fields. Their loaded graphs keep national code, salary, bank card, background, family, resume, and manager national code.
- Factory `LoadAsync` creates one context and disposes it.
- `LoadAsync(ensureHeadquarters: true)` creates the headquarters department once.

Source check:

- `OrgChartPages_DoNotQueryPersonnelDbContextForEmployees` confirms `OrgChartPage` and the department-detail chart loader use `OrgChartService` and that `OrgChartPage` has no page-level employee query. This is not the proof of authorization; the service tests execute at runtime.

`UiCreationSiteAuditTests` now also forbids `new OrgChartService()` in UI code and requires the factory constructor on `OrgChartPage` and `DepartmentDetailPage`.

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
| 362 | 327 | 0 | 35 |

Focused OrgChart authorization tests:

```text
dotnet test HR.Tests/HR.Tests.csproj -c Release --no-build --filter FullyQualifiedName~OrgChartAuthorizationTests
```

| Total | Passed | Failed | Skipped |
|---|---|---|---|
| 8 | 8 | 0 | 0 |

SQL Server / LocalDB execution and the WPF interactive runtime remain **NOT TESTED**. `HR_TEST_SQL` and related SQL opt-in variables were not set. The `Personnel` database was not touched. Org chart, department detail, and avatar rendering were not hosted in WPF.

## Remaining P0-2 gaps

Closed in this change:

- OrgChart employee reads now require a signed-in session at the service boundary.
- Viewer OrgChart data keeps permitted chart fields and does not carry restricted employee or nested-manager fields.
- HR and Admin keep the full authorized graphs behind the same chart projection.
- `OrgChartPage` no longer queries `PersonnelDbContext` for employees.

Still open:

- SQL Server execution of these reads was not run.
- WPF Viewer/HR/Admin smoke of OrgChart and department-detail chart was not run.
- Other UI sites still create a context for non-OrgChart work: `EmployeeListPage` / `EmployeOverview` completeness readers, `AddEmployeePage` lookups, and `BasicInfo` exemption lookups. Those completeness readers already go through `ProfileCompletenessReader`, which requires a session.
- Viewer still sees phones, addresses, birth date, email, portrait photos, leave, and assessment scores on other screens. Those items stay outside the P0-2 reduced-field list, except portraits, which remain so existing Viewer screens continue to work.
- Employee-self scoping is still unimplemented.
- `GetByIdAsync` still returns soft-deleted employees.
- Session remains a static in-process object with no timeout or role re-read after login.
- `DepartmentService.EnsureHeadquartersAsync` itself still has no session check. OrgChart now calls it only after `OrgChartService` has required authentication.

## Restrictions confirmed

- No database migrations or schema changes.
- No SQL Server / LocalDB execution. `HR_TEST_SQL` and related SQL opt-in variables were not set. The `Personnel` database was not touched.
- Recovery and `FeatureEnabled` were not modified.
- No broad UI redesign.
- No pull request and no merge.
