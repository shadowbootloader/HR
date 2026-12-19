# TASK-SAMI-DI-TRANSACTION-BOUNDARY-REVIEW-002

Independent transaction-semantics and test-design review of DI audit findings on exact reviewed source `b601c840901cad4c00b9f70b95b6a2e0de787db8`.

| Field | Value |
| --- | --- |
| Repository | `https://github.com/shadowbootloader/HR` |
| Role | Independent Principal Engineer — Transaction Semantics and Test Design |
| Exact reviewed source | `b601c840901cad4c00b9f70b95b6a2e0de787db8` (`origin/di/lifetime-tests-003`) |
| Parent of reviewed source | `efce1222099447df2d2efaa723c230e63fc041a8` |
| Official recovery baseline / expected parent of this docs branch | `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` |
| Prior audit (read-only context) | `8ddfcdf656e5531c0c75e200b076e30140e987d3` (`docs/sami-di-test-coverage-audit-001/DI-TEST-COVERAGE-AUDIT.md`) |
| Report branch | `docs/sami-di-transaction-boundary-review-002` |
| SQL / LocalDB / migrations / `Personnel` | Not executed. Not connected. |
| Application source and test files | Not modified |
| Candidate branch | Inspected read-only in detached worktree `/tmp/hr-reviewed-b601c84`. Not merged. Not cherry-picked. |

All line numbers below refer to files at `b601c840901cad4c00b9f70b95b6a2e0de787db8`.

---

## 1. Commit identity and inspection method

`git rev-parse origin/di/lifetime-tests-003` = `b601c840901cad4c00b9f70b95b6a2e0de787db8`  
Subject: `test(di): port lifetime tests onto hardened DI baseline`

`git merge-base --is-ancestor e36eeb959af3db81482450ddf21d8c0f1d9a9c55 b601c840901cad4c00b9f70b95b6a2e0de787db8` succeeds. The reviewed source is a later DI descendant of the official recovery baseline. Production `EmployeeService` write order on the baseline `e36eeb959af3db81482450ddf21d8c0f1d9a9c55` already matches the reviewed source: `SyncEmployeeAsync` runs before `BeginTransactionAsync`.

This report branch was created directly at `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`. Inspection used `git show` / `git blame` and a detached worktree at `/tmp/hr-reviewed-b601c84`. Nothing from the candidate was merged or cherry-picked.

The prior audit (`8ddfcdf`) already recorded that document linking sits outside the later employee transaction and that offline collaborator tests never enter `DocumentLinkService` or `AssessmentService` from `EmployeeService` writes. This review re-reads the production control flow, separates **method-call order** from **when SQL is actually issued**, and designs tests for the real boundaries.

No `dotnet test`, SQL Server, LocalDB, migration, or schema script was executed for this review.

---

## 2. Executive findings

1. **`CreateAsync` and `UpdateAsync` open one explicit transaction, but only after `DocumentLinkService.SyncEmployeeAsync` has already run.** Assessment recording is inside that transaction and joins it through a borrowed `AssessmentService`.
2. **Document-link SQL writes are deferred.** `SyncEmployeeAsync` queries, promotes files, and tracks `Document` entities. It does not call `SaveChangesAsync`. Those tracked `Document` inserts/updates flush later, at the `SaveChangesAsync` that sits inside the employee transaction. Document **queries** and **filesystem** moves/deletes happen before the transaction.
3. **`AssessmentService.RecordSelfAssessmentAsync` participates in the employee transaction** when constructed as `new AssessmentService(Db)`. `SaveAttemptAsync` starts its own transaction only when `CurrentTransaction` is null.
4. **`HardDeleteAsync` has no explicit transaction.** `RemoveEmployeeAsync` deletes files immediately, then stages `Document` row removal. The later `SaveChangesAsync` is atomic for database rows under EF Core’s implicit transaction, and is not atomic with the filesystem.
5. **The current employee write order is historical and was deliberately preserved by DI work.** It is a correctness risk for filesystem consistency, for the window between document-link work and transaction start, and for hard-delete failure after files are already gone. Assessment-inside-transaction is intentional and largely correct.
6. **Actual collaborator invocation cannot be proven on the current offline closed SQL endpoint.** `HR.Tests` has only the SQL Server provider. `PersonnelDbContext` maps `HierarchyId` on `Employee`. A valid `CreateAsync` fails in `ValidateAsync` before `SyncEmployeeAsync`. Genuine invocation, transaction membership, and rollback require isolated SQL Server. Existing tests must not use `SqlServerFixture` / `HR_TEST_SQL` / `Personnel`.

**Recommendation:** Option B — move employee document-link operations into the employee transaction, and wrap `HardDeleteAsync` in an explicit transaction. Keep filesystem compensation as a documented residual risk under both options. Details in sections 8–10.

---

## 3. Production transaction map

### 3.1 Context ownership that transactions depend on

`EmployeeService` factory mode creates one `PersonnelDbContext` per public operation:

```907:915:HR.Core/Services/Data/EmployeeService.cs
        private OperationScope Enter()
        {
            if (_operation.Value != null || _factory == null)
                return OperationScope.None;

            var db = _factory.CreateDbContext();
            _operation.Value = db;
            return new OperationScope(this, db);
        }
```

Borrowed construction (`new EmployeeService(db)`) sets `_factory == null`, so `Enter()` is a no-op and the caller owns the context.

`DocumentLinkService` never owns a context. Every employee and department call site passes the caller `Db`.

`AssessmentService(PersonnelDbContext)` borrows the caller context (`AssessmentService.cs` lines 19–29). Nested `Enter()` is a no-op when `_factory == null` (`AssessmentService.cs` lines 530–533).

### 3.2 `EmployeeService.CreateAsync` control flow

```223:252:HR.Core/Services/Data/EmployeeService.cs
        public async Task<Employee> CreateAsync(Employee employee)
        {
            await using var operation = Enter();
            AccessGuard.RequirePeopleManagement();
            if (employee == null)
                throw new ArgumentNullException(nameof(employee));

            if (employee.EmployeeId == Guid.Empty)
                employee.EmployeeId = Guid.NewGuid();

            employee.IsDeleted = false;

            NormalizeForInsert(employee);
            await ValidateAsync(employee);
            await new DocumentLinkService().SyncEmployeeAsync(Db, employee);

            try
            {
                await using var tx = await Db.Database.BeginTransactionAsync();
                Db.Employees.Add(employee);
                await Db.SaveChangesAsync();
                if (employee.SelfAssessment != null)
                    await new AssessmentService(Db).RecordSelfAssessmentAsync(employee.EmployeeId, ToScores(employee.SelfAssessment));
                await tx.CommitAsync();
                return employee;
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatDbError(ex), ex);
            }
        }
```

Trace:

