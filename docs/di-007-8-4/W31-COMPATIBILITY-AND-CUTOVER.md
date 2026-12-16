# W31 compatibility and cutover

A row in `DocumentStorageControl` does not stop a binary that never reads it. This cutover uses a schema change the current SQL text cannot survive, applied only after the journal-aware build is the one operators launch. There is no claim that a client census proves every old copy is gone.

## What the baseline actually does

Startup does not open the database and does not migrate. `App.OnStartup` (`App.xaml.cs:30–37`) builds the factory, shows login, and does not call `Database.Migrate`. The repository has no `Migrations` folder. `HR.csproj` and `HR.Core.csproj` set no assembly version. Nothing at startup reports a client version to SQL.

The connection is Windows integrated security. `PersonnelConnection.Resolve` (`PersonnelConnection.cs:14–18`) uses `PERSONNEL_CONNECTION` when set, otherwise `appsettings.json`, otherwise the fallback `Trusted_Connection=True` (`:11–12`, and `HR/appsettings.json:3`). `AppComposition.Configure` (`AppComposition.cs:28`) and `PersonnelDbContext.OnConfiguring` (`PersonnelDbContext.cs:17–25`) both call `Resolve`. An old exe and a new exe running as the same Windows user are the same SQL login. Revoking that login stops both. Copying a new connection string into the old `appsettings.json` would put the old exe back on the database. A login cutover is not a gate the unmodified binary cannot bypass.

`Application Name` is chosen by the client. A logon trigger that trusts it is bypassed by editing the connection string. It is not the v1 gate.

EF Core selects the columns the old model knows. Extra tables and extra columns are ignored. A marker table is invisible to the old binary. A trigger on `INSERT` or `UPDATE` runs only when that statement reaches SQL. The legacy file deletes happen earlier:

| Path | First database call | First destructive file call |
| --- | --- | --- |
| Employee save | `DocumentLinkService.SyncEmployeeAsync` queries `Document` (`DocumentLinkService.cs:29–31`) | `LinkAsync` promotes at `:130`, `RetireMissing` deletes at `:163` |
| Department logo | `DepartmentService.CreateAsync` saves the department at `:130` before `SyncDepartmentLogoAsync` queries `Document` at `:65–67`. Update assigns `LogoPath` in memory at `:180`, then syncs at `:231` | Promote and `RetireMissing` run only after that `Document` query |
| Department delete | `RemoveDepartmentAsync` queries `Document` (`:99`) | `RemoveRows` deletes at `:177` |
| Employee hard delete | `RemoveEmployeeAsync` queries `Document` (`:93`) | `RemoveRows` at `:177` |
| Interview replace | `ReplaceAsync` queries `InterviewRecord` (`InterviewService.cs:47`) | `Promote` at `:60–61` and `:73` |

`ImagePicker.Stage` (`ImagePicker.cs:60`) copies into `_staging/` and does not delete a committed file. `DeleteUnreferenced` has no production caller.

A missing table or column makes those queries throw `SqlException` before `Promote` or `TryDelete`. `DepartmentService.CreateAsync` catches only `DbUpdateException` (`:135`). A failed `Document` query is not that type and leaves the method. The department insert at `:130` has already committed if it used the old `LogoPath` column. That is why the cutover also renames `LogoPath`: the old insert must fail, not store a staged path and then throw.

## v1 gate

The journal-aware build is the minimum supported client once cutover has been applied. There is no numeric product version in the project files to compare. Support is the schema probe below, not an assembly attribute.

The operator-applied cutover script renames:

| Current name | Name the old SQL uses | New name |
| --- | --- | --- |
| Table `Document` | `PersonnelDbContext.cs:606` | `DocumentFile` |
| Table `InterviewRecord` | `PersonnelDbContext.cs:742` | `InterviewRecordFile` |
| Column `Department.LogoPath` | `PersonnelDbContext.cs:258` | `LogoStoredPath` |

The new build maps those names. The old build still emits `Document`, `InterviewRecord`, and `LogoPath`. SQL Server returns an invalid-object or invalid-column error. The file calls listed above do not run. Login tables are unchanged, so the old program can still open the login window and then fail on the first employee, department, or interview operation that touches the renamed objects.

The script is manual. Startup continues not to call `Migrate`, so the first launch of the new build does not rename the database under an operator who has not run the script, and the old build has no migration code that could rename it back.

The new build probes once per process, on the same connection it uses for work:

- `OBJECT_ID(N'dbo.DocumentFile')` is not null
- `OBJECT_ID(N'dbo.InterviewRecordFile')` is not null
- `COL_LENGTH(N'dbo.Department', N'LogoStoredPath')` is not null
- `OBJECT_ID(N'dbo.Document')` is null

