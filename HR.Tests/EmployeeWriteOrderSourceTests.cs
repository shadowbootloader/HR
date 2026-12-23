namespace HR.Tests;

/// <summary>
/// Offline source-order proofs for Option B. These tests do not execute SQL
/// and do not prove collaborator invocation. Isolated SQL Server tests remain
/// gated by DiLifetimeSql and were not run in this task.
/// </summary>
public class EmployeeWriteOrderSourceTests
{
    [Fact]
    public void CreateAsync_BeginsTransaction_BeforeDocumentSync_AndKeepsAssessmentInside()
    {
        var body = MethodBody("CreateAsync");

        var begin = IndexOf(body, "BeginTransactionAsync");
        var add = IndexOf(body, "Db.Employees.Add(employee)");
        var sync = IndexOf(body, "SyncEmployeeAsync");
        var save = IndexOf(body, "SaveChangesAsync");
        var assessment = IndexOf(body, "RecordSelfAssessmentAsync");
        var commit = IndexOf(body, "CommitAsync");

        Assert.True(begin < add, "CreateAsync must begin the transaction before adding the employee.");
        Assert.True(add < sync, "CreateAsync must add the employee before document synchronization so tracking and FK order stay intact.");
        Assert.True(sync < save, "CreateAsync must synchronize documents before SaveChanges.");
        Assert.True(save < assessment, "CreateAsync must save the employee graph before recording self-assessment.");
        Assert.True(assessment < commit, "CreateAsync must record self-assessment before commit.");
        Assert.Contains("await using var tx", body);
    }

    [Fact]
    public void UpdateAsync_BeginsTransaction_BeforeDocumentSync_AndKeepsAssessmentInside()
    {
        var body = MethodBody("UpdateAsync");

        var replaceFiles = IndexOf(body, "ReplaceChildren(existing.PersonFiles, employee.PersonFiles");
        var begin = IndexOf(body, "BeginTransactionAsync");
        var sync = IndexOf(body, "SyncEmployeeAsync");
        var save = IndexOf(body, "SaveChangesAsync");
        var assessment = IndexOf(body, "RecordSelfAssessmentAsync");
        var commit = IndexOf(body, "CommitAsync");

        Assert.True(replaceFiles < begin, "UpdateAsync must attach PersonFile rows before the transaction so sync rewrites the tracked instances.");
        Assert.True(begin < sync, "UpdateAsync must begin the transaction before document synchronization.");
        Assert.True(sync < save, "UpdateAsync must synchronize documents before SaveChanges.");
        Assert.True(save < assessment, "UpdateAsync must save the employee graph before recording self-assessment.");
        Assert.True(assessment < commit, "UpdateAsync must record self-assessment before commit.");
        Assert.Contains("SyncEmployeeAsync(Db, existing)", body);
    }