| Step | Line | What happens | Transaction? |
| --- | --- | --- | --- |
| 1 | 225 | `Enter()` creates/reuses operation context | No |
| 2 | 226–236 | Access, null, id assignment, normalize, `ValidateAsync` (`Db.Employees` and related queries) | No |
| 3 | 237 | `SyncEmployeeAsync` | **No** |
| 4 | 241 | `BeginTransactionAsync` | Starts |
| 5 | 242–243 | `Employees.Add` + `SaveChangesAsync` | Yes. This flush also persists tracked `Document` / `PersonFile` path changes from step 3 |
| 6 | 244–245 | Optional `RecordSelfAssessmentAsync` on borrowed context | Yes, joins current transaction |
| 7 | 246 | `CommitAsync` | Commits |
| 8 | 249–251 | `DbUpdateException` rewritten | `await using` disposes `tx`; uncommitted transaction rolls back |
| 9 | 225 `await using` | Operation context disposed | After success or failure |

`ValidateAsync` is the first database round-trip on a valid create (`EmployeeService.cs` lines 781–784). Offline tests that call `CreateAsync` with `DiLifetimeSupport.ValidEmployee` fail there on `HierarchyId` and never reach line 237. That is why `DiLifetimeCrossServiceTests.Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun` does not prove collaborator invocation.

`CreateAsync` assigns `EmployeeId` before sync (lines 230–231). Document linking therefore does not need the employee row to exist in order to build `employees/{employeeId:N}`. The GUID existing in memory is enough for the folder name. That removes the usual “must insert first to learn the key” reason for running sync outside the later transaction.

### 3.3 `EmployeeService.UpdateAsync` control flow

`UpdateAsync` loads the employee graph, validates, mutates the tracker, then repeats the create pattern:

```384:397:HR.Core/Services/Data/EmployeeService.cs
            await new DocumentLinkService().SyncEmployeeAsync(Db, employee);

            try
            {
                await using var tx = await Db.Database.BeginTransactionAsync();
                await Db.SaveChangesAsync();
                if (existing.SelfAssessment != null)
                    await new AssessmentService(Db).RecordSelfAssessmentAsync(existing.EmployeeId, ToScores(existing.SelfAssessment));
                await tx.CommitAsync();
            }
            catch (DbUpdateException ex)
            {
                throw new InvalidOperationException(FormatDbError(ex), ex);
            }
```

Trace:

| Step | Lines | What happens | Transaction? |
| --- | --- | --- | --- |
| 1 | 257–293 | `Enter`, access, load `existing` with children | No |
| 2 | 294 | `ValidateAsync` | No |
| 3 | 295–382 | Tracker mutations: scalars, supplement, `ReplaceChildren`, self-assessment row, bank link | No. In-memory only |
| 4 | 384 | `SyncEmployeeAsync(Db, employee)` using the **incoming** graph | **No** |
| 5 | 388–389 | Begin transaction, `SaveChangesAsync` | Yes. Flushes employee graph **and** tracked document changes |
| 6 | 390–391 | Optional assessment recording | Yes |
| 7 | 392 | Commit | Yes |

`ReplaceChildren` for `PersonFiles` (line 332) attaches the incoming file rows to `existing` before sync. `SyncEmployeeAsync` then rewrites `FileAddress` on those same `PersonFile` instances when a file is promoted (`DocumentLinkService.cs` lines 55–56). The later `SaveChangesAsync` persists the rewritten paths.

If `SyncEmployeeAsync` throws on update, the tracker already holds the employee edits, but `SaveChangesAsync` has not run. Disposing the context discards those edits. Filesystem changes from a partial sync remain.

No existing DI test covers `UpdateAsync` collaborator sharing or rollback. `EmployeeServiceFactoryLifetimeTests.CreateAndUpdate_CreateOneContext_AndDisposeItBeforeAnySave` uses null arguments. `DiLifetimeFailurePathTests.UnauthorizedWrite_StillDisposesTheContextCreatedByEnter` stops at the access check.

### 3.4 `DocumentLinkService` interactions with `EmployeeService`

`EmployeeService` constructs `DocumentLinkService` with `new DocumentLinkService()` at three sites only:

- `CreateAsync` line 237: `SyncEmployeeAsync`
- `UpdateAsync` line 384: `SyncEmployeeAsync`
- `HardDeleteAsync` line 555: `RemoveEmployeeAsync`

There is no `IDocumentLinkService`. Tests cannot substitute a fake without changing production code.

`SyncEmployeeAsync`:

```27:61:HR.Core/Services/Files/DocumentLinkService.cs
        public async Task SyncEmployeeAsync(PersonnelDbContext db, Employee employee)
        {
            var documents = await db.Documents
                .Where(d => d.EmployeeId == employee.EmployeeId)
                .ToListAsync();

            var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in employee.PersonFiles)
            {
                if (string.IsNullOrWhiteSpace(file.FileAddress) || file.FileAddress.Trim() == "—")
                    continue;

                if (!System.IO.File.Exists(_storage.FullPath(file.FileAddress)))
                {
                    live.Add(Normalize(file.FileAddress));
                    continue;
                }

                var linked = await LinkAsync(
                    db,
                    documents,
                    file.FileAddress,
                    $"employees/{employee.EmployeeId:N}",
                    employee.EmployeeId,
                    departmentId: null,
                    await FileTypeTitleAsync(db, file.FileTypeId));

                if (linked == null) continue;
                file.FileAddress = linked.StoredRelativePath;
                file.FileSize = linked.SizeBytes;
                live.Add(linked.StoredRelativePath);
            }

            RetireMissing(documents, live);
        }
```

`LinkAsync` (`DocumentLinkService.cs` lines 103–149):

- Returns null if the file is missing on disk.
- Reuses an existing live document with the same SHA-256; may `TryDelete` a duplicate staged path (lines 122–127).
- Otherwise `Promote`s the file into the owner folder (line 130) **immediately**.
- Looks up `DocumentType` (line 131).
- `db.Documents.Add(document)` (line 147). No `SaveChangesAsync`.

`RetireMissing` (lines 152–165) marks missing documents `IsDeleted = true` and `TryDelete`s the file when no other live row still uses that path.

`RemoveEmployeeAsync`:

```91:95:HR.Core/Services/Files/DocumentLinkService.cs
        public async Task RemoveEmployeeAsync(PersonnelDbContext db, Guid employeeId)
        {
            var documents = await db.Documents.Where(d => d.EmployeeId == employeeId).ToListAsync();
            RemoveRows(db, documents);
        }
```

`RemoveRows` (lines 167–178) `RemoveRange`s the document entities, then `TryDelete`s each stored path immediately.

`FileStorageService.Promote` (`FileStorageService.cs` lines 88–118) moves a file already under the storage root, or copies an external file. `TryDelete` (lines 138–159) deletes the file and its `.meta.json`. Neither operation participates in a SQL transaction.

Default construction `new DocumentLinkService()` calls `FileStorageService.Load()` (`DocumentLinkService.cs` lines 22–24), which reads `HR_FILE_STORAGE`, then `appsettings.json`, then `%ProgramData%\HRSuite\files`. Tests that exercise linking must set a temp root. `DiLifetimeSql.UseTempStorage()` exists for the isolated DI SQL fixture.

