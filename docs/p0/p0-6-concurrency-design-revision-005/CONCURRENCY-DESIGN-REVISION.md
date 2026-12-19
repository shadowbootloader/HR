# P0-6 concurrency design revision 005

| Field | Value |
| --- | --- |
| Task | `TASK-MASTER-P0-6-CONCURRENCY-DESIGN-REVISION-005` |
| Repository | `https://github.com/shadowbootloader/HR` |
| Branch | `docs/p0-6-concurrency-design-revision-005` |
| Implementation baseline (exact parent) | `92915033ad5bf699eaaa616f8bfa21f594017a5e` |
| Previous design commit | `803636dc76a6cc5b3f8e07f5298dd7752ad6a908` |
| Previous independent review commit | `f37f832c5390ed148bc7f806a1bb5f12e6dd0a34` |
| Scope | Docs-only revised architecture. No source, test, schema, or migration changes. |
| SQL Server / LocalDB / Production DB | **NOT RUN**. Not connected. |
| Pull request / merge | Not opened. Not merged. |

Every baseline citation is from `92915033ad5bf699eaaa616f8bfa21f594017a5e`. Every previous-design citation is from `docs/p0/p0-6-concurrency-design-004/CONCURRENCY-DESIGN.md` at `803636dc76a6cc5b3f8e07f5298dd7752ad6a908`. Every finding ID is from Morgan’s review `docs/morgan-p0-6-design-review-001/CONCURRENCY-DESIGN-REVIEW.md` at `f37f832c5390ed148bc7f806a1bb5f12e6dd0a34`.

The Last Active Admin invariant is unchanged: an active Admin is an `AppUser` with `IsActive == true` and a `UserRole` whose `Role.Name` is `Admin` (`HR.Core/Services/Auth/AuthService.cs` 326–332; `HR.Core/Services/Auth/AppRoles.cs` 5). Supported operations that can leave zero active Admins remain `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, and `DeleteUserAsync`. This revision adds coordination. It does not relax recount, lock, or rejection rules, and it does not change messages at `AuthService.cs` 13–16.

---

## 0. Revised architectural decision

**Adopt one hierarchical, transaction-owned SQL Server `sp_getapplock` catalog for every supported `AppUser` writer, including `LoginAsync` and `EmployeeService.HardDeleteAsync`.** Keep `HR.Auth.LastActiveAdmin` Exclusive and keep `SERIALIZABLE` on admin-reducing mutations. Login takes `HR.Auth.AppUser.{AppUserId:N}` Exclusive and does **not** take `HR.Auth.LastActiveAdmin`.

The executable protocol that this document freezes is:

1. **Login identity.** Discover `AppUserId` with an `AsNoTracking` scalar projection. That lookup must not attach an `AppUser`, `UserRole`, or `Role` instance. After `HR.Auth.AppUser.{AppUserId:N}` is held, run `LoadFreshUserWithRolesAsync` (§6.3): `ReloadAsync` a tracked `AppUser` or load a fresh graph, and reload `UserRole` rows after detaching any tracked role links. Evaluate password, `IsActive`, lockout, and roles only from that post-lock graph.
2. **Hard delete.** `HardDeleteAsync` joins the catalog. It takes `HR.Employee.{EmployeeId:N}` Exclusive, discovers every linked `AppUserId`, acquires those `HR.Auth.AppUser.{id:N}` locks in ascending `Guid` order, re-verifies the set, and only then performs employee DML. `FK_AppUser_Employee` `ON DELETE SET NULL` therefore runs only after every affected user lock is held.
3. **RoleCatalog.** Completeness is observed with an unlocked `AsNoTracking` read. The transaction then takes **exactly one** of Shared or Exclusive. Shared-to-Exclusive conversion is forbidden.
4. **Applock results.** The T-SQL batch returns the integer `sp_getapplock` code as a scalar. It does not `THROW 50001` for negative codes. C# classifies `0`, `1`, `-1`, `-2`, `-3`, and `-999` separately.
5. **Borrowed `DbContext`.** Same-entity conflict detection runs on the live tracker **before** park. After a successful mutation, rebase restore writes post-mutation originals and re-applies only non-conflicting caller properties, so a later caller `SaveChangesAsync` cannot overwrite the admin mutation.
6. **One global order** covers Auth and Employee paths. Every applock uses `@LockOwner = N'Transaction'`.

No schema change is required. `sp_getapplock`, `UQ_AppUser_Username`, `UQ_Role_Name`, and the existing FKs are sufficient.

---

## 1. Baseline facts this revision must respect

### 1.1 Writer and schema facts

| Fact | Citation |
| --- | --- |
| `LoginAsync` loads a tracked user by username, including roles, with no applock and no explicit transaction | `AuthService.cs` 191–233, 196–198 |
| `EnsureRolesCoreAsync` inserts missing roles with `nextId = max(RoleId)+1` | `AuthService.cs` 235–247 |
| Last-admin helper parks every pending entry, begins `SERIALIZABLE` unless joined, then takes `HR.Auth.LastActiveAdmin` | `AuthService.cs` 338–368, 399–416 |
| Baseline applock batch uses `IF @lockResult < 0 THROW 50001` | `AuthService.cs` 406–415 |
| Mapping collapses SQL 50001 into `LastActiveAdminLockFailedMessage` | `AuthService.cs` 433–475; `HR.Tests/LastAdminLockMappingTests.cs` 26–41 |
| Public auth methods accept no `CancellationToken` | `AuthService.cs` 48–191 |
| Borrowed helpers park before the action body | `AuthService.cs` 341–343, 383–385, 523–533 |
| `CreateInitialAdminAsync` checks emptiness, then `CreateUserCoreAsync`, with no serializing transaction | `AuthService.cs` 53–61, 249–281 |
| `CreateUserCoreAsync` can set `EmployeeId` after `Employees.AnyAsync` | `AuthService.cs` 260, 269 |
| Production login uses a factory `AuthService` | `HR/Pages/LoginWindow.xaml.cs` 13–16, 60, 66 |
| Production user administration uses a factory `AuthService` per click | `HR/Pages/UsersPage.xaml.cs` 109, 132, 154, 175, 196 |
| `UsersPage` does not edit `Username` after create | `UsersPage.xaml.cs` 65 |
| `HardDeleteAsync` begins a default transaction, loads the employee graph without `AppUser`, deletes the employee | `HR.Core/Services/Data/EmployeeService.cs` 502–596, 507, 593–595 |
| Factory `OperationScope` creates one context per employee operation | `EmployeeService.cs` 913–921 |
| EF `AppUser.EmployeeId` delete behavior is `SetNull` | `HR.Core/Data/PersonnelDbContext.cs` 729 |
| Database FK `FK_AppUser_Employee` is `ON DELETE SET NULL` | `HR/DB/DbScript.sql` 2808–2810 |
| `AppUser.EmployeeId` is nullable and non-unique | `HR.Core/Data/Entities/AuthEntities.cs` 14; `DbScript.sql` 178; no unique `EmployeeId` index |
| Unique username / unique role name | `PersonnelDbContext.cs` 728, 717; `DbScript.sql` 2299–2303, 2644–2648 |
| `UserRole` cascade delete | `PersonnelDbContext.cs` 736; `DbScript.sql` 3356–3358 |
| Snapshot isolation and RCSI off | `DbScript.sql` 55, 59 |
| No `EnableRetryOnFailure` | `PersonnelDbContext.cs` 17–25; `HR/Composition/AppComposition.cs` 28–31 |
| EF Core 10 SQL Server provider | `HR.Core/HR.Core.csproj` 16 |
| `LoginPolicy` outcomes | `HR.Core/Services/Auth/LoginPolicy.cs` 18–45 |

There is no production API that renames `Username`. Concurrent delete of user A plus insert of user B with A’s former username is still possible through `DeleteUserAsync` and `CreateUserAsync`. Login must treat that as username reassignment.

### 1.2 Why the previous design is not implementable as written

Morgan’s review rejected `803636d` with blockers B-01 and B-02 and Important findings I-01 through I-11. The previous text claimed a post-lock “re-read” while baseline EF Core identity resolution would return the pre-lock tracked instance. It claimed a per-user exclusive lock for every existing-row `AppUser` writer while `HardDeleteAsync` updates `AppUser.EmployeeId` through the FK and takes no auth applock. Sequences, diagrams, RoleCatalog modes, `THROW 50001`, park-before-conflict, and borrowed join rules contradicted each other. This revision replaces those contracts. It does not patch them in place.

---

## 2. Application-lock catalog

### 2.1 Frozen resource-name format

Every `sp_getapplock` `@Resource` is one of the constant ASCII names below, or a constant prefix plus a `Guid` formatted with `ToString("N")` (32 lowercase hex digits, invariant culture). Usernames never enter a resource string. `D`, `B`, and `P` Guid formats are forbidden. `@DbPrincipal` is omitted and therefore defaults to `public`. Resource-name comparison uses the database collation (`DbScript.sql` 10 `CATALOG_COLLATION = DATABASE_DEFAULT`). Constant ASCII names plus one Guid format avoid a practical collision.

### 2.2 Catalog

All locks in this catalog use `@LockOwner = N'Transaction'`. Session ownership is forbidden because pooled connections (`MultipleActiveResultSets=True`) can return a session lock to the pool. A transaction-owned lock is legal only while a transaction is open. Every coordinated writer therefore begins an explicit transaction when the caller has none.

| Order | Resource | Allowed modes | Timeout | Who takes it |
| --- | --- | --- | --- | --- |
| 1 | `HR.Auth.InitialAdmin` | Exclusive only | 15000 ms | `CreateInitialAdminAsync` only |
| 2 | `HR.Auth.RoleCatalog` | Shared **or** Exclusive, never both in one transaction | 5000 ms for `LoginAsync` and `EnsureRolesAsync`; 15000 ms for create, initial admin, and admin-reducing mutations | Writers listed in §3 |
| 3 | `HR.Auth.LastActiveAdmin` | Exclusive only | 15000 ms | `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, `DeleteUserAsync` |
| 4 | `HR.Auth.AppUserCreate` | Exclusive only | 15000 ms | `CreateUserAsync`, `CreateInitialAdminAsync` |
| 5 | `HR.Employee.{EmployeeId:N}` | Exclusive only | 15000 ms | `HardDeleteAsync`; `CreateUserAsync` when `employeeId` has a value |
| 6 | `HR.Auth.AppUser.{AppUserId:N}` | Exclusive only | 5000 ms for `LoginAsync`; 15000 ms for every other holder | Every existing-row `AppUser` writer listed in §4. When one transaction needs several ids, acquire them in ascending `Guid` order (`Guid.CompareTo`) |
| 7 | Engine row / key / range / table locks from DML | SQL Server defaults for the transaction isolation | n/a | After every required applock of that transaction |

Unused `sp_getapplock` modes (`Update`, `IntentShared`, `IntentExclusive`) are not used. Compatibility is the Shared/Exclusive matrix: Shared is compatible with Shared; Exclusive is compatible with nothing else on the same resource.

A Shared login lock on the user row would still allow two lockout writers to lost-update `FailedAttemptCount`. Login therefore takes Exclusive on `HR.Auth.AppUser.{AppUserId:N}`.

### 2.3 Ownership claim (participating writers only)

After `HR.Auth.AppUser.{AppUserId:N}` Exclusive is granted, **participating catalog writers** serialize on that user. Participating writers are exactly the supported APIs in §4.

Non-participants:

- Direct SQL `INSERT` / `UPDATE` / `DELETE` against `AppUser`, `UserRole`, `Role`, or `Employee`.
- Script seed in `HR/DB/DbScript.sql`.
- Any future code path that writes those tables without taking this catalog.

An applock is not a row lock. SQL Server row, key, range, and FK locks remain independent. Direct SQL can still block or deadlock a participating writer. That boundary is explicit in §16.

`HardDeleteAsync` is a participating writer under this revision. The previous design left it outside the catalog; that hole is closed here.

### 2.4 In-process gates

`AdminMutationGate` (`AuthService.cs` 24) remains an in-process optimization for admin-reducing mutations. It is not an applock and does not cross processes. SQLite offline tests skip `sp_getapplock` (`IsSqlServer()` false) and use process gates that mirror the catalog names. Those gates prove in-process ordering and tracker rules. They do not prove SQL Server applocks.

