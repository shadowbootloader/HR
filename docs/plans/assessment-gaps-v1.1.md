# Assessment gap build plan (v1.1)

Baseline: `feature/v1.1` at `7c7faeb3a1c309c75ab214c88a73aa5f33e9143c`.  
Inputs: gap-analysis document (`source.md`) and workbook `HR-document-vs-code-comparison` (sheet `جدول مقایسه`, 170 rows).  
Scope of this plan: the **137** rows whose status is `بخشی هست` (89) or `نیست` (48).  
This document changes no application code, tests, or database scripts.

Leave and Attendance are out of priority. Draft PR [#60](https://github.com/shadowbootloader/HR/pull/60) (skills verification form) stays on its own branch and is not part of any package below.

## 1. How to run this plan

Owner rule, applied in this order:

1. Keep the running app working after every merge. No package may remove a current screen, score path, or permission.
2. Finish the already-assigned first wave (no schema change), including the app-performance task.
3. Then take remaining packages from smallest change to largest.
4. Several developers work in parallel. Inside one wave, no two developers own the same file.
5. One database owner applies the combined additive schema once. Existing rows and historical `AssessmentAttempt.TotalScore` values stay unchanged.
6. Pay auto-recalculation (`CompensationPolicyService` / `CompensationAutoRecalc`) is recorded as an owner decision. This plan does not change it.

Size labels used below:

| Size | Meaning |
|---|---|
| XS | One or two existing files, no new table, behaviour stays compatible |
| S | A few files, optional nullable columns already covered by the combined schema, or no schema |
| M | New service surface or UI, uses the combined schema, does not rewrite Nine-Box scores by itself |
| L | One of the eight large packages named in the request |
| DB | Schema-only additive change |

After Wave 0, remaining packages in size order:

`XS → S → DB (additive, behaviour unchanged) → M → L`

Large packages wait for the schema wave. They do not wait for every medium package, except where a dependency is listed.

## 2. Evidence check against `7c7faeb`

The workbook was treated as a lead, not as proof. The following claims were re-read in this checkout.

### 2.1 Confirmed

| Claim | Code |
|---|---|
| Nine-Box performance groups by `EvaluationCycleId ?? AttemptId` and keeps the latest `SubmittedAt`, then `AttemptId` | `HR.Core/Services/Assessments/NineBoxTalentService.cs:337-344` |
| `AttemptRow` does not load `EvaluationType` or `EvaluatorEmployeeId` | same file `:217-224` |
| Assessment Center saves with `SaveAttemptAsync` and no cycle / type / evaluator | `HR/Pages/EmployeeAssessmentCenterPage.xaml.cs:390-407` → `AssessmentService.SaveAttemptCoreAsync` uses `AttemptExecutionContext.Default` (`AssessmentService.cs:646-648`) |
| Evidence/execution assign UI sets cycle and type, and does not set evaluator | `HR/Pages/AssessmentEvidenceExecutionPage.xaml.cs:295-306` |
| Closed cycle rejects new attempts; `EndDate` is stored and not checked on submit | `AssessmentAttemptPersistence.RequireUsableCycleAsync` `:153-159`; `EvaluationCycle.EndDate` is only validated as `StartDate <= EndDate` |
| Evaluator check is “employee exists and is not deleted” | `AssessmentAttemptPersistence.cs:140-144` |
| Out-of-range numeric answers are clamped, not rejected | `AssessmentAttemptScorer.Normalize` `:313` |
| Evidence verify overwrites status; verifier may be a free-text `reviewer`; no submitter check | `AssessmentEvidenceService.VerifyEvidenceAsync` `:92-114` |
| `CheckEvidenceCoverageAsync` is unused by scoring | callers are tests only |
| KPI evaluate takes an in-memory dictionary and has no app caller | `JobProfileService.EvaluateKpiScore` `:261-263`; tests in `JobProfileServiceTests` |
| `SetKpisAsync` deletes and reinserts KPI rows | `JobProfileService.cs:219-221` |
| Job profile update is in-place; no version column | `JobProfileEntities.cs:98-120`; `JobProfileService.cs:109-119` |
| Cycle close sets `Closed` with no gate | `EvaluationCycleService.CloseCycleCoreAsync` `:113-121` |
| Appeal assign blocks original evaluator and the appellant; resolve does not check that the actor is the assigned reviewer | `GovernanceAndIdpService.cs:106-113` and `:132-163` |
| Compensation uses the latest scored attempt of any type, and missing score becomes `0` | `CompensationPolicyService.cs:439-443`, `:488` |
| Auto-recalc writes `EmployeeSupplement.Salary` | `CompensationPolicyService.cs:338-339`; `CompensationAutoRecalc.cs:33`, `:62` |
| Job-fit treats a missing competency score as `0` in the weighted match | `RecommendationsWorkspaceService.cs:266` |
| Report CSV/text export does not require `Reports.Export` | `ReportsAnalyticsWorkspaceService.BuildCsv` `:126-128`; page `:152-170` |
| `ListEvidenceAsync` requires only authentication | `AssessmentEvidenceService.cs:123` |
| No `AggregationPolicy`, `KpiObservation`, `DecisionCase`, `JobProfileVersion`, or `EvidenceRequirement` | search of `HR.Core` and `HR/DB/DbScript.sql` |
| Employee delete cascades to attempts | `PersonnelDbContext.cs:794` |

### 2.2 Corrections to the workbook

1. **Nine-Box tests and cycles.** The sheet says no Nine-Box test fills `EvaluationCycleId`. The helper `SeedSubmittedAttemptAsync` accepts `cycleId` (`HR.Tests/NineBoxTalentServiceTests.cs:513-531`), but every call site omits it (`:45-47`, `:94-95`, `:112-113`, `:214-219`, `:246`, `:410-412`). The behavioural gap stands: last-attempt-in-cycle is untested. The helper is ready.
2. **`SubmitAttemptWithContextAsync` callers.** The sheet says a second search found the name only in SQL files. The method is defined in `AssessmentExecutionService.cs:96` and called from `HR.Tests/AssessmentExecutionServiceTests.cs` and `HR.Tests/ProjectsWorkspaceServiceTests.cs:431`. No WPF page calls it. The product gap stands.
3. **Projects workspace can pass an evaluator.** `ProjectsWorkspaceService.AssignMemberAssessmentAsync` accepts `evaluatorEmployeeId` (`:348-370`). The evidence/execution page still does not. UI-created attempts from Assessment Center remain `Self` with a null cycle.
4. **Appeal independence is partial, not absent.** Assigning a reviewer already rejects the original evaluator and the appellant. What is missing is: the resolver must be that assigned reviewer; calibration has no conflict check; evidence verify has no submitter check.
5. **Workbook baseline label.** Sheet `خلاصه` says the examined code is `master` at `7c7faeb`. This task’s checkout is `feature/v1.1` at the same commit. File contents used here match that commit.
6. **KPI default missing policy.** Confirmed `Zero` (`JobProfileEntities.cs:138`, SQL default `N'Zero'`). `Normalize` maps blank stored values to `Zero` (`:73-76`). Changing that default is an owner decision (D4), not a silent code fix.
7. **Potential axis.** Confirmed: potential averages all potential attempts and competency-linked dimension scores, with no cycle grouping (`NineBoxTalentService.cs:359-392`). Aggregation work must say whether potential stays on that rule until a later policy.

No workbook row in the 137 was found to be fully wrong. Status counts `89 + 48` match the sheet.

### 2.3 Rows outside the 137 (not planned as build items)

`در کد هست` (13): 1, 6, 13, 25, 26, 27, 46, 57, 58, 66, 67, 150, 162.  
`از روی کد قابل تعیین نیست` (20): 2, 3, 8, 89, 114, 125, 126, 127, 128, 129, 130, 131, 132, 141, 142, 157, 158, 163, 165, 166.  
Item 89 (peer confidentiality in a live run) is undetermined on the sheet; the related requirement is still mapped to WP-S06 because evaluator ids are not shown today and must stay hidden when Wave 0 starts storing them.

## 3. Principle-only items

These 137-set rows state a design rule or a summary. They are not dropped. Each one is also pointed at the packages that implement the rule.

| Item | Status | Principle | Implemented by |
|---|---|---|---|
| 5 | بخشی هست | Components must connect into one decision cycle | WP-L01, WP-L03, WP-L04, WP-L06 |
| 9 | بخشی هست | No single source represents performance without an approved rule | WP-L01; Wave 0 WP-00-A stores the source |
| 10 | بخشی هست | Decisions must be reproducible; AI does not decide | WP-L01, WP-L02, WP-L07; D1 for pay |
| 12 | بخشی هست | Sensitive decisions need human control / committee | WP-L05; D1 |
| 14 | بخشی هست | Past results keep the criteria version of their time | WP-L02 |
| 15 | بخشی هست | Missing data is never a silent zero | WP-00-C labels first; D4/D5 before any score formula change |
| 16 | بخشی هست | Financial outputs stay shadow until official approval | WP-L07; D1 |
| 133 | بخشی هست | Determinism | WP-L01, WP-L02, WP-L04 |
| 134 | نیست | Order independence | WP-L01 |
| 135 | بخشی هست | Traceability | WP-L01, WP-L03, WP-L04, WP-L08 |
| 136 | بخشی هست | Historical reproducibility | WP-L02 |
| 137 | بخشی هست | No silent defaults | WP-00-C, WP-L04, D4, D5 |
| 138 | بخشی هست | Human governance | WP-L05, WP-L07, D1 |
| 139 | بخشی هست | Appealability | WP-00-B, WP-S08, WP-L08 |
| 140 | بخشی هست | Authorization on sensitive operations | WP-XS01, WP-XS02, WP-S12 |
| 164 | بخشی هست | Aggregation / policy / KPI / governance stay in services | all L packages; pages stay orchestration |
| 167 | بخشی هست | No silent rewrite of historical assessment data | WP-L02, WP-M12, schema rule “no UPDATE of historical scores” |
| 168 | بخشی هست | No automatic promotion, termination, or pay change | WP-L07; D1 (pay auto-recalc is the open conflict) |
| 169 | بخشی هست | Chain from valid source to auditable decision | WP-L01 through WP-L06 |
| 170 | نیست | Document’s three first priorities | WP-L01, WP-L03, WP-L04 |

## 4. Package catalogue (size order)

Schema column: `none` means the package must not edit `HR/DB/*.sql`. `uses DB` means it reads tables created by WP-DB and must not edit those scripts.

### 4.1 Wave 0 — already assigned, in progress, no schema change

These four packages are **in progress**. Later packages must not reopen their files until Wave 0 merges.

#### WP-00-PERF — app performance (in progress)

- Size: M (wide file touch, no schema).
- Goal: make page loads and service reads faster without changing scores or workflows.
- Known hotspots verified in this checkout:
  - `CareerDevelopmentWorkspaceService.GetThreeViewsAsync` calls `GetEmployeeThreeViewsAsync` and `EvaluateNineBoxAsync`, and each call loads its own talent snapshot (`:138-140`, `NineBoxTalentService.cs:97-126`).
  - `GetOrganizationNineBoxAsync` loads every live employee, then filters department in memory (`NineBoxTalentService.cs:140-150`).
  - Workspace services construct collaborators with `new` on each call.
- Files: pages and services widely, **except** files owned by WP-00-A/B/C in this same wave.
- Tests: existing suite stays green; add timing-neutral tests only if a query shape changes.
- Must not change Nine-Box formulas, compensation writes, or assessment persistence rules.

#### WP-00-A — cycle, assessor type, reject bad submissions (in progress)

- Size: S. Schema: none.
- Items: 4, 18, 29, 31 (submit-time rules only).
- Work: Assessment Center (and any other result-save path) persists `EvaluationCycleId`, `EvaluationType`, and `EvaluatorEmployeeId` through `SubmitAttemptWithContextAsync`. Reject invalid type, duplicate context attempt beyond existing max/cooldown, out-of-range answers, and submit after cycle close **or after `EndDate`**.
- Files owned: `HR/Pages/EmployeeAssessmentCenterPage.xaml(.cs)`, `HR/Pages/AssessmentTestShellPage.xaml(.cs)`, `HR.Core/Services/Assessments/AssessmentService.cs`, `AssessmentExecutionService.cs`, `AssessmentAttemptPersistence.cs`, `AssessmentAttemptScorer.cs`, `AssessmentExecutionModels.cs`, matching tests.
- Invariant: a rejected submit writes no attempt row. Existing saved scores stay as stored.
- Does not implement weighted aggregation.

#### WP-00-B — evidence verifier, criterion display, independent appeal reviewer (in progress)

- Size: S. Schema: none.
- Items: 41 (submitter ≠ verifier), 43 (show evidence beside its competency/criterion using existing `CompetencyId`), 23/71/73 (reviewer independence, including resolve-time).
- Work: `VerifyEvidenceAsync` refuses when the verifier is the recorder. Evidence list shows the linked competency. Appeal resolve requires the assigned reviewer, and that reviewer still cannot be the evaluator or the appellant.
- Files owned: `AssessmentEvidenceService.cs`, `AssessmentEvidenceModels.cs`, `AssessmentEvidenceExecutionWorkspaceService.cs`, `HR/Pages/AssessmentEvidenceExecutionPage.xaml(.cs)`, `GovernanceAndIdpService.cs`, career-development appeal UI, matching tests.
- Does not add `EvidenceRequirement` or change scores when evidence is missing.

#### WP-00-C — Nine-Box / readiness coverage and missing-data labels (in progress)

- Size: S. Schema: none.
- Items: 17 (coverage labels), 82, 15/137 (labels only).
- Work: show coverage and missing-data labels on Nine-Box and readiness. **Do not change numeric scores.**
- Files owned: `NineBoxTalentService.cs`, `NineBoxTalentModels.cs`, `CareerDevelopmentWorkspaceService.cs`, `HR/Pages/CareerDevelopmentPage.xaml(.cs)`, readiness labels on recommendations workspace/page, matching tests.
- Conflict with WP-00-PERF: PERF must not edit these files during Wave 0.

### 4.2 XS — after Wave 0, no schema

#### WP-XS01 — enforce `Reports.Export` in the service

- Items: 98, 140, 155.
- Files: `ReportsAnalyticsWorkspaceService.cs`, `HR/Pages/ReportsAnalyticsPage.xaml.cs`, `HR.Tests/ReportsAnalyticsWorkspaceServiceTests.cs`.
- Change: `BuildCsv` / text export call `AccessGuard.RequirePermission(PermissionKeys.ReportsExport)`. Page keeps the button hidden when `CanExport` is false.
- Depends on: Wave 0 merge if PERF touched these files; otherwise independent.
- Tests: caller without `Reports.Export` is rejected even if the page method is invoked.

#### WP-XS02 — evidence list authorization in the service

- Items: 98, 99.
- Files: `AssessmentEvidenceService.cs`, `AssessmentEvidenceServiceTests.cs`.
- Change: `ListEvidenceAsync` requires `Assessments.Read` (or self-scope to the caller’s employee). Self-scoped callers cannot list another employee by passing `employeeId`.
- Depends on: WP-00-B (same service file).

#### WP-XS03 — lock score changes on a closed cycle

- Items: 106, 154.
- Files: `GovernanceAndIdpService.cs`, `GovernanceAndIdpServiceTests.cs`.
- Change: calibration and appeal adjustment refuse when the attempt’s cycle is `Closed`. Open-cycle behaviour stays. No new status values yet (those belong to WP-L06).
- Depends on: WP-00-B.

#### WP-XS04 — characterization tests, no product change

- Items: 35 (partial until WP-L01), 159.
- Files: `HR.Tests/NineBoxTalentServiceTests.cs`, `HR.Tests/DefaultAssessmentsCatalogTests.cs` or a new test file. No production file.
- Change: pin current last-attempt-in-cycle behaviour with `EvaluationCycleId` set; pin `employee-360` dimension weights `0.4/0.35/0.25` under `dimensionWeighted`. These tests are rewritten by WP-L01, not deleted silently.
- Depends on: WP-00-C if that package edits Nine-Box tests; otherwise can run in Wave 1.

### 4.3 S — after XS, still no product schema edit

#### WP-S05 — evaluator eligibility from existing org/project data

- Items: 77, 80 (direct manager only), 145.
- Files: `AssessmentAttemptPersistence.cs`, `AssessmentExecutionService.cs`, execution tests.
- Rules (recommended defaults, see D6): `Self` evaluator is the employee or null; `Manager` evaluator equals `EmployeeSupplement.DirectManagerEmployeeId`; `Peer` shares department or an active project membership; evaluator ≠ subject except `Self`. Invalid peer is rejected and audited in the existing encrypted audit log. No matrix-manager role yet (WP-M01).
- Depends on: WP-00-A.

#### WP-S06 — hide peer evaluator identity from the employee

- Items: 79 (confidentiality part), 99.
- Files: career-development / assessment history view models and pages that will show evaluator after WP-00-A. Exact page list is frozen after Wave 0.
- Rule: employee self-view never receives peer `EvaluatorEmployeeId` or name. HR with `CareerDevelopment.Write` may see ids.
- Depends on: WP-00-A, WP-00-C.

#### WP-S07 — employee can attach their own evidence

- Items: 11, 87.
- Files: `AssessmentEvidenceService.cs`, evidence execution page, tests.
- Change: self-scoped employee may record evidence for their own `EmployeeId` without `Assessments.Write`. Verify stays a different actor (WP-00-B).
- Depends on: WP-XS02.

#### WP-S08 — appeal window

- Items: 88.
- Files: `GovernanceAndIdpService.cs`, appeal UI, tests.
- Change: reject a new appeal after cycle `EndDate` plus D8 days (recommended default 14). Uses existing cycle dates. No new column required if D8 stays a constant; if the owner wants a per-cycle deadline, WP-DB already adds `EvaluationCycle.AppealDeadlineDays`.
- Depends on: WP-XS03.

#### WP-S09 — create IDP actions from competency gaps

- Items: 24, 90.
- Files: `GovernanceAndIdpService.cs`, `RecommendationsWorkspaceService.cs` (read gaps only), IDP UI, tests.
- Change: HR can create an `IdpActionItem` from a gap row. Does not write assessment scores.
- Depends on: WP-00-C if recommendations files were touched; else Wave 0 merge.

#### WP-S10 — show IDP progress as context on the next cycle

- Items: 91.
- Files: career-development workspace/page, `GovernanceAndIdpService` read API.
- Change: display linked IDP status. IDP progress never replaces a performance score.
- Depends on: WP-S09.

#### WP-S11 — show barriers beside IDP

- Items: 92.
- Files: evidence/IDP workspace reads of existing `PerformanceBarrierFactor`. No score change.
- Depends on: WP-00-B.

#### WP-S12 — separation-of-duty permission keys

- Items: 97.
- Files: `PermissionKeys.cs`, permission seed/UI, services that currently share `Assessments.Write` / `CareerDevelopment.Write`.
- New keys (additive): `Assessments.VerifyEvidence`, `Assessments.Calibrate`, `Kpi.Record`, `Kpi.Verify`, `EvaluationCycles.Finalize`, `Committee.Vote`, `Committee.Decide`, `Compensation.Shadow`. Existing roles keep current keys so the app still works; new keys are granted explicitly.
- Depends on: WP-XS01, WP-XS02. Touches many services, so it runs alone in its wave for those service files. Prefer adding checks without rewriting business rules.

### 4.4 DB — one additive schema change

#### WP-DB — combined additive schema

- Size: DB. Owner: one database developer.
- Files owned exclusively: `HR/DB/DbScript.sql`, `HR/DB/DbUpgrade.sql`, `HR.Core/Data/Entities/*` new files and additive properties, `PersonnelDbContext.cs`, `PersonnelDbContextModelSnapshot.cs`, `HR.Tests/SqliteJournalModel.cs` only if a new check constraint needs the SQLite adapter, `HR.Tests/SqlUpgradeAndCompensationRegressionTests.cs` (assert upgrade keeps salary and scores).
- Full proposal: section 6.
- Invariant: upgrade is idempotent, additive, and does not `UPDATE` `AssessmentAttempt.TotalScore`, `EmployeeSupplement.Salary`, or existing KPI definition rows.
- Depends on: Wave 0 merged. Can run in parallel with XS/S packages because those packages do not edit SQL scripts.

### 4.5 M — after WP-DB, before or beside large packages when files do not collide

#### WP-M01 — matrix manager and project-peer roles

- Items: 80 (remainder).
- Schema: uses `EmployeeSupplement.MatrixManagerEmployeeId` (nullable, added by WP-DB).
- Files: employee supplement edit path, `AssessmentAttemptPersistence.cs`.
- Depends on: WP-DB, WP-S05.

#### WP-M02 — coverage and source-disagreement warnings

- Items: 83, 84, 149.
- Uses `EvaluationAggregate` after WP-L01; until then this package stays blocked.
- Files: new `AssessmentQualityService.cs`, career-development display.
- Depends on: WP-L01.

#### WP-M03 — quality review queue

- Items: 81.
- Tables: `AssessmentQualityFlag`.
- Files: new service + HR queue page. No automatic deletion of attempts.
- Depends on: WP-DB, WP-L01.

#### WP-M04 — distinguish missing / no response / not observable / declined

- Items: 85.
- Uses nullable `AssessmentAttempt.ResponseDisposition` added by WP-DB. Default null means legacy completed attempt.
- Files: persistence + labels. Scores unchanged unless D5 says otherwise.
- Depends on: WP-DB, WP-00-A.

#### WP-M05 — cycle event history and in-app notices

- Items: 108.
- Tables: `EvaluationCycleEvent`.
- Files: `EvaluationCycleService.cs`, new event reader. No email in the recommended default (D11).
- Depends on: WP-DB.

#### WP-M06 — score explanation

- Items: 86, 113.
- Reads aggregate breakdown. Files: new explanation DTO + career-development panel.
- Depends on: WP-L01.

#### WP-M07 — manager completion dashboard

- Items: 111.
- Files: new dashboard page/service reading assignments, coverage, overdue. Does not write scores.
- Depends on: WP-00-A, WP-M05 optional.

#### WP-M08 — distribution and bias warning with minimum sample

- Items: 110.
- Files: `ReportsAnalyticsWorkspaceService.cs`. Hide the warning when the group is smaller than D10 (recommended 8).
- Depends on: WP-XS01.

#### WP-M09 — mid-cycle job and manager change

- Items: 94, 95.
- Uses cycle employee snapshot from WP-L02. Records manager/department at snapshot time.
- Depends on: WP-L02.

#### WP-M10 — controlled historical recalculation

- Items: 63.
- New operation writes a new aggregate version; old aggregate rows stay. Permission `EvaluationCycles.Finalize`.
- Depends on: WP-L01, WP-L02.

#### WP-M11 — appeal correction creates a new result version

- Items: 73, 123.
- Stop in-place `TotalScore` overwrite for new corrections; keep `ScoreAdjustmentAudit`. Legacy rows remain readable.
- Depends on: WP-L01, WP-XS03. Owner decision D7.

#### WP-M12 — append-only evidence history and restrict employee-delete cascade

- Items: 96, 167.
- Tables: `AssessmentEvidenceVerificationEvent`. Change attempt FK from employee cascade to restrict, after a data check that no orphan path is required. Historical attempts stay if an employee is soft-deleted (`Employee.IsDeleted` already exists).
- Depends on: WP-DB, WP-00-B.

### 4.6 L — large packages

Detailed design is in section 5. Summary:

| Id | Package | Schema | Depends on |
|---|---|---|---|
| WP-L01 | Source aggregation policy | uses DB | WP-00-A, WP-00-C, WP-XS04, WP-DB |
| WP-L02 | Versioned job profile / criteria and cycle snapshot | uses DB | WP-DB |
| WP-L03 | Evidence requirements per criterion | uses DB | WP-00-B, WP-DB, WP-L02 |
| WP-L04 | KPI observations with provenance | uses DB | WP-DB, WP-L02 |
| WP-L05 | Decision committee, quorum, votes, conflict of interest | uses DB | WP-DB, WP-L01, WP-L06 |
| WP-L06 | Cycle state machine and finalization gate | uses DB | WP-DB, WP-L01, WP-L03, WP-L04 |
| WP-L07 | Shadow pay simulation | uses DB | WP-DB, WP-L01; D1 unchanged until owner decides |
| WP-L08 | Multi-cycle reports and export | uses DB | WP-L01, WP-L02, WP-XS01 |

## 5. Large package designs

Shared rules for every large package:

- Extend current entities. Do not create a second attempt table or a second job-profile catalogue.
- New writes go to new tables. Existing `TotalScore` remains the raw attempt score.
- Until a cycle has a published aggregate, Nine-Box keeps the current read path so the app stays usable. After publish, Nine-Box performance reads the aggregate. Switching the read path is a single, reviewed change inside WP-L01.
- Services live in `HR.Core/Services/Assessments` or `HR.Core/Services/Compensation`. Pages call workspace services.
- Every write checks a permission in the service.

### 5.1 WP-L01 — source aggregation policy

**Extend:** `AssessmentAttempt` (raw source row). **Add:** policy, source result, aggregate.

Tables (also listed in section 6):

- `AggregationPolicy` — `Id`, `Code`, `Title`, `IsActive`, `CreatedAt`, `CreatedBy`
- `AggregationPolicyVersion` — `Id`, `PolicyId`, `VersionNumber`, `EvaluationTypeScope` (or `All`), `MinPeerCount`, `MinCoveragePercent`, `MissingSourcePolicy` (`Fail` / `Skip` / `Redistribute`), `LateResponsePolicy` (`Reject` / `AcceptUntilClose`), `DisagreementThreshold`, `PublishedAt`, `PublishedBy`, `IsImmutable`
- `AggregationPolicySourceWeight` — `Id`, `PolicyVersionId`, `EvaluationType`, `WeightPercent`
- `EvaluationSourceResult` — `Id`, `EmployeeId`, `EvaluationCycleId`, `PolicyVersionId`, `EvaluationType`, `Score`, `ValidResponseCount`, `ExpectedResponseCount`, `CoveragePercent`, `MissingFlag`, `ComputedAt`
- `EvaluationAggregate` — `Id`, `EmployeeId`, `EvaluationCycleId`, `PolicyVersionId`, `JobProfileVersionId` (nullable until WP-L02), `Score`, `Status` (`Draft` / `Published` / `Superseded`), `BreakdownJson`, `ComputedAt`, `ComputedBy`, `PreviousAggregateId`
- `EvaluationAggregateComponent` — `Id`, `AggregateId`, `AttemptId`, `EvaluationType`, `RawScore`, `WeightApplied`, `Included`, `ExcludeReason`

Service interface:

```csharp
public interface IAggregationPolicyService
{
    Task<AggregationPolicyVersionRecord> PublishVersionAsync(AggregationPolicyDraft draft, CancellationToken ct);
    Task<AggregationPolicyVersionRecord?> GetPublishedAsync(string policyCode, CancellationToken ct);
}

public interface IEvaluationAggregationService
{
    Task<EvaluationAggregateRecord> ComputeAsync(Guid employeeId, Guid cycleId, CancellationToken ct);
    Task<EvaluationAggregateRecord> PublishAsync(Guid aggregateId, CancellationToken ct);
    Task<EvaluationAggregateRecord?> GetPublishedAsync(Guid employeeId, Guid cycleId, CancellationToken ct);
}
```

Permissions: publish policy `EvaluationCycles.Write`; compute `CareerDevelopment.Write`; employee read of own published breakdown `CareerDevelopment.Read` plus self-scope.

Invariants:

- Compute is a pure function of included attempts + policy version. Reordering inserts does not change `Score`.
- Invalid, duplicate, out-of-range, and after-close attempts never enter (Wave 0 already rejects them).
- Self is one source and is not counted again inside Peer or ThreeSixty.
- Missing required source follows `MissingSourcePolicy`. It is never stored as score `0` unless the owner later chooses that policy (D3). Recommended default: `Fail` the aggregate (`Score` null, status not publishable).
- Seed weights `0.4/0.35/0.25` on form `employee-360` stay dimension weights. They are not copied into `AggregationPolicySourceWeight` unless the owner sets D2.
- Publishing writes a new aggregate row. It does not update `AssessmentAttempt.TotalScore`.
- Nine-Box performance, after the switch, averages published cycle aggregates. Potential stays on the current average until D12.

Tests:

- Weighting, min peer count, missing source, duplicate exclude, late reject.
- Property: shuffle attempt order, same score.
- Integration: Self + Manager + two Peers in one cycle.
- Nine-Box regression: two cycles still required; last-attempt characterization test from WP-XS04 is replaced by an aggregate test.
- Compensation is not switched to the aggregate in this package (D1 / WP-L07).

Files owned: new aggregation files; `NineBoxTalentService.cs` only for the read-path switch; `NineBoxTalentModels.cs`; Nine-Box tests. Must not edit `JobProfileService.cs`, evidence service, or compensation service.

### 5.2 WP-L02 — versioned job profile / criteria and cycle snapshot

**Extend:** `JobProfile`, `JobProfileKpi`, `JobProfileCompetency`, `EmployeeJobAssignment`, `EvaluationCycle`. Live catalogue rows stay editable. A published version is immutable.

Tables:

- `JobProfileVersion` — `Id`, `JobProfileId`, `VersionNumber`, `Code`, `Title`, `JobFamily`, `CareerTrack`, `Level`, `Purpose`, `Responsibilities`, `AuthorityLimits`, `DepartmentId`, `PublishedAt`, `PublishedBy`, `ContentHash`
- `JobProfileVersionKpi` — copy of KPI definition columns plus `JobProfileVersionId`, `SourceKpiId`
- `JobProfileVersionCompetency` — `JobProfileVersionId`, `CompetencyId`, `RequiredLevel`, `IsCritical`
- `EvaluationCycleSnapshot` — `Id`, `EvaluationCycleId`, `AggregationPolicyVersionId`, `TakenAt`, `TakenBy`
- `EvaluationCycleEmployeeSnapshot` — `Id`, `CycleSnapshotId`, `EmployeeId`, `EmployeeJobAssignmentId`, `JobProfileVersionId`, `DirectManagerEmployeeId`, `DepartmentId`, `EffectiveFrom`

Service interface:

```csharp
public interface IJobProfileVersionService
{
    Task<JobProfileVersionRecord> PublishAsync(Guid jobProfileId, CancellationToken ct);
    Task<JobProfileVersionRecord?> GetAsync(Guid versionId, CancellationToken ct);
}

public interface IEvaluationCycleSnapshotService
{
    Task<EvaluationCycleSnapshotRecord> TakeAsync(Guid cycleId, CancellationToken ct);
    Task<EvaluationCycleEmployeeSnapshotRecord?> GetEmployeeAsync(Guid cycleId, Guid employeeId, CancellationToken ct);
}
```

Permissions: publish profile `JobProfiles.Write`; take snapshot `EvaluationCycles.Write`.

Invariants:

- `SetKpisAsync` continues to edit the live catalogue. It also refuses to edit a published version row.
- Opening / activating a cycle takes a snapshot (recommended: on transition to `Active`, D9). Later catalogue edits do not change that snapshot.
- Mid-cycle assignment change: recommended default D9 is “snapshot at cycle start wins for that cycle; the new assignment applies to the next cycle.”
- Closed historical attempts keep their stored `TotalScore` and `AssessmentVersion`. Snapshot is additional.

Tests: change KPI weight after snapshot; change assignment mid-cycle; re-read closed cycle; attempt to update a version row fails.

Files owned: new version/snapshot files; `JobProfileService.cs`; `JobProfilesPage`; `EvaluationCycleService.cs` only to call `TakeAsync`. Must not edit Nine-Box or compensation.

### 5.3 WP-L03 — evidence requirements per criterion

**Extend:** `AssessmentEvidence` with nullable `EvaluationCycleId`, `JobProfileVersionId`, `CriterionCode`, `ContentVersion`. Keep `CompetencyId`.

Tables:

- `EvidenceRequirement` — `Id`, `JobProfileVersionId` (nullable), `CompetencyId` (nullable), `KpiCode` (nullable), `CriterionCode`, `EvidenceType` (nullable = any), `MinimumCount`, `MaxAgeDays`, `RequiresVerification`, `Sensitivity`
- `AssessmentEvidenceCriterionLink` — `Id`, `EvidenceId`, `CriterionCode`, `EvaluationCycleId`, `EmployeeId`  
  Unique `(EvidenceId, CriterionCode, EvaluationCycleId)` so one file cannot silently cover unrelated criteria. A second link needs an explicit HR action.

Service interface:

```csharp
public interface IEvidenceRequirementService
{
    Task ReplaceForProfileVersionAsync(Guid jobProfileVersionId, IReadOnlyList<EvidenceRequirementDraft> rows, CancellationToken ct);
    Task<CriterionEvidenceStatus> EvaluateCriterionAsync(Guid employeeId, Guid cycleId, string criterionCode, CancellationToken ct);
}
```

`CriterionEvidenceStatus`: `Satisfied`, `InsufficientEvidence`, `NotRequired`. Insufficient is not a score of zero.

Permissions: define requirements `JobProfiles.Write`; link evidence `Assessments.Write`; verify remains WP-00-B rules plus `Assessments.VerifyEvidence` after WP-S12.

Invariants:

- Only `Verified` and not expired evidence counts.
- Pending / Rejected / Expired do not satisfy a requirement and do not change `TotalScore` in this package.
- Finalization (WP-L06) reads `InsufficientEvidence`. This package does not close cycles.
- Wave 0 already shows evidence next to competency; this package adds criterion code and cycle.

Tests: status matrix; expired; conflicted verifier; duplicate link; insufficient coverage; status change after finalize is rejected by WP-L06.

Files owned: new requirement files; additive fields on evidence entity are owned by WP-DB; `AssessmentEvidenceService.cs` after WP-XS02/WP-S07; evidence page.

### 5.4 WP-L04 — KPI observations with provenance

**Extend:** `JobProfileKpi` stays the live definition. Observations point at `JobProfileVersionKpi`.

Tables:

- `KpiObservation` — `Id`, `EmployeeId`, `EvaluationCycleId`, `JobProfileVersionId`, `JobProfileVersionKpiId`, `KpiCode`, `PeriodStart`, `PeriodEnd`, `RawValue`, `Unit`, `NormalizedValue`, `SourceKind` (`Manual` / `Import` / `System`), `SourceRef`, `ObservedAt`, `RecordedAt`, `RecordedBy`, `Status` (`Missing` / `PendingValidation` / `Verified` / `Rejected` / `Disputed` / `Excluded`), `VerifiedBy`, `VerifiedAt`
- `KpiObservationCorrection` — `Id`, `ObservationId`, `PreviousRawValue`, `NewRawValue`, `Reason`, `ApprovedBy`, `CorrectedAt`, `CorrectedBy`

Service interface:

```csharp
public interface IKpiObservationService
{
    Task<KpiObservationRecord> RecordAsync(KpiObservationDraft draft, CancellationToken ct);
    Task<KpiObservationRecord> VerifyAsync(Guid observationId, string status, string reason, CancellationToken ct);
    Task<KpiObservationRecord> CorrectAsync(Guid observationId, decimal newRaw, string reason, CancellationToken ct);
    Task<JobProfileKpiEvaluationResult> EvaluateCycleAsync(Guid employeeId, Guid cycleId, CancellationToken ct);
}
```

`EvaluateCycleAsync` builds the dictionary from **Verified** observations and calls existing `JobProfileService.EvaluateKpiScore`. It does not invent a second formula.

Permissions: record `Kpi.Record`; verify `Kpi.Verify`; employee read of own provenance `JobProfiles.Read` + self-scope.

Invariants:

- Physical delete of an observation used by a published aggregate is refused.
- Correction inserts `KpiObservationCorrection` and updates the current observation value; previous value remains.
- Wrong unit or wrong cycle is rejected.
- Missing verified value follows the KPI’s `MissingDataPolicy` as stored on the **version** row. Changing the default away from `Zero` is D4 and is not done in the schema wave.
- Evaluation result is reproducible from observation ids + version id.

Tests: boundary values, wrong unit, duplicate period, wrong cycle, missing, correction audit, disputed excluded, historical reproduce.

Files owned: new KPI observation files and a provenance page. `JobProfileService.EvaluateKpiScore` stays; WP-L02 owns `JobProfileService.cs`, so WP-L04 starts after WP-L02 merges or WP-L02 exposes the evaluate method without further edits.

### 5.5 WP-L05 — decision committee, quorum, votes, conflict of interest

**Extend:** `AssessmentAppeal` and `ScoreAdjustmentAudit` stay. Committee does not replace appeal.

Tables:

- `DecisionCommittee` — `Id`, `Code`, `Title`, `Quorum`, `MinApproveVotes`, `IsActive`
- `DecisionCommitteeMember` — `Id`, `CommitteeId`, `EmployeeId`, `Role`, `IsActive`
- `DecisionCase` — `Id`, `CommitteeId`, `EmployeeId`, `EvaluationCycleId`, `AggregateId`, `CaseType` (`Promotion` / `Bonus` / `Succession` / `Other`), `Status` (`Pending` / `Approved` / `Rejected` / `Returned`), `OpenedAt`, `OpenedBy`, `ClosedAt`
- `DecisionCaseConflict` — `Id`, `CaseId`, `MemberEmployeeId`, `Reason`, `DeclaredAt`
- `DecisionCaseVote` — `Id`, `CaseId`, `MemberEmployeeId`, `Vote` (`Approve` / `Reject` / `Abstain`), `Reason`, `VotedAt`  
  Unique `(CaseId, MemberEmployeeId)`. A vote row is insert-only.
- `DecisionCaseMinutes` — `Id`, `CaseId`, `Body`, `RecordedAt`, `RecordedBy`

Service interface:

```csharp
public interface IDecisionCommitteeService
{
    Task<DecisionCaseRecord> OpenAsync(DecisionCaseDraft draft, CancellationToken ct);
    Task DeclareConflictAsync(Guid caseId, Guid memberEmployeeId, string reason, CancellationToken ct);
    Task VoteAsync(Guid caseId, DecisionVoteDraft vote, CancellationToken ct);
    Task<DecisionCaseRecord> CloseAsync(Guid caseId, CancellationToken ct);
}
```

Permissions: open/close `Committee.Decide`; vote `Committee.Vote`.

Invariants:

- Close refuses if votes cast by non-conflicted active members `< Quorum`, or approve votes `< MinApproveVotes` when status would be `Approved`.
- A member with a conflict cannot vote. The case employee cannot vote on their own case.
- A member cannot update another member’s vote.
- Until `Approved`, the case has no pay or personnel effect.
- Recommended defaults: quorum 3, min approve 2, abstain does not count as approve (D13).

Tests: short quorum, inactive member, conflict, duplicate vote, contradictory votes, successful appeal path still independent, rejected case leaves scores unchanged.

Files owned: new committee files and page. Must not edit compensation writes.

### 5.6 WP-L06 — cycle state machine and finalization gate

**Extend:** `EvaluationCycle.Status` remains `Planned` / `Active` / `Closed` so current screens keep working. Add `EvaluationCycle.LifecycleStatus` for the finer machine. Map:

| LifecycleStatus | Legacy Status |
|---|---|
| Draft | Planned |
| Open, Submitted, UnderReview, Calibrating, Appealed | Active |
| Finalized, Superseded | Closed |
| Cancelled | Closed, `IsActive = 0` |

Allowed transitions are explicit in `EvaluationCycleLifecycle`. Illegal jumps throw and write nothing.

Finalization gate (all required):

- published aggregate for each in-scope employee, or an explicit `InsufficientData` result
- required sources present per policy
- evidence requirements satisfied or waived with reason
- KPI observations verified or marked missing under the version policy
- no appeal in `Submitted` / `UnderReview`
- required committee cases not `Pending`

Service interface:

```csharp
public interface IEvaluationCycleLifecycleService
{
    Task TransitionAsync(Guid cycleId, string toLifecycleStatus, string reason, CancellationToken ct);
    Task<FinalizationGateResult> EvaluateGateAsync(Guid cycleId, CancellationToken ct);
    Task FinalizeAsync(Guid cycleId, CancellationToken ct);
}
```

Permissions: ordinary cycle edit stays `EvaluationCycles.Write`; finalize `EvaluationCycles.Finalize`.

Invariants:

- After `Finalized`, attempt submit, evidence verify, KPI correct, and in-place score adjust are refused. Correction uses WP-M10 / WP-M11.
- `CloseCycleAsync` remains available and, after this package, calls the gate. If the gate fails, the cycle stays Active and the UI shows the failing checks. Recommended: do not keep a silent close (D14).
- Each transition appends `EvaluationCycleEvent`.

Tests: each illegal transition; gate failure reasons; post-finalize write refused; legacy Planned/Active/Closed readers still work.

Files owned: lifecycle service, `EvaluationCycleService.cs`, cycle page. Depends on L01/L03/L04 read APIs.

### 5.7 WP-L07 — shadow pay simulation

**Extend:** `CompensationPolicyService.SimulateAsync` (single employee, no write) and `CompensationPolicyRule`. Do not write `EmployeeSupplement.Salary` from a shadow run.

Tables:

- `ShadowPayScenario` — `Id`, `Code`, `Title`, `PolicyFingerprint`, `EvaluationCycleId`, `TargetDepartmentId`, `CreatedAt`, `CreatedBy`, `AssumptionsJson`
- `ShadowPayScenarioEmployee` — `Id`, `ScenarioId`, `EmployeeId`, `InputScore`, `InputScoreSource` (`LatestAttempt` / `PublishedAggregate`), `CurrentSalary`, `SimulatedTotal`, `Delta`, `BreakdownJson`

Service interface:

```csharp
public interface IShadowPaySimulationService
{
    Task<ShadowPayScenarioRecord> RunAsync(ShadowPayScenarioDraft draft, CancellationToken ct);
    Task<ShadowPayScenarioRecord> GetAsync(Guid scenarioId, CancellationToken ct);
}
```

Permissions: `Compensation.Shadow` to run; `Compensation.Read` to view. No method on this interface writes salary.

Invariants:

- Run is repeatable from stored inputs.
- `CompensationAutoRecalc` is **not** modified here. D1 stays open.
- Recommended input score until D1/D15: published aggregate when present, otherwise current latest-attempt behaviour, labelled on the scenario row so the two are not mixed silently.
- Budget cap and scenario compare are display fields on the scenario result, not payroll posts.

Tests: simulate does not change salary or snapshot; two runs with same inputs match; missing aggregate is labelled, not coerced without a label.

Files owned: new shadow files, compensation policies page (shadow panel only). `CompensationPolicyService.cs` may gain a read-only helper; auto-recalc files stay untouched.

### 5.8 WP-L08 — multi-cycle reports and export

**Extend:** `ReportsAnalyticsWorkspaceService` and CSV export. Add Excel/PDF only if D16 chooses a library already acceptable to the owner; recommended default is CSV plus a structured text pack until a library is approved.

Outputs:

- trend by cycle using published aggregates
- flag when score change coincides with policy or profile version change
- export columns: cycle, policy version, profile version, source breakdown, evidence status, appeal status
- `Reports.Export` required (WP-XS01)

Service: extend the reports workspace; add `IAssessmentReportExportService` if the file would otherwise collide with dashboard work.

Invariants: export never writes scores. Self-scoped users export only their own rows. Peer names stay hidden (WP-S06).

Tests: two cycles with different policy versions; export permission; self-scope.

Files owned: reports workspace, reports page, new export helper, reports tests.

## 6. Combined schema proposal (WP-DB)

One additive change to `HR/DB/DbScript.sql` and `HR/DB/DbUpgrade.sql`. Pattern matches the current scripts: `IF OBJECT_ID(...) IS NULL CREATE TABLE`, `IF COL_LENGTH(...) IS NULL ALTER TABLE ADD`. No `DROP TABLE`, no `DROP COLUMN`, no rewrite of existing score or salary values.

### 6.1 Nullable columns on existing tables

| Table | Column | Purpose |
|---|---|---|
| `EvaluationCycle` | `LifecycleStatus nvarchar(20) NULL` | finer state; null means use legacy `Status` |
| `EvaluationCycle` | `AggregationPolicyVersionId uniqueidentifier NULL` | policy frozen for the cycle |
| `EvaluationCycle` | `AppealDeadlineDays int NULL` | optional per-cycle appeal window |
| `EvaluationCycle` | `SnapshotId uniqueidentifier NULL` | cycle snapshot |
| `AssessmentAttempt` | `ResponseDisposition nvarchar(20) NULL` | missing / no response / not observable / declined |
| `AssessmentEvidence` | `EvaluationCycleId uniqueidentifier NULL` | cycle link |
| `AssessmentEvidence` | `JobProfileVersionId uniqueidentifier NULL` | version link |
| `AssessmentEvidence` | `CriterionCode nvarchar(64) NULL` | criterion link |
| `AssessmentEvidence` | `ContentVersion int NULL` | evidence version, default 1 for new rows only |
| `EmployeeSupplement` | `MatrixManagerEmployeeId uniqueidentifier NULL` | matrix manager |
| `AssessmentAppeal` | `DeadlineAt datetime2 NULL` | stored deadline |

Existing rows keep nulls. Application code treats null lifecycle as the current Planned/Active/Closed behaviour.

### 6.2 New tables

Use `uniqueidentifier` keys unless noted. All FKs `ON DELETE NO ACTION`. Check constraints for status strings.

1. `AggregationPolicy` (`Id`, `Code` unique, `Title`, `IsActive`, `CreatedAt`, `CreatedBy`)
2. `AggregationPolicyVersion` (`Id`, `PolicyId`, `VersionNumber`, `MinPeerCount`, `MinCoveragePercent`, `MissingSourcePolicy`, `LateResponsePolicy`, `DisagreementThreshold`, `PublishedAt`, `PublishedBy`) unique (`PolicyId`, `VersionNumber`)
3. `AggregationPolicySourceWeight` (`Id`, `PolicyVersionId`, `EvaluationType`, `WeightPercent`) unique (`PolicyVersionId`, `EvaluationType`)
4. `EvaluationSourceResult` (`Id`, `EmployeeId`, `EvaluationCycleId`, `PolicyVersionId`, `EvaluationType`, `Score`, `ValidResponseCount`, `ExpectedResponseCount`, `CoveragePercent`, `MissingFlag`, `ComputedAt`)
5. `EvaluationAggregate` (`Id`, `EmployeeId`, `EvaluationCycleId`, `PolicyVersionId`, `JobProfileVersionId` null, `Score` null, `Status`, `BreakdownJson`, `ComputedAt`, `ComputedBy`, `PreviousAggregateId` null)
6. `EvaluationAggregateComponent` (`Id`, `AggregateId`, `AttemptId`, `EvaluationType`, `RawScore`, `WeightApplied`, `Included`, `ExcludeReason` null)
7. `JobProfileVersion` (fields in §5.2) unique (`JobProfileId`, `VersionNumber`)
8. `JobProfileVersionKpi` (definition copy + `JobProfileVersionId`, `SourceKpiId`)
9. `JobProfileVersionCompetency` (`Id`, `JobProfileVersionId`, `CompetencyId`, `RequiredLevel`, `IsCritical`)
10. `EvaluationCycleSnapshot` (`Id`, `EvaluationCycleId` unique, `AggregationPolicyVersionId` null, `TakenAt`, `TakenBy`)
11. `EvaluationCycleEmployeeSnapshot` (`Id`, `CycleSnapshotId`, `EmployeeId`, `EmployeeJobAssignmentId` null, `JobProfileVersionId` null, `DirectManagerEmployeeId` null, `DepartmentId` null, `EffectiveFrom` null) unique (`CycleSnapshotId`, `EmployeeId`)
12. `EvidenceRequirement` (fields in §5.3)
13. `AssessmentEvidenceCriterionLink` (`Id`, `EvidenceId`, `CriterionCode`, `EvaluationCycleId`, `EmployeeId`)
14. `AssessmentEvidenceVerificationEvent` (`Id` int identity, `EvidenceId`, `FromStatus`, `ToStatus`, `Actor`, `Reason`, `OccurredAt`)
15. `KpiObservation` (fields in §5.4)
16. `KpiObservationCorrection` (fields in §5.4)
17. `DecisionCommittee`, `DecisionCommitteeMember`, `DecisionCase`, `DecisionCaseConflict`, `DecisionCaseVote`, `DecisionCaseMinutes` (fields in §5.5)
18. `EvaluationCycleEvent` (`Id`, `EvaluationCycleId`, `FromStatus`, `ToStatus`, `Reason`, `Actor`, `OccurredAt`)
19. `ShadowPayScenario`, `ShadowPayScenarioEmployee` (fields in §5.7)
20. `AssessmentQualityFlag` (`Id`, `AttemptId`, `EmployeeId`, `EvaluationCycleId`, `FlagType`, `Detail`, `Status`, `CreatedAt`, `ResolvedAt`, `ResolvedBy`, `ResolutionReason`)

Indexes: employee + cycle on aggregate, source result, observation, snapshot employee; status on observation, case, quality flag.

EF: add entity classes and `DbSet`s; map table names explicitly (the context already does this for singular SQL names). Update the model snapshot. Offline tests use `EnsureCreated` from the EF model, so new entities must be on `PersonnelDbContext`.

Upgrade safety: pre-check that new FKs point at existing tables; do not add a check that fails on current `EvaluationCycle.Status` values.

## 7. Parallel waves and file ownership

Rule: inside a wave, a file appears in only one developer’s list. Shared test helpers are owned by the package that changes the production file under test.

### Wave 0 — in progress

| Developer | Package | Owns |
|---|---|---|
| W0-P | WP-00-PERF | pages/services not listed below |
| W0-A | WP-00-A | Assessment Center, test shell, `AssessmentService`, `AssessmentExecutionService`, `AssessmentAttemptPersistence`, `AssessmentAttemptScorer`, execution models |
| W0-B | WP-00-B | evidence service/models/workspace/page, `GovernanceAndIdpService`, appeal UI |
| W0-C | WP-00-C | Nine-Box service/models, career-development workspace/page, readiness labels |

### Wave 1 — XS, after Wave 0 merge

| Developer | Package | Owns |
|---|---|---|
| W1-1 | WP-XS01 | reports workspace + reports page + reports tests |
| W1-2 | WP-XS02 | `AssessmentEvidenceService` + evidence tests |
| W1-3 | WP-XS03 | `GovernanceAndIdpService` + governance tests |
| W1-4 | WP-XS04 | Nine-Box tests + catalog/360 tests only |

### Wave 2 — S, plus schema owner in parallel

Schema files are untouched by S packages.

| Developer | Package | Owns |
|---|---|---|
| W2-DB | WP-DB | `DbScript.sql`, `DbUpgrade.sql`, entities, `PersonnelDbContext`, model snapshot, SQL upgrade regression test |
| W2-1 | WP-S05 | persistence + execution service (Wave 0-A files, now free) |
| W2-2 | WP-S06 | history/self-view pages that show attempts |
| W2-3 | WP-S07 | evidence service (after W1-2) — **if W1-2 is merged**; otherwise W2-3 waits |
| W2-4 | WP-S09 | IDP service write path + recommendations read |

WP-S08, WP-S10, WP-S11 wait for Wave 3 because they reuse governance / career-development / evidence files.

### Wave 3 — remaining S and start of M reads

| Developer | Package | Owns |
|---|---|---|
| W3-1 | WP-S08 | governance service |
| W3-2 | WP-S10 | career-development workspace/page |
| W3-3 | WP-S11 | evidence execution workspace |
| W3-4 | WP-S12 | `PermissionKeys` and permission seed; service permission checks land as small follow-up commits owned by each service’s later package if a file is busy |

### Wave 4 — large packages that do not share files

| Developer | Package | Owns |
|---|---|---|
| W4-1 | WP-L02 | job profile versioning, `JobProfileService`, job profiles page, cycle snapshot call |
| W4-2 | WP-L01 | aggregation services, Nine-Box read switch, Nine-Box tests |
| W4-3 | WP-L07 | shadow pay files, compensation page shadow panel |
| W4-4 | WP-M05 | cycle event service (not `EvaluationCycleService` if W4-1 needs it; events can be written by a helper W4-1 calls after merge) |

WP-L03 waits for WP-L02 (profile version id). WP-L04 waits for WP-L02. WP-L06 waits for L01/L03/L04. WP-L05 waits for L06. WP-L08 waits for L01/L02.

### Wave 5

| Developer | Package | Owns |
|---|---|---|
| W5-1 | WP-L03 | evidence requirement service + evidence service/page |
| W5-2 | WP-L04 | KPI observation service + provenance page |
| W5-3 | WP-M01 | persistence eligibility + employee supplement field |
| W5-4 | WP-M08 | reports workspace (after L08 starts, reports stay with one owner: move M08 into L08 if both need the same file) |

### Wave 6

| Developer | Package | Owns |
|---|---|---|
| W6-1 | WP-L06 | lifecycle service + `EvaluationCycleService` + cycle page |
| W6-2 | WP-M02 + WP-M06 | quality/explanation read models (after L01) |
| W6-3 | WP-M03 + WP-M04 | quality queue + disposition |
| W6-4 | WP-M07 | manager dashboard |

### Wave 7

| Developer | Package | Owns |
|---|---|---|
| W7-1 | WP-L05 | committee |
| W7-2 | WP-L08 | multi-cycle reports/export |
| W7-3 | WP-M09 + WP-M10 | snapshot consumers, historical recalc |
| W7-4 | WP-M11 + WP-M12 | correction versions, evidence event history, cascade restrict |

Every merge keeps Assessment Center, evidence, Nine-Box, compensation simulate, and existing permissions working. New tables stay unused until their package lands.

## 8. Item-to-package map (all 137)

| Item | Status | Package |
|---|---|---|
| 4 | بخشی هست | WP-00-A |
| 5 | بخشی هست | principle; WP-L01/L03/L04/L06 |
| 7 | بخشی هست | WP-L03, WP-L04, WP-L02, WP-L05, WP-L07 |
| 9 | بخشی هست | principle; WP-L01 |
| 10 | بخشی هست | principle; WP-L01/L02; D1 |
| 11 | بخشی هست | WP-S07, WP-L08 |
| 12 | بخشی هست | principle; WP-L05; D1 |
| 14 | بخشی هست | principle; WP-L02 |
| 15 | بخشی هست | principle; WP-00-C; D4 D5 |
| 16 | بخشی هست | principle; WP-L07; D1 |
| 17 | بخشی هست | WP-00-C, WP-L01 |
| 18 | بخشی هست | WP-00-A, WP-S05 |
| 19 | بخشی هست | WP-L03 |
| 20 | بخشی هست | WP-L02 |
| 21 | بخشی هست | WP-L04 |
| 22 | بخشی هست | WP-L05, WP-L07 |
| 23 | بخشی هست | WP-00-B, WP-L05 |
| 24 | بخشی هست | WP-S09, WP-S10 |
| 28 | نیست | WP-L01 |
| 29 | بخشی هست | WP-00-A, WP-L01 |
| 30 | نیست | WP-L01 |
| 31 | بخشی هست | WP-00-A, WP-S05, WP-L01 |
| 32 | نیست | WP-L01 |
| 33 | بخشی هست | WP-L01 |
| 34 | نیست | WP-L01 |
| 35 | نیست | WP-XS04, WP-L01 |
| 36 | بخشی هست | WP-L03 |
| 37 | بخشی هست | WP-L03 |
| 38 | نیست | WP-L03 |
| 39 | نیست | WP-L03 |
| 40 | بخشی هست | WP-L03 |
| 41 | بخشی هست | WP-00-B, WP-M12 |
| 42 | نیست | WP-L03 |
| 43 | بخشی هست | WP-00-B, WP-L03 |
| 44 | نیست | WP-L03, WP-L06 |
| 45 | بخشی هست | WP-L03 |
| 47 | نیست | WP-L04 |
| 48 | نیست | WP-L04 |
| 49 | نیست | WP-L04 |
| 50 | بخشی هست | WP-L04, WP-L02 |
| 51 | نیست | WP-L04 |
| 52 | نیست | WP-L04 |
| 53 | نیست | WP-L04 |
| 54 | نیست | WP-L04 |
| 55 | نیست | WP-L04 |
| 56 | بخشی هست | WP-L04 |
| 59 | نیست | WP-L02 |
| 60 | نیست | WP-L02 |
| 61 | بخشی هست | WP-L02, WP-M09 |
| 62 | بخشی هست | WP-L02, WP-L01 |
| 63 | بخشی هست | WP-M10 |
| 64 | نیست | WP-L02 |
| 65 | نیست | WP-L02 |
| 68 | نیست | WP-L05 |
| 69 | نیست | WP-L05 |
| 70 | نیست | WP-L05 |
| 71 | بخشی هست | WP-00-B, WP-L05 |
| 72 | بخشی هست | WP-L05 |
| 73 | بخشی هست | WP-00-B, WP-M11 |
| 74 | بخشی هست | WP-L05, WP-L07, D1 |
| 75 | بخشی هست | WP-L05 |
| 76 | بخشی هست | WP-L05 |
| 77 | نیست | WP-S05 |
| 78 | بخشی هست | WP-L01 |
| 79 | نیست | WP-S06, WP-L01 |
| 80 | بخشی هست | WP-S05, WP-M01 |
| 81 | نیست | WP-M03 |
| 82 | بخشی هست | WP-00-C, WP-M02 |
| 83 | بخشی هست | WP-M02 |
| 84 | نیست | WP-M02, WP-L01 |
| 85 | نیست | WP-M04 |
| 86 | بخشی هست | WP-M06, WP-L08 |
| 87 | بخشی هست | WP-S07, WP-S08 |
| 88 | بخشی هست | WP-S08, WP-00-B |
| 90 | بخشی هست | WP-S09 |
| 91 | بخشی هست | WP-S10 |
| 92 | بخشی هست | WP-S11 |
| 93 | بخشی هست | WP-L02, WP-L04 |
| 94 | بخشی هست | WP-M09 |
| 95 | نیست | WP-M09 |
| 96 | بخشی هست | WP-M12, WP-L05, WP-L06 |
| 97 | نیست | WP-S12 |
| 98 | بخشی هست | WP-XS01, WP-XS02 |
| 99 | بخشی هست | WP-XS02, WP-S06 |
| 100 | بخشی هست | WP-L07 |
| 101 | بخشی هست | WP-L07 |
| 102 | بخشی هست | WP-L07 |
| 103 | بخشی هست | WP-L07 |
| 104 | بخشی هست | WP-L07, D1 |
| 105 | بخشی هست | WP-L06 |
| 106 | بخشی هست | WP-XS03, WP-L06 |
| 107 | نیست | WP-L06 |
| 108 | بخشی هست | WP-M05 |
| 109 | بخشی هست | WP-L08 |
| 110 | بخشی هست | WP-M08 |
| 111 | بخشی هست | WP-M07 |
| 112 | بخشی هست | WP-L08 |
| 113 | بخشی هست | WP-M06 |
| 115 | نیست | WP-L01 |
| 116 | نیست | WP-L01 |
| 117 | نیست | WP-L01 |
| 118 | نیست | WP-L03 |
| 119 | بخشی هست | WP-L03, WP-M12 |
| 120 | نیست | WP-L04 |
| 121 | نیست | WP-L02 |
| 122 | نیست | WP-L05 |
| 123 | بخشی هست | WP-M11 |
| 124 | بخشی هست | WP-L07 |
| 133 | بخشی هست | principle; WP-L01/L02/L04 |
| 134 | نیست | principle; WP-L01 |
| 135 | بخشی هست | principle; WP-L01/L03/L04/L08 |
| 136 | بخشی هست | principle; WP-L02 |
| 137 | بخشی هست | principle; WP-00-C; D4 D5 |
| 138 | بخشی هست | principle; WP-L05/L07; D1 |
| 139 | بخشی هست | principle; WP-00-B, WP-S08, WP-L08 |
| 140 | بخشی هست | principle; WP-XS01/XS02, WP-S12 |
| 143 | نیست | WP-L01 |
| 144 | بخشی هست | WP-00-C, WP-L01, D5 |
| 145 | نیست | WP-S05 |
| 146 | بخشی هست | WP-L03 |
| 147 | نیست | WP-L04, WP-L06 |
| 148 | بخشی هست | WP-L02 |
| 149 | نیست | WP-M02 |
| 151 | نیست | WP-L05 |
| 152 | نیست | WP-L05 |
| 153 | بخشی هست | WP-L07, D1 |
| 154 | بخشی هست | WP-XS03, WP-L06, WP-M11 |
| 155 | بخشی هست | WP-XS01 |
| 156 | بخشی هست | WP-L02 |
| 159 | بخشی هست | WP-XS04 |
| 160 | نیست | WP-L04 |
| 161 | بخشی هست | WP-L05, WP-L07 |
| 164 | بخشی هست | principle; all L packages |
| 167 | بخشی هست | principle; WP-L02, WP-M12 |
| 168 | بخشی هست | principle; WP-L07; D1 |
| 169 | بخشی هست | principle; WP-L01–L06 |
| 170 | نیست | principle; WP-L01, WP-L03, WP-L04 |

Checklist: 89 partial + 48 missing = 137. Every number above is in that set. No item is left without a package or a principle row.

## 9. Owner decisions (not decided here)

Each item has a recommended default so developers can proceed behind a flag or a labelled fallback. The owner can override before the dependent package merges.

| Id | Decision | Recommended default | Blocks |
|---|---|---|---|
| **D1** | Pay can auto-recalculate from the latest assessment score (`CompensationPolicyService` / `CompensationAutoRecalc`), which the owner once asked for. The gap document forbids pay changes without human approval. | **Do not change current auto-recalc in this plan.** Record the conflict. Shadow simulation (WP-L07) never writes salary. | WP-L07 input labelling; any later switch of pay to aggregates |
| D2 | Source weights for aggregation | Self 20, Manager 50, Peer 30, ThreeSixty treated as its own source only when the attempt type is `ThreeSixty`; TechnicalExam excluded from performance unless the cycle policy lists it | WP-L01 |
| D3 | Missing required source | Aggregate not publishable (`Score` null), not zero | WP-L01, WP-L06 |
| D4 | KPI missing-data default | Keep stored default `Zero` for existing KPI rows; new published versions default to `Fail` only if the owner agrees | WP-L04 |
| D5 | Job-fit and compensation missing score shown as zero today | Wave 0 labels only. Do not change the numeric formula until the owner accepts a new rule | WP-00-C, later formula change |
| D6 | Peer eligibility | Same department **or** same active project; manager must be `DirectManagerEmployeeId` | WP-S05 |
| D7 | Appeal/calibration score write | Keep in-place write until WP-M11; then new aggregate version | WP-M11 |
| D8 | Appeal window | 14 days after cycle `EndDate` | WP-S08 |
| D9 | Mid-cycle job change | Cycle-start snapshot applies for the whole cycle | WP-L02, WP-M09 |
| D10 | Minimum group size for bias warning | 8 | WP-M08 |
| D11 | Notifications | In-app / cycle event list only | WP-M05 |
| D12 | Potential axis | Leave current potential average until a separate policy is approved | WP-L01 |
| D13 | Committee quorum | 3 members, 2 approve, abstain does not approve | WP-L05 |
| D14 | Legacy `CloseCycleAsync` | After WP-L06, close runs the finalization gate | WP-L06 |
| D15 | Score used by shadow pay | Published aggregate if present, else current latest attempt, always labelled | WP-L07 |
| D16 | PDF/Excel | CSV + structured text until a library is approved | WP-L08 |
| D17 | PR #60 | Stays unmerged and separate | none of the packages above |

## 10. Counts

| Size | Packages |
|---|---|
| In progress (Wave 0) | 4 — WP-00-PERF, WP-00-A, WP-00-B, WP-00-C |
| XS | 4 |
| S | 8 |
| DB | 1 |
| M | 12 |
| L | 8 |
| **Total** | **37** |

Order to execute: Wave 0 (already running) → XS → S with WP-DB in parallel → M/L by the waves in section 7.

## 11. What this plan does not do

- It does not merge any pull request.
- It does not change pay auto-recalculation.
- It does not include Leave, Attendance, or PR #60.
- It does not run SQL against a real `Personnel` database.