**Important distinction the prior skipped SQL test does not record.**  
`DiLifetimeSqlServerTests.Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` asserts that some command text contains `[Document]`, and asserts `CommandHadTransaction` only for `AssessmentAttempt` commands (`DiLifetimeSqlServerTests.cs` lines 133–137). A `Document` `SELECT` issued by `SyncEmployeeAsync` at line 237 currently runs **before** `BeginTransactionAsync`, so `CommandHadTransaction` for that select is false. A later `INSERT`/`UPDATE` against `Document` issued by `SaveChangesAsync` at line 243 currently runs **inside** the transaction. A test that only checks “some Document command occurred on the same context” cannot tell those two facts apart.

### 3.5 `AssessmentService.RecordSelfAssessmentAsync` participation

`CreateAsync` / `UpdateAsync` call:

```csharp
await new AssessmentService(Db).RecordSelfAssessmentAsync(...)
```

Borrowed constructor, so the assessment service uses the employee operation context and does not dispose it.

```100:114:HR.Core/Services/Assessments/AssessmentService.cs
        public async Task RecordSelfAssessmentAsync(Guid employeeId, SelfAssessmentScores scores, DateTime? when = null)
        {
            await using var operation = Enter();
            await EnsureSelfAssessmentAsync();
            var attempt = SelfAssessmentCatalog.ToAttempt(employeeId, scores, when ?? DateTime.UtcNow);
            var latest = await Db.AssessmentAttempts
                .Include(item => item.Answers).ThenInclude(answer => answer.Question)
                .Where(item => item.EmployeeId == employeeId && item.Assessment.Code == SelfAssessmentCatalog.Code)
                .OrderByDescending(item => item.SubmittedAt)
                .FirstOrDefaultAsync();

            if (latest != null && SameScores(latest, attempt))
                return;

            await SaveAttemptAsync(attempt);
        }
```

`EnsureSelfAssessmentAsync` (`AssessmentService.cs` lines 80–95) may `SaveChangesAsync` if the `self-sliders` catalog is missing or stored levels need repair. Because the employee transaction is already open, that seed write enlists in the outer transaction.

`SaveAttemptAsync` checks that the employee exists and is not deleted (`AssessmentService.cs` lines 247–248). On create, that check runs after the employee `SaveChangesAsync` at line 243, on the same connection and transaction, so the new row is visible.

```286:298:HR.Core/Services/Assessments/AssessmentService.cs
            var ownsTransaction = Db.Database.CurrentTransaction == null;
            await using var transaction = ownsTransaction ? await Db.Database.BeginTransactionAsync() : null;
            try
            {
                Db.AssessmentAttempts.Add(attempt);
                await Db.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            }
            catch
            {
                if (transaction != null) await transaction.RollbackAsync();
                throw;
            }
```

When called from `EmployeeService`, `CurrentTransaction` is the transaction started at line 241 or 388, so `ownsTransaction` is false. Assessment `SaveChangesAsync` joins the employee transaction. Assessment failure does not commit a nested transaction of its own.

On update, if scores are unchanged, `RecordSelfAssessmentAsync` returns at line 111–112 without writing a new attempt. The employee `SaveChangesAsync` at line 389 has already persisted the employee graph.

`AssessmentAttempt` has `OnDelete(DeleteBehavior.Cascade)` from employee (`PersonnelDbContext.cs` line 689). `HardDeleteAsync` still deletes attempts explicitly (lines 557–562) and does not call `AssessmentService`.

### 3.6 `HardDeleteAsync` atomicity and document-link side effects

```503:506:HR.Core/Services/Data/EmployeeService.cs
        public async Task<bool> HardDeleteAsync(Guid employeeId)
        {
            await using var operation = Enter();
            AccessGuard.RequirePeopleManagement();
            var employee = await Db.Employees
```

There is no `BeginTransactionAsync` anywhere in `HardDeleteAsync` (lines 503–591).

Trace:

| Step | Lines | What happens | Transaction? |
| --- | --- | --- | --- |
| 1 | 505–534 | Load employee and children. Missing row returns false | No explicit tx |
| 2 | 537–553 | Null department manager/deputy/custodian and direct-manager pointers in the tracker | No |
| 3 | 555 | `RemoveEmployeeAsync`: query documents, stage deletes, **delete files now** | No |
| 4 | 557–560 | Load assessment attempts | No |
| 5 | 561–588 | Stage removal of attempts, children, supplement, self-assessment, employee | No |
| 6 | 589 | `SaveChangesAsync` | EF Core wraps this single `SaveChanges` in an implicit transaction if none is open |

Database consequence: if line 589 succeeds, document rows and employee rows disappear together. If line 589 throws, EF Core rolls back that `SaveChanges`, so document rows and employee rows remain.

Filesystem consequence: files were already deleted at line 555. A failed `SaveChangesAsync` leaves database rows pointing at missing files.

`Document.EmployeeId` uses `OnDelete(DeleteBehavior.NoAction)` (`PersonnelDbContext.cs` line 615). Hard delete must remove `Document` rows before or with the employee row. `RemoveEmployeeAsync` stages that removal; the implicit `SaveChanges` transaction is what keeps the database consistent. The filesystem is outside that guarantee.

`DiLifetimeCrossServiceTests.HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` fails on the initial employee load (`HierarchyId`) and never reaches line 555.

`EmployeeDeleteTests.SoftDelete_HidesFromRoster_AndHardDelete_ClearsRelatedRows` uses `SqlServerFixture`, which drops and recreates `Personnel` when `HR_TEST_SQL` is set (`SqlServerFixture.cs` lines 31–37). That fixture is unsafe for this work. It also does not assert failure atomicity or leftover files.

### 3.7 Related `DepartmentService` order (same collaborator, different boundary)

Department writes use the same `DocumentLinkService` and also have no explicit transaction:

- `CreateAsync`: `SaveChangesAsync` first (identity `DepartmentId` is database-generated), then `SyncDepartmentLogoAsync`, then a second `SaveChangesAsync` (`DepartmentService.cs` lines 145–148).
- `UpdateAsync`: sync logo, then one `SaveChangesAsync` (lines 248–249).
- `DeleteAsync`: `RemoveDepartmentAsync`, remove department, `SaveChangesAsync` (lines 312–314).

Department create matches the `DocumentLinkService` comment at `DocumentLinkService.cs` lines 12–13: link files **after** the owner row is saved. Employee create does the opposite: link files **before** the owner row is saved and before the employee transaction starts. Employee IDs are client-assigned GUIDs, so employee create does not need the department-style “save first to learn the key” sequence.

### 3.8 Catch, dispose, and rollback