SQLite gate wait order is the same numeric order as §2.2. A SQLite test that needs several `AppUser` gates takes them in ascending `Guid` order.

---

## 3. RoleCatalog protocol (no conversion)

### 3.1 Completeness

The catalog is **complete** when an `AsNoTracking` read of `Role.Name` contains every name in `AppRoles.All` (`Admin`, `HR`, `Viewer`). The observation takes **no** `HR.Auth.RoleCatalog` lock.

### 3.2 Mode selection

Inside one transaction a writer that needs the role catalog executes exactly this protocol:

1. Unlocked `AsNoTracking` completeness read.
2. If complete, request `HR.Auth.RoleCatalog` **Shared**. Do not request Exclusive later in this transaction.
3. If incomplete, request `HR.Auth.RoleCatalog` **Exclusive**. Do not request Shared first. After the Exclusive grant, re-read the catalog with `AsNoTracking`. Insert any still-missing `AppRoles.All` names. Keep Exclusive until commit or rollback. Do not convert Exclusive to Shared.

**Conversion ban.** A transaction must never hold `HR.Auth.RoleCatalog` Shared and then request Exclusive on `HR.Auth.RoleCatalog`. SQL Server treats that as a conversion. Two converters deadlock. This design eliminates conversion by choosing one mode after an unlocked observation and never upgrading.

If step 1 observed complete and step 2 Shared is granted, a concurrent Exclusive seeder may have been in flight. Shared waits until that seeder commits. After Shared is granted, the catalog is re-read with `AsNoTracking`. If it is still incomplete, the transaction rolls back its owned work and fails closed with a retryable catalog error. It does **not** convert Shared to Exclusive.

If step 1 observed incomplete and step 3 Exclusive is granted, the seeder re-reads and inserts. `UQ_Role_Name` and `Role.RoleId` (`ValueGeneratedNever`, `PersonnelDbContext.cs` 715) remain last barriers. A unique or primary-key collision rolls back and fails closed as a retryable catalog error.

### 3.3 Who runs the protocol

| Writer | RoleCatalog |
| --- | --- |
| `LoginAsync` | Yes. May insert missing roles under Exclusive. |
| `EnsureRolesAsync` | Yes. May insert missing roles under Exclusive. If the unlocked read is complete, return without taking RoleCatalog. |
| `CreateUserAsync`, `CreateInitialAdminAsync` | Yes. May insert missing roles under Exclusive. |
| Admin-reducing mutations | Yes. They read `Role` for `IsAdmin` and the last-admin recount. They never insert `Role`. If the unlocked read is incomplete, they take Exclusive, re-read, and fail with the existing unknown-role / incomplete-catalog error if still incomplete. They do not insert. |
| `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)` | No. |
| `HardDeleteAsync` | No. |

`EnsureRolesAsync` is the only writer that may skip RoleCatalog after a complete unlocked read. Every other RoleCatalog participant still takes Shared or Exclusive so a concurrent seeder cannot insert `RoleId = max+1` while that participant reads `Role`.

---

## 4. Strict global lock acquisition order

Acquire only the locks the operation needs, always in this numeric order. Never acquire a lower-numbered lock after a higher-numbered lock. Never acquire `HR.Auth.AppUser.{id:N}` locks out of ascending `Guid` order.

| Order | Resource |
| --- | --- |
| 1 | `HR.Auth.InitialAdmin` Exclusive |
| 2 | `HR.Auth.RoleCatalog` Shared **or** Exclusive |
| 3 | `HR.Auth.LastActiveAdmin` Exclusive |
| 4 | `HR.Auth.AppUserCreate` Exclusive |
| 5 | `HR.Employee.{EmployeeId:N}` Exclusive |
| 6 | `HR.Auth.AppUser.{AppUserId:N}` Exclusive, ascending `Guid` |
| 7 | Engine DML locks |

Per-writer applock subsets, in order:

| Writer | Applocks in order |
| --- | --- |
| `CreateInitialAdminAsync` | 1 `HR.Auth.InitialAdmin` Exclusive → 2 `HR.Auth.RoleCatalog` Shared or Exclusive → 4 `HR.Auth.AppUserCreate` Exclusive |
| `CreateUserAsync` with `employeeId == null` | 2 RoleCatalog → 4 AppUserCreate |
| `CreateUserAsync` with `employeeId` set | 2 RoleCatalog → 4 AppUserCreate → 5 `HR.Employee.{EmployeeId:N}` Exclusive |
| `EnsureRolesAsync` | 2 RoleCatalog Exclusive only when the unlocked read is incomplete; otherwise no applock |
| `LoginAsync` when the post-catalog username lookup finds a row | 2 RoleCatalog → 6 `HR.Auth.AppUser.{id:N}` Exclusive |
| `LoginAsync` when the username is not found | 2 RoleCatalog only |
| Admin-reducing mutation | 2 RoleCatalog → 3 `HR.Auth.LastActiveAdmin` Exclusive → 6 AppUser.{id} Exclusive |
| `ResetPasswordAsync`, `UpdateDisplayNameAsync`, `SetActiveAsync(..., true)` | 6 AppUser.{id} Exclusive |
| `HardDeleteAsync` | 5 `HR.Employee.{EmployeeId:N}` Exclusive → 6 every linked `HR.Auth.AppUser.{id:N}` Exclusive in ascending `Guid` order |

Login never takes `HR.Auth.LastActiveAdmin`, `HR.Auth.AppUserCreate`, `HR.Auth.InitialAdmin`, or `HR.Employee.{EmployeeId:N}`. Admin-reducing mutations never take `HR.Auth.AppUserCreate` or `HR.Employee.{EmployeeId:N}`. Reset / rename / reactivate take only the per-user lock. Hard delete never takes RoleCatalog or LastActiveAdmin.

If a caller already holds a higher lock in the transaction ledger (§10.4) and then calls a writer that needs a lower lock, refuse the nested call with a domain error. Production UI does not nest auth writes. Nested `HardDeleteAsync` after any order-6 lock is refused because hard delete would need order 5 after order 6.

Release of transaction-owned applocks happens only when the owning transaction commits or rolls back. There is no explicit `sp_releaseapplock`.

---

## 5. Exact `sp_getapplock` T-SQL and C# contract

### 5.1 T-SQL batch

The lock batch returns the integer result. It does **not** `THROW`. It does **not** collapse negative codes into error 50001.

```sql
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock
    @Resource = @resource,
    @LockMode = @lockMode,
    @LockOwner = N'Transaction',
    @LockTimeout = @lockTimeoutMs,
    @DbPrincipal = N'public';
SELECT @lockResult AS [Value];
```

Parameters:

- `@resource` `nvarchar(255)`: a catalog name from §2.2.
- `@lockMode` `nvarchar(32)`: `N'Shared'` or `N'Exclusive'` only.
- `@lockTimeoutMs` `int`: `5000` or `15000` as specified in §2.2. Never negative. Never `0` as a substitute for a wait.

The batch runs only when `db.Database.IsSqlServer()` is true **and** `db.Database.CurrentTransaction` is not null. If SQL Server is the provider and no transaction is open, the helper throws before calling `sp_getapplock`. SQLite and every non-SQL Server provider skip the batch and return success `0` after taking the matching process gate.

### 5.2 C# capture

Implementation reads one scalar `int` from that batch (`SqlQueryRaw<int>` / equivalent single-row reader) on the same connection and transaction as the `DbContext`. The helper then classifies the integer. It does not inspect `THROW` numbers for applock outcomes.

### 5.3 Return-code handling

| Code | SQL Server meaning | C# handling | Domain result | Retry |
| --- | --- | --- | --- | --- |
| `0` | Granted immediately | Success. Record the resource in the transaction ledger. | Continue | n/a |
| `1` | Granted after wait | Success. Record the resource in the transaction ledger. | Continue | n/a |
| `-1` | Timeout | Throw `AuthLockTimeoutException` (or equivalent) with the resource class. Preserve no SQL text in the UI message. | Last-admin resource `HR.Auth.LastActiveAdmin`: keep `LastActiveAdminLockFailedMessage`. Login resource `HR.Auth.AppUser.{id:N}`: login lock-timeout message, retryable. Any other resource: resource-class lock-timeout message. | Bounded retry of the **whole owned transaction**, then fail closed. Never retry a last-admin domain rejection. |
| `-2` | Canceled | Throw `OperationCanceledException`. | Cancel. Not a lock-failed message. | No |
| `-3` | Chosen as deadlock victim | Throw `AuthLockDeadlockException`. The victim transaction is already rolled back by SQL Server. | Retryable transient lock error for that resource class. | Bounded retry of the whole owned transaction, then fail closed. |
| `-999` | Parameter, validation, or other `sp_getapplock` error | Throw `AuthLockParameterException`. | Fail closed. Non-retryable classified lock-configuration error. | No |
| any other negative | Undocumented negative | Treat as `-999`. | Same as `-999`. | No |

Cancel versus timeout are never mapped to the same domain message.

SQL Server command cancel often surfaces as `SqlException` rather than `OperationCanceledException`. Classification:

1. If the captured applock code is `-2`, cancel.
2. Else if the token passed to the helper is cancellation-requested, cancel.
3. Else if `SqlException` indicates attention / operation canceled by user (SQL Server cancel), cancel.
4. Else if SQL error `1205`, treat as deadlock victim, same retry class as `-3`.
5. Else map as an unrelated SQL failure for that operation class.

Baseline `THROW 50001` mapping (`AuthService.cs` 406–415, 433–475) is replaced for every coordinated writer. Existing `LastAdminLockMappingTests` that freeze 50001 collapse must be rewritten in the later implementation task. This design commit does not change those tests.

### 5.4 Timeouts

| Path | Applock timeout |
| --- | --- |
| `LoginAsync` on `HR.Auth.RoleCatalog` and `HR.Auth.AppUser.{id:N}` | 5000 ms |
| `EnsureRolesAsync` on `HR.Auth.RoleCatalog` | 5000 ms |
| Every other catalog acquisition, including last-admin and hard delete | 15000 ms |

A long last-admin recount can make a concurrent login wait on engine range locks and then fail closed on the 5-second login applock or command timeout. That failure is a distinct retryable login lock error. It is not `LastActiveAdminLockFailedMessage`.

### 5.5 `CancellationToken`

Every coordinated public method gains `CancellationToken cancellationToken = default` in the later implementation: `LoginAsync`, `CreateInitialAdminAsync`, `CreateUserAsync`, `EnsureRolesAsync`, `ResetPasswordAsync`, `SetActiveAsync`, `UpdateDisplayNameAsync`, `UpdateRolesAndDisplayNameAsync`, `AssignRolesAsync`, `DeleteUserAsync`, and `EmployeeService.HardDeleteAsync`. The token is passed to `AdminMutationGate.WaitAsync`, process gates, EF queries, `SaveChangesAsync`, `BeginTransactionAsync`, commit, and the applock command.

Until a UI wires a non-default token, production `LoginWindow` and `UsersPage` pass the default token. Cancel still has a defined meaning: applock `-2`, token cancellation, or SQL cancel classification in §5.3.

`AdminMutationGate.WaitAsync` uses the same token. A canceled wait throws `OperationCanceledException` and does not start a transaction.

---

## 6. EF Core tracking rules

These rules are mandatory. A second LINQ query against an already tracked key is **not** a re-read.

### 6.1 Identity lookup (login only)

```csharp
var name = (username ?? string.Empty).Trim();
Guid? discoveredId = await db.AppUsers
    .AsNoTracking()
    .Where(user => user.Username == name)
    .Select(user => (Guid?)user.AppUserId)
    .FirstOrDefaultAsync(cancellationToken);
```

This query projects a scalar. It must not `Include` roles. It must not materialize `AppUser`. It must not attach an entity to `ChangeTracker`.

The same `AsNoTracking` scalar projection is repeated **after** RoleCatalog is held and **before** the per-user lock, still without tracking.

Admin APIs already receive `userId`. They do not look up by username. Their first tracking load of the target happens only after every required applock is held (§6.3).

Hard delete discovers linked ids with:

```csharp
var linkedIds = await db.AppUsers
    .AsNoTracking()
    .Where(user => user.EmployeeId == employeeId)
    .Select(user => user.AppUserId)
    .ToListAsync(cancellationToken);
```

### 6.2 Forbidden evaluation sources