All four are required before `FeatureEnabled` may be set to 1 and before any journal promote or delete runs. If the flag is already 1 and the probe fails, file create, replace, interview replace, and hard delete are refused. The legacy pre-commit delete path does not run.

## Phases

**Phase A. Deploy, do not enforce.** Install the journal-aware build. Leave the flag off. Leave the old table names. The probe sees the old schema, so the flag cannot be turned on. An old exe that is still launched still runs today's `Promote` and `TryDelete`. Phase A does not claim those copies are blocked. Replacing shortcuts and removing old copies is operational hygiene, not a proof.

**Phase B. Cutover.** Follow the maintenance procedure below. Do not apply the rename while any HR process or SQL session is still running. From the moment the rename commits, an unmodified old binary fails on the queries above, including one that was offline and connects later. The new build's probe passes before normal access returns. The flag stays off until an operator turns it on. With the flag off and the new schema, the new build does not use pre-commit `TryDelete`. File saves either wait for the flag or, when no group is open, publish through the W30 protocol in the same process. They do not call `FileStorageService.Promote` at `:107` or `MoveMeta` at `:333`.

**Phase C. Flag on.** New saves write journal groups. The processor drains them with W30 publication. Open groups keep the owner lock.

There is no heartbeat that proves every copy of the old executable has been deleted from disk. `App.OnStartup` does not report a version (`App.xaml.cs:30–37`). The maintenance procedure proves something narrower and required: no HR process is running and no SQL session from the application is open at the moment of the rename. An old copy that is not running fails closed when it next opens a renamed object. An old copy that is frozen after its query and before `Promote` is required to be stopped before the rename. The rename does not stop that process by itself.

## Mechanisms that were rejected as the sole gate

| Mechanism | Why it does not, by itself, stop this binary |
| --- | --- |
| `DocumentStorageControl` row | The old build never reads it |
| Trigger on later `INSERT`/`UPDATE` | `TryDelete` and `Promote` have already run |
| Disable the shared Windows login | Stops the new build too, because both use `Trusted_Connection` |
| New SQL password in the new config | The old build uses whatever connection string is copied beside it |
| `Application Name` logon trigger | The old `appsettings.json` can be edited |
| Assembly version check | No version is recorded, and the database never sees it |

A central file service that is the only writer of the store would stop a desktop exe from deleting files directly. v1 does not add one. Clients still write the root they are configured to use. Direct access to that folder, outside either exe, remains possible for an account that has NTFS or share permission.

## Rollback and emergency disable

Turning the flag off does not restore the old table names and does not make the old exe safe. With the new schema and the flag off:

- An open group stays open. The processor keeps draining it with W30 publication. A new file save rolls back.
- No open group: the supported build still publishes by the W30 protocol. It does not return to pre-commit delete.

Reversing the rename would make the old exe able to delete files again. v1 does not include that reverse script. Emergency recovery is the journal-aware build at schema version 1, draining open groups. Hand-deleting files is not a step.

## Maintenance procedure

Phase B is this sequence. Skipping a step is not a cutover.

1. Stop every running HR instance, on every machine that uses this database and this file root. Closing the window is the stop. A process that is frozen is terminated. Confirm the process list has no `HR` executable.
2. Quiesce. On SQL Server, list sessions whose program or host is an HR client (`sys.dm_exec_sessions`). The count for this application is zero. On the file root, no HR process has a file open. The operator records the session list and the process list before continuing.
3. Keep them stopped. For the window, set the database to restricted access or disable the logins the clients use, and pause the share if the root is UNC, so a late start cannot open a new connection or a new file handle. The operator's own admin connection remains.
4. Only then run the rename in one SQL transaction: `Document` to `DocumentFile`, `InterviewRecord` to `InterviewRecordFile`, `Department.LogoPath` to `LogoStoredPath`.
5. Start one new build and run the schema probe. Normal access stays disabled until all four probe conditions succeed.
6. Restore logins and the share only after that probe. The flag is still off until a later explicit step.

## Frozen old process

`SyncEmployeeAsync` queries `Document` at `DocumentLinkService.cs:29` and only then calls `Promote` (`:130`) or `TryDelete` (`:163`). `ReplaceAsync` queries `InterviewRecord` at `InterviewService.cs:47` and promotes at `:60–61`. `RemoveRows` deletes at `DocumentLinkService.cs:177` after the query at `:93` or `:99`. `DepartmentService.CreateAsync` saves at `:130` before the logo sync.

If that query has already returned and the process is frozen, a later rename does not rewind the process to the query. `Promote` and `TryDelete` do not look up the table name again. The rename alone does not stop that process.

The maintenance procedure stops it before the rename. Step 1 ends the process. Step 2 checks that no session remains. Step 3 refuses a new connection until step 5. There is no frozen process left to resume into `Promote`.

## Production call order