`CreateAsync` and `UpdateAsync` catch only `DbUpdateException`. Assessment failures throw `InvalidOperationException` and skip that catch. In both cases `await using var tx` disposes the transaction. EF Core rolls back an uncommitted transaction on dispose. `CommitAsync` failure likewise leaves the transaction uncommitted; dispose rolls back.

`docs/di-007-8-2/TRANSACTION-PRESERVATION.md` on the reviewed lineage states that DI changed `_db` to the per-operation `Db` and **did not change** the write order: document sync remains before the transaction; file delete and `Promote` remain outside the transaction; “این ریسک بسته نشده است” (this risk is not closed).

---

## 4. Intentional behavior versus correctness risk

### 4.1 What looks intentional

- One operation context for employee write + document link + assessment, introduced/preserved by `b1f83b36`.
- Explicit transaction around employee `SaveChanges` plus self-assessment recording. Assessment recording was added in `ffcc5d94`; the shared-context join is required for create-time assessment because `SaveAttemptAsync` checks that the employee exists.
- `SaveAttemptAsync` joining an ambient transaction when `CurrentTransaction` is not null.
- `DocumentLinkService` using the caller context rather than opening its own.

### 4.2 What looks historical, then frozen

`SyncEmployeeAsync` before `BeginTransactionAsync` already existed at `e9e9f25e5dd2a8c5600a32ae49e18196450dce39` (`feat(files): store uploads on a configurable path and link Document rows`, 2026-11-17), in `HR/Services/Data/EmployeeService.cs` lines 186–190 of that commit. DI lifetime work in `b1f83b36` kept that order and only replaced `_db` with `Db`. `docs/di-007-8-2/TRANSACTION-PRESERVATION.md` records that preservation explicitly.

The `DocumentLinkService` summary comment says linking happens **after** saving the employee or department. Department create follows that comment. Employee create and update do not.

Client-assigned employee GUIDs make pre-insert folder naming possible. They do not require document-link queries, file promotion, or tracker staging to occur before `BeginTransactionAsync`.

### 4.3 Correctness risks in the current code

**R1. Filesystem side effects are outside every employee transaction.**  
Create/update can `Promote` or `TryDelete` files, then fail at `BeginTransactionAsync`, `SaveChangesAsync`, assessment recording, or `CommitAsync`. The database rolls back. Files stay moved or deleted. `EmployeeFileFlowTests` covers the success path only, and only through `SqlServerFixture`.

**R2. Document-link queries and file work run before the transaction starts.**  
`DiLifetimeSqlServerTests.TransactionStartFailure_DisposesTheContext_AndDoesNotPersist` forces `BeginTransactionAsync` to fail. Production has already executed `SyncEmployeeAsync` at that point. The test employee has no `PersonFiles`, so the test cannot observe promoted files. A create with staged files can leave files under `employees/{id}/` with no employee row and no `Document` row.

**R3. `HardDeleteAsync` deletes files before the database commit point.**  
Success-path tests can pass while a `SaveChanges` failure still destroys files and keeps rows.

**R4. Hard delete has no explicit transaction around its reads and staged writes.**  
The final `SaveChangesAsync` is atomic for the database. The preceding reads (employee graph, department pointers, documents, attempts) are separate auto-commit statements. Concurrent updates can interleave. Create/update at least open an explicit transaction for the flush and assessment; hard delete does not.

**R5. Update mutates the tracker, then runs document linking, then starts the transaction.**  
A sync failure leaves no database write, which is good, but file promotion/retirement may already have happened against the incoming file list.

**R6. Tests and implementer wording over-claim a shared transaction for document linking.**  
`docs/di-lifetime-tests-003/DI-LIFETIME-TEST-REPORT.md` says create shares one context with document and assessment services, and that create begins one transaction, saves the employee, records self-assessment, then commits. Same context is true. Same transaction is true for assessment commands and for deferred `Document` **writes** at `SaveChanges`. It is not true for the `SyncEmployeeAsync` call, its `Document` **queries**, or filesystem operations.

**R7. Default `DocumentLinkService` storage root can escape a test temp directory** if `HR_FILE_STORAGE` is unset. Any future collaborator test must pin storage.

These are correctness risks. They are not explained by a documented product rule that document files must be committed independently of the employee row.

---

## 5. How to test actual collaborator invocation without connecting to SQL Server

### 5.1 What “actual invocation” requires

A genuine `CreateAsync` collaborator test must:

1. Sign in as HR (`AccessGuard.RequirePeopleManagement`, `EmployeeService.cs` line 226).
2. Pass validation that queries `Db.Employees` (`ValidateAsync` lines 781–784).
3. Enter `SyncEmployeeAsync`, which queries `db.Documents` (`DocumentLinkService.cs` lines 29–31).
4. Optionally enter `RecordSelfAssessmentAsync`, which queries assessments and attempts.

A genuine `HardDeleteAsync` collaborator test must load the employee (lines 507–534) and then call `RemoveEmployeeAsync` (line 555), which queries `db.Documents`.

### 5.2 Why the current offline harness cannot do that

`HR.Tests/HR.Tests.csproj` references:

- `Microsoft.EntityFrameworkCore.SqlServer` 10.0.15
- `Microsoft.EntityFrameworkCore.SqlServer.HierarchyId` 10.0.15
- xunit, Visual Studio runner, `Xunit.SkippableFact`

There is no InMemory provider, no SQLite provider, no mocking library, and no `IDocumentLinkService`.

`Employee` maps `HierarchyId?` properties (`Employee.cs` lines 32–34). Offline DI tests construct `TrackingContext` with the SQL Server provider and `useHierarchyId: false` (`DiLifetimeSupport.cs` lines 80, 170–174) against `DummySql` (`Server=127.0.0.1,1`). The first `Employees` query throws an `InvalidOperationException` containing `HierarchyId`. Prior audit recorded that failure mode. This review did not re-execute tests.

Consequences:

- Valid `CreateAsync` dies in `ValidateAsync`, before line 237.
- `HardDeleteAsync` dies on the employee load, before line 555.
- Direct `DocumentLinkService.RemoveEmployeeAsync(trackingContext, id)` also dies on `HierarchyId` (`DiLifetimeCrossServiceTests.DocumentLinkService_UsesTheCallerContext_AndDoesNotOpenItsOwn`).
- `RecordingInterceptor` can record `CommandHadTransaction` only after a provider actually executes commands.

`PersonnelDbContext` is a concrete EF context. Query methods are not virtual. `EmployeeService` methods are not virtual. `DocumentLinkService` is a sealed concrete class constructed with `new` inside `EmployeeService`. Existing interfaces (`IEmployeeService`, `IDepartmentService`) do not expose a document-link seam.

Fabricating SQL Server readers for the full `PersonnelDbContext` model, including `HierarchyId`, is not supported by current test packages and would not be a reliable offline substitute.

### 5.3 What *can* be tested offline with existing infrastructure