`LoginPolicy.Evaluate`, password verification, last-admin target `IsActive` / role membership, and `CurrentUser` construction must not read:

- a pre-lock tracked `AppUser`
- a pre-lock tracked `UserRole` / `Role` graph
- the untracked discovery projection (it contains only the id)

### 6.3 Genuine post-lock refresh

After the required `HR.Auth.AppUser.{id:N}` locks are held, refresh one user as follows.

```csharp
static async Task<AppUser?> LoadFreshUserWithRolesAsync(
    PersonnelDbContext db, Guid appUserId, CancellationToken cancellationToken)
{
    foreach (var roleEntry in db.ChangeTracker.Entries<UserRole>()
                 .Where(entry => entry.Entity.AppUserId == appUserId)
                 .ToList())
    {
        roleEntry.State = EntityState.Detached;
    }

    var tracked = db.ChangeTracker.Entries<AppUser>()
        .FirstOrDefault(entry => entry.Entity.AppUserId == appUserId);

    if (tracked != null)
    {
        await tracked.ReloadAsync(cancellationToken);
        if (tracked.State == EntityState.Detached)
            return null;

        var freshRoles = await db.UserRoles
            .Where(link => link.AppUserId == appUserId)
            .Include(link => link.Role)
            .ToListAsync(cancellationToken);
        tracked.Entity.Roles = freshRoles;
        return tracked.Entity;
    }

    return await db.AppUsers
        .Include(user => user.Roles)
        .ThenInclude(link => link.Role)
        .FirstOrDefaultAsync(user => user.AppUserId == appUserId, cancellationToken);
}
```

Why this is a real refresh:

- `ReloadAsync` issues a database query for that primary key and overwrites current and original values. If the row is gone, EF Core detaches the instance.
- `UserRole` rows are detached **before** the role query, so identity resolution cannot return a stale tracked role set.
- `Role` rows may identity-resolve. Supported APIs do not rename `Role.Name`. Catalog inserts add names; they do not rewrite existing names. Last-admin matching still uses the loaded `Role.Name`.
- If the caller had parked the target as `Unchanged`, `ReloadAsync` refreshes that parked instance from committed (or transaction-visible) state.

Borrowed callers may already track the target before `LoginAsync` or an admin method runs. The refresh protocol covers that case. Factory production callers typically track nothing; the `tracked == null` branch then loads a fresh graph.

After refresh, login also checks `user.Username == name` using ordinal comparison against the trimmed request. A mismatch is handled in §7.3.

### 6.4 Write tracking after refresh

Login marks only `FailedAttemptCount`, `LockoutEndUtc`, and on success `LastLoginAt`. It does not mark `EmployeeId`, `IsActive`, `DisplayName`, or password columns. Admin mutations write only their declared columns and `UserRole` rows. Hard delete does not attach `AppUser` rows; SQL Server applies `ON DELETE SET NULL`. If the borrowed tracker already holds those `AppUser` instances, hard delete reloads `EmployeeId` on those tracked instances after a successful `SaveChanges` of the employee delete, or detaches them, so the tracker cannot later rewrite a stale `EmployeeId`.

---

## 7. Login protocol

### 7.1 Sequence

1. `DetectChanges`.
2. Untracked scalar username lookup (§6.1). This lookup is outside the later transaction and creates no tracked entity.
3. If an id was found, run same-entity conflict detection for that id on the **live** tracker (§11). If conflict, throw. Do not park. Do not begin a transaction.
4. Capture `ChangeTrackerSnapshot`. Park caller pending changes.
5. Begin `READ COMMITTED` if `CurrentTransaction` is null. If joining, keep the caller transaction.
6. Run the RoleCatalog protocol (§3).
7. Repeat the untracked scalar username lookup.
8. If no id: commit the service-owned transaction so any RoleCatalog seed from step 6 remains durable. Rebase-restore parked changes. Return `InvalidCredentials`. Take no `HR.Auth.AppUser.{id:N}` lock.
9. If the id differs from step 2, run conflict detection for the new id against the parked snapshot of caller pending state. Park has already run, so this check uses the captured pending `Modified` / `Deleted` / `Added` values, not the parked `Unchanged` tracker rows. A conflict rolls back a service-owned transaction, restores the pre-call snapshot, and throws. Production factory contexts have no pending target.
10. Acquire `HR.Auth.AppUser.{id:N}` Exclusive, 5000 ms, using §5.
11. `LoadFreshUserWithRolesAsync` (§6.3).
12. Apply §7.3 identity outcomes on the fresh row.
13. Verify the password against the **fresh** `PasswordHash`, `PasswordSalt`, and `Iterations`.
14. `LoginPolicy.Evaluate` on fresh `IsActive`, `FailedAttemptCount`, `LockoutEndUtc`, and the password result. Keep `LoginPolicy` unchanged.
15. Write only the lockout / last-login columns that baseline login writes (`AuthService.cs` 209–221), using the fresh decision.
16. `SaveChangesAsync`. Commit if the service owns the transaction.
17. Rebase-restore parked changes (§11). On any failure, restore `ChangeTrackerSnapshot`, roll back only a service-owned transaction, and rethrow the classified error.

Login never takes `AdminMutationGate` and never takes `HR.Auth.LastActiveAdmin`.

### 7.2 Username not found

If step 2 or step 7 finds no row, login returns `InvalidCredentials` with the existing message. It does not create a user lock. A concurrent `CreateUserAsync` that commits after this lookup can make the next login succeed. This attempt stays fail-closed.

### 7.3 Post-lock identity outcomes

| Observation after lock and fresh load | Handling |
| --- | --- |
| Row missing (deleted between lookup and lock, or deleted by a waiter that committed first) | No lockout write. Return `InvalidCredentials`. |
| Row present, `Username` is not the requested trimmed name (renamed by direct SQL, or the discovered id no longer owns that username) | No lockout write. Return `InvalidCredentials`. Do not authenticate a different username. |
| Row present, username matches, password / active / lockout evaluated on fresh columns | Apply `LoginPolicy` to the fresh values. |
| Row present, username matches, roles loaded fresh | On success, `ToCurrent` uses only the fresh role names. |

Username reassignment (user A deleted, user B inserted with A’s former username):

- Discovery may still return A’s id if A has not yet committed delete, or B’s id if B has committed.
- After locking A’s id, a fresh load of A is missing or A’s username no longer matches. Result: `InvalidCredentials` for this attempt.
- After locking B’s id, fresh load of B matches the username. Login proceeds against B’s fresh password, active flag, and roles.
- This attempt never authenticates A’s stale tracked snapshot.

There is no automatic silent retry inside `LoginAsync`. The next user-initiated login performs a new untracked lookup. That keeps the protocol finite and fail-closed.

### 7.4 Password, active, and role checks are post-lock only

Deactivation that commits before login’s lock grant is visible to `ReloadAsync` / the fresh query. Login then returns `Inactive` when `IsActive` is false.

Role replacement that commits before login’s lock grant is visible to the detached role reload. `CurrentUser` roles match that fresh set. Session snapshot after `AuthSession.SignIn` remains a later session-refresh concern (deferred D-03). It is not a last-admin bypass.

Password reset that commits before login’s lock grant is visible to fresh password verification. Login cannot succeed against a pre-reset hash.

---

## 8. Hard delete protocol

### 8.1 Why hard delete joins the catalog

`HardDeleteAsync` is a production `AppUser` writer. After `DELETE Employee`, SQL Server sets `AppUser.EmployeeId` null for **every** matching row (`DbScript.sql` 2808–2810). `AppUser.EmployeeId` is non-unique, so one employee can affect many users. An applock held by login or reset does not block that FK update. Leaving hard delete outside the catalog would keep B-02 and I-01 open.

Hard delete cannot change roles or `IsActive`. It still must serialize with every participating writer of each affected `AppUser` row.

### 8.2 Discovery versus delete race

A newly linked `AppUser` can appear if `CreateUserAsync` inserts `EmployeeId` after hard delete discovered the old set. `CreateUserAsync` with a non-null `employeeId` therefore takes `HR.Employee.{EmployeeId:N}` Exclusive after `HR.Auth.AppUserCreate` and before insert. Hard delete takes the same Employee lock **before** discovery. While hard delete holds that Employee lock, a participating create cannot insert a new link.

Direct SQL can still insert a link. After AppUser locks are held, hard delete re-verifies the linked id set. If the set changed, it does **not** acquire a newly discovered id that would break ascending order. It rolls back the owned transaction and retries the whole hard-delete protocol, bounded, then fails closed.

### 8.3 Sequence

1. `AccessGuard.RequirePeopleManagement` (unchanged).
2. `DetectChanges`. Capture snapshot. Park pending work that is not a linked `AppUser` of this employee. Leave linked `AppUser` rows unparked so conflict detection can still see them.
3. Begin a transaction if the caller has none. Isolation stays the provider default (`READ COMMITTED` on shipped SQL Server). If joining, apply §10.
4. Acquire `HR.Employee.{EmployeeId:N}` Exclusive, 15000 ms.
5. Untracked discovery of linked `AppUserId` values (§6.1).
6. Live-tracker conflict detection on those linked users (§11.2). If conflict, restore and fail closed. Park any remaining non-conflicting linked-user pending rows.
7. Sort those ids ascending by `Guid.CompareTo`. Acquire `HR.Auth.AppUser.{id:N}` Exclusive for each id in that order, 15000 ms each.
8. Untracked re-discovery. If the set is not identical to the locked set, roll back a service-owned transaction and retry from step 3, at most 3 attempts, then fail closed with a hard-delete lock/retry message. If joined, do not roll back the caller transaction; throw and leave the caller to roll back.
9. If the employee row is missing, commit a service-owned transaction and return `false` (baseline 536–539). Applocks release on commit.
10. Perform the existing employee-graph load and child deletes (`EmployeeService.cs` 508–593).
11. `SaveChangesAsync`. SQL Server `ON DELETE SET NULL` updates every still-linked `AppUser`.
12. Refresh or detach any tracked `AppUser` whose `EmployeeId` was that employee (§6.4).
13. Commit if owned. Rebase-restore parked changes.

Applocks are acquired **before** employee-graph DML. Engine locks therefore occur at order 7, after order 5 and order 6.

### 8.4 Multiple linked users

Example: users `A` and `C` reference employee `E`, with `A < C` by `Guid`.

Hard delete acquires:

1. `HR.Employee.{E:N}` Exclusive
2. `HR.Auth.AppUser.{A:N}` Exclusive
3. `HR.Auth.AppUser.{C:N}` Exclusive

Login of `C` takes RoleCatalog then `HR.Auth.AppUser.{C:N}`. It does not take the Employee lock. The two writers meet at `HR.Auth.AppUser.{C:N}`. One waits. There is no applock cycle.

Login of an unrelated user `B` proceeds in parallel unless engine locks intervene.

### 8.5 CreateUser link versus hard delete

`CreateUserAsync(..., employeeId: E)` acquires RoleCatalog, `HR.Auth.AppUserCreate`, then `HR.Employee.{E:N}`. Hard delete of `E` acquires `HR.Employee.{E:N}` first among its locks. One waits on the Employee lock. After hard delete holds Employee Exclusive, create waits and then fails the employee-existence check if the employee is gone, or inserts only after hard delete commits and the employee no longer exists, which fails closed. After create holds Employee Exclusive, hard delete waits, then discovers the newly linked user and locks it.

Production `UsersPage.Create_Click` passes `employeeId: null` (`UsersPage.xaml.cs` 133). The Employee lock still applies to any borrowed or future caller that sets `employeeId`.

---

## 9. Other writer protocols

Isolation when the service owns the transaction:

| Operation | Isolation |
| --- | --- |
| Admin-reducing mutations | `SERIALIZABLE` |
| `LoginAsync` | `READ COMMITTED` |
| Reset, display name, reactivation | `READ COMMITTED` |
| Create, initial admin, ensure roles | `READ COMMITTED` |
| `HardDeleteAsync` | Provider default (`READ COMMITTED` on shipped SQL Server) |

Every coordinated write begins an explicit transaction when the caller has none.

### 9.1 Admin-reducing mutation

Applies to `AssignRolesAsync`, `UpdateRolesAndDisplayNameAsync`, `SetActiveAsync(..., false)`, and `DeleteUserAsync`.

