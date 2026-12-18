# TASK-WINDOWS-INTERACTIVE-READINESS-001 — Windows WPF Interactive Validation Readiness

## Summary

| Question | Answer |
|---|---|
| Is an interactive Windows desktop session available on the machine? | **Yes.** An active, unlocked console session exists (verified, read-only). |
| Can WPF windows be displayed in that session? | **Very likely yes, not demonstrated.** The session has a desktop compositor, the shell, and WPF runtimes. No window was launched during this check. |
| Can the agent's remote shell see or control WPF windows? | **No.** The shell runs inside the interactive session, but its input and output are redirected, it has no console window, and the agent has no screen-viewing, screenshot, mouse, or keyboard channel. |
| Is there an authorized RDP session? | **No.** RDP is disabled, its service is stopped, and nothing listens on the RDP port. |
| Can the existing console session be used? | **Yes, by a person.** A human operator working at the console (the logged-on user, or someone they authorize) can run the checklist manually. |
| Outstanding interactive scenarios | **NOT TESTED** (this task is a readiness investigation, not execution). |
| Readiness status | **READY FOR MANUAL EXECUTION BY A HUMAN OPERATOR AT THE CONSOLE. NOT EXECUTABLE BY THE CURRENT REMOTE AGENT.** |

B-01 from the previous validation is recorded as an **environment access limitation of the agent's remote channel**, not a proven code defect, in line with the user's earlier decision.

---

## 1. Scope, Reference and Method