| Capability | How, without SQL Server | Proves collaborator invocation from `EmployeeService`? |
| --- | --- | --- |
| Source order of `SyncEmployeeAsync` vs `BeginTransactionAsync` | Read `EmployeeService.cs` as text | No. Static only |
| `FileStorageService.Promote` / `TryDelete` / `Stage` | Existing `FileStorageTests` plus temp directories | No. Storage only |
| Factory create/dispose on closed endpoint | Existing `TrackingFactory` | No. Fails before collaborators |
| Borrowed `AssessmentService` does not dispose caller context | Existing `DiLifetimeContextOwnershipTests` | No. Does not run `RecordSelfAssessmentAsync` from employee write |
| Direct `DocumentLinkService` call uses caller context | Existing closed-endpoint test | Partial. Invocation of `DocumentLinkService` in isolation, not from `EmployeeService` |
| Default storage root / `HR_FILE_STORAGE` | Set env var, inspect `FileStorageService.Load` | No |

**Conclusion:** with packages and seams already in `HR.Tests`, actual `EmployeeService` → `DocumentLinkService` / `AssessmentService` invocation cannot be executed offline. Isolated SQL Server is required. Adding InMemory or SQLite would be new infrastructure; the implementer report already notes that those providers cannot build the `HierarchyId` model. This review does not recommend treating a new provider as available.

### 5.4 Isolated SQL Server path that already exists

Use only `DiLifetimeSql` / `DiLifetimeSqlFixture`:

- Opt-in `HR_DI_LIFETIME_SQL_OPT_IN=CREATE_DISPOSABLE_HR_DI_LIFETIME_DATABASE`
- `HR_DI_LIFETIME_SQL` and `HR_DI_LIFETIME_SQL_SERVER_IDENTITY`
- Unique `HR_DI_LIFETIME_` database
- Refuse the instance if `Personnel` exists
- `DiLifetimeSql.CreateFactory(RecordingInterceptor)`
- `DiLifetimeSql.UseTempStorage()` / `ClearTempStorage`
- `TrackingContext.SaveChangesError` to fail a chosen `SaveChanges` call
- `RecordingInterceptor.TransactionStartError` / `CommitError`
- `RecordingInterceptor.CommandTexts` + `CommandHadTransaction`

Do **not** use `HR.Tests/SqlServerFixture.cs`, `HR_TEST_SQL`, or any connection whose catalog is `Personnel`.

`RecordingInterceptor` already records whether `CurrentTransaction` was non-null when each command executed (`DiLifetimeSupport.cs` lines 356–364). That is the right seam for “document commands with and without an active transaction.”

---

## 6. Option A — Preserve current transaction boundaries and explicitly document/test the behavior

Keep:

- `SyncEmployeeAsync` before `BeginTransactionAsync` on create and update
- Assessment recording inside the transaction
- `HardDeleteAsync` with no explicit transaction
- Immediate filesystem `Promote` / `TryDelete`

Then document the real contract and add tests that record it.

### 6.1 Consistency

**Database, success path.** Create/update still persist employee rows, deferred `Document` writes, and assessment attempts in one commit, because document writes flush at the in-transaction `SaveChangesAsync`. Readers after commit see a consistent employee + document + assessment set.

**Database, failure after transaction start.** Rollback still undoes employee, document-row, and assessment writes from that transaction.

**Database, failure before transaction start.** Create has not inserted the employee. Document queries ran. Tracked document inserts are discarded with the context. That part stays consistent.

**Filesystem vs database.** Not consistent. Promoted files can exist without rows. Retired or hard-deleted files can disappear while rows remain or while the employee write never commits.

**Documented contract under Option A** would have to say: employee database writes and assessment writes share a transaction; document-link **queries and files** run before that transaction; document-link **row writes** join the later `SaveChanges`; hard delete removes files before the database save.

### 6.2 Rollback semantics

- Assessment failure after employee insert: transaction dispose rolls back employee, document rows, and assessment rows. Matches current `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext` intent.
- Commit failure: same database rollback.
- Transaction-start failure: no employee row. Document-link work has already happened.
- `SyncEmployeeAsync` failure: no transaction, no employee insert. Partial file promotion possible.
- Hard-delete `SaveChanges` failure: implicit transaction rolls back database deletes. Files already deleted. No rollback of files.

Option A preserves these semantics. Tests can lock them in. They remain surprising for anyone who reads “create is transactional.”

### 6.3 Filesystem side effects

Unchanged:

- `Promote` during sync (`DocumentLinkService.cs` line 130, `FileStorageService.cs` lines 88–118)
- Duplicate staged file `TryDelete` (lines 124–125)
- `RetireMissing` `TryDelete` (line 163)
- Hard-delete `TryDelete` (line 177)

No compensating restore exists in `EmployeeService` catch blocks. Catch blocks only rewrite `DbUpdateException`.

### 6.4 Failure recovery

Recovery is manual or opportunistic:

- Orphan files under `employees/{id}/` after a failed create
- Missing files with surviving `Document` / `PersonFile` rows after failed update retirement or failed hard delete
- `FileStorageService.DeleteUnreferenced` can remove orphans if a later maintenance pass is run; production write paths do not call it on failure

Option A must document these recovery cases. It does not add automatic repair.

### 6.5 Regression risk

Lowest production-code risk: no write-path change. Callers (`AddEmployeePage.xaml.cs` lines 274 and 283, `EmployeeRowControl.xaml.cs` line 200) keep current timing.

Highest **semantic** risk: documenting a split contract can freeze a historical accident. Future DI or file work may continue to preserve the split, as `TRANSACTION-PRESERVATION.md` already did.

Test risk: Option A tests must assert `CommandHadTransaction == false` for the pre-transaction `Document` **select**, and `true` for in-transaction `Document` **writes**. A weaker “Document command occurred” assertion would hide the split.

Option A is viable only as a temporary freeze with honest documentation. It leaves R1–R5 open.

---

## 7. Option B — Move document-link operations into the employee transaction

Target shape, if implemented later (this review does not implement it):

**Create**

1. Validate
2. `BeginTransactionAsync`
3. `SyncEmployeeAsync` (or `Add` then sync; either is FK-safe at `SaveChanges` because EF orders inserts and `Document.EmployeeId` is optional at the CLR level with a required FK to `Employee` when set)
4. Add employee if not already added
5. `SaveChangesAsync`
6. Assessment
7. Commit

**Update**

1. Load, validate, mutate tracker
2. `BeginTransactionAsync`
3. `SyncEmployeeAsync`
4. `SaveChangesAsync`
5. Assessment
6. Commit

**Hard delete**

1. `BeginTransactionAsync` after access check
2. Load and stage all row changes, including `RemoveEmployeeAsync`
3. `SaveChangesAsync`
4. Commit

Preferred create order: begin transaction, add employee, sync, save. That matches the department comment more closely and keeps the new employee in the tracker before document rows are staged. Sync-before-add also works today because `SaveChanges` sees both the added employee and the added documents.

### 7.1 Technical correctness and safety

