# TASK-RECOVERY-BASELINE-INTEGRATION-001

Candidate integrated source baseline for the Recovery rebuild. This report records verification and integration only. It is not authorization to begin Recovery implementation.

## Commit identity

The integrated source commit is the merge that combines the original UI histories. This report is added by a later commit on the same branch. The report commit SHA is the branch tip after that commit lands, and it is intentionally not written in this file, because a file cannot record the SHA of the commit that adds it.

| Role | SHA |
| --- | --- |
| Branch | `recovery-baseline/ui-integrated-b1f83b3` |
| Exact base | `b1f83b36cd8ac456728066505955cfd3c11d612d` |
| Integrated source commit | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Integrated source tree | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| First parent (UI-007, original object) | `44f48dd7fbce96a3ca49103231f1f0858f84767b` |
| Second parent (UI-005, original object) | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| Report commit | Not recorded here. It is the subsequent commit that adds only this file. |

`master` was not moved. It remained `a246f36e0b40e6f2ba54ddb741b2808ed51f9045`.

The integration commit message includes a `Co-authored-by` trailer added by the local commit hook. That trailer does not change the tree.

## Bundle hash verification

The UI history was imported from the published bundle. The objects were not recreated.

| Check | Result |
| --- | --- |
| Published branch | `docs/ui-validation-bundle` |
| Published commit | `755740276ced3754169a0b25836c04ba40753862` |
| Path | `docs/ui-validation-bundle/HR-ui-validation.bundle` |
| Raw URL | `https://raw.githubusercontent.com/shadowbootloader/HR/755740276ced3754169a0b25836c04ba40753862/docs/ui-validation-bundle/HR-ui-validation.bundle` |
| Expected SHA-256 | `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` |
| Downloaded file SHA-256 | `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` |
| Blob in the published commit | `f44d92134f61ff4915e13dffc5b01c991bde654f` (1,646,533 bytes) |
| SHA-256 of that blob | `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990` |
| `git bundle verify` | Bundle is okay. Complete history. Hash algorithm sha1. Six refs. |

The downloaded bytes and the blob stored at the published commit are the same hash.

Verified bundle refs, each matching the imported Git object:

| Ref | Commit |
| --- | --- |
| `refs/heads/baseline-b1f83b3` | `b1f83b36cd8ac456728066505955cfd3c11d612d` |
| `refs/heads/ui-004/department-static-event-lifetime` | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` |
| `refs/heads/ui-005/loginwindow-constructor-injection` | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` |
| `refs/heads/ui-006/department-staff-refresh` | `a2e8015d79de7ba62886c282655422eca81835ff` |
| `refs/heads/ui-006/department-staff-refresh-review-fixes` | `b2707627914976a6d03e4bb2c4f4f67612058ea0` |
| `refs/heads/ui-007/department-kpi-refresh` | `44f48dd7fbce96a3ca49103231f1f0858f84767b` |

Object check of both UI histories, including every ancestor back through the repository root: zero missing objects. Each of the six commits above has a complete tree of 402 blobs.

## Original UI commits

Both required commits descend from `b1f83b36cd8ac456728066505955cfd3c11d612d`. Their original commit objects are unchanged and are ancestors of the integrated source commit.

| Label | SHA | Parent | Subject |
| --- | --- | --- | --- |
| Base | `b1f83b36cd8ac456728066505955cfd3c11d612d` | `5794c0da9198a16f200088dccea559831ede4ac9` | fix(employees): give each factory operation its own context |
| UI-004 | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | base | fix(ui): tie DepartmentDetailPage static event subscription to Loaded/Unloaded |
| UI-006 | `a2e8015d79de7ba62886c282655422eca81835ff` | UI-004 | fix(ui): refresh DepartmentDetailPage staff rows after row actions |
| UI-006 review fixes | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | UI-006 | fix(ui): harden department staff refresh against partial failure and tab-switch overlap |
| UI-007 | `44f48dd7fbce96a3ca49103231f1f0858f84767b` | UI-006 review fixes | feat(ui): refresh department header KPIs after personnel row actions |
| UI-005 | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | base | refactor(ui): inject the context factory into LoginWindow |

