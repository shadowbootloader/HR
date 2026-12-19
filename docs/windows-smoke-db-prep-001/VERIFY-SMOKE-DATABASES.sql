/* ============================================================================
   VERIFY-SMOKE-DATABASES.sql
   Read-Only Verification Queries for Disposable Smoke Databases
   Repository: https://github.com/shadowbootloader/HR
   Source Baseline Commit: e36eeb959af3db81482450ddf21d8c0f1d9a9c55

   SAFETY CHECKS IMPLEMENTED IN THIS SCRIPT:
   - Reads data and metadata only. It contains no DDL or DML statement.
     The instance guard changes only the session setting SET NOEXEC.
   - Instance identity guard (fail-closed): execution continues only when the
     sqlcmd target is exactly (localdb)\HRSmoke, SERVERPROPERTY('InstanceName')
     has the LocalDB form LOCALDB#..., the master data file is under
     \AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\,
     and the connection uses Named pipe. Any other or unknown identity sets
     NOEXEC ON.
   - The script contains no statement that selects the database [Personnel].
     It stops if the current database is [Personnel]. The client connection
     itself is opened by sqlcmd before the script runs.
   - Aborts immediately if $(SMOKE_DATE) is missing or invalid (must be YYYYMMDD).
   - These checks were reviewed statically. This script has not been executed.

   RECOMMENDED USAGE: run this script through Invoke-SmokeDatabases.ps1 in this folder.
   The wrapper validates the date suffix before sqlcmd starts and uses the fixed
   target (localdb)\HRSmoke. Direct sqlcmd execution with an arbitrary SMOKE_DATE
   value is not the recommended procedure, because sqlcmd substitutes the value
   into the script text before T-SQL is parsed.
     powershell -NoProfile -ExecutionPolicy Bypass -File .\Invoke-SmokeDatabases.ps1 -SmokeDate 20261218 -Action Verify

   sqlcmd substitutes $(SMOKE_DATE) as text before the T-SQL date check runs.
   The T-SQL date check therefore cannot reject a value that changes the script text.
   ============================================================================ */

:on error exit

SET NOCOUNT ON;
GO

/* --- INSTANCE IDENTITY GUARD (fail-closed): allow only (localdb)\HRSmoke --- */
/* All five conditions must hold. A missing value, a failed metadata read, an
   unsubstituted sqlcmd variable, an unsupported engine version (< SQL Server 2019 / 15.0),
   or any mismatch disables the rest of the script. */
DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';
DECLARE @GuardInstanceName nvarchar(128) = CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'));
DECLARE @GuardProductMajorVersion int = TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion'));
DECLARE @GuardMasterDataFile nvarchar(260) = NULL;
DECLARE @GuardTransport nvarchar(40) = NULL;
DECLARE @GuardIdentityOk bit = 0;