`DocumentLinkService` does not begin a transaction and does not open a context. Running it while `Db.Database.CurrentTransaction` is non-null is safe for SQL Server: its queries and the later `SaveChanges` enlist in the ambient transaction.

`SaveAttemptAsync` already uses that enlistment rule. Option B extends the same rule to document-link SQL.

FK safety: `Document` → `Employee` is `OnDelete(NoAction)` (`PersonnelDbContext.cs` line 615). Create currently stages documents before `Employees.Add`. `SaveChanges` still succeeds today because the employee is added before the flush. Moving sync after `BeginTransactionAsync` does not change that flush order unless the implementation also reorders `Add`.

`EnsureSelfAssessmentAsync` may `SaveChanges` during assessment recording. That already happens inside the employee transaction. Option B does not need to change assessment participation.

Hard-delete explicit transaction is technically safe. The method already uses one context. An explicit transaction would cover the reads and the final save, and would make `RemoveEmployeeAsync` document queries run under that transaction.

### 7.2 Consistency

**Database.** Document-link `SELECT`s, type lookups, employee writes, document-row writes, and assessment writes share one transaction on create/update. Hard-delete reads and writes share one transaction. Concurrent observers no longer see document-link queries outside the employee write transaction.

**Deferred writes.** Document row inserts still flush at `SaveChangesAsync`. After Option B they also **start** inside the transaction, including the queries that decide what to insert or retire.

**Filesystem vs database.** Still not fully consistent. `Promote` / `TryDelete` still run immediately when sync/remove is called, now inside the SQL transaction but still outside SQL commit. A later rollback still cannot un-move or un-delete files.

Option B closes the database half of the split. It does not close the filesystem half.

### 7.3 Rollback semantics

- Transaction-start failure: sync has not run. No file promotion. This is a real improvement over current `TransactionStartFailure_*`.
- Sync failure after transaction start: dispose rolls back any work in that transaction. On create, the employee insert has not been flushed yet if sync still runs before `SaveChanges`. File promotion may already have happened.
- Assessment or commit failure: database rollback includes document-row writes, as today. File promotion still not rolled back.
- Hard-delete `SaveChanges` failure: explicit transaction rolls back database deletes, as the implicit `SaveChanges` transaction already does. Files still not restored.

Option B makes rollback cover every **SQL** document-link command. Rollback still does not cover files.

### 7.4 Filesystem side effects

Same physical operations as Option A. Timing changes:

- Create/update file promotion happens after `BeginTransactionAsync` succeeds.
- Hard-delete file deletion still happens before `SaveChanges` unless a later design defers `TryDelete` until after commit.

A complete filesystem solution would stage file moves, commit SQL, then promote/delete files, or write a compensation log. That is outside both Option A and Option B as specified. Option B should document the residual filesystem window rather than claim full atomicity.

### 7.5 Failure recovery

Database recovery improves: fewer cases where document queries and employee writes disagree about transaction membership; transaction-start failure no longer promotes files.

Filesystem recovery remains: orphan promoted files after a later rollback; missing files after hard-delete rollback. Operators still need a documented repair path (`DeleteUnreferenced`, restore from backup, or a future compensation design).

### 7.6 Regression risk

Moderate, localized to `EmployeeService.CreateAsync`, `UpdateAsync`, and `HardDeleteAsync`.

Risks to watch if Option B is implemented later:

- Create currently syncs **before** `Employees.Add`. Reordering add vs sync must keep `PersonFile` path rewrites on the same instances that get inserted.
- Update sync uses the incoming `employee` graph after `ReplaceChildren`. Moving the call after `BeginTransactionAsync` is safe if it still runs after tracker mutation and before `SaveChangesAsync`.
- Hard delete currently queries documents before loading attempts. An explicit transaction should wrap both.
- `SaveAttemptAsync` must continue to see `CurrentTransaction != null`.
- Tests that assumed document `SELECT`s run with `CommandHadTransaction == false` would need updating. Current skipped SQL tests do not assert that bit for `Document`.
- Department write paths stay unchanged unless a later task includes them. Employee Option B does not automatically fix department logo linking.

Regression risk is acceptable because the change is a call-order / transaction-scope change on one service, with existing interceptor tests able to prove the new membership.

---

## 8. Recommendation

**Recommend Option B.**

Evidence:

1. Production create/update already treat assessment recording as part of the employee transaction (`EmployeeService.cs` lines 241–246 and 388–392; `AssessmentService.cs` lines 286–287). Document-link SQL is the collaborator left outside that boundary at the **call** site, even though document **writes** hitchhike on the later in-transaction `SaveChanges`.
2. The split is historical (`e9e9f25`, 2026-11-17) and was frozen by DI preservation (`b1f83b36`, `TRANSACTION-PRESERVATION.md`), not justified by a need to learn the employee key. Employee IDs are assigned at `CreateAsync` lines 230–231 before sync.
3. `DocumentLinkService` is transaction-agnostic and context-borrowing. Moving the call inside `BeginTransactionAsync` is technically safe.
4. Transaction-start failure currently happens **after** sync (`CreateAsync` lines 237 then 241). Option B closes that window for both SQL and files.
5. `HardDeleteAsync` has no explicit transaction (lines 503–591) and deletes files before `SaveChangesAsync` (line 555 then 589). An explicit transaction is the minimum database atomicity fix; file deletion after commit is a follow-on.
6. Option A can be tested, but the tests would lock in a contract that `DocumentLinkService`’s own comment and department create do not follow, and that leaves orphan/missing files on ordinary failure paths.

Option B is the database-boundary fix. After Option B, filesystem side effects remain a separate residual risk under both options until file operations are deferred until after commit or compensated. That residual risk should be documented, not used as a reason to keep document-link SQL outside the employee transaction.

This review does not implement Option B.

---

## 9. Test design

Proposed tests are **not** added in this docs-only task. Names are exact proposals.

Classification:

- **Offline:** executable with current `HR.Tests` packages and closed-endpoint / filesystem / source inspection. No SQL Server.
- **Isolated SQL Server:** requires `DiLifetimeSql` opt-in, disposable `HR_DI_LIFETIME_*` database, HierarchyId-capable SQL Server. Never `Personnel`. Never `SqlServerFixture`.

Existing helpers to reuse: `DiLifetimeSupport.SignInHr`, `ValidEmployee`, `NextNationalCode`, `TrackingFactory`, `TrackingContext.SaveChangesError`, `RecordingInterceptor`, `DiLifetimeSql.RequireConnectionAsync`, `CreateFactory`, `Open`, `UseTempStorage`, `ClearTempStorage`, `EnsureSelfAssessmentCatalogAsync`.

Pin `HR_FILE_STORAGE` through `UseTempStorage()` in every test that can reach `DocumentLinkService`.

### 9.1 `CreateAsync` collaborator invocation

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Class:** `DiLifetimeSqlServerTests`  
**Method:** `CreateAsync_InvokesDocumentLinkAndAssessment_OnTheOperationContext`  
**Classification:** Isolated SQL Server