1. Self-deactivation / self-delete guards stay before database work (`AuthService.cs` 90–91, 151–152).
2. `DetectChanges`. Same-entity conflict check on the live tracker for the known `userId`. Fail before the process gate.
3. Capture snapshot. Park.
4. Wait `AdminMutationGate` with the cancellation token.
5. If `CurrentTransaction` is null, begin `SERIALIZABLE`. If joining, apply §10.2: refuse unless the joined isolation is `SERIALIZABLE`.
6. RoleCatalog protocol (§3). Admin path does not insert roles.
7. `HR.Auth.LastActiveAdmin` Exclusive, 15000 ms.
8. `HR.Auth.AppUser.{userId:N}` Exclusive, 15000 ms.
9. `LoadFreshUserWithRolesAsync`. If missing, throw the existing not-found message.
10. Recount other active Admins. Reject with messages 13–15 when required. Keep those strings unchanged.
11. Write. `SaveChangesAsync`. Commit if owned.
12. Rebase-restore. Release the gate.

The first tracking load of the target is step 9, after every applock. Baseline already loaded inside the helper after the last-admin applock (`RequireUserWithRolesAsync` 106, 138, 156, 174). This revision keeps that “load after locks” rule and adds a genuine refresh if the borrowed tracker already holds the row.

### 9.2 Reset, display name, reactivation

1. Conflict check on the live tracker. Capture. Park.
2. Begin `READ COMMITTED` if needed.
3. `HR.Auth.AppUser.{userId:N}` Exclusive, 15000 ms.
4. Fresh load of the `AppUser` row. Roles are not required. If the borrowed tracker holds the row, `ReloadAsync`; if the row is gone, not-found.
5. Write the declared columns. Commit if owned. Rebase-restore.

### 9.3 `CreateUserAsync`

1. Conflict check: pending `Added` `AppUser` with the same trimmed username is a conflict.
2. Capture. Park.
3. Begin `READ COMMITTED` if needed.
4. RoleCatalog protocol. Insert missing roles only under Exclusive.
5. `HR.Auth.AppUserCreate` Exclusive, 15000 ms.
6. If `employeeId` has a value, `HR.Employee.{EmployeeId:N}` Exclusive, 15000 ms, then re-check that the employee exists.
7. Re-check username. Insert `AppUser` and `UserRole`. `UQ_AppUser_Username` maps to the existing duplicate-username message.
8. One explicit transaction covers role seed, user insert, and `UserRole` insert. Inner `SaveChangesAsync` calls join that transaction. They do not commit it.
9. Commit if owned. Rebase-restore.

The new `AppUserId` is generated in process. No per-user lock is taken for a row that does not yet exist. `HR.Auth.AppUserCreate` serializes participating inserts.

### 9.4 `CreateInitialAdminAsync`

Invariant: at most one successful `CreateInitialAdminAsync` inserts into an empty `AppUser` table. A second caller observes a non-empty table and throws the existing message (`AuthService.cs` 57).

1. Live-tracker conflict check: any pending `Added` `AppUser` is a conflict. Capture. Park.
2. Begin `READ COMMITTED` if needed.
3. `HR.Auth.InitialAdmin` Exclusive, 15000 ms.
4. RoleCatalog protocol.
5. `HR.Auth.AppUserCreate` Exclusive, 15000 ms.
6. Re-read `AppUsers.AnyAsync()`. `AnyAsync` is a database predicate and is not defeated by the identity map. If any row exists, throw the existing message.
7. Insert the Admin, including role seed and `UserRole`, inside this **same** transaction. `CreateUserCoreAsync` must not open a nested transaction and must not commit. Both the possible role `SaveChangesAsync` and the user `SaveChangesAsync` join the outer transaction.
8. Commit if owned.

`HasUsersAsync` in `LoginWindow.PrepareAsync` remains advisory. The locked emptiness re-check is authoritative.

SQLite skips applocks, takes a process-wide bootstrap gate analogous to `AdminMutationGate`, and still runs the empty-table check inside the explicit transaction.

`CreateUserAsync` still requires `AccessGuard.RequireAdmin`. Production UI cannot create a user on an empty table. A borrowed test caller can. After any user exists, initial admin fails the locked emptiness check.

### 9.5 `EnsureRolesAsync`

1. Begin `READ COMMITTED` if needed.
2. Unlocked `AsNoTracking` completeness read. If complete, commit a service-owned transaction and return. No RoleCatalog lock.
3. If incomplete, RoleCatalog Exclusive, re-read, insert missing, commit.

### 9.6 Why last-admin strength is preserved

- Admin-reducing mutations still recount after `AdminMutationGate` and `HR.Auth.LastActiveAdmin`.
- They re-read the target under `HR.Auth.AppUser.{id:N}` with a genuine refresh.
- Login, reset, rename, create, reactivation, and hard delete cannot clear the last Admin role or deactivate the last Admin through those APIs.
- Reactivation stays off `LastActiveAdmin`. A recount that misses a concurrent reactivation may reject conservatively. Two demotions cannot both observe two Admins and both commit.
- Create of a new Admin does not take `LastActiveAdmin`. Deactivation does not take `AppUserCreate`. Conservative rejection remains allowed. Zero active Admins remains forbidden on supported reducing paths.
- Direct SQL remains outside the supported API contract.

---

## 10. Transactions, borrowed contexts, and mixed services

### 10.1 Ownership

| Caller state | Behavior |
| --- | --- |
| No active transaction | Service begins the isolation in §9, takes applocks, writes, commits or rolls back. |
| Caller already owns a transaction | Service joins it. It does not begin, commit, roll back, or dispose the caller transaction. Applocks live until the caller completes the outer transaction. |

EF Core throws if `BeginTransactionAsync` is called while `CurrentTransaction` is set. Join is required. SQL Server has no true nested transactions. Production factory callers (`LoginWindow`, `UsersPage`, factory `EmployeeService`) open no outer transaction.

A long caller transaction extends applock hold time.

On failure, restore `ChangeTrackerSnapshot`. Roll back only a transaction this service began. A joined failure must not roll back the caller transaction. Baseline admin catch already restores the tracker and rethrows (`AuthService.cs` 358–361).

### 10.2 Joined last-admin isolation (I-08)

If an admin-reducing mutation joins an existing transaction, the implementation reads the session isolation:

```sql
SELECT transaction_isolation_level
FROM sys.dm_exec_sessions
WHERE session_id = @@SPID;
```

`4` means `SERIALIZABLE`. Any other value, or a provider that cannot prove `SERIALIZABLE`, causes an immediate domain error **before** applocks and **before** recount:

`تغییر مدیران سامانه باید داخل تراکنش Serializable انجام شود.`

The service does not silently recount under `READ COMMITTED`. Production factory UI never joins. Borrowed tests that need a joined last-admin mutation must begin `SERIALIZABLE` themselves.

SQLite last-admin tests that begin a serializable transaction may join. A SQLite join of a non-serializable transaction is refused by the same rule.

### 10.3 Mixed `EmployeeService` / `AuthService` borrowed context (I-11)

Production factory paths use separate contexts. They meet only in SQL Server, through applocks and engine locks.

If a test or future caller shares one `PersonnelDbContext`:

| Situation | Rule |
| --- | --- |
| `HardDeleteAsync` began the default transaction; auth then joins | Login / reset / rename / reactivate may join `READ COMMITTED`. Admin-reducing mutation is refused by §10.2 because default isolation is not `SERIALIZABLE`. |
| Auth began a transaction; `HardDeleteAsync` then joins | Hard delete may join only if the transaction ledger does not already hold any order-6 `HR.Auth.AppUser.*` lock. Otherwise refuse: hard delete would need order 5 after order 6. |
| Hard delete already holds Employee and AppUser locks; nested login of a locked user | Refuse. Login must acquire `HR.Auth.RoleCatalog` at order 2, and hard delete already holds order 5 and order 6. The ledger rejects that inversion. |
| Auth holds RoleCatalog and AppUser locks; nested hard delete | Refuse. Hard delete would need order 5 after order 6. |

The implementation keeps a transaction-scoped ledger of held catalog resources on the `DbContext` (or an ambient equivalent keyed by the current transaction). Before each acquisition, the ledger rejects a request whose order is lower than the highest held order, and rejects an AppUser id that is lower than an already held AppUser id.

### 10.4 Ledger

The ledger records `(order, resource, mode)` for the current transaction. It is cleared on commit or rollback. Nested calls consult it. SQLite process gates use the same ledger rules.

---

## 11. Borrowed-context same-entity rule

### 11.1 Defect at baseline

Both write helpers park every `Added` / `Modified` / `Deleted` entry before the action body (`AuthService.cs` 341–343, 383–385, 523–533, 589–602). Parking a pending target `AppUser` reverts it to original values and `Unchanged`, or detaches an `Added` row. After success, restore puts caller current values back (`604–623`). A later caller `SaveChangesAsync` can overwrite the mutation or delete the user.

### 11.2 Safe order (no conflict-hiding window)

Every borrowed auth write, including login, uses this order:

1. `DetectChanges`.
2. Identify the target id (login: untracked lookup; admin: argument `userId`; create: username).
3. **Conflict detection on the live tracker.** Park has not run. Pending `Modified` / `Deleted` / `Added` state is visible.
4. If conflict: throw the stable conflict message. Do not park. Do not begin a service transaction. Leave caller pending state untouched. If the caller already owns a transaction, leave it open.
5. Capture `ChangeTrackerSnapshot`.
6. Park remaining pending changes so the mutation `SaveChangesAsync` cannot flush unrelated caller work.
7. Begin or join the transaction. Acquire locks. Fresh-load. Mutate. Save.
8. On success: rebase-restore (§11.4).
9. On failure: restore `ChangeTrackerSnapshot`.

Park never runs before conflict detection. A parked `Unchanged` target cannot hide a pending `IsActive`, `DisplayName`, lockout, password, `UserRole`, or `Deleted` conflict.

`HardDeleteAsync` cannot identify linked `AppUser` ids until `HR.Employee.{EmployeeId:N}` is held. Its borrowed-context order is therefore:

1. `DetectChanges`. Capture snapshot. Park unrelated pending work that is not an `AppUser` linked to this employee. Do **not** park linked `AppUser` rows yet.
2. Begin or join the transaction. Acquire `HR.Employee.{EmployeeId:N}` Exclusive.
3. Untracked discovery of linked ids.
4. Live-tracker conflict detection on those linked `AppUser` rows. If conflict: restore snapshot, roll back only a service-owned transaction, throw. Caller pending state stays intact.
5. Park any remaining linked-user pending rows that were non-conflicting.
6. Acquire `HR.Auth.AppUser.{id:N}` locks in ascending order. Re-verify. Employee DML. Rebase-restore on success.

If step 4 finds a conflict, park of linked users has not run, so pending `EmployeeId` or `Deleted` state is still visible.

### 11.3 Conflict versus preserve

Mutation write sets:

| Mutation | `AppUser` columns written | `UserRole` written | Row deleted |
| --- | --- | --- | --- |
| `LoginAsync` | `FailedAttemptCount`, `LockoutEndUtc`, `LastLoginAt` | No | No |
| `ResetPasswordAsync` | `PasswordHash`, `PasswordSalt`, `Iterations`, `FailedAttemptCount`, `LockoutEndUtc` | No | No |
| `SetActiveAsync` | `IsActive` | No | No |
| `UpdateDisplayNameAsync` | `DisplayName` | No | No |
| `AssignRolesAsync` | None | Replace target set | No |
| `UpdateRolesAndDisplayNameAsync` | `DisplayName` | Replace target set | No |
| `DeleteUserAsync` | Entire row | Target set | Yes |
| `CreateUserAsync` / `CreateInitialAdminAsync` | Insert new row | Insert | No |
| `EnsureRolesAsync` | None | None | No (`Role` only) |
| `HardDeleteAsync` | `EmployeeId` via FK `SET NULL` | No | No (`Employee` deleted) |

**Conflict — reject, leave caller pending state untouched:**