| Item | Value |
|---|---|
| Repository | `https://github.com/shadowbootloader/HR` |
| Reference baseline | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Baseline tree (verified locally) | `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085` |
| Report branch | `docs/windows-interactive-readiness-001` (created from the reference baseline) |
| Previous validation report | [`docs/ui-validation-007/INTEGRATED-UI-VALIDATION-RESULT.md`](https://github.com/shadowbootloader/HR/blob/docs/ui-validation-007-integrated-runtime/docs/ui-validation-007/INTEGRATED-UI-VALIDATION-RESULT.md) (branch `docs/ui-validation-007-integrated-runtime`, commit `41a0cfe529504fe547017a6bfb4ffdda4ad9c51e`) |
| Correct runtime checklist | [`docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md`](https://github.com/shadowbootloader/HR/blob/1e2f816c8df494fd405e89ac9bd6eda88ab816be/docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md) at commit `1e2f816c8df494fd405e89ac9bd6eda88ab816be` |
| Inspection time | 2026-12-18, about 05:03–05:07 PST (UTC-8) |
| Operating system | Windows 11 Enterprise, version 10.0.26300 |
| Method | Read-only commands only: `query session`, `query user`, `qwinsta`, process and session queries, Win32 window-station/desktop queries, display enumeration, service/registry reads, LocalDB listing, and `git` reads of repository objects. |

The path `docs/ui-validation-003-hardening/RUNTIME-SMOKE-CHECKLIST.md` returned 404 in the previous task. The correct checklist is the one linked above.

Not done during this investigation: no software installed; no Windows security, firewall, policy, or remote-access setting changed; no RDP enabled; no GUI application launched; no input sent to any window; no screenshot taken; no SQL connection opened; no database or LocalDB instance created, started, dropped, or modified; no application source changed.

---

## 2. Task 1 — Is an interactive Windows desktop session available?

**Verified observations**

| Check | Observed result |
|---|---|
| `query session` / `qwinsta` | `services` session 0 = Disc. `console` session 4 = **Active**, with a logged-on user. No other sessions. |
| `query user` | `console` session 4 = **Active**, logon time 2026-12-18 2:01 AM (machine local time). |
| Shell session | The remote PowerShell process reports session ID **4**, `SESSIONNAME=Console`, `[Environment]::UserInteractive = True`. |
| Shell parent chain | `powershell.exe` (session 4) ← `Grok Bot.exe` (session 4) ← `Grok Bot.exe` (session 4) ← `explorer.exe` (session 4). The shell is a child of the desktop shell's process tree. |
| Desktop processes | `dwm`, `explorer`, and `winlogon` are running in session 4. |
| Window station / desktop of the shell | `WinSta0` / `Default` (the interactive window station and desktop). |
| Input desktop | `OpenInputDesktop` returned `Default`. |
| Lock screen | `LogonUI` is not running, so the session is not at the lock screen. |
| Display | One primary display, `\\.\DISPLAY1`, 1536×864. |
| Visible top-level windows | Several processes in session 4 own top-level windows, including `explorer` and `Grok Bot`. Other user applications are also open; their names are omitted here. |

**Conclusion:** An interactive desktop session **is available** on the machine. The earlier statement that interactive desktop access was unavailable refers to the agent's remote channel, not to the absence of a desktop session on the machine.

---

## 3. Task 2 — Can WPF windows be displayed and controlled through an authorized interactive session?

**Display (assumption based on verified prerequisites, not demonstrated):**
- Verified: session 4 is active and unlocked, `dwm` and `explorer` run there, the input desktop is `Default`, and a display is attached.
- Verified: WPF runtimes are installed (`Microsoft.WindowsDesktop.App` 8.0.27, 8.0.34, 9.0.23, 10.0.16, 11.0.1). The app project `HR/HR.csproj` targets `net10.0-windows`.
- Verified: the remote shell runs in session 4 on `WinSta0\Default`, so a GUI process started from it would normally appear on that desktop.
- Not demonstrated: no WPF window was launched, to avoid disturbing the user's desktop. Whether `HR.exe` opens its Login window is exactly what scenario E1 checks, so it stays **NOT TESTED**.

**Control:**
- By the agent: **No.** See section 4.
- By a person at the console: **Yes.** The logged-on user can see the screen and use the mouse and keyboard normally. This is the authorized interactive session that can run the checklist.

The shell runs at **Medium** integrity (not elevated). One unrelated user application on the desktop runs elevated. If `HR.exe` were ever run elevated, a non-elevated automation tool could not send it input. The checklist does not require elevation, so run `HR.exe` normally.

---

## 4. Task 3 — Exact limitation preventing mouse/keyboard interaction from the remote environment

**Verified observations**

| Check | Observed result |
|---|---|
| Console window of the remote shell | `GetConsoleWindow()` = **0** (no console window). |
| Standard input | `[Console]::IsInputRedirected` = **True**. |
| Standard output | `[Console]::IsOutputRedirected` = **True**. |
| Agent tools on the machine | Command execution (PowerShell) and file reads only. No screen capture, no UI inspection channel, and no mouse or keyboard input channel is exposed to the agent. |
| Previous capability record | `docs/ui-validation-007/evidence/phase-b-capability.log` on the previous report branch records the same: "Remote PowerShell shell over agent machine bridge (no desktop/GUI control channel)". |

**Limitation:** The agent reaches the machine through a redirected command pipe. Although that pipe's PowerShell process lives in the interactive session, the agent cannot see the screen, capture evidence screenshots, or send mouse or keyboard input to WPF windows. Session isolation is **not** the cause: the shell is not in session 0 and is on `WinSta0\Default`. The cause is the missing GUI observation and input channel.

The checklist requires observational evidence and screenshots for PASS. Scripted input from the redirected shell would not give the agent a way to observe the result, and simulating UI interactions was ruled out. So the agent cannot close the interactive scenarios through this channel.

---

## 5. Task 4 — Can an existing authorized RDP or console session be used?

| Option | Verified state | Usable? |
|---|---|---|
| Existing RDP session | None. `query session` lists only `services` (0) and `console` (4). | **No.** |
| RDP service | `TermService` = Stopped (Manual). `UmRdpService` = Stopped (Manual). | **No.** Not changed. |
| RDP allowed by policy | `HKLM\SYSTEM\CurrentControlSet\Control\Terminal Server\fDenyTSConnections` = **1** (connections denied). | **No.** Not changed. |
| RDP listener | No listener on TCP 3389. | **No.** |
| Existing console session | Session 4, Active, unlocked, logged on. | **Yes, for a person at the machine.** Not usable by the agent for GUI work, for the reason in section 4. |

**Conclusion:** The practical path is **manual execution by a human operator at the existing console session**. Enabling RDP would change remote-access settings, which this task forbids, so it was not done and is not proposed as an agent action. If the user wants remote interactive access later, that is their decision and their change.

---

## 6. Task 5 — Execution procedure for the outstanding checklist

All steps below are for a **human operator at the console session**. None were executed in this task. Follow the corrected checklist exactly: [RUNTIME-SMOKE-CHECKLIST.md](https://github.com/shadowbootloader/HR/blob/1e2f816c8df494fd405e89ac9bd6eda88ab816be/docs/ui-validation-001/RUNTIME-SMOKE-CHECKLIST.md). Record each scenario as PASS, FAIL, or NOT TESTED, and never mark PASS without the required evidence.

**Ref note:** The checklist text says section E runs only on the UI-005 ref (`49283b3`) and section F only on the UI-007 ref (`44f48dd`), because those branches were separate. The reference baseline `e36eeb9` (`integrate(ui): combine UI-007 ancestry with UI-005 on the DI baseline`) contains both commits as ancestors (verified with `git merge-base --is-ancestor`). To close the integrated-baseline runtime validation, build and run `e36eeb9` for both E and F, and record that choice. Do not substitute separate branch results.

### 6.1 Preparation (no GUI needed)
1. In a fresh clone or worktree, check out `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`. Verify HEAD, verify the tree is `2ce2d1bbaa3bd898cee6b2655ad1103407e1c085`, and verify the working tree is clean.
2. `dotnet restore HR.slnx`, then `dotnet build HR.slnx -c Release --no-restore -p:TreatWarningsAsErrors=true`.
3. Record the full path of the built `HR.exe` as the "app binary for runtime checklist".
4. Confirm `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` are unset. Never set them: `SqlServerFixture` drops and recreates `Personnel` when `HR_TEST_SQL` is set.
5. Confirm no `HR` process is running: `Get-Process HR -ErrorAction SilentlyContinue`.

### 6.2 G0 — disposable database gate
1. **G0.1** The DB owner creates `HR_SMOKE_<date>` on a dedicated local instance, preferably `(localdb)\HRSmoke`, and prepares its schema with the documented project method (see section 7). Record `SELECT DB_NAME()`.
2. **G0.2** In the same console that will start the app, set `$env:PERSONNEL_CONNECTION` to the disposable database, for example `Server=(localdb)\HRSmoke;Database=HR_SMOKE_<date>;Integrated Security=True;TrustServerCertificate=True`. Record `echo $env:PERSONNEL_CONNECTION` and confirm it does not contain `Database=Personnel`. This matters because, when `PERSONNEL_CONNECTION` is unset, `PersonnelConnection.Resolve()` falls back to `appsettings.json`, whose default is `Server=.;Database=Personnel`.
3. **G0.3** After login, confirm from `sys.dm_exec_sessions` that the `HR.exe` session is only on `HR_SMOKE_*`.
4. **G0.4** Seed: Admin `smoke_admin` with a known password; Viewer `smoke_viewer`; **SMOKE-A** with exactly 5 active employees (A1..A5) and no others; **SMOKE-DELETE** with exactly 2 active employees (D1, D2); **SMOKE-EMPTY** with none; **SMOKE-PAGING** with enough employees for a second page (for example 60). Confirm the counts.
5. **G0.5** Create the second database `HR_SMOKE_EMPTY_<date>` with schema only and no users.

If any G0 item is FAIL or NOT TESTED, all later scenarios are NOT TESTED.

### 6.3 Section E (UI-005 scenarios, run on the integrated baseline)
| Order | Scenario | Key check | Evidence |
|---|---|---|---|
| 1 | E1 | `HR.exe` shows Login, no exception dialog, process alive | Observation + screenshot |
| 2 | E2 | Wrong password for `smoke_admin` shows a Persian error in Login; window stays open | Screenshot + exact message text |
| 3 | E3 | Correct login opens MainWindow with correct display name and Admin role | Screenshot |
| 4 | E4 | Three logout/login cycles; after the third, exactly one `HR` process | `Get-Process HR` |
| 5 | E5 | Point `PERSONNEL_CONNECTION` to `HR_SMOKE_EMPTY_<date>`; bootstrap first user; login works | Screenshot + user count |
| 6 | **E5R** | Close app fully; restore `PERSONNEL_CONNECTION` to main `HR_SMOKE_<date>`; `echo` it; restart and log in as `smoke_admin`; confirm the session is on the main database | `echo` output + session query |
| 7 | E6 | Close Login with X before login; `HR` process gone within 5 seconds | `Get-Process HR` |
| 8 | E8 | Empty fields + Login shows Persian validation, no MainWindow | Screenshot |
| 9 | E9 | Unknown user `no_such_user_<n>` shows failed-login message | Screenshot + text |
| 10 | E10 | Close MainWindow with X; process gone within 5 seconds; Login does not reopen | `Get-Process HR` |

E7 is a static check and already passed in the previous validation. If E5R fails, E6–E10 and all of section F are NOT TESTED.

### 6.4 G1 — database identity before section F
1. **G1.1** App closed; `echo $env:PERSONNEL_CONNECTION` contains `Database=HR_SMOKE_<date>`, not `HR_SMOKE_EMPTY`, not `Database=Personnel`.
2. **G1.2** Start the integrated-baseline `HR.exe` from that console and log in as `smoke_admin`.
3. **G1.3** Confirm the active `HR.exe` session is only on `HR_SMOKE_<date>`.
4. **G1.4** Confirm the G0.4 counts still hold (SMOKE-A = 5 active, SMOKE-DELETE = 2 active, SMOKE-EMPTY = 0).

If G1 is FAIL or NOT TESTED, all of section F is NOT TESTED.

### 6.5 Section F (UI-007 scenarios, run on the integrated baseline)
Run in checklist order: F1, F2, F3, F16, F17, F4, F18, F5, F6, F7, F8, F9, F10, F11, F12, F13, F14, F15.

- F2: SMOKE-A KPI "تعداد کارکنان" = 5.
- F4: soft-delete A1 → KPI = 4, "پرسنل" tab stays active.
- F18: deleted A1 not counted; KPI stays 4 after navigation.
- F5: restore A1 → KPI = 5.
- F6: on SMOKE-DELETE, soft-delete D1 → KPI = 1; permanent delete D1 → row gone, KPI = 1; D2 unchanged.
- F9: two quick soft-deletes A3, A4 → KPI = 3; restore both → KPI = 5.
- F8/F10: paging and tab switching keep state, no exception.
- F11/F15: one click gives one navigation; one Back returns.
- F14: Viewer sees no action buttons.
- **F12:** requires Extended Events (`rpc_completed`, `sql_batch_completed`, filtered to `database_name = HR_SMOKE_*`) on the disposable instance. Without it, F12 = NOT TESTED.
- **F13:** NOT TESTED by design.

### 6.6 Evidence and cleanup
- Save screenshots, PowerShell output, and SQL count output per scenario, sanitized.
- Close `HR.exe`. Remove `PERSONNEL_CONNECTION` from the console.
- Dispose of `HR_SMOKE_<date>` and `HR_SMOKE_EMPTY_<date>` only with the DB owner's approval. Never touch `Personnel`.
- Report results on a docs-only branch. Do not report full PASS while any interactive scenario is untested.

---

## 7. Task 6 — Disposable SQL Server environment requirements

**Verified on the machine (read-only):**

| Item | Observed |
|---|---|
| SQL Server engine service | None installed. Only `SQLWriter` (VSS Writer) exists. No `sqlservr` process. |
| LocalDB | Installed: Microsoft SQL Server 2025 LocalDB, 17.0.4025.3. `SqlLocalDB info` lists `MSSQLLocalDB`; `SqlLocalDB info MSSQLLocalDB` reports "The automatic instance MSSQLLocalDB is not created." |
| `sqlcmd` | Installed, version 15.0.1300.359. |
| SSMS / Azure Data Studio | Not found. |
| `PERSONNEL_CONNECTION`, `HR_TEST_SQL`, `HR_TEST_SQL_RECOVERY` in the shell | All unset. |
| Default connection in code | `HR/appsettings.json` and `PersonnelConnection.Fallback`: `Server=.;Database=Personnel;Trusted_Connection=True;...`. `PERSONNEL_CONNECTION` overrides both. |

**Requirements for the later runtime run (not performed now):**
1. **Instance:** a dedicated local instance, preferably a named LocalDB instance such as `(localdb)\HRSmoke`, created by the DB owner. Creating or starting an instance was out of scope here.
2. **Databases:** `HR_SMOKE_<date>` (main) and `HR_SMOKE_EMPTY_<date>` (schema only, no users). Neither may be named `Personnel`.
3. **Schema:** prepared by the DB owner using the documented project method. Caution: the schema script present in the baseline, `HR/DB/DbScript.sql`, begins with `CREATE DATABASE [Personnel]` and fixed `.mdf`/`.ldf` paths under the default instance's data folder. It must not be run unchanged for a disposable database. The README names `HR/DB/LastPersonnel.sql` as the reference script, but that file is not in the baseline tree. The DB owner should decide the correct adapted script. The checklist itself does not run migrations.
4. **Seed data:** as in G0.4, on the disposable database only.
5. **Connection:** `PERSONNEL_CONNECTION` set explicitly to the disposable database in the console that starts `HR.exe`, and checked with `echo` before every launch and after E5R.
6. **Test variables:** `HR_TEST_SQL` and `HR_TEST_SQL_RECOVERY` stay unset. `HR.Tests/SqlServerFixture.cs` connects to `master`, drops `Personnel` if it exists, recreates `Personnel`, and applies the schema when `HR_TEST_SQL` is set. The 31 SQL-dependent tests must not be run against any shared or operational server.
7. **Inspection tool:** `sqlcmd` can supply `SELECT DB_NAME()`, counts, and `sys.dm_exec_sessions` output for G0, E5R, and G1 without SSMS. Extended Events for F12 can also be created and read with `sqlcmd` on the disposable instance, if the DB owner approves.
8. **Safety:** no production connections or migrations; never stop a shared SQL Server; no Recovery enablement; no `FeatureEnabled` change; no physical file operations.

---

## 8. Outstanding Scenario Status

| Section | Scenarios | Status |
|---|---|---|
| Gates | G0, G1 | **NOT TESTED** |
| Section E | E1–E6, E5R, E8–E10 | **NOT TESTED** |
| Section E | E7 | PASS (static check, previous validation) |
| Section F | F1–F18 | **NOT TESTED** (F13 is NOT TESTED by design) |

No interactive scenario was executed or simulated in this task, and none is claimed as passed.

---

## 9. Findings

**Blocker**
- **B-01 (environment access limitation, not a proven code defect):** The agent's remote channel is a redirected command pipe with no screen, screenshot, or mouse/keyboard capability, so the agent cannot execute or evidence the interactive WPF scenarios. The machine itself does have an active, unlocked console desktop session.

**Important**
- **I-01:** A human operator at the existing console session can run the checklist. This is the practical route to close the interactive runtime validation.
- **I-02:** No RDP session exists, and RDP is disabled (`fDenyTSConnections = 1`, `TermService` stopped). No setting was changed.
- **I-03:** No SQL Server engine service is installed. LocalDB 2025 is installed, but its automatic instance is not created. A dedicated disposable instance still has to be prepared by the DB owner.
- **I-04:** SSMS is not installed; `sqlcmd` is available for database identity and count evidence.
- **I-05:** `HR/DB/DbScript.sql` creates `Personnel` with fixed file paths, and the README's `HR/DB/LastPersonnel.sql` is absent from the baseline. Schema preparation for the disposable databases needs a DB-owner decision.
- **I-06:** If `PERSONNEL_CONNECTION` is unset, the app falls back to `Database=Personnel`. It must be set and checked before every launch.

---

## 10. Final Status

**PARTIALLY VALIDATED (readiness).** The machine is ready for manual interactive WPF validation by a human operator at the console. The remote agent cannot perform it. Interactive runtime validation remains **NOT TESTED**, not RUNTIME PASS.