Setup:

- `RequireConnectionAsync`, `EnsureSelfAssessmentCatalogAsync`, `UseTempStorage`
- Stage one real file with `FileStorageService.Stage`
- `ValidEmployee` plus `PersonFiles` plus `SelfAssessment`
- `RecordingInterceptor` on `CreateFactory`

Act: `new EmployeeService(factory).CreateAsync(employee)`

Assertions:

- One factory context; all `CommandContexts` are that instance
- `CommandTexts` contains a `Document` command and an `AssessmentAttempt` command
- `SaveChanges` ran; employee row exists
- `Document` row exists for the employee; promoted file exists under the temp root
- Self-assessment attempt exists
- Context disposed once

This is the executed replacement for the current name-overclaiming offline test `Create_CreatesOneOperationContext_BeforeDocumentAndAssessmentServicesCanRun`.

**Offline companion (does not prove invocation):**  
**File:** `HR.Tests/EmployeeWriteOrderSourceTests.cs`  
**Method:** `CreateAsync_Source_CallsSyncEmployeeAsync_BeforeBeginTransaction`  
**Classification:** Offline  
Assert current source order at lines 237 and 241 until production changes. After Option B, invert the assertion. Static tests do not replace the SQL invocation test.

### 9.2 `UpdateAsync` collaborator invocation

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `UpdateAsync_InvokesDocumentLinkAndAssessment_OnTheOperationContext`  
**Classification:** Isolated SQL Server

Setup: create an employee with one file and self-assessment on a setup factory; reload; change a scalar; replace or add a person file; change one slider score.

Act: `UpdateAsync` on a recorder factory.

Assertions:

- One operation context
- `Document` and `AssessmentAttempt` commands on that context
- Updated scalar persisted
- New file promoted; retired file’s document `IsDeleted` as production currently does
- New self-assessment attempt if scores changed
- Context disposed

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `UpdateAsync_AssessmentFailure_RollsBackEmployeeAndDocumentRows`  
**Classification:** Isolated SQL Server

Setup: `TrackingContext.SaveChangesError = call => call >= 2 ? failure : null` after a successful create, matching the create rollback test’s second-save pattern. Include a file change so document tracker state exists.

Assertions: employee scalars unchanged; document live set unchanged; context disposed.

No offline test can execute `UpdateAsync` past `ValidateAsync` / the employee load.

### 9.3 `HardDeleteAsync` failure behavior

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `HardDeleteAsync_SaveChangesFailure_KeepsDatabaseRows_AndRecordsFileSideEffects`  
**Classification:** Isolated SQL Server

Setup: create employee with a staged person file; confirm `Document` row and promoted file exist. Factory returns `TrackingContext` with `SaveChangesError = _ => new DbUpdateException("forced hard-delete save failure")`.

Act: `HardDeleteAsync`

Assertions:

- Exception thrown
- Employee row still present
- `Document` row still present
- Context disposed
- Record whether the promoted file still exists. **Current production expectation:** file already deleted by `RemoveRows`. That assertion documents R3. After a later “delete files only after commit” change, invert the file assertion.

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `HardDeleteAsync_Success_RemovesDocumentRowsAndFiles_OnTheOperationContext`  
**Classification:** Isolated SQL Server

Assertions: employee gone; documents gone; files gone; all commands on the one operation context; `TransactionStarts` currently **0** (no explicit transaction). After Option B hard-delete wrapping, expect one start and one commit.

**Offline:** `HardDelete_CreatesOneOperationContext_BeforeDocumentLinkServiceCanRun` remains a dispose-on-load-failure test only. Rename or stop treating it as collaborator coverage.

### 9.4 Document commands with and without an active transaction

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `CreateAsync_DocumentSelect_RunsWithoutTransaction_DocumentWrite_RunsInsideTransaction`  
**Classification:** Isolated SQL Server  
**Purpose:** record **current** Option A behavior.

Setup: create with a real staged file; `RecordingInterceptor`.

Assertions:

- First `Document` command is a select; corresponding `CommandHadTransaction` is **false**
- `BeginTransaction` start count is 1
- Later `Document` insert/update, if present, has `CommandHadTransaction` **true**
- `AssessmentAttempt` commands have `CommandHadTransaction` **true**

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `CreateAsync_WhenTransactionStartFails_DocumentLinkHasAlreadyRun`  
**Classification:** Isolated SQL Server

Setup: staged file; `TransactionStartError` set.

Assertions:

- Create throws
- Employee row absent
- `Document` row absent
- Record filesystem: **current** production may already have promoted the file under `employees/{id}/`
- This is the file-aware extension of existing `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist`

**After Option B, replace the two tests above with:**  
**Method:** `CreateAsync_DocumentSelectAndWrite_RunInsideTheEmployeeTransaction`  
Assert every `Document` command during create has `CommandHadTransaction == true`, and transaction-start failure leaves staged files unpromoted.

**Direct collaborator, no employee transaction:**  
**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `DocumentLinkService_SyncEmployeeAsync_WithoutAmbientTransaction_IssuesDocumentSelect`  
**Classification:** Isolated SQL Server

Setup: insert employee through `EmployeeService`; open a fresh context; call `SyncEmployeeAsync` directly with temp storage.

Assertions: `CurrentTransaction` is null; document select runs; caller context is not disposed by `DocumentLinkService`.

**Offline filesystem only:**  
**File:** `HR.Tests/FileStorageTests.cs`  
**Method:** `Promote_MovesStagedFile_WithoutAnyDatabase`  
**Classification:** Offline  
Already partly covered by `Promote_MovesTheFileUnderTheOwner_AndCleanupRemovesOrphans`. Keep filesystem proofs separate from SQL membership proofs.

### 9.5 Assessment failure and rollback

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `CreateAsync_AssessmentFailure_RollsBackEmployeeInsert_AndDocumentRows`  
**Classification:** Isolated SQL Server

Extend existing `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext` with a staged person file.

Assertions:

- Forced later `SaveChanges` failure
- Employee row absent
- Self-assessment row absent
- Assessment attempt absent
- `Document` row absent
- Record whether the promoted file remains (current residual filesystem risk)
- `TransactionRollbacks` >= 1 or employee absent after uncommitted dispose
- Context disposed

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `UpdateAsync_AssessmentFailure_RollsBackEmployeeUpdate`  
**Classification:** Isolated SQL Server

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `RecordSelfAssessmentAsync_BorrowedContext_JoinsAmbientTransaction_AndDoesNotCommitIndependently`  
**Classification:** Isolated SQL Server

Setup: open context, begin transaction, insert employee, call `new AssessmentService(db).RecordSelfAssessmentAsync`, **do not commit**, dispose transaction.

Assertions: attempt not visible on a second connection; borrowed `AssessmentService.Dispose` does not dispose the caller context.