Tests are not in this list. Read-only `FullPath` calls do not change bytes or committed paths: `ImagePicker.Load` (`ImagePicker.cs:30`), `EmployeOverview` audio (`EmployeOverview.xaml.cs:130`), `DocumentLinkService` existence checks (`:39`, `:114`), `InterviewService.Promote` existence check (`:71`).

| Path | Order | After the rename, before any destructive file call |
| --- | --- | --- |
| `ImagePicker.Choose` (`ImagePicker.cs:60`) to `Stage` / `CopyInto` (`FileStorageService.cs:81–84`, `:223`) | File copy into a new `_staging/{guid}` name. No SQL. `overwrite: false` | Still runs. It creates a new staged name. It does not open, move, or delete a committed path |
| `InterviewInfo` pickers (`InterviewInfo.xaml.cs:51`, `:58`) | Same `Stage` | Same residual: a new staged file only |
| `PersonFileChildMapper.AddIfAny` (`PersonFileChildMapper.cs:46–58`) | In-memory `FileAddress`. Not committed here | No file call |
| `AddDepartmentPage` builds `LogoPath` (`AddDepartmentPage.xaml.cs:219`) | In memory until `DepartmentService` | No file call |
| `InterviewInfo` draft paths (`InterviewInfo.xaml.cs:73–74`) | In memory until `ReplaceAsync` (`:43`) | No file call |
| `EmployeeService.CreateAsync` (`EmployeeService.cs:237`, then `:241–246`) | `SyncEmployeeAsync` queries `Document` (`DocumentLinkService.cs:29`) before `LinkAsync` `:130`, `TryDelete` `:125` or `:163`, and before the employee transaction | Query throws. No promote, no delete, no employee commit |
| `EmployeeService.UpdateAsync` (`:384`, then `:388–392`) | Same sync order | Same |
| `EmployeeService.HardDeleteAsync` (`:555`, `PersonFile` remove `:570`, save `:589`) | `RemoveEmployeeAsync` queries `Document` (`DocumentLinkService.cs:93`) then `RemoveRows` `:177` | Query throws. No `TryDelete` |
| `DepartmentService.CreateAsync` (`:130–132`) | `SaveChanges` of `Department`, including `LogoPath`, then `SyncDepartmentLogoAsync` (`DocumentLinkService.cs:65`) | `LogoPath` rename makes the insert fail at `:130` (`DbUpdateException` at `:135`). No sync, no promote. `Document` rename alone would be too late for this insert |
| `DepartmentService.UpdateAsync` (`:180`, `:231–232`) | In-memory `LogoPath`, then sync query, then `SaveChanges` | `Document` query throws before `Promote` and before `SaveChanges` |
| `DepartmentService.DeleteAsync` (`:292–294`) via `DepartmentDetailPage` (`DepartmentDetailPage.xaml.cs:232`) | `RemoveDepartmentAsync` queries `Document` (`:99`) then `TryDelete` (`:177`) then department delete | Query throws. No delete |
| `InterviewService.ReplaceAsync` (`:47–65`) and `Promote` (`:68–73`) | Query, then `FileStorageService.Promote` (`:112` or `:114`) and `MoveMeta` (`:333–334`), then `SaveChanges` at `:65` | Query throws. No move, no copy, no meta delete |
| `FileStorageService.DeleteUnreferenced` (`:161`, delete at `:179`) | No production caller. Test `FileStorageTests.cs:49` only | Not a production path |

`File.Move` and `File.Copy` in production are reached only through `Promote` (`:112`, `:114`), `MoveMeta` (`:334`), and `Stage` (`:223`). `File.Delete` in production is `TryDelete` (`:147`, `:154`) and `MoveMeta` (`:333`). Those sit after the queries in the table, except `Stage`.

## Cutover failures

SQL Server rolls back a DDL transaction that does not commit. A failure halfway, or a disconnect of the admin session, leaves the old names if the transaction aborts, or the new names if it committed. The operator reads `OBJECT_ID` and `COL_LENGTH` before any retry. The operator does not run a second rename against a half-observed guess. There is no automatic script that renames `DocumentFile` back to `Document`.

Probe failure: logins and the share stay disabled. The flag stays off. The operator fixes the schema or the build and runs the probe again.

An old client that connects after access returns gets the invalid-object or invalid-column error on the paths in the table. The existing UI shows `ex.Message`. The operator message to users is that the previous program cannot save and they must open the new build. The old program has not deleted a committed file on that attempt, because the query failed first. A client that was stopped in step 1 is not an exception.

## Residual facts

Before Phase B, an old exe can still perform today's file flow. That window is explicit. After Phase B, the same exe fails the renamed queries before those file calls. A person or script with write permission on the store can still delete files without using either exe. Closing that gap is the deferred central store, not this cutover.