    [Fact]
    public void HardDeleteAsync_BeginsTransaction_BeforeReads_AndCommitsAfterSaveChanges()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));
        var start = source.IndexOf("private static async Task<bool> HardDeleteOnceAsync", StringComparison.Ordinal);
        Assert.True(start >= 0, "HardDeleteOnceAsync was not found.");
        var next = source.IndexOf("private static bool SameIdSet", start, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound HardDeleteOnceAsync.");
        var body = source[start..next];

        var conflict = IndexOf(body, "ThrowIfHardDeleteConflict");
        var parkUsers = IndexOf(body, "ParkUsers");
        var begin = IndexOf(body, "BeginTransactionAsync");
        var employeeLock = IndexOf(body, "AcquireEmployeeAsync");
        var discover = IndexOf(body, "DiscoverLinkedUserIdsAsync");
        var userLocks = IndexOf(body, "AcquireAppUsersAscendingAsync");
        var load = IndexOf(body, "db.Employees");
        var removeDocuments = IndexOf(body, "RemoveEmployeeAsync");
        var save = IndexOf(body, "SaveChangesAsync");
        var commit = LastIndexOf(body, "CommitAsync");

        Assert.True(conflict < begin, "HardDeleteAsync must conflict-check candidate AppUsers before the transaction.");
        Assert.True(begin < employeeLock, "HardDeleteAsync must acquire the employee lock inside the transaction.");
        Assert.True(employeeLock < discover, "HardDeleteAsync must discover linked users after the employee lock.");
        Assert.True(discover < userLocks, "HardDeleteAsync must lock linked AppUsers after discovery.");
        Assert.True(userLocks < parkUsers, "HardDeleteAsync must not park AppUser rows before locks and re-verify.");
        Assert.True(parkUsers < load, "HardDeleteAsync must begin the transaction before loading the employee graph.");
        Assert.True(load < removeDocuments, "HardDeleteAsync must load the employee before removing document rows.");
        Assert.True(removeDocuments < save, "HardDeleteAsync must stage document removal before SaveChanges.");
        Assert.True(save < commit, "HardDeleteAsync must commit only after SaveChanges succeeds.");
        Assert.Contains("if (employee == null)", body);
    }

    [Fact]
    public void DepartmentService_WriteOrder_UsesOneTransactionBeforeLogoCompensation()
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "DepartmentService.cs"));
        Assert.Contains("BeginTransactionAsync", source);
        Assert.Contains("await Documents.SyncDepartmentLogoAsync(Db, department);", source);
        Assert.Contains("FileConsistencyScope.EnterFor(Db, ownsTransaction)", source);

        var create = DepartmentMethodBody(source, "public async Task<Department> CreateAsync(Department department)");
        var begin = create.IndexOf("BeginTransactionAsync", StringComparison.Ordinal);
        var add = create.IndexOf("Db.Departments.Add(department)", StringComparison.Ordinal);
        var firstSave = create.IndexOf("SaveChangesAsync", StringComparison.Ordinal);
        var sync = create.IndexOf("SyncDepartmentLogoAsync", StringComparison.Ordinal);
        var commit = create.IndexOf("CommitAsync", StringComparison.Ordinal);
        var succeed = create.IndexOf("files.Succeed()", StringComparison.Ordinal);
        Assert.True(begin >= 0 && add > begin, "CreateAsync must begin the transaction before inserting the department.");
        Assert.True(firstSave > add, "CreateAsync must persist the department inside the open transaction so the identity exists for logo promotion.");
        Assert.True(sync > firstSave, "CreateAsync must promote the logo after the department identity is assigned.");
        Assert.True(commit > sync, "CreateAsync must commit only after logo sync and the second save.");
        Assert.True(succeed > commit, "CreateAsync must complete filesystem cleanup only after SQL commit.");
    }

    private static string MethodBody(string methodName)
    {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "HR.Core", "Services", "Data", "EmployeeService.cs"));
        var signature = methodName switch
        {
            "CreateAsync" => "public async Task<Employee> CreateAsync(Employee employee)",
            "UpdateAsync" => "public async Task<Employee> UpdateAsync(Employee employee)",
            "HardDeleteAsync" => "public async Task<bool> HardDeleteAsync(Guid employeeId, CancellationToken cancellationToken = default)",
            _ => throw new ArgumentOutOfRangeException(nameof(methodName))
        };

        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, methodName + " was not found.");
        var next = source.IndexOf("\n        public ", start + signature.Length, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound " + methodName + ".");
        return source[start..next];
    }

    private static string DepartmentMethodBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " was not found.");
        var next = source.IndexOf("\n        public ", start + signature.Length, StringComparison.Ordinal);
        Assert.True(next > start, "Could not bound " + signature + ".");
        return source[start..next];
    }

    private static int IndexOf(string body, string value)
    {
        var index = body.IndexOf(value, StringComparison.Ordinal);
        Assert.True(index >= 0, "Expected to find: " + value);
        return index;
    }

    private static int LastIndexOf(string body, string value)
    {
        var index = body.LastIndexOf(value, StringComparison.Ordinal);
        Assert.True(index >= 0, "Expected to find: " + value);
        return index;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "HR.slnx")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("HR.slnx پیدا نشد.");
    }
}