**Offline:** `AssessmentService_UsesTheCallerContext_AndDoesNotOpenItsOwn` only proves `HistoryAsync` uses the supplied context and fails on `HierarchyId`. Keep it as an ownership test, not a rollback test.

### 9.6 Context ownership and disposal

**File:** `HR.Tests/DiLifetimeContextOwnershipTests.cs`  
**Method:** `CreateAsync_FailureAfterEnter_DisposesTheOperationContext`  
**Classification:** Offline  
Already partly covered by `Exceptions_DoNotLeakTheOperationContext`. Keep unauthorized / null / missing-name cases. They do not reach collaborators.

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `CreateAsync_Success_DisposesTheSingleOperationContext_AfterCommit`  
**Classification:** Isolated SQL Server  
Existing `SuccessfulIndependentReads_*` covers reads. Add the write success dispose assertion, or fold it into `CreateAsync_InvokesDocumentLinkAndAssessment_OnTheOperationContext`.

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `CreateAsync_AssessmentFailure_DisposesContext_AndDoesNotDisposeTheFactory`  
**Classification:** Isolated SQL Server

**File:** `HR.Tests/DiLifetimeContextOwnershipTests.cs`  
**Method:** `BorrowedEmployeeService_CreateFailure_DoesNotDisposeTheCallerContext`  
**Classification:** Offline for pre-query failures; Isolated SQL Server if the failure must occur after a successful query.

**File:** `HR.Tests/DiLifetimeCrossServiceTests.cs`  
**Method:** `BorrowedAssessmentService_Dispose_DoesNotDisposeEmployeeOperationContext`  
**Classification:** Offline  
Already covered by `AssessmentService_DoesNotDisposeABorrowedContext`.

**File:** `HR.Tests/DiLifetimeSqlServerTests.cs`  
**Method:** `HardDeleteAsync_Failure_DisposesTheOperationContext`  
**Classification:** Isolated SQL Server for post-load failure; Offline only for the current closed-endpoint load failure.

Factory rule for every factory-mode write test: `factory.Disposed == false`, `Created[0].DisposeCalls == 1`, `IsDisposed == true`.

### 9.7 Offline versus isolated SQL Server summary

| Proposed test | Offline | Isolated SQL Server |
| --- | --- | --- |
| Source-order create/update/hard-delete | Yes | No |
| `FileStorageService` promote/delete | Yes | No |
| Closed-endpoint dispose / unauthorized / validation | Yes | No |
| Borrowed assessment dispose | Yes | No |
| Direct `DocumentLinkService` on closed endpoint | Yes, failure only | Needed for success |
| `CreateAsync` collaborator invocation | No | **Required** |
| `UpdateAsync` collaborator invocation | No | **Required** |
| Hard-delete success and `SaveChanges` failure | No | **Required** |
| Document commands with/without transaction | No | **Required** |
| Assessment failure rollback, with files | No | **Required** |
| Write-path context dispose after success or rollback | No | **Required** |

Existing skipped tests that must be executed on isolated SQL Server before DI approval, and then tightened:

- `Create_SharesOneContextAndOneTransaction_WithDocumentLinkAndAssessmentServices` — add `Document` `CommandHadTransaction` split
- `HardDelete_PassesTheOperationContextToDocumentLinkService` — add file and failure cases
- `AssessmentFailure_RollsBackTheEmployeeInsert_AndDisposesTheContext` — add document-row and file assertions
- `TransactionStartFailure_DisposesTheContext_AndDoesNotPersist` — add file assertions

Do not use `EmployeeFileFlowTests`, `EmployeeDeleteTests`, or `PhotoSelfAssessmentUpdateTests` as the DI transaction proof. They depend on `SqlServerFixture` and `Personnel`.

---

## 10. Which tests existing infrastructure can implement safely

Safe with **existing** infrastructure, no new packages:

1. Offline source-order tests.
2. Offline `FileStorageTests` extensions on a temp root.
3. Offline closed-endpoint ownership/dispose tests already in the DI suite.
4. Isolated SQL Server tests using `DiLifetimeSqlFixture` only, after that fixture’s live safety path has been independently accepted. The prior audit recorded that live fixture initialize/dispose was unexecuted.
5. `RecordingInterceptor` membership assertions.
6. `TrackingContext.SaveChangesError` failure injection.
7. Temp `HR_FILE_STORAGE` via `UseTempStorage`.

Not available without new infrastructure or production seams:

- Offline execution of `ValidateAsync` success
- Offline `SyncEmployeeAsync` against `PersonnelDbContext`
- Mock `IDocumentLinkService` (interface does not exist)
- InMemory/SQLite `PersonnelDbContext` (packages absent; HierarchyId model)

Unsafe even if SQL Server is present:

- Any test that sets `HR_TEST_SQL` or constructs `SqlServerFixture`
- Any connection string targeting `Personnel`

---

## 11. Unresolved questions

1. Should hard-delete file deletion move to **after** successful `SaveChanges` / commit, even if Option B adds an explicit transaction? Option B as specified does not restore files on rollback.
2. Should create/update `Promote` also move to after commit, with `PersonFile.FileAddress` rewritten only after the database commit? That would be a third design beyond Options A and B.
3. Should `DepartmentService` logo sync and delete receive the same transaction treatment? Department create currently saves first, then syncs, then saves again, with no explicit transaction.
4. Is `EnsureSelfAssessmentAsync` allowed to seed or repair the catalog inside an employee write transaction? Current code does that. Rollback would undo a first-time catalog seed if assessment recording fails.
5. What isolation level should employee writes use? `BeginTransactionAsync` uses the provider default. This review did not measure lock duration if document-link queries move inside the transaction.
6. Live `DiLifetimeSqlFixture` initialize/dispose remains unverified by this review, because SQL execution was forbidden. Isolated SQL tests in section 9 depend on that fixture being safe.
7. `SqlServerFixture` can still drop `Personnel`. Suite-level execution policy is unresolved and is outside this docs-only change.
8. After a failed create that promoted files, should production call `DeleteUnreferenced`, or is orphan cleanup an operator task?
9. `EmployeeService.Dispose` in factory mode uses `Db` (`_operation.Value ?? _owned!`) after operations have cleared `_operation`. That is a lifetime smell adjacent to ownership tests; it was not re-proven here.
10. UI `AddEmployeePage` checks national code / personnel code on one `EmployeeService` factory instance, then saves on another (`AddEmployeePage.xaml.cs` lines 257–283). Those are separate operations and separate transactions. Not a collaborator-boundary bug, but a lost-update window.

---

## 12. Scope confirmation

- Reviewed source inspected: `b601c840901cad4c00b9f70b95b6a2e0de787db8`
- Official baseline parent of this report: `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
- Application source: not modified
- Test files: not modified
- SQL, LocalDB, migrations, schema scripts: not executed
- `Personnel`: not connected
- Candidate branch: not merged, not cherry-picked
- No pull request opened
- This report is the only file added on the docs-only branch based at `e36eeb959af3db81482450ddf21d8c0f1d9a9c55`