1. Pending `Deleted` on the target `AppUser` or any of its `UserRole` rows, for every mutation of that user, including `DeleteUserAsync`.
2. Pending `Modified` on any `AppUser` column in that mutation’s write set.
3. Pending `Added`, `Modified`, or `Deleted` `UserRole` for the target user when the mutation writes `UserRole` or deletes the user.
4. Pending `Added` `AppUser` whose `Username` equals the username being inserted.
5. `DeleteUserAsync` plus any pending change on that user or its roles.
6. `HardDeleteAsync` plus pending `Modified` `EmployeeId` or pending `Deleted` on any linked `AppUser`.
7. `CreateInitialAdminAsync` plus any pending `Added` `AppUser`. Emptiness is a database predicate; a pending insert would otherwise appear after bootstrap restore.

Conflict message (stable): `این کاربر روی همین زمینه تغییرات ذخیره‌نشده دارد. ابتدا ذخیره یا لغو کنید.`

**Preserve:** unrelated pending entities, and same-target `Modified` only on columns the mutation does not write.

### 11.4 Rebase restore after success

For each parked same-target entry that was a non-conflict:

1. Set original values to the post-mutation database values.
2. Re-apply only the caller’s non-conflicting modified properties.
3. Leave mutation-written properties unmodified, with `IsModified == false`.
4. Restore unrelated parked entries as baseline restore does.

A later caller `SaveChangesAsync` can persist the caller’s non-conflicting columns. It cannot write the mutation-written columns back to the parked pre-mutation values, because those properties are unmodified and originals match the committed mutation.

If the caller discards the pending non-conflicting change, the database keeps the mutation.

Factory contexts used by production UI have no caller pending target. The rule protects `AuthService(PersonnelDbContext)` and tests.

### 11.5 Stage coupling (I-07)

Same-entity conflict detection and rebase restore ship **in the same implementation stage as, or before,** the first writer that reloads and saves a tracked `AppUser`. Login re-read and per-user locks must not ship while park/restore can still overwrite a successful mutation on a later caller save.

---

## 12. Sequence diagrams

Every diagram uses the catalog names, modes, and order from §2 and §4. RoleCatalog appears only as the §3 protocol: unlocked completeness read, then exactly one of Shared or Exclusive. Login discovery is always an untracked scalar lookup. Post-lock login and admin loads are always `LoadFreshUserWithRolesAsync`.

### 12.1 Login success (single caller)

```mermaid
sequenceDiagram
    participant UI as LoginWindow
    participant L as LoginAsync
    participant DB as SQL Server

    UI->>L: username, password
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>L: live-tracker conflict check if id found
    L->>L: snapshot and park
    L->>DB: BEGIN READ COMMITTED
    L->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    alt catalog complete
        L->>DB: sp_getapplock HR.Auth.RoleCatalog Shared
    else catalog incomplete
        L->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
        L->>DB: re-read Role catalog and INSERT missing Role rows
    end
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    L->>DB: LoadFreshUserWithRolesAsync (ReloadAsync or untracked-then-track)
    L->>L: verify fresh Username, password, LoginPolicy, roles
    L->>DB: UPDATE FailedAttemptCount, LockoutEndUtc, LastLoginAt
    L->>DB: COMMIT
    L->>L: rebase-restore parked changes
    L-->>UI: Success + CurrentUser from fresh roles
```

### 12.2 Login username not found

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant DB as SQL Server

    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>L: snapshot and park
    L->>DB: BEGIN READ COMMITTED
    L->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    alt catalog complete
        L->>DB: sp_getapplock HR.Auth.RoleCatalog Shared
    else catalog incomplete
        L->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
        L->>DB: re-read Role catalog and INSERT missing Role rows
    end
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    Note over L,DB: no row; do not take HR.Auth.AppUser.{id:N}
    L->>DB: COMMIT
    L->>L: rebase-restore parked changes
    L-->>L: InvalidCredentials
```

### 12.3 Login user deleted between lookup and lock

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant D as DeleteUserAsync
    participant DB as SQL Server

    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    Note over L: discovered id U; no tracked AppUser
    D->>DB: BEGIN SERIALIZABLE
    D->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    D->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    D->>DB: sp_getapplock HR.Auth.AppUser.{U:N} Exclusive
    D->>DB: LoadFreshUserWithRolesAsync
    D->>DB: DELETE UserRole then AppUser
    D->>DB: COMMIT
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    alt username gone
        L->>DB: COMMIT
        L-->>L: InvalidCredentials
    else username now maps to a new id V
        L->>DB: sp_getapplock HR.Auth.AppUser.{V:N} Exclusive
        L->>DB: LoadFreshUserWithRolesAsync for V
        L->>L: evaluate only V fresh state
    else stale id U still returned then locked
        L->>DB: sp_getapplock HR.Auth.AppUser.{U:N} Exclusive
        L->>DB: LoadFreshUserWithRolesAsync for U
        Note over L: row missing or Username mismatch
        L->>DB: COMMIT
        L-->>L: InvalidCredentials
    end
```

### 12.4 Admin role assignment (single caller)

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant A as AssignRolesAsync
    participant DB as SQL Server

    UI->>A: userId, roles
    A->>A: AccessGuard.RequireAdmin
    A->>A: live-tracker conflict check
    A->>A: snapshot and park
    A->>A: wait AdminMutationGate
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    alt catalog complete
        A->>DB: sp_getapplock HR.Auth.RoleCatalog Shared
    else catalog incomplete
        A->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
        A->>DB: re-read Role catalog; fail if still incomplete; do not insert
    end
    A->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    A->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    A->>DB: LoadFreshUserWithRolesAsync
    A->>DB: COUNT other active Admins
    alt last active Admin demotion
        A->>DB: ROLLBACK
        A->>A: restore snapshot, release AdminMutationGate
        A-->>UI: LastActiveAdminDemotionMessage
    else allowed
        A->>DB: replace UserRole rows
        A->>DB: COMMIT
        A->>A: rebase-restore, release AdminMutationGate
        A-->>UI: success
    end
```

### 12.5 Last-Admin deactivation rejected

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant S as SetActiveAsync(false)
    participant DB as SQL Server

    UI->>S: lastAdminId, false
    S->>S: reject self-deactivation if same session user
    S->>S: live-tracker conflict check
    S->>S: snapshot and park
    S->>S: wait AdminMutationGate
    S->>DB: BEGIN SERIALIZABLE
    S->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    alt catalog complete
        S->>DB: sp_getapplock HR.Auth.RoleCatalog Shared
    else catalog incomplete
        S->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
        S->>DB: re-read Role catalog; fail if still incomplete; do not insert
    end
    S->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    S->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    S->>DB: LoadFreshUserWithRolesAsync
    S->>DB: COUNT other active Admins
    S->>DB: ROLLBACK
    S->>S: restore snapshot, release AdminMutationGate
    S-->>UI: LastActiveAdminDeactivationMessage
```

### 12.6 Last-Admin deletion allowed when another Admin remains

```mermaid
sequenceDiagram
    participant UI as UsersPage
    participant D as DeleteUserAsync
    participant DB as SQL Server

    UI->>D: adminId
    D->>D: reject self-delete if same session user
    D->>D: live-tracker conflict check
    D->>D: snapshot and park
    D->>D: wait AdminMutationGate
    D->>DB: BEGIN SERIALIZABLE
    D->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    alt catalog complete
        D->>DB: sp_getapplock HR.Auth.RoleCatalog Shared
    else catalog incomplete
        D->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
        D->>DB: re-read Role catalog; fail if still incomplete; do not insert
    end
    D->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    D->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    D->>DB: LoadFreshUserWithRolesAsync
    D->>DB: COUNT other active Admins
    D->>DB: DELETE UserRole then AppUser
    D->>DB: COMMIT
    D->>D: rebase-restore, release AdminMutationGate
    D-->>UI: success
```

### 12.7 Concurrent login versus deactivation of the same user

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    A->>A: live-tracker conflict check, park, wait AdminMutationGate
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    A->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    A->>DB: wait HR.Auth.AppUser.{id:N} Exclusive
    L->>DB: LoadFreshUserWithRolesAsync
    L->>DB: UPDATE lockout / LastLoginAt
    L->>DB: COMMIT
    Note over L,DB: HR.Auth.AppUser.{id:N} released
    A->>DB: HR.Auth.AppUser.{id:N} granted
    A->>DB: LoadFreshUserWithRolesAsync, recount, UPDATE IsActive = 0
    A->>DB: COMMIT
```

Login never waits on `HR.Auth.LastActiveAdmin`. The admin mutation waits on the per-user lock. There is no applock cycle. A later login fresh-loads `IsActive = false` and returns Inactive.

### 12.8 Concurrent login versus AssignRoles of the same user

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant R as AssignRolesAsync
    participant DB as SQL Server

    R->>R: live-tracker conflict check, park, wait AdminMutationGate
    R->>DB: BEGIN SERIALIZABLE
    R->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    R->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    R->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    Note over L,DB: Shared RoleCatalog is compatible with Shared; Exclusive RoleCatalog waits
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: wait HR.Auth.AppUser.{id:N} Exclusive
    R->>DB: LoadFreshUserWithRolesAsync, recount, replace UserRole
    R->>DB: COMMIT
    L->>DB: HR.Auth.AppUser.{id:N} granted
    L->>DB: LoadFreshUserWithRolesAsync
    L->>DB: UPDATE lockout / LastLoginAt
    L->>DB: COMMIT
    L-->>L: CurrentUser built from fresh roles
```

### 12.9 Concurrent two-Admin demotion and deactivation across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 AssignRoles(AdminA to Viewer)
    participant P2 as Process 2 SetActive(AdminB, false)
    participant DB as SQL Server

    Note over P1,P2: Two active Admins. AdminMutationGate is process-local and does not coordinate P1 with P2.
    P1->>DB: BEGIN SERIALIZABLE
    P1->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P1->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    P2->>DB: BEGIN SERIALIZABLE
    P2->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P2->>DB: wait HR.Auth.LastActiveAdmin Exclusive
    P1->>DB: sp_getapplock HR.Auth.AppUser.{A:N} Exclusive
    P1->>DB: LoadFreshUserWithRolesAsync, recount other active Admins = 1
    P1->>DB: demote A, COMMIT
    P2->>DB: HR.Auth.LastActiveAdmin granted
    P2->>DB: sp_getapplock HR.Auth.AppUser.{B:N} Exclusive
    P2->>DB: LoadFreshUserWithRolesAsync, recount other active Admins = 0
    P2->>DB: ROLLBACK
    P2-->>P2: LastActiveAdminDeactivationMessage
```

Exactly one of the two last Admins is reduced. One active Admin remains.

### 12.10 Concurrent two-Admin deactivation across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 SetActive(AdminA, false)
    participant P2 as Process 2 SetActive(AdminB, false)
    participant DB as SQL Server

    P1->>DB: BEGIN SERIALIZABLE
    P1->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P1->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    P2->>DB: BEGIN SERIALIZABLE
    P2->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P2->>DB: wait HR.Auth.LastActiveAdmin Exclusive
    P1->>DB: sp_getapplock HR.Auth.AppUser.{A:N} Exclusive
    P1->>DB: LoadFreshUserWithRolesAsync, recount = 1, deactivate A, COMMIT
    P2->>DB: HR.Auth.LastActiveAdmin granted
    P2->>DB: sp_getapplock HR.Auth.AppUser.{B:N} Exclusive
    P2->>DB: LoadFreshUserWithRolesAsync, recount = 0, ROLLBACK
    P2-->>P2: LastActiveAdminDeactivationMessage
```

### 12.11 Admin mutation SaveChanges failure and rollback

```mermaid
sequenceDiagram
    participant A as AssignRolesAsync
    participant DB as SQL Server
    participant T as Borrowed tracker

    A->>T: live-tracker conflict check
    A->>T: snapshot and park
    A->>A: wait AdminMutationGate
    A->>DB: BEGIN SERIALIZABLE
    A->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    A->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    A->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    A->>DB: LoadFreshUserWithRolesAsync
    A->>DB: replace UserRole in tracker
    A->>DB: SaveChanges fails
    A->>DB: ROLLBACK
    A->>T: restore pre-call snapshot
    A->>A: release AdminMutationGate
    A-->>A: throw mapped failure
    Note over DB: roles unchanged
    Note over T: caller pending work restored
```

### 12.12 Login applock timeout

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    A->>DB: BEGIN SERIALIZABLE
    A->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    A->>DB: sp_getapplock HR.Auth.LastActiveAdmin Exclusive
    A->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    L->>DB: wait HR.Auth.AppUser.{id:N} Exclusive up to 5000 ms
    L->>DB: scalar sp_getapplock result = -1
    L->>DB: ROLLBACK
    L-->>L: login lock-timeout domain error
    A->>DB: deactivation continues and COMMITs
