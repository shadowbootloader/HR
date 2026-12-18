# TASK-UI-VALIDATION-005 — Windows Execution Readiness

## Final status: **BLOCKED — WINDOWS ENVIRONMENT UNAVAILABLE**
No Windows validation, build, test or smoke scenario was executed. No result below is simulated.

## Baseline (verified in the repository)
| Item | Commit | Verified |
|---|---|---|
| UI-004 | `2fcfed7f6c4409bd9d69db3a8c1bdb8e605e1f8b` | matches bundle ref |
| UI-005 | `49283b34f4f8c7d60c43c768eddd8b33b303d89f` | matches bundle ref |
| UI-006 (review fixes) | `b2707627914976a6d03e4bb2c4f4f67612058ea0` | matches bundle ref |
| UI-007 | `44f48dd7fbce96a3ca49103231f1f0858f84767b` | matches bundle ref |
| Harness | `3b9ba1bf6172b889b213e69c4542f70e35e8c5f8` | commit exists |
| Corrected checklist | `1e2f816c8df494fd405e89ac9bd6eda88ab816be` | = branch head `docs/ui-validation-003-hardening` (`git ls-remote`) |

Note: the task text gives UI-007 as `44f48dd7fbce96a3ca49103231f1f0858f84767` (39 characters, a trailing `b` is missing). The real 40-character commit is `44f48dd7fbce96a3ca49103231f1f0858f84767b`; the script uses the correct value.

## Phase 1 — Environment assessment (actual evidence, this session)
| Requirement | Result | Evidence |
|---|---|---|
| Windows OS | **NO** | `uname -srm`: `Linux 6.18.44-fc-v2836 x86_64`; Ubuntu 24.04.5 LTS |
| PowerShell 7+ | **NO** | `which pwsh powershell pwsh.exe` found nothing |
| .NET SDK | **NO** | `which dotnet` found nothing; `/usr/share/dotnet`, `/usr/lib/dotnet`, `~/.dotnet` absent |
| WPF build/runtime | **NO** | needs Windows + `net10.0-windows` workload; no `wine`/`mono`/`msbuild` |
| Disposable SQL Server DB | **NO** | no `sqlcmd`/`sqllocaldb`; nothing listening on 1433 |
| Run approved `validate-ui.ps1` | **NO** | needs the four items above, plus NuGet access: `api.nuget.org` is refused by this session's network policy (HTTP 403 from the agent proxy) |

Safety environment (verified): `HR_TEST_SQL`, `HR_TEST_SQL_RECOVERY`, `PERSONNEL_CONNECTION` are all unset here.

## Missing prerequisites
Windows 10/11 x64; PowerShell 7.0+; Git for Windows; .NET 10 SDK (with Windows desktop/WPF support); NuGet access; a dedicated disposable SQL instance (preferably a private LocalDB instance) for the manual checklist; SSMS (or equivalent) for session and count evidence; Extended Events permission on that disposable instance for F12.

## Handoff instructions for a Windows operator
1. Obtain files from GitHub `shadowbootloader/HR`: bundle `docs/ui-validation-bundle/HR-ui-validation.bundle` (branch `docs/ui-validation-bundle`); `validate-ui.ps1` and `RUNTIME-SMOKE-CHECKLIST.md` from commit `1e2f816c8df494fd405e89ac9bd6eda88ab816be` (`docs/ui-validation-001/`).
2. Verify the files (PowerShell 7):
   - `(Get-FileHash .\HR-ui-validation.bundle -Algorithm SHA256).Hash.ToLower()` must equal `3646a47989270a7353189d65dc84ed85ddb21da008b418929f44bb12bfc97990`.
   - `git hash-object .\validate-ui.ps1` must equal `9951d348253389a872f5a60d1c87d8a135068307`.
   - `git hash-object .\RUNTIME-SMOKE-CHECKLIST.md` must equal `f601a224d628879ada660101a9b5b95b7cb31df3`.
3. Verify tools: `$PSVersionTable.PSVersion` (>= 7.0), `dotnet --list-sdks` (>= 10.x), `git --version`.
4. Make sure `HR_TEST_SQL`, `HR_TEST_SQL_RECOVERY`, `PERSONNEL_CONNECTION` are unset in that console (`Get-ChildItem Env:HR_TEST*,Env:PERSONNEL*` prints nothing).
5. Run: `pwsh -NoProfile -File .\validate-ui.ps1 -Bundle .\HR-ui-validation.bundle -Work C:\hr-validate` (Work folder fresh, outside any git repository).
   - Expected evidence: exit code 0; `C:\hr-validate\logs\SUMMARY.txt` ends with `OVERALL: PASS`, `PASS UI-007 (...)`, `PASS UI-005 (...)`, four `VERIFIED` refs; per-ref SDK version lines; `TEST COUNTS: total>0 executed>0 passed=executed failed=0`; `logs\ui-007-testresults\...\tests.trx` and `logs\ui-005-testresults\...\tests.trx`; the `app binary for runtime checklist` path for each ref.
   - Any `FAIL` stage or exit code 1 means validation defects or harness problems: stop, keep the whole `logs` folder and report.
6. Do the manual checklist in order: G0 (disposable DB) -> section E with the UI-005 binary -> E5R -> G1 -> section F with the UI-007 binary. Record PASS / FAIL / NOT TESTED per row, with screenshots, SSMS evidence and (F12) Extended Events counts.
7. Return the `logs` folder, TRX files and the filled checklist. Do not connect to the real `Personnel` database; do not stop or disconnect a shared SQL Server.

## Remaining technical risks
- `validate-ui.ps1` has never been executed anywhere. PowerShell syntax and runtime behavior (process handling, TRX counter attribute names, the `dotnet test --list-tests` output format) were reviewed statically only. A mismatch makes the filter-proof stage fail closed, not pass falsely.
- 18 SQL-fixture-bound test classes are excluded; offline tests do not cover them (including the `AuthService`/`LeaveService` lifetime tests). Architect decision pending.
- `-p:TreatWarningsAsErrors=true` is applied to the whole solution; pre-existing baseline warnings could fail the build. There is no baseline comparison (deferred).
- Database isolation is limited to the harness-set unreachable `127.0.0.1,1` endpoint for child test processes; it is not a firewall.
- F12 needs Extended Events; F13 (refresh-failure path) is not manually testable and stays NOT TESTED.
- Runtime behavior of UI-004/005/006/007 is unverified (static reading only).