UI-005 is a direct child of the base. UI-007's first-parent chain is UI-007, UI-006 review fixes, UI-006, UI-004, base. No other parents exist on those commits.

## Integrated commit ancestry

The branch was created at the exact base, fast-forwarded to the original UI-007 commit, then merged with the original UI-005 commit. The fast-forward did not create a commit. The only new commit is the merge.

```
*   e36eeb959af3db81482450ddf21d8c0f1d9a9c55  integrate(ui): combine UI-007 ancestry with UI-005
|\
| * 49283b34f4f8c7d60c43c768eddd8b33b303d89f  UI-005
* | 44f48dd7fbce96a3ca49103231f1f0858f84767b  UI-007
* | b2707627914976a6d03e4bb2c4f4f67612058ea0  UI-006 review fixes
* | a2e8015d79de7ba62886c282655422eca81835ff  UI-006
* | 2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b  UI-004
|/
* b1f83b36cd8ac456728066505955cfd3c11d612d  base
```

Commits reachable from the integrated source commit and not reachable from the base:

| SHA | Parents | Subject |
| --- | --- | --- |
| `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` | `44f48dd7fbce96a3ca49103231f1f0858f84767b` `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | integrate(ui): combine UI-007 ancestry with UI-005 on the DI baseline |
| `44f48dd7fbce96a3ca49103231f1f0858f84767b` | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | feat(ui): refresh department header KPIs after personnel row actions |
| `b2707627914976a6d03e4bb2c4f4f67612058ea0` | `a2e8015d79de7ba62886c282655422eca81835ff` | fix(ui): harden department staff refresh against partial failure and tab-switch overlap |
| `a2e8015d79de7ba62886c282655422eca81835ff` | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | fix(ui): refresh DepartmentDetailPage staff rows after row actions |
| `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | `b1f83b36cd8ac456728066505955cfd3c11d612d` | refactor(ui): inject the context factory into LoginWindow |
| `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | `b1f83b36cd8ac456728066505955cfd3c11d612d` | fix(ui): tie DepartmentDetailPage static event subscription to Loaded/Unloaded |

`git diff` from UI-007 to the integrated source commit is byte-identical to `git diff` from the base to UI-005. `git diff` from UI-005 to the integrated source commit is byte-identical to `git diff` from the base to UI-007.

## Conflicts

No overlapping paths. No conflict markers. Neither side was discarded.

UI-007 and its ancestry change only `HR/Pages/DepartmentDetailPage.xaml.cs`. UI-005 changes only `HR/App.xaml.cs`, `HR/Pages/LoginWindow.xaml.cs`, and `HR/Pages/MainWindow.xaml.cs`.

## Complete changed-file list

Versus the base, the integrated source tree changes four files. Added and deleted line counts are from `git diff --numstat`.

| File | Added | Deleted | Blob at integrated source | Taken from |
| --- | --- | --- | --- | --- |
| `HR/App.xaml.cs` | 11 | 4 | `54efd005be8322f286bfccfe9e1e5dc3a82e2194` | UI-005, identical blob |
| `HR/Pages/DepartmentDetailPage.xaml.cs` | 129 | 5 | `aa2c469db3ea3b99e4cf492c3c2f20b10b56cafd` | UI-007, identical blob |
| `HR/Pages/LoginWindow.xaml.cs` | 3 | 11 | `cdf81e39be0e5abc2d6be23b1d7d753813228cf1` | UI-005, identical blob |
| `HR/Pages/MainWindow.xaml.cs` | 1 | 1 | `14ed016a8e5b400fbd717fbbad1918a023d0e5b0` | UI-005, identical blob |

Combined stat versus the base: 4 files changed, 144 insertions, 21 deletions.

Per original commit, the same paths:

| Commit | File | Added | Deleted |
| --- | --- | --- | --- |
| UI-004 `2fcfed7f` | `HR/Pages/DepartmentDetailPage.xaml.cs` | 13 | 2 |
| UI-006 `a2e8015d` | `HR/Pages/DepartmentDetailPage.xaml.cs` | 53 | 1 |
| UI-006 review fixes `b2707627` | `HR/Pages/DepartmentDetailPage.xaml.cs` | 12 | 2 |
| UI-007 `44f48dd7` | `HR/Pages/DepartmentDetailPage.xaml.cs` | 53 | 2 |
| UI-005 `49283b34` | `HR/App.xaml.cs` | 11 | 4 |
| UI-005 `49283b34` | `HR/Pages/LoginWindow.xaml.cs` | 3 | 11 |
| UI-005 `49283b34` | `HR/Pages/MainWindow.xaml.cs` | 1 | 1 |

What those changes do:

- UI-004 subscribes `DepartmentDetailPage` to the static `EmployeeRowControl.NavigationRequested` event on Loaded and unsubscribes it on Unloaded.
- UI-006 reloads staff rows after `ListRefreshRequested`, with one active load and one coalesced pending reload.
- UI-006 review fixes restore the previous staff list if a reload fails after the list was cleared, and avoid a second staff load while a reload is already running.
- UI-007 also rebinds header KPIs through `BindDepartmentAsync` after a personnel row action, preserving the active tab, with its own single-flight queue.
- UI-005 removes `LoginWindow`'s `App.Services` lookup. `App` resolves `IDbContextFactory<PersonnelDbContext>` once and passes that instance to `LoginWindow` and `MainWindow`. `MainWindow` gains an `ArgumentNullException` guard.

The report commit adds one further path, `docs/recovery-baseline-integration-001/BASELINE-INTEGRATION-REPORT.md`. That path is not part of the integrated source tree `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`.

## Scope check

The diff from the base to the integrated source commit contains no `Recovery`, `FeatureEnabled`, `W30`, `W31`, `appsettings`, or `Migration` text.

No Recovery source was added. No database script, migration, production configuration, or `FeatureEnabled` value was changed. No application data files were read or written. W30 and W31 were not implemented. No existing branch, including `master`, was modified.

## Build and test results

Environment: Linux, .NET SDK 10.0.405 installed for this validation run only. Nothing from that install was committed. `HR_TEST_SQL` was unset. No SQL connection was opened and no migration was run.

| Check | Result |
| --- | --- |
| `dotnet build HR/HR.csproj` | Failed, exit 1. `NETSDK1100`: Windows targeting is off by default on Linux. The project file was not edited. |
| `dotnet build HR/HR.csproj -p:EnableWindowsTargeting=true` | Succeeded. 0 warnings, 0 errors. Output `HR/bin/Debug/net10.0-windows/HR.dll`. The property was passed only on the command line. |
| `dotnet test HR.Tests/HR.Tests.csproj` | Passed. Failed 0, passed 146, skipped 16, total 162, duration 5 s. |

The 16 skipped tests are the SQL-backed tests. With `HR_TEST_SQL` unset, `SqlServerFixture` returns before opening a connection. They were not executed.

`HR.Tests` references `HR.Core` only. Those 146 passing tests do not compile or execute the WPF pages. The Windows-targeted compile of `HR/HR.csproj` is the check that compiled the four integrated files.

Windows/WPF runtime validation: NOT TESTED. The assembly was not launched. No Windows desktop session was available.

## Unresolved concerns

- LoginWindow constructor injection and the department staff/KPI refresh were compiled, and they were not run.
- The automated suite does not cover `HR/Pages` or `HR/App.xaml.cs`.
- The original UI commits record that they were not built in the environment that created them. This integration compiled them later on Linux with `EnableWindowsTargeting`; that does not replace a Windows runtime pass.
- This branch is a candidate baseline awaiting Chief Architect approval. Recovery implementation is not authorized by this integration.