```

Timeout `-1` is not mapped to cancel and is not mapped through `THROW 50001`.

### 12.13 CreateInitialAdmin race across two processes

```mermaid
sequenceDiagram
    participant P1 as Process 1 CreateInitialAdmin
    participant P2 as Process 2 CreateInitialAdmin
    participant DB as SQL Server

    P1->>DB: BEGIN READ COMMITTED
    P1->>DB: sp_getapplock HR.Auth.InitialAdmin Exclusive
    P2->>DB: BEGIN READ COMMITTED
    P2->>DB: wait HR.Auth.InitialAdmin Exclusive
    P1->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P1->>DB: sp_getapplock HR.Auth.AppUserCreate Exclusive
    P1->>DB: re-check AppUsers empty
    P1->>DB: INSERT Role if needed, Admin AppUser, and UserRole in this same transaction
    P1->>DB: COMMIT
    P2->>DB: HR.Auth.InitialAdmin granted
    P2->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    P2->>DB: sp_getapplock HR.Auth.AppUserCreate Exclusive
    P2->>DB: re-check AppUsers empty
    P2->>DB: ROLLBACK
    P2-->>P2: users already exist
```

### 12.14 Same-entity pending conflict, caller transaction stays open

```mermaid
sequenceDiagram
    participant C as Borrowed caller
    participant A as SetActiveAsync(false)
    participant DB as SQL Server

    C->>DB: BEGIN caller transaction
    C->>C: mark target IsActive modified
    C->>A: SetActiveAsync(id, false)
    A->>A: live-tracker conflict check sees pending IsActive
    Note over A: park has not run
    A-->>C: same-entity conflict error
    Note over DB: no mutation write, no applock
    Note over C: caller transaction still open
    Note over C: pending IsActive still Modified
```

### 12.15 Hard delete with two linked users

```mermaid
sequenceDiagram
    participant H as HardDeleteAsync
    participant DB as SQL Server

    H->>H: DetectChanges, snapshot, park non-linked pending work
    H->>DB: BEGIN READ COMMITTED
    H->>DB: sp_getapplock HR.Employee.{E:N} Exclusive
    H->>DB: AsNoTracking SELECT AppUserId WHERE EmployeeId = E
    Note over H: linked ids A and C, A less than C
    H->>H: live-tracker conflict check on A and C
    H->>DB: sp_getapplock HR.Auth.AppUser.{A:N} Exclusive
    H->>DB: sp_getapplock HR.Auth.AppUser.{C:N} Exclusive
    H->>DB: AsNoTracking re-SELECT linked AppUserId set
    H->>DB: load employee graph and delete children
    H->>DB: DELETE Employee
    H->>DB: FK_AppUser_Employee SET NULL on A and C
    H->>DB: COMMIT
```

### 12.16 Hard delete versus login of a linked user

```mermaid
sequenceDiagram
    participant H as HardDeleteAsync
    participant L as LoginAsync
    participant DB as SQL Server

    H->>DB: BEGIN READ COMMITTED
    H->>DB: sp_getapplock HR.Employee.{E:N} Exclusive
    H->>DB: AsNoTracking SELECT AppUserId WHERE EmployeeId = E
    H->>H: live-tracker conflict check on linked users including U
    H->>DB: sp_getapplock HR.Auth.AppUser.{U:N} Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: BEGIN READ COMMITTED
    L->>DB: RoleCatalog protocol §3: AsNoTracking Role.Name with no hold, then HR.Auth.RoleCatalog Shared XOR Exclusive
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: wait HR.Auth.AppUser.{U:N} Exclusive
    H->>DB: re-verify linked set, DELETE Employee, SET NULL EmployeeId
    H->>DB: COMMIT
    L->>DB: HR.Auth.AppUser.{U:N} granted
    L->>DB: LoadFreshUserWithRolesAsync
    Note over L: EmployeeId is null; IsActive and roles unchanged
    L->>DB: UPDATE lockout / LastLoginAt
    L->>DB: COMMIT
```

### 12.17 CreateInitialAdmin is not the only bootstrap diagram; RoleCatalog exclusive seed during login

```mermaid
sequenceDiagram
    participant L as LoginAsync
    participant DB as SQL Server

    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: BEGIN READ COMMITTED
    L->>DB: AsNoTracking SELECT Role.Name (no RoleCatalog hold)
    Note over L: catalog incomplete
    L->>DB: sp_getapplock HR.Auth.RoleCatalog Exclusive
    Note over L: Shared was never held; no conversion
    L->>DB: re-read Role catalog
    L->>DB: INSERT missing Role rows
    L->>DB: AsNoTracking scalar SELECT AppUserId by Username
    L->>DB: sp_getapplock HR.Auth.AppUser.{id:N} Exclusive
    L->>DB: LoadFreshUserWithRolesAsync
    L->>DB: COMMIT
```

---

## 13. Lock acquisition diagram

```mermaid
flowchart TD
    start[Writer starts] --> which{Which writer?}

    which -->|LoginAsync| loginLookup[AsNoTracking scalar SELECT AppUserId by Username]
    loginLookup --> loginFound0{Id found?}
    loginFound0 -->|yes| loginConflict{Live-tracker conflict on that id?}
    loginFound0 -->|no| loginPark[Snapshot and park]
    loginConflict -->|yes| reject[Throw conflict. No park. No applock. Caller pending unchanged.]
    loginConflict -->|no| loginPark
    loginPark --> loginTx[BEGIN READ COMMITTED or join]
    loginTx --> catL[2 RoleCatalog protocol: unlocked read then Shared XOR Exclusive]
    catL --> lookup2[AsNoTracking scalar SELECT AppUserId by Username]
    lookup2 --> found{Row found?}
    found -->|no| endTx[COMMIT or ROLLBACK owned transaction]
    found -->|yes| l5login[6 HR.Auth.AppUser.id Exclusive]
    l5login --> rereadL[LoadFreshUserWithRolesAsync and LoginPolicy]
    rereadL --> dmlL[7 UPDATE lockout columns]
    dmlL --> endTx

    which -->|Admin-reducing mutation| adminConflict{Live-tracker same-entity conflict?}
    adminConflict -->|yes| reject
    adminConflict -->|no| adminPark[Snapshot and park]
    adminPark --> gate[AdminMutationGate in-process]
    gate --> adminTx{Caller already owns a transaction?}
    adminTx -->|no| adminBegin[BEGIN SERIALIZABLE]
    adminTx -->|yes| adminJoin[Join only if SERIALIZABLE. Do not commit caller transaction.]
    adminBegin --> catA[2 RoleCatalog protocol: unlocked read then Shared XOR Exclusive]
    adminJoin --> catA
    catA --> l3[3 HR.Auth.LastActiveAdmin Exclusive]
    l3 --> l5admin[6 HR.Auth.AppUser.id Exclusive]
    l5admin --> recount[LoadFreshUserWithRolesAsync, recount, reject or write]
    recount --> dmlA[7 UPDATE or DELETE AppUser / UserRole]
    dmlA --> endTx

    which -->|Reset / Rename / Reactivate / Create| liveConflict{Live-tracker same-entity conflict?}
    liveConflict -->|yes| reject
    liveConflict -->|no| park[Snapshot and park]
    park --> ownTx{Caller already owns a transaction?}
    ownTx -->|no| begin[BEGIN explicit transaction at the operation isolation]
    ownTx -->|yes| join[Join caller transaction. Do not commit it.]
    begin --> which2{Which of those writers?}
    join --> which2

    which2 -->|CreateInitialAdminAsync| l1[1 HR.Auth.InitialAdmin Exclusive]
    l1 --> cat1[2 RoleCatalog protocol: unlocked read then Shared XOR Exclusive]
    cat1 --> l4a[4 HR.Auth.AppUserCreate Exclusive]
    l4a --> recheck[Re-check AppUsers empty]
    recheck --> dml1[7 INSERT Role if needed, AppUser, and UserRole]
    dml1 --> endTx

    which2 -->|CreateUserAsync| catC[2 RoleCatalog protocol: unlocked read then Shared XOR Exclusive]
    catC --> l4b[4 HR.Auth.AppUserCreate Exclusive]
    l4b --> empLink{employeeId set?}
    empLink -->|yes| lEmpC[5 HR.Employee.EmployeeId Exclusive]
    empLink -->|no| dmlC[7 INSERT AppUser and UserRole]
    lEmpC --> dmlC
    dmlC --> endTx

    which2 -->|Reset / Rename / Reactivate| l5row[6 HR.Auth.AppUser.id Exclusive]
    l5row --> freshR[ReloadAsync AppUser]
    freshR --> dmlR[7 UPDATE AppUser columns]
    dmlR --> endTx

    which -->|EnsureRolesAsync| ensPark[Snapshot and park]
    ensPark --> ensTx[BEGIN READ COMMITTED or join]
    ensTx --> obsE[Unlocked AsNoTracking Role.Name read]
    obsE --> completeE{Catalog complete?}
    completeE -->|yes| endTx
    completeE -->|no| l2xE[2 HR.Auth.RoleCatalog Exclusive then INSERT Role]
    l2xE --> endTx

    which -->|HardDeleteAsync| hdPark[Snapshot. Park non-linked pending work]
    hdPark --> hdTx[BEGIN READ COMMITTED or join]
    hdTx --> lEmpH[5 HR.Employee.EmployeeId Exclusive]
    lEmpH --> disc[AsNoTracking discover linked AppUserId set]
    disc --> hdConflict{Live-tracker conflict on linked users?}
    hdConflict -->|yes| reject
    hdConflict -->|no| lUsers[6 HR.Auth.AppUser.id Exclusive in ascending Guid order]
    lUsers --> verify{Re-discovered set identical?}
    verify -->|no| retryH[ROLLBACK owned transaction and retry HardDelete from Employee lock]
    verify -->|yes| dmlH[7 employee graph DML, DELETE Employee, FK SET NULL]
    dmlH --> endTx
    retryH --> hdTx

    endTx --> release[Transaction-owned applocks release]
