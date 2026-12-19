# Windows Candidate Validation 006

## Metadata & environment

- Repository: https://github.com/shadowbootloader/HR
- Date: 2026-12-19 (America/Los_Angeles)
- Machine: DESKTOP-C119185, Microsoft Windows NT 10.0.26300.0 (26H2)
- .NET SDK used (`dotnet --version` in each worktree): 11.0.101 (installed SDKs: 8.0.428, 11.0.101)
- Runtimes: Microsoft.NETCore.App 8.0.27, 8.0.34, 9.0.23, 10.0.16, 11.0.1; WindowsDesktop.App and AspNetCore.App matching; tests ran on net10.0
- Each commit validated independently in its own clean detached worktree; no branches combined, no cherry-picks.

## Restrictions compliance

- No SQL Server / LocalDB connection; `HR_TEST_SQL_OPT_IN`, `HR_TEST_SQL`, `HR_DI_LIFETIME_SQL_OPT_IN` explicitly removed from the process environment.
- HRSmoke not started, stopped, modified, or deleted. No sqlcmd. No database creation. No CREATE/VERIFY scripts. No Personnel access.
- No source/test modifications, no PR, no merge. Only this report committed on a docs-only branch.
- Interactive WPF testing NOT EXECUTED (not required).

## Summary matrix

| Candidate | HEAD | Parent | Restore | Build (TWAE) | Full offline (P/F/S/T) | Focused (P/F/S/T) | Verdict |
|---|---|---|---|---|---|---|---|
| Morgan | 525124a92ad3a79b85c86a5d81f92ca114957005 | b6a51be444aedccbdf81100ca7182e5bb50ea446 | 0 | 0 W / 0 E | 529/0/26/555 | 219/0/0/219 | PASS |
| Sami | 03caf4df5db157660a6eaa87543f8d793ec3c564 | 1b4343de89d9b2d334a12177cd6f7a5dd2dbc427 | 0 | 0 W / 0 E | 327/0/35/362 | 14/0/0/14 | PASS |
| Master | 3c44a1aba4414793f6623710e841646145e1232f | eb42c4641a7a4ca4f36fddbb59dffb6153057599 | 0 | 0 W / 0 E | 304/0/35/339 | 24/0/0/24 | PASS |

## Morgan

- HEAD: `525124a92ad3a79b85c86a5d81f92ca114957005`
- Parent (HEAD^): `b6a51be444aedccbdf81100ca7182e5bb50ea446`
- Subject: test(sql): reject bare Personnel objects and four-part names
- Worktree: clean detached worktree `hr-cand-val-006\morgan`
- `git status --short`: clean (empty)
- `git fsck --no-dangling`: exit 0
- `dotnet restore HR.slnx`: exit 0
- `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`: exit 0, 0 warnings, 0 errors, ~19s
- Full offline tests (`dotnet test HR.slnx -c Release --no-build`): exit 0 — Passed 529, Failed 0, Skipped 26, Total 555
- Skipped (26) by exact reason:
- 10 × `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- 16 × `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
- Focused filter: `FullyQualifiedName~SqlSafetyScanner|FullyQualifiedName~SqlFixtureSafety|FullyQualifiedName~DiLifetimeSqlFixtureSafety` — exit 0 — Passed 219, Failed 0, Skipped 0, Total 219
- Interactive WPF testing: NOT EXECUTED / NOT REQUIRED
- **Verdict: PASS**

## Sami

- HEAD: `03caf4df5db157660a6eaa87543f8d793ec3c564`
- Parent (HEAD^): `1b4343de89d9b2d334a12177cd6f7a5dd2dbc427`
- Subject: fix(auth): require a session for OrgChart employee reads
- Worktree: clean detached worktree `hr-cand-val-006\sami`
- `git status --short`: clean (empty)
- `git fsck --no-dangling`: exit 0
- `dotnet restore HR.slnx`: exit 0
- `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`: exit 0, 0 warnings, 0 errors, ~18s
- Full offline tests (`dotnet test HR.slnx -c Release --no-build`): exit 0 — Passed 327, Failed 0, Skipped 35, Total 362
- Skipped (35) by exact reason:
- 19 × `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- 16 × `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
- Focused filter: `FullyQualifiedName~OrgChartAuthorization|FullyQualifiedName~UiCreationSiteAudit` — exit 0 — Passed 14, Failed 0, Skipped 0, Total 14
- Interactive WPF testing: NOT EXECUTED / NOT REQUIRED
- **Verdict: PASS**

## Master

- HEAD: `3c44a1aba4414793f6623710e841646145e1232f`
- Parent (HEAD^): `eb42c4641a7a4ca4f36fddbb59dffb6153057599`
- Subject: fix(auth): close P0-6 review findings I-2, I-3, I-5, and I-6
- Worktree: clean detached worktree `hr-cand-val-006\master`
- `git status --short`: clean (empty)
- `git fsck --no-dangling`: exit 0
- `dotnet restore HR.slnx`: exit 0
- `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`: exit 0, 0 warnings, 0 errors, ~10s
- Full offline tests (`dotnet test HR.slnx -c Release --no-build`): exit 0 — Passed 304, Failed 0, Skipped 35, Total 339
- Skipped (35) by exact reason:
- 19 × `SQL-SERVER-REQUIRED: متغیر HR_DI_LIFETIME_SQL_OPT_IN تنظیم نشده است؛ آزمون SQL عمر زمینه در اجرای آفلاین رد می‌شود.`
- 16 × `SQL opt-in HR_TEST_SQL_OPT_IN is not set; legacy SQL tests are skipped. HR_TEST_SQL alone cannot start fixture setup.`
- Focused filter: `FullyQualifiedName~LastAdmin` — exit 0 — Passed 24, Failed 0, Skipped 0, Total 24
- Interactive WPF testing: NOT EXECUTED / NOT REQUIRED
- **Verdict: PASS**

## Cleanup

All three validation worktrees removed with `git worktree remove --force` followed by `git worktree prune`.