BEGIN TRY
    SELECT @GuardMasterDataFile = mf.physical_name
    FROM sys.master_files AS mf
    WHERE mf.database_id = 1
      AND mf.file_id = 1
      AND mf.type = 0;

    SELECT @GuardTransport = c.net_transport
    FROM sys.dm_exec_connections AS c
    WHERE c.session_id = @@SPID;

    IF LOWER(@GuardSqlcmdServer) COLLATE Latin1_General_BIN2 = N'(localdb)\hrsmoke'
       AND @GuardInstanceName LIKE N'LOCALDB#[0-9A-Fa-f]%'
       AND LOWER(REPLACE(@GuardMasterDataFile, N'/', N'\')) COLLATE Latin1_General_BIN2
           LIKE N'%\appdata\local\microsoft\microsoft sql server local db\instances\hrsmoke\master.mdf'
       AND @GuardTransport = N'Named pipe'
       AND @GuardProductMajorVersion >= 15
        SET @GuardIdentityOk = 1;
END TRY
BEGIN CATCH
    SET @GuardIdentityOk = 0;
END CATCH;

IF ISNULL(@GuardIdentityOk, 0) <> 1
BEGIN
    RAISERROR(N'ABORTED: Instance identity check failed. Execution is allowed only when sqlcmd is connected to (localdb)\HRSmoke on SQL Server 2019+ (ProductMajorVersion >= 15). Requested server: %s. Server instance name: %s. ProductMajorVersion: %d. Master data file: %s. Transport: %s.', 16, 1,
        @GuardSqlcmdServer, @GuardInstanceName, @GuardProductMajorVersion, @GuardMasterDataFile, @GuardTransport);
    SET NOEXEC ON;
END
GO

DECLARE @SmokeDate nvarchar(32) = N'$(SMOKE_DATE)';
IF @SmokeDate = N'$' + N'(SMOKE_DATE)'
   OR @SmokeDate LIKE N'%<%>%'
   OR LEN(@SmokeDate) <> 8
   OR @SmokeDate LIKE N'%[^0-9]%'
BEGIN
    RAISERROR(N'ABORTED: Pass a valid 8-digit date via sqlcmd -v SMOKE_DATE=YYYYMMDD (example: -v SMOKE_DATE=20261218).', 16, 1);
    SET NOEXEC ON;
END
IF DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Refusing to execute while connected to [Personnel]. Connect to [master].', 16, 1);
    SET NOEXEC ON;
END
IF DB_ID(N'HR_SMOKE_$(SMOKE_DATE)') IS NULL
BEGIN
    RAISERROR(N'ABORTED: Database [HR_SMOKE_$(SMOKE_DATE)] does not exist.', 16, 1);
    SET NOEXEC ON;
END
IF DB_ID(N'HR_SMOKE_EMPTY_$(SMOKE_DATE)') IS NULL
BEGIN
    RAISERROR(N'ABORTED: Database [HR_SMOKE_EMPTY_$(SMOKE_DATE)] does not exist.', 16, 1);
    SET NOEXEC ON;
END
GO

/* ============================================================================
   SECTION 1: PRIMARY SMOKE DATABASE [HR_SMOKE_$(SMOKE_DATE)]
   ============================================================================ */
/* --- INSTANCE IDENTITY GUARD (fail-closed): allow only (localdb)\HRSmoke --- */
/* All five conditions must hold. A missing value, a failed metadata read, an
   unsubstituted sqlcmd variable, an unsupported engine version (< SQL Server 2019 / 15.0),
   or any mismatch disables the rest of the script. */
DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';
DECLARE @GuardInstanceName nvarchar(128) = CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'));
DECLARE @GuardProductMajorVersion int = TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion'));
DECLARE @GuardMasterDataFile nvarchar(260) = NULL;
DECLARE @GuardTransport nvarchar(40) = NULL;
DECLARE @GuardIdentityOk bit = 0;

BEGIN TRY
    SELECT @GuardMasterDataFile = mf.physical_name
    FROM sys.master_files AS mf
    WHERE mf.database_id = 1
      AND mf.file_id = 1
      AND mf.type = 0;

    SELECT @GuardTransport = c.net_transport
    FROM sys.dm_exec_connections AS c
    WHERE c.session_id = @@SPID;

    IF LOWER(@GuardSqlcmdServer) COLLATE Latin1_General_BIN2 = N'(localdb)\hrsmoke'
       AND @GuardInstanceName LIKE N'LOCALDB#[0-9A-Fa-f]%'
       AND LOWER(REPLACE(@GuardMasterDataFile, N'/', N'\')) COLLATE Latin1_General_BIN2
           LIKE N'%\appdata\local\microsoft\microsoft sql server local db\instances\hrsmoke\master.mdf'
       AND @GuardTransport = N'Named pipe'
       AND @GuardProductMajorVersion >= 15
        SET @GuardIdentityOk = 1;
END TRY
BEGIN CATCH
    SET @GuardIdentityOk = 0;
END CATCH;

IF ISNULL(@GuardIdentityOk, 0) <> 1
BEGIN
    RAISERROR(N'ABORTED: Instance identity check failed. Execution is allowed only when sqlcmd is connected to (localdb)\HRSmoke on SQL Server 2019+ (ProductMajorVersion >= 15). Requested server: %s. Server instance name: %s. ProductMajorVersion: %d. Master data file: %s. Transport: %s.', 16, 1,
        @GuardSqlcmdServer, @GuardInstanceName, @GuardProductMajorVersion, @GuardMasterDataFile, @GuardTransport);
    SET NOEXEC ON;
END
GO

USE [HR_SMOKE_$(SMOKE_DATE)];
GO

IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Database identity check failed for [HR_SMOKE_$(SMOKE_DATE)].', 16, 1);
    SET NOEXEC ON;
END
GO

PRINT N'=== 1.1 DATABASE IDENTITY (PRIMARY) ===';
SELECT
    @@SERVERNAME                                            AS ServerName,
    N'$(SQLCMDSERVER)'                                      AS SqlcmdServer_ExpectedLocalDbHRSmoke,
    CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'))  AS InstanceName_ExpectedLocalDbHash,
    TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion')) AS ProductMajorVersion_ExpectedGte15,
    (SELECT mf.physical_name FROM sys.master_files AS mf WHERE mf.database_id = 1 AND mf.file_id = 1 AND mf.type = 0) AS MasterDataFile,
    (SELECT c.net_transport FROM sys.dm_exec_connections AS c WHERE c.session_id = @@SPID) AS NetTransport_ExpectedNamedPipe,
    DB_NAME()                                               AS CurrentDatabase,
    SUSER_SNAME()                                           AS CurrentLogin,
    CASE WHEN DB_NAME() <> N'Personnel' THEN N'OK' ELSE N'FAIL' END AS DatabaseNameIsNotPersonnel;
GO

PRINT N'=== 1.2 SCHEMA OBJECT COUNTS (PRIMARY) ===';
SELECT
    (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0) AS TableCount_Expected81,
    (SELECT COUNT(*) FROM sys.foreign_keys)                   AS ForeignKeyCount_Expected110,
    (SELECT COUNT(*) FROM sys.check_constraints)              AS CheckConstraintCount_Expected12,
    (SELECT COUNT(*) FROM sys.key_constraints WHERE type = 'UQ') AS UniqueConstraintCount_Expected43,
    (SELECT COUNT(*) FROM sys.indexes AS i INNER JOIN sys.tables AS t ON t.object_id = i.object_id WHERE t.is_ms_shipped = 0 AND i.name IS NOT NULL AND i.is_primary_key = 0 AND i.is_unique_constraint = 0) AS NonConstraintIndexCount_Expected13;
GO

PRINT N'=== 1.3 REFERENCE & LOOKUP COUNTS (PRIMARY) ===';
SELECT N'Role'            AS TableName, COUNT(*) AS RowCount, 3   AS Expected FROM [dbo].[Role]
UNION ALL SELECT N'Gender',          COUNT(*), 2   FROM [dbo].[Gender]
UNION ALL SELECT N'MaritalStatus',   COUNT(*), 2   FROM [dbo].[MaritalStatus]
UNION ALL SELECT N'MilitaryStatus',  COUNT(*), 4   FROM [dbo].[MilitaryStatus]
UNION ALL SELECT N'InsuranceType',   COUNT(*), 3   FROM [dbo].[InsuranceType]
UNION ALL SELECT N'CooperationType', COUNT(*), 5   FROM [dbo].[CooperationType]
UNION ALL SELECT N'DocumentType',    COUNT(*), 8   FROM [dbo].[DocumentType]
UNION ALL SELECT N'GeoType',         COUNT(*), 3   FROM [dbo].[GeoType]
UNION ALL SELECT N'Geo',             COUNT(*), 274 FROM [dbo].[Geo]
UNION ALL SELECT N'Assessment',      COUNT(*), 7   FROM [dbo].[Assessment];
GO

PRINT N'=== 1.4 USER & ROLE VERIFICATION (PRIMARY) ===';
SELECT
    u.Username,
    u.DisplayName,
    r.Name                    AS RoleName,
    u.IsActive,
    u.FailedAttemptCount,
    u.Iterations              AS Pbkdf2Iterations_Expected100000,
    DATALENGTH(u.PasswordSalt) AS SaltBytes_Expected16,
    DATALENGTH(u.PasswordHash) AS HashBytes_Expected32
FROM [dbo].[AppUser] u
LEFT JOIN [dbo].[UserRole] ur ON ur.AppUserId = u.AppUserId
LEFT JOIN [dbo].[Role] r      ON r.RoleId = ur.RoleId
ORDER BY u.Username;
GO

PRINT N'=== 1.5 DEPARTMENT & EMPLOYEE COUNTS (PRIMARY) ===';
SELECT
    d.DepartmentId,
    d.Title                                                           AS DepartmentTitle,
    d.ParentDepartmentId,
    SUM(CASE WHEN e.EmployeeId IS NOT NULL AND e.IsDeleted = 0 THEN 1 ELSE 0 END) AS ActiveEmployees,
    SUM(CASE WHEN e.EmployeeId IS NOT NULL AND e.IsDeleted = 1 THEN 1 ELSE 0 END) AS DeletedEmployees,
    COUNT(e.EmployeeId)                                               AS TotalEmployees
FROM [dbo].[Department] d
LEFT JOIN [dbo].[EmployeeSupplement] es ON es.DepartmentId = d.DepartmentId
LEFT JOIN [dbo].[Employee] e            ON e.EmployeeId = es.EmployeeId
GROUP BY d.DepartmentId, d.Title, d.ParentDepartmentId
ORDER BY d.DepartmentId;
GO

PRINT N'=== 1.6 OVERALL GATE G0.4 SUMMARY (PRIMARY) ===';
SELECT
    (SELECT COUNT(*) FROM [dbo].[AppUser])                                                  AS TotalUsers_Expected2,
    (SELECT COUNT(*) FROM [dbo].[Employee] WHERE IsDeleted = 0)                             AS TotalActiveEmployees_Expected67,
    (SELECT COUNT(*) FROM [dbo].[Employee] WHERE IsDeleted = 1)                             AS TotalDeletedEmployees_Expected0,
    (SELECT COUNT(*) FROM [dbo].[EmployeeSupplement] es JOIN [dbo].[Employee] e ON e.EmployeeId = es.EmployeeId JOIN [dbo].[Department] d ON d.DepartmentId = es.DepartmentId WHERE d.Title = N'SMOKE-A' AND e.IsDeleted = 0)      AS SmokeA_Expected5,
    (SELECT COUNT(*) FROM [dbo].[EmployeeSupplement] es JOIN [dbo].[Employee] e ON e.EmployeeId = es.EmployeeId JOIN [dbo].[Department] d ON d.DepartmentId = es.DepartmentId WHERE d.Title = N'SMOKE-DELETE' AND e.IsDeleted = 0) AS SmokeDelete_Expected2,
    (SELECT COUNT(*) FROM [dbo].[EmployeeSupplement] es JOIN [dbo].[Employee] e ON e.EmployeeId = es.EmployeeId JOIN [dbo].[Department] d ON d.DepartmentId = es.DepartmentId WHERE d.Title = N'SMOKE-EMPTY' AND e.IsDeleted = 0)  AS SmokeEmpty_Expected0,
    (SELECT COUNT(*) FROM [dbo].[EmployeeSupplement] es JOIN [dbo].[Employee] e ON e.EmployeeId = es.EmployeeId JOIN [dbo].[Department] d ON d.DepartmentId = es.DepartmentId WHERE d.Title = N'SMOKE-PAGING' AND e.IsDeleted = 0) AS SmokePaging_Expected60;
GO

/* ============================================================================
   SECTION 2: EMPTY-USER SMOKE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]
   ============================================================================ */
/* --- INSTANCE IDENTITY GUARD (fail-closed): allow only (localdb)\HRSmoke --- */
/* All five conditions must hold. A missing value, a failed metadata read, an
   unsubstituted sqlcmd variable, an unsupported engine version (< SQL Server 2019 / 15.0),
   or any mismatch disables the rest of the script. */
DECLARE @GuardSqlcmdServer nvarchar(256) = N'$(SQLCMDSERVER)';
DECLARE @GuardInstanceName nvarchar(128) = CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'));
DECLARE @GuardProductMajorVersion int = TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion'));
DECLARE @GuardMasterDataFile nvarchar(260) = NULL;
DECLARE @GuardTransport nvarchar(40) = NULL;
DECLARE @GuardIdentityOk bit = 0;

BEGIN TRY
    SELECT @GuardMasterDataFile = mf.physical_name
    FROM sys.master_files AS mf
    WHERE mf.database_id = 1
      AND mf.file_id = 1
      AND mf.type = 0;

    SELECT @GuardTransport = c.net_transport
    FROM sys.dm_exec_connections AS c
    WHERE c.session_id = @@SPID;

    IF LOWER(@GuardSqlcmdServer) COLLATE Latin1_General_BIN2 = N'(localdb)\hrsmoke'
       AND @GuardInstanceName LIKE N'LOCALDB#[0-9A-Fa-f]%'
       AND LOWER(REPLACE(@GuardMasterDataFile, N'/', N'\')) COLLATE Latin1_General_BIN2
           LIKE N'%\appdata\local\microsoft\microsoft sql server local db\instances\hrsmoke\master.mdf'
       AND @GuardTransport = N'Named pipe'
       AND @GuardProductMajorVersion >= 15
        SET @GuardIdentityOk = 1;
END TRY
BEGIN CATCH
    SET @GuardIdentityOk = 0;
END CATCH;

IF ISNULL(@GuardIdentityOk, 0) <> 1
BEGIN
    RAISERROR(N'ABORTED: Instance identity check failed. Execution is allowed only when sqlcmd is connected to (localdb)\HRSmoke on SQL Server 2019+ (ProductMajorVersion >= 15). Requested server: %s. Server instance name: %s. ProductMajorVersion: %d. Master data file: %s. Transport: %s.', 16, 1,
        @GuardSqlcmdServer, @GuardInstanceName, @GuardProductMajorVersion, @GuardMasterDataFile, @GuardTransport);
    SET NOEXEC ON;
END
GO

USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];
GO

IF DB_NAME() <> N'HR_SMOKE_EMPTY_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Database identity check failed for [HR_SMOKE_EMPTY_$(SMOKE_DATE)].', 16, 1);
    SET NOEXEC ON;
END
GO

PRINT N'=== 2.1 DATABASE IDENTITY & GATE G0.5 SUMMARY (EMPTY-USER DB) ===';
SELECT
    @@SERVERNAME                                                 AS ServerName,
    N'$(SQLCMDSERVER)'                                           AS SqlcmdServer_ExpectedLocalDbHRSmoke,
    CONVERT(nvarchar(128), SERVERPROPERTY('InstanceName'))       AS InstanceName_ExpectedLocalDbHash,
    TRY_CONVERT(int, SERVERPROPERTY('ProductMajorVersion'))      AS ProductMajorVersion_ExpectedGte15,
    (SELECT mf.physical_name FROM sys.master_files AS mf WHERE mf.database_id = 1 AND mf.file_id = 1 AND mf.type = 0) AS MasterDataFile,
    (SELECT c.net_transport FROM sys.dm_exec_connections AS c WHERE c.session_id = @@SPID) AS NetTransport_ExpectedNamedPipe,
    DB_NAME()                                                    AS CurrentDatabase,
    CASE WHEN DB_NAME() <> N'Personnel' THEN N'OK' ELSE N'FAIL' END AS DatabaseNameIsNotPersonnel,
    (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped = 0)    AS TableCount_Expected81,
    (SELECT COUNT(*) FROM [dbo].[Role])                          AS RoleCount_Expected3,
    (SELECT COUNT(*) FROM [dbo].[AppUser])                       AS AppUserCount_Expected0,
    (SELECT COUNT(*) FROM [dbo].[UserRole])                      AS UserRoleCount_Expected0,
    (SELECT COUNT(*) FROM [dbo].[Department])                    AS DepartmentCount_Expected0,
    (SELECT COUNT(*) FROM [dbo].[Employee])                      AS EmployeeCount_Expected0;
GO

USE [master];
GO