```

Acquisition is strictly top-down by resource number. `HR.Auth.RoleCatalog` is entered once per transaction, in one mode. Release happens only when the owning transaction commits or rolls back. `AdminMutationGate` is acquired before the SQL transaction on admin-reducing mutations and released after commit or rollback. It is not an applock and does not cross processes.

---

## 14. Deadlock and blocking analysis

These interleavings are reasoned from baseline code and SQL Server lock rules. They were **not** executed on SQL Server.

Notation: `X` exclusive applock, `S` shared applock.

### 14.1 Proof of applock deadlock freedom

**Claim.** If every participating writer acquires catalog locks only in the §4 order, and never converts `HR.Auth.RoleCatalog` Shared to Exclusive, then the wait-for graph of applocks is acyclic.

**Proof.**

1. Assign each catalog resource the numeric order in §2.2 / §4. Order-6 resources are themselves totally ordered by ascending `AppUserId`.
2. Each participating writer requests a strictly increasing subsequence of that order. §4 tables list those subsequences. Hard delete requests order 5 then order 6 ids in ascending order. Login requests order 2 then at most one order-6 id. Admin-reducing mutations request 2, then 3, then 6. Create requests 2, then 4, then optionally 5. Initial admin requests 1, then 2, then 4.
3. A cycle in a wait-for graph of exclusive/shared locks requires some transaction to wait for a resource whose order is less than or equal to a resource it already holds, or two transactions to request the same pair in opposite order.
4. Opposite-order pairs cannot occur: every writer uses the same total order.
5. RoleCatalog conversion cannot occur: §3 forbids holding Shared and later requesting Exclusive on `HR.Auth.RoleCatalog` in the same transaction. Two Shared holders are compatible. Exclusive waits for Shared holders and vice versa, always at order 2, before any higher lock.
6. Multiple order-6 locks are requested in one global `Guid` order, so two hard deletes, or a hard delete and another multi-user holder, cannot form an AppUser cycle.
7. Nested calls that would request a lower order after a higher held order are refused by the ledger (§10.4). They do not enter the wait-for graph.
8. Transaction-owned applocks release together at commit/rollback, so a waiter never observes a partial reverse release order.

Therefore no applock cycle exists among participating writers.

### 14.2 Residual engine blocking (not an applock cycle)

**D1.** Login holds `HR.Auth.AppUser.{id:N}` X. Admin holds `HR.Auth.LastActiveAdmin` X and waits on that per-user lock. Login does not request `HR.Auth.LastActiveAdmin`. Blocking, no cycle.

**D2.** Login of Admin B while Admin A is demoted. Admin holds `SERIALIZABLE` recount range locks. Login of B may wait on a row lock. No applock cycle. Residual engine blocking lasts until the admin transaction commits. Login may fail closed on its 5-second timeout.

**D3.** Complete-catalog login and admin mutations take `HR.Auth.RoleCatalog` Shared after an unlocked observation. Shared locks are compatible. A seeder that needs Exclusive waits at order 2. No Shared-to-Exclusive upgrade occurs.

**D4.** Two creates of the same username take `HR.Auth.AppUserCreate` X. The loser re-checks. `UQ_AppUser_Username` remains the barrier.

**D5.** Create Admin concurrent with last-admin deactivation. Create does not take `HR.Auth.LastActiveAdmin`. Deactivation does not take `HR.Auth.AppUserCreate`. At least one Admin remains. Conservative rejection of a sole-Admin deactivation is allowed.

**D6.** Reset versus login of the same user. Both take `HR.Auth.AppUser.{id:N}` X. The second fresh-loads.

**D7.** Delete versus display-name update. Both take `HR.Auth.AppUser.{id:N}` X before DML. The waiter fresh-loads and finds no row or the updated name.

**D8.** Hard delete versus login of a linked user. Hard delete holds Employee X and the linked AppUser X locks. Login waits on the AppUser lock. Login does not request the Employee lock. No cycle.

**D9.** Hard delete versus `CreateUserAsync` with the same `employeeId`. Both request `HR.Employee.{EmployeeId:N}` X. Create requests it after AppUserCreate. Hard delete requests it first among its locks. One waits. No cycle.

**D10.** Engine deadlocks can still occur if direct SQL takes row locks in another order. Participating code retries a bounded number of times on SQL `1205` and applock `-3`, then fails closed. Last-admin domain rejections are not retried.

### 14.3 Baseline hazards this revision closes

| Id | Baseline hazard | Closure |
| --- | --- | --- |
| B1 | Login updates the same row an admin mutation is writing, with no applock | Per-user X lock plus genuine refresh |
| B2 | Login updates a different Admin that the recount scans | Residual D2 wait accepted; last-admin invariant unchanged |
| B3 | Reset races login lockout | Per-user X lock plus genuine refresh |
| B4 | Reactivation races deactivation | Per-user X lock plus genuine refresh |
| B5 | Display-name or password write races delete | Per-user X lock before DML |
| B6 | User insert races a serializable recount | `HR.Auth.AppUserCreate` plus unique username |
| B7 | Two seeders compute the same `nextId` | RoleCatalog Exclusive when inserting |
| B8 | Two processes; login and non-gated writers take no last-admin lock | Database-scoped applocks |
| B9 | Joined non-serializable last-admin recount | Refused (§10.2) |
| B10 | Hard delete `SET NULL` without auth applocks | Employee lock plus all linked AppUser locks |
| B11 | Login evaluates a tracked pre-lock snapshot | Untracked id lookup plus post-lock fresh load |

---

## 15. Race matrix

| Id | Writers | Baseline / previous-design hazard | This revision | Locks |
| --- | --- | --- | --- | --- |
| R01 | Login ×2 same user | Lost update on `FailedAttemptCount` | Per-user X, fresh load, write | RoleCatalog; AppUser.{id} X; `READ COMMITTED` |
| R02 | Login ×2 different users | Independent rows; role-seed race | Parallel user locks; RoleCatalog protocol | RoleCatalog as needed |
| R03 | Login + AssignRoles same user | Stale roles / wait / `1205` | Both take AppUser.{id}; login fresh-loads roles | Admin: RoleCatalog, LastActiveAdmin, AppUser.{id} |
| R04 | Login + AssignRoles different users | Recount range wait | Login stays off LastActiveAdmin; residual wait accepted | Admin `SERIALIZABLE` |
| R05 | Login + deactivate same user | Login success from stale `IsActive = true` | Fresh load after lock | AppUser.{id} X |
| R06 | Login + deactivate last Admin | Deactivation rejected; login may block | Last-admin rule unchanged | LastActiveAdmin + AppUser.{id} |
| R07 | Login + reactivate same user | Stale Inactive | Fresh load after lock | AppUser.{id} X |
| R08 | Login + delete same user | Login writes a disappearing row | Loser fresh-loads missing row → InvalidCredentials / not-found | LastActiveAdmin + AppUser.{id} |
| R09 | Login + reset same user | Lost update password vs lockout | Per-user X, fresh password and lockout | AppUser.{id} X |
| R10 | Login + display name same user | Row-lock wait | Targeted lockout update plus per-user lock | AppUser.{id} X |
| R11 | Login + combined role/name save | Combination of R03 and R10 | Combined save under last-admin and per-user locks | LastActiveAdmin + AppUser.{id} |
| R12 | Login + create | Role-seed race | RoleCatalog protocol; create takes AppUserCreate | RoleCatalog; AppUserCreate |
| R13 | Login + EnsureRoles | Duplicate `RoleId` | Exclusive catalog lock when inserting | RoleCatalog X |
| R14 | Login + initial admin on empty table | Login of missing user | InvalidCredentials; bootstrap serialized | InitialAdmin X |
| R15–R21 | Last-admin pairs | Baseline last-admin lock serializes in-process; cross-process depends on applock | Keep LastActiveAdmin + SERIALIZABLE; add RoleCatalog and per-user lock | LastActiveAdmin X |
| R22 | Reactivate + deactivate same user | Lost update on `IsActive` | Per-user X, fresh load | AppUser.{id} X |
| R23 | Reactivate + last-admin deactivate other Admin | Conservative reject possible | Never zero Admins | Deactivation LastActiveAdmin; reactivation AppUser.{id} |
| R24–R28 | Reactivate / reset / rename versus delete or assign | Lost update or lock inversion | Per-user X before DML | AppUser.{id} X |
| R29 | Create ×2 same username | Check-then-insert | AppUserCreate X plus unique index | AppUserCreate X |
| R30 | Create Admin + last-admin deactivation | Insert versus recount | Conservative reject allowed; never zero Admins | LastActiveAdmin; AppUserCreate |
| R31 | Create + login of the new username | Login before insert commit | Fail-closed InvalidCredentials | Create AppUserCreate |
| R32–R33 | Initial admin ×2 | Two empty-table inserts | InitialAdmin X and empty re-check in one transaction | InitialAdmin X |
| R34 | Initial admin + CreateUser | Borrowed create on empty table | Locked emptiness check; after any insert, initial admin fails | InitialAdmin; AppUserCreate |
| R35–R36 | EnsureRoles races | Duplicate `RoleId` / serializable role read | RoleCatalog protocol, no conversion | RoleCatalog |
| R37–R39 | Borrowed pending same-entity / last-admin | Park/restore overwrite | Live conflict check then rebase | Tracker rules §11 |
| R40 | Admin mutation joins `READ COMMITTED` | Weak recount | Refused unless SERIALIZABLE | §10.2 |
| R41 | Hard delete + any writer of a linked user | FK `SET NULL` outside catalog; multiple users | Employee X, all linked AppUser X sorted, re-verify | Employee.{E}; AppUser.{ids} |
| R42 | Direct SQL deactivate last Admin | Bypasses AuthService | Out of scope for supported APIs | None |
| R43 | Last-admin applock timeout | Baseline maps every 50001 to one message | Scalar `-1` → last-admin lock-timeout message | LastActiveAdmin 15 s |
| R44 | Login holds per-user lock; admin waits past 15 s | n/a at baseline | Admin times out, fail closed | AppUser.{id} 15 s on admin path |
| R45 | Login + demotion + deactivation, last two Admins | Deadlock / last-admin race | Last-admin pair queues on LastActiveAdmin; login queues on per-user locks | §4 hierarchy |
| R46 | Process crash after applock, before commit | Connection drop rolls back | Transaction-owned applock releases | Transaction owner |
| R47 | UsersPage overlapping clicks | Process gate serializes last-admin clicks | Keep gate as optimization | Gate + applocks |
| R48 | Bootstrap UI stale `HasUsersAsync` | Double insert | Locked emptiness re-check | InitialAdmin X |
| R49 | Login username reassigned | Authenticate wrong tracked user | Fresh load; username mismatch → InvalidCredentials | AppUser.{id} X |
| R50 | Hard delete vs create with same EmployeeId | New link escapes discovery | Create takes Employee X; hard delete re-verifies | Employee.{E} X |
| R51 | Two hard deletes, overlapping linked users | Unordered multi-row locks | Ascending AppUserId order | AppUser ids sorted |
| R52 | Applock cancel `-2` | Collapsed into 50001 | `OperationCanceledException` | §5.3 |
| R53 | Applock `-999` | Collapsed into 50001 | Non-retryable configuration error | §5.3 |

---

## 16. Direct SQL boundary

Supported application APIs are the participating writers in §4. The following are outside that contract:

- Ad-hoc `UPDATE AppUser SET IsActive = 0` or role deletes that can remove the last Admin.
- Direct `INSERT` of `AppUser` / `UserRole` / `Role`.
- Direct `DELETE Employee` that fires `FK_AppUser_Employee`.
- Manual `Role` rename or delete.
- Script re-seed.

This design does not claim that direct SQL is serialized by the applock catalog. Direct SQL can still block participating writers, deadlock with them, or break the Last Active Admin invariant. Operators must not use direct SQL as a substitute for `AuthService` or `EmployeeService.HardDeleteAsync`.

---

## 17. SQLite / offline limitations

SQLite has no `sp_getapplock`. The helper skips the T-SQL batch when `IsSqlServer()` is false.

| Offline SQLite tests **can** verify | Offline SQLite tests **cannot** prove |
| --- | --- |
| Process-gate ordering and in-process mutual exclusion | SQL Server `sp_getapplock` grant `0`/`1`, timeout `-1`, cancel `-2`, deadlock victim `-3`, parameter error `-999` |
| Explicit transactions and last-admin recount on SQLite | Cross-process SQL Server applock release on commit, rollback, or session kill |
| Tracker conflict-before-park, rebase restore, and borrowed join refusal | SQL Server `SERIALIZABLE` range locks, `1205`, or RCSI interaction |
| Untracked login lookup and `ReloadAsync` / detach refresh against SQLite | SQL Server lock waits between two OS processes |
| Empty-table bootstrap under a process bootstrap gate | Two-process `CreateInitialAdminAsync` on SQL Server |
| Hard-delete discovery of multiple linked users and sorted process gates | SQL Server FK `ON DELETE SET NULL` lock waits against login |
| Source-order assertions for lock sequence | That a passing SQLite suite means production SQL Server locking is correct |

A green SQLite run is necessary for tracker and invariant behavior. It is not evidence that SQL Server applocks work. Live SQL Server proof remains **NOT RUN** until a disposable catalog is authorized. Never use `Personnel`.

---

## 18. Testability plan

Implementation is a later task. Tests below are the acceptance plan for that task. This design commit runs none of them.

### 18.1 Offline behavioral tests (SQLite)

1. Existing last-admin recount tests stay green. Last-admin rejection messages remain exactly the baseline strings 13–15.
2. Same-entity scenarios: conflict on overlapping columns; rebase of non-overlapping `DisplayName` during login; pending `Deleted` conflict; later caller save does not overwrite mutation-written columns.
3. Conflict detection observes pending `IsActive` **before** park. A test that parks first must fail the source-order assertion.
4. Login lookup does not attach `AppUser` (tracker count unchanged after discovery).
5. After a concurrent deactivation committed on a second context, login returns Inactive. This proves refresh on SQLite. It does not prove SQL Server applocks.
6. Login of a deleted user returns InvalidCredentials.
7. Two-context login versus reset of the same user: final password and lockout fields match one serial order under process gates.
8. Initial-admin A1–A3: two concurrent calls, different usernames, empty SQLite file, exactly one success; same username, exactly one success; call after a user exists, existing error.
9. Hard delete of an employee linked to two users clears both `EmployeeId` values. Process gates are acquired in ascending `AppUserId` order.
10. Joined last-admin mutation on a non-serializable transaction is refused.
11. Source-order tests assert §4 lock order, RoleCatalog single-mode acquisition, conflict-before-park, and scalar applock capture with no `THROW 50001`. Source-order tests do not replace behavioral tests.
12. Lock-mapping tests classify captured integers `0`, `1`, `-1`, `-2`, `-3`, and `-999` without collapsing cancel into timeout. These tests construct the integer results. They do not execute `sp_getapplock`.

### 18.2 Isolated SQL Server integration tests — **NOT RUN**

Use a disposable catalog, never `Personnel`. Required before treating an implementation as production-ready:

1. Live grant `0`/`1`, timeout `-1`, cancel `-2` if injectable, and release on commit and rollback for every catalog resource.
2. Two processes demote or deactivate the last two Admins. Exactly one succeeds. One active Admin remains.
3. Login concurrent with deactivation of the same user. Final `IsActive` and lockout fields match a serial order. Login cannot succeed from a stale active flag.
4. Login concurrent with `AssignRolesAsync` of the same user. `CurrentUser` roles match the post-lock fresh load.
5. Login concurrent with password reset. No lost update.
6. Delete concurrent with login. Loser sees a missing row.
7. Hard delete of an employee linked to two users, concurrent with login of each user. `EmployeeId` is null afterwards. Roles and `IsActive` stay intact. No participating writer authenticates from a pre-lock snapshot.
8. Hard delete concurrent with `CreateUserAsync` that sets the same `EmployeeId`. The new link does not escape the Employee lock.
9. Two processes call `CreateInitialAdminAsync` on an empty table. Exactly one Admin exists.
10. Applock timeout on `HR.Auth.LastActiveAdmin` and on `HR.Auth.AppUser.{id:N}` returns the distinct timeout messages, not cancel, and not a collapsed 50001.
11. Deadlock victim retry, then fail closed.
12. Kill a session that holds `HR.Auth.LastActiveAdmin`. The waiter proceeds. Uncommitted work is gone.
13. Scalar batch returns `-999` for an illegal `@LockMode` in a dedicated helper test.

SQL opt-in remains off until that environment is authorized.

### 18.3 What this design commit did not run

- SQL Server, LocalDB, `Personnel`
- Live applocks
- Two OS processes
- WPF `LoginWindow` / `UsersPage`
- `dotnet test`

---

## 19. Implementation stages and rollback

This design commit changes no source. Each later stage is a separate future commit.

**Stage 0 — this document.** Rollback: revert the docs commit.

**Stage 1 — scalar applock helper, explicit transactions, same-entity conflict-before-park and rebase, last-admin path unchanged in meaning.** Ship tracker rules here so I-07 cannot reopen. Keep `HR.Auth.LastActiveAdmin`. Replace `THROW 50001` collapse with §5. Rollback: revert Stage 1. Baseline last-admin helper remains.

**Stage 2 — per-user locks, login untracked lookup, genuine refresh, reset/rename/reactivate/admin existing-row writers.** Rollback: revert Stage 2 only. Stage 1 last-admin and tracker protection remain.

**Stage 3 — RoleCatalog single-mode protocol, AppUserCreate, CreateUser Employee lock.** Rollback: revert Stage 3. Unique constraints still protect username and role name.

**Stage 4 — InitialAdmin lock, one transaction covering emptiness, role seed, user insert, and UserRole insert, SQLite bootstrap gate.** Rollback: revert Stage 4. Empty-table race returns.

**Stage 5 — HardDeleteAsync catalog participation, Employee lock, sorted multi-user locks, re-verify loop.** Rollback: revert Stage 5. Hard delete returns to baseline FK `SET NULL` without applocks. Do not roll back Stage 1 last-admin protection.

**Stage 6 — CancellationToken on coordinated APIs, distinct timeout/cancel/deadlock messages, bounded retry.** Do not enable `EnableRetryOnFailure` until every explicit transaction is wrapped in `CreateExecutionStrategy().ExecuteAsync`. Rollback: revert Stage 6.

**Stage 7 — Isolated SQL Server proof on a disposable catalog.** No production deploy until this stage passes.

Rollback rules: revert application code only; no down-migration; never disable `HR.Auth.LastActiveAdmin` or the last-admin recount to roll back a later stage; transaction-owned applocks disappear when the process stops.

---

## 20. Traceability matrix (Morgan review `f37f832c5390ed148bc7f806a1bb5f12e6dd0a34`)

| ID | Severity | Resolution in this revision |
| --- | --- | --- |
| B-01 | Blocker | §6 and §7: login discovers `AppUserId` with `AsNoTracking` scalar projection and creates no tracked entity. After the per-user lock, `LoadFreshUserWithRolesAsync` detaches `UserRole` rows, `ReloadAsync`s a tracked `AppUser` or loads a fresh graph, and reloads roles. `LoginPolicy`, password, `IsActive`, and `CurrentUser` roles are evaluated only from that post-lock graph. Admin first tracking load stays after locks and uses the same refresh if the borrowed tracker already holds the row. Diagrams 12.1–12.3 and 12.7–12.8 show untracked lookup and fresh load. |
| B-02 | Blocker | §8: `HardDeleteAsync` joins the catalog in the first implementation. It locks `HR.Employee.{EmployeeId:N}` and every linked `HR.Auth.AppUser.{id:N}` before `DELETE Employee`. The “every existing-row writer” claim now includes hard delete. Direct SQL remains a listed non-participant (§2.3, §16). |
| I-01 | Important | §8.3–§8.4: discovery loads **all** `AppUserId` values whose `EmployeeId` matches. Locks are acquired in ascending `Guid` order. Diagram 12.15 shows two linked users. |
| I-02 | Important | §3: completeness is observed with an unlocked `AsNoTracking` read. The transaction then takes Shared **or** Exclusive, never both. Shared-to-Exclusive conversion is forbidden. Incomplete-catalog Shared grant that is still incomplete fails closed and does not convert. |
| I-03 | Important | §12 and §13: every admin diagram and the lock flowchart include the RoleCatalog protocol before `HR.Auth.LastActiveAdmin`. Resource names, modes, and order match §2 and §4. |
| I-04 | Important | §5: the T-SQL batch returns `@lockResult` as a scalar. It does not `THROW 50001`. C# classifies `0`, `1`, `-1`, `-2`, `-3`, and `-999` separately. Cancel and timeout use different exceptions and messages. |
| I-05 | Important | §5.5: coordinated APIs gain `CancellationToken`. Cancel is defined as applock `-2`, token cancellation, or SQL cancel classification. `-2` is never mapped to `LastActiveAdminLockFailedMessage`. |
| I-06 | Important | §11.2: auth conflict detection runs on the live tracker before `Park`, for login and every borrowed auth write. Hard delete discovers linked users under the Employee lock, then conflict-checks those users on the live tracker before parking them. Diagram 12.14 shows auth conflict with no park and no applock. Diagram 12.15 shows hard-delete conflict check after discovery and before AppUser locks. |
| I-07 | Important | §11.5 and §19 Stage 1: same-entity conflict/rebase ships with or before the first writer that reloads and saves a tracked `AppUser`. |
| I-08 | Important | §10.2: a joined last-admin mutation is refused unless the session isolation is `SERIALIZABLE`. Production factory UI never joins. |
| I-09 | Important | §9.4: one explicit transaction covers emptiness re-check, role seed, user insert, and `UserRole` insert. Inner saves join that transaction and do not commit it. Diagram 12.13 states the single transaction. |
| I-10 | Important | §2.3: ownership is restated as participating catalog writers only. Non-participants are direct SQL, script seed, and any path that skips the catalog. Hard delete is a participant. |
| I-11 | Important | §10.3: mixed borrowed `EmployeeService` / `AuthService` join and isolation rules are specified, including last-admin refusal on hard-delete `READ COMMITTED` and ledger refusal of nested lock-order inversions. |
| D-01 | Deferred | Cross-process SQL Server proof remains **NOT RUN** (§18.2). This revision does not claim it has been executed. |
| D-02 | Deferred | C# ordinal `Admin` matching versus SQL collation remains documented. Role seed stays canonical `AppRoles.All`. |
| D-03 | Deferred | Session roles stay a snapshot after `AuthSession.SignIn`. Separate session-refresh task. |
| D-04 | Deferred | Direct SQL remains outside the supported API contract (§16). |
| D-05 | Deferred | `LoginWindow` still names `LastPersonnel.sql`; schema citations in this document come from `HR/DB/DbScript.sql`. |
| D-06 | Deferred | `EnableRetryOnFailure` stays off until execution-strategy wrapping exists (§19 Stage 6). |
| D-07 | Deferred | `AdminMutationGate` wait uses `CancellationToken` in Stage 6. A numeric gate timeout remains optional and is not required for cross-process safety. |
| D-08 | Deferred | Resource-name format is frozen in §2.1: `Guid.ToString("N")`, lowercase, invariant. Collation comparison is documented. |

---

## 21. Alternatives considered

| Alternative | Verdict |
| --- | --- |
| Global Exclusive applock for every auth write | Rejected. Login would queue behind every admin write. |
| Row `UPDLOCK, HOLDLOCK` only | Rejected as the sole mechanism. Last-admin is a predicate. EF LINQ does not emit those hints by default. |
| `rowversion` on `AppUser` | Rejected. Schema change; does not serialize last-admin phantoms. |
| Triggers / indexed views | Rejected. Schema and deployment change. |
| Process `SemaphoreSlim` only | Rejected as the cross-process guarantee. |
| Leave `HardDeleteAsync` outside the catalog and retract the every-writer claim | Rejected for this revision. The task requires covering every AppUser affected by FK `SET NULL` inside the serialization protocol. |
| RoleCatalog Shared then convert to Exclusive | Rejected. Conversion deadlocks. |
| Keep `IF @lockResult < 0 THROW 50001` | Rejected. Collapses timeout, cancel, deadlock victim, and parameter error. |
| Hierarchical transaction-owned applocks, genuine EF refresh, hard-delete participation, scalar lock results | **Selected.** |

---

## 22. Explicitly remaining risks

1. SQL Server runtime is unproven. Cross-process applocks, login-versus-admin waits, hard-delete waits, and initial-admin races remain **NOT RUN**.
2. This document is unimplemented. Baseline `92915033` still has the writer gaps in §1.
3. Direct SQL can still remove the last active Admin or insert extra users.
4. `EnableRetryOnFailure` remains off.
5. Session roles are not refreshed after demotion.
6. A borrowed caller can still `SaveChangesAsync` a pending delete of an unrelated Admin after parking hid that delete from a different mutation. The last-admin API is not on that save path. Callers must not save a pending last-Admin delete without the last-admin API.
7. WPF interactive runtime was not executed.
8. Manual `Role` rename or delete remains outside the application.

None of these remaining items is a reason to weaken the Last Active Admin recount, the last-admin applock, or the fail-closed rejection messages.

---

## 23. Diagram / prose consistency audit

The following statements are identical in the catalog table (§2.2), writer table (§4), sequences (§7–§9), Mermaid sequences (§12), and flowchart (§13):

1. Numeric order is InitialAdmin, RoleCatalog, LastActiveAdmin, AppUserCreate, Employee.{EmployeeId:N}, AppUser.{AppUserId:N} ascending, then engine DML.
2. RoleCatalog is observed unlocked, then taken Shared **or** Exclusive, never converted.
3. Login takes RoleCatalog then AppUser.{id} and never LastActiveAdmin.
4. Admin-reducing mutations take RoleCatalog, then LastActiveAdmin, then AppUser.{id}.
5. Hard delete takes Employee.{EmployeeId:N}, then every linked AppUser.{id} in ascending order, then DML.
6. Create with `employeeId` takes RoleCatalog, AppUserCreate, then Employee.{EmployeeId:N}.
7. Every applock is `@LockOwner = N'Transaction'`.
8. Applock results are scalar integers, not `THROW 50001`.
9. Login discovery is untracked; post-lock state is a genuine refresh.
10. Auth conflict detection precedes park. Hard delete discovers linked users under `HR.Employee.{EmployeeId:N}`, then conflict-checks those users on the live tracker before parking them and before `HR.Auth.AppUser.{id:N}` acquisition.

If a later implementation finds any diagram arrow that acquires a lock out of this order, the diagram is wrong and must be corrected before code is written.
