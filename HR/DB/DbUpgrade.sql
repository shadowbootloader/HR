/*
===============================================================================
  HR Database Upgrade Script (HR/DB/DbUpgrade.sql)
===============================================================================
  *** IMPORTANT: TAKE A FULL DATABASE BACKUP BEFORE RUNNING THIS SCRIPT! ***

  Starting (Old) Baseline Version:
    - Commit : 5a2935d3f88074a3aec1db6c53547ee6931620d3 (2026-11-20 09:34:24 -0800)
               "change password Hassh algorithm and Some Daata Entites for that
                from sha to Argon2id" (merge-base of master and integration/v1).
    - Schema : Its HR/DB/DbScript.sql is byte-identical to cb2b8c8 (2026-11-19,
               81 tables, 521,532 bytes). Commit 5a2935d3 updated EF for Argon2id
               (AppUser.PasswordEncoded + nullable PasswordHash/PasswordSalt)
               without modifying DbScript.sql, so an old database may or may not
               already have AppUser.PasswordEncoded; this script handles both.
    - Note   : Supersedes the earlier draft (47ebec4d + 5a2935d3, 110 tables)
               and folds in PR #64 (Approved Org Chart), PR #65 (SQL schema fixes),
               Alter-ApprovedOrgChart.sql, and Alter-AssessmentLevelSemantics.sql.

  Target Version:
    - Branch : integration/v1 (base commit 22e460fdfe8ffb5ddf9cee827d4017cbae0d8246)
    - Schema : Matches HR/DB/DbScript.sql exactly (112 tables, 857 columns,
               including Approved Org Chart and Assessment Level Semantics).

  Eligible Databases:
    - Any non-system SQL Server database (name does NOT have to be Personnel)
      that contains the [world] schema and core HR marker tables (dbo.Employee,
      dbo.Department, dbo.AppUser, dbo.Assessment, dbo.AssessmentLevel,
      dbo.AssessmentAttempt, dbo.AssessmentAssignment, dbo.AssessmentDimension,
      dbo.Geo), whether at the 5a2935d3/cb2b8c8 baseline, a partially upgraded
      state, or already at the target version.

  Safety & Transaction Guarantees:
    - Idempotent: safe to run repeatedly; no conversion or seed row is applied twice.
    - Atomic (all-or-nothing): all DDL/DML executes inside ONE single batch and
      ONE transaction (SET XACT_ABORT ON + BEGIN TRY/CATCH + ROLLBACK + THROW)
      with no GO separators inside the transaction, so any error rolls back
      completely in both SSMS and sqlcmd without requiring special flags.
    - Data-preserving: no DROP TABLE, no DROP COLUMN, no data truncation or loss.
      Pre-flight checks validate existing rows before adding CHECK/UNIQUE/FK
      constraints and abort cleanly with actionable messages if bad data exists.
    - DocumentStorageControl.FeatureEnabled remains 0 (false) and is never enabled.
    - Excludes the skills form from draft PR #60.
===============================================================================
*/

-- Batch 1: Session SET options required for filtered indexes (must precede GO).
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

-- Batch 2: Eligibility guards, pre-flight data checks, and single atomic upgrade transaction.
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @TargetDb sysname = DB_NAME();

-- 1. Refuse system databases
IF @TargetDb IN (N'master', N'model', N'msdb', N'tempdb') OR DB_ID() <= 4
BEGIN
    RAISERROR(N'Refusing to run HR database upgrade on system database [%s]. Select an HR database first.', 16, 1, @TargetDb);
    RETURN;
END

-- 2. Confirm HR marker schema and core tables exist (do not hard-code DB name)
IF SCHEMA_ID(N'world') IS NULL
   OR OBJECT_ID(N'dbo.Employee', N'U') IS NULL
   OR OBJECT_ID(N'dbo.Department', N'U') IS NULL
   OR OBJECT_ID(N'dbo.AppUser', N'U') IS NULL
   OR OBJECT_ID(N'dbo.Assessment', N'U') IS NULL
   OR OBJECT_ID(N'dbo.AssessmentLevel', N'U') IS NULL
   OR OBJECT_ID(N'dbo.AssessmentAttempt', N'U') IS NULL
   OR OBJECT_ID(N'dbo.AssessmentAssignment', N'U') IS NULL
   OR OBJECT_ID(N'dbo.AssessmentDimension', N'U') IS NULL
   OR OBJECT_ID(N'dbo.Geo', N'U') IS NULL
BEGIN
    RAISERROR(N'Database [%s] does not look like an HR Personnel database (missing [world] schema or required HR marker tables). Aborting without changes.', 16, 1, @TargetDb);
    RETURN;
END

-- 3. Pre-flight data integrity checks before opening the transaction
DECLARE @BadCount int = 0;

-- 3a. dbo.Department self-parenting check (required by CK_Department_NotSelfParent)
SELECT @BadCount = COUNT(*)
FROM [dbo].[Department]
WHERE [ParentDepartmentId] IS NOT NULL AND [ParentDepartmentId] = [DepartmentId];
IF @BadCount > 0
BEGIN
    RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Department] have ParentDepartmentId = DepartmentId, which violates CK_Department_NotSelfParent. Fix those rows before upgrading.', 16, 1, @TargetDb, @BadCount);
    RETURN;
END

-- 3b. Pre-flight checks on dbo.Assessment columns if they already exist (partial/custom DB)
IF COL_LENGTH(N'dbo.Assessment', N'Version') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[Assessment] WHERE [Version] < 1 OR [Version] IS NULL;', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Assessment] have Version < 1 or NULL (violates CK_Assessment_Version).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END

    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM (SELECT [Code], [Version] FROM [dbo].[Assessment] GROUP BY [Code], [Version] HAVING COUNT(*) > 1) d;', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d duplicate (Code, Version) group(s) exist in [dbo].[Assessment] (violates UQ_Assessment_Code_Version).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.Assessment', N'LevelComparisonBasis') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[Assessment] WHERE [LevelComparisonBasis] IS NULL OR [LevelComparisonBasis] NOT IN (N''RoundedScore'', N''UnroundedScore'');', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Assessment] have invalid LevelComparisonBasis (violates CK_Assessment_LevelComparisonBasis).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.Assessment', N'Status') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[Assessment] WHERE [Status] IS NULL OR [Status] NOT IN (N''Draft'', N''Published'', N''Retired'');', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Assessment] have invalid Status (violates CK_Assessment_Status).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.Assessment', N'EvaluationAxis') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[Assessment] WHERE [EvaluationAxis] IS NULL OR [EvaluationAxis] NOT IN (N''General'', N''Performance'', N''Potential'', N''Criticality'');', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Assessment] have invalid EvaluationAxis (violates CK_Assessment_EvaluationAxis).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.Assessment', N'ParentAssessmentId') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[Assessment] a WHERE a.[ParentAssessmentId] IS NOT NULL AND NOT EXISTS (SELECT 1 FROM [dbo].[Assessment] p WHERE p.[AssessmentId] = a.[ParentAssessmentId]);', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[Assessment] reference a missing ParentAssessmentId (violates FK_Assessment_ParentAssessment).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.AssessmentAttempt', N'AssessmentVersion') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[AssessmentAttempt] WHERE [AssessmentVersion] IS NOT NULL AND [AssessmentVersion] < 1;', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[AssessmentAttempt] have AssessmentVersion < 1 (violates CK_AssessmentAttempt_AssessmentVersion).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

IF COL_LENGTH(N'dbo.AssessmentAttempt', N'AttemptNumber') IS NOT NULL
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM [dbo].[AssessmentAttempt] WHERE [AttemptNumber] < 1;', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d row(s) in [dbo].[AssessmentAttempt] have AttemptNumber < 1 (violates CK_AssessmentAttempt_AttemptNumber).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END


-- 3c. Pre-flight: AssessmentAssignment 6-column uniqueness if context columns already exist
IF OBJECT_ID(N'dbo.AssessmentAssignment', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'EmployeeId') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'AssessmentId') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'EvaluationCycleId') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'EvaluationType') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'EvaluatorEmployeeId') IS NOT NULL
   AND COL_LENGTH(N'dbo.AssessmentAssignment', N'ProjectId') IS NOT NULL
   AND NOT EXISTS (
        SELECT 1
        FROM sys.indexes
        WHERE name = N'UX_AssessmentAssignment_Context'
          AND object_id = OBJECT_ID(N'dbo.AssessmentAssignment'))
BEGIN
    EXEC sp_executesql N'SELECT @cnt = COUNT(*) FROM (SELECT [EmployeeId], [AssessmentId], [EvaluationCycleId], [EvaluationType], [EvaluatorEmployeeId], [ProjectId] FROM [dbo].[AssessmentAssignment] GROUP BY [EmployeeId], [AssessmentId], [EvaluationCycleId], [EvaluationType], [EvaluatorEmployeeId], [ProjectId] HAVING COUNT(*) > 1) d;', N'@cnt int OUTPUT', @cnt = @BadCount OUTPUT;
    IF @BadCount > 0
    BEGIN
        RAISERROR(N'Pre-flight check failed on [%s]: %d duplicate (EmployeeId, AssessmentId, EvaluationCycleId, EvaluationType, EvaluatorEmployeeId, ProjectId) group(s) exist in [dbo].[AssessmentAssignment] (violates UX_AssessmentAssignment_Context).', 16, 1, @TargetDb, @BadCount);
        RETURN;
    END
END

BEGIN TRY
    BEGIN TRANSACTION;

    -- Section 1: AppUser Argon2id schema (commit 5a2935d3)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AppUser'', N''U'') IS NOT NULL
BEGIN
    IF COL_LENGTH(N''dbo.AppUser'', N''PasswordEncoded'') IS NULL
    BEGIN
        ALTER TABLE [dbo].[AppUser]
            ADD [PasswordEncoded] [nvarchar](128) NULL;
    END

    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.AppUser'')
          AND name = N''PasswordHash''
          AND is_nullable = 0
    )
    BEGIN
        ALTER TABLE [dbo].[AppUser]
            ALTER COLUMN [PasswordHash] [varbinary](64) NULL;
    END

    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.AppUser'')
          AND name = N''PasswordSalt''
          AND is_nullable = 0
    )
    BEGIN
        ALTER TABLE [dbo].[AppUser]
            ALTER COLUMN [PasswordSalt] [varbinary](32) NULL;
    END
END
';

    -- Section 1b: ForeignCooperation.EmployeeId / RelatedPersonId must be nullable.
    -- CK_ForeignCooperation and the two foreign keys block ALTER COLUMN, so they are
    -- dropped and recreated only while either column is still NOT NULL.
    -- A trusted enabled CK_ForeignCooperation cannot coexist with NOT NULL columns
    -- and rows, because the check requires exactly one of the two IDs to be NULL.
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ForeignCooperation'', N''U'') IS NOT NULL
   AND EXISTS (
        SELECT 1
        FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND name IN (N''EmployeeId'', N''RelatedPersonId'')
          AND is_nullable = 0
   )
BEGIN
    DECLARE @RowCount int = (SELECT COUNT(*) FROM [dbo].[ForeignCooperation]);
    IF @RowCount > 0
    BEGIN
        DECLARE @Db sysname = DB_NAME();
        DECLARE @Msg nvarchar(500) = N''Upgrade stopped on ['' + @Db + N'']: [dbo].[ForeignCooperation] still has NOT NULL EmployeeId/RelatedPersonId and '' + CONVERT(nvarchar(20), @RowCount) + N'' row(s). CK_ForeignCooperation requires exactly one of those columns to be NULL, so the upgrade will not delete or rewrite those rows. Fix the table, then rerun HR/DB/DbUpgrade.sql.'';
        THROW 50001, @Msg, 1;
    END

    DECLARE @Unexpected nvarchar(4000) = N'''';
    SELECT @Unexpected = @Unexpected + CASE WHEN @Unexpected = N'''' THEN N'''' ELSE N'', '' END + d.obj
    FROM (
        SELECT N''index '' + i.name AS obj
        FROM sys.indexes AS i
        INNER JOIN sys.index_columns AS ic
            ON ic.object_id = i.object_id AND ic.index_id = i.index_id
        INNER JOIN sys.columns AS c
            ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        WHERE i.object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND c.name IN (N''EmployeeId'', N''RelatedPersonId'')
          AND i.is_primary_key = 0
        UNION
        SELECT N''statistics '' + s.name
        FROM sys.stats AS s
        INNER JOIN sys.stats_columns AS sc
            ON sc.object_id = s.object_id AND sc.stats_id = s.stats_id
        INNER JOIN sys.columns AS c
            ON c.object_id = sc.object_id AND c.column_id = sc.column_id
        WHERE s.object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND c.name IN (N''EmployeeId'', N''RelatedPersonId'')
          AND s.user_created = 1
        UNION
        SELECT N''check '' + cc.name
        FROM sys.check_constraints AS cc
        WHERE cc.parent_object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND cc.name <> N''CK_ForeignCooperation''
          AND (
                cc.definition LIKE N''%EmployeeId%''
             OR cc.definition LIKE N''%RelatedPersonId%''
          )
        UNION
        SELECT N''foreign key '' + fk.name
        FROM sys.foreign_keys AS fk
        INNER JOIN sys.foreign_key_columns AS fkc
            ON fkc.constraint_object_id = fk.object_id
        INNER JOIN sys.columns AS c
            ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
        WHERE fk.parent_object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND c.name IN (N''EmployeeId'', N''RelatedPersonId'')
          AND fk.name NOT IN (N''FK_ForeignCooperation_Employee'', N''FK_ForeignCooperation_RelatedPerson'')
    ) AS d;

    IF @Unexpected <> N''''
    BEGIN
        DECLARE @Db2 sysname = DB_NAME();
        DECLARE @Msg2 nvarchar(4000) = N''Upgrade stopped on ['' + @Db2 + N'']: [dbo].[ForeignCooperation] has unexpected objects on EmployeeId/RelatedPersonId ('' + @Unexpected + N''). The upgrade will not drop unknown objects. Remove or rename them, then rerun HR/DB/DbUpgrade.sql.'';
        THROW 50002, @Msg2, 1;
    END

    IF OBJECT_ID(N''dbo.CK_ForeignCooperation'', N''C'') IS NOT NULL
        ALTER TABLE [dbo].[ForeignCooperation] DROP CONSTRAINT [CK_ForeignCooperation];

    IF OBJECT_ID(N''dbo.FK_ForeignCooperation_Employee'', N''F'') IS NOT NULL
        ALTER TABLE [dbo].[ForeignCooperation] DROP CONSTRAINT [FK_ForeignCooperation_Employee];

    IF OBJECT_ID(N''dbo.FK_ForeignCooperation_RelatedPerson'', N''F'') IS NOT NULL
        ALTER TABLE [dbo].[ForeignCooperation] DROP CONSTRAINT [FK_ForeignCooperation_RelatedPerson];

    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND name = N''EmployeeId''
          AND is_nullable = 0
    )
        ALTER TABLE [dbo].[ForeignCooperation]
            ALTER COLUMN [EmployeeId] [uniqueidentifier] NULL;

    IF EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.ForeignCooperation'')
          AND name = N''RelatedPersonId''
          AND is_nullable = 0
    )
        ALTER TABLE [dbo].[ForeignCooperation]
            ALTER COLUMN [RelatedPersonId] [uniqueidentifier] NULL;

    IF OBJECT_ID(N''dbo.FK_ForeignCooperation_Employee'', N''F'') IS NULL
    BEGIN
        ALTER TABLE [dbo].[ForeignCooperation] WITH CHECK
            ADD CONSTRAINT [FK_ForeignCooperation_Employee] FOREIGN KEY([EmployeeId])
            REFERENCES [dbo].[Employee] ([EmployeeId]);
        ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_Employee];
    END

    IF OBJECT_ID(N''dbo.FK_ForeignCooperation_RelatedPerson'', N''F'') IS NULL
    BEGIN
        ALTER TABLE [dbo].[ForeignCooperation] WITH CHECK
            ADD CONSTRAINT [FK_ForeignCooperation_RelatedPerson] FOREIGN KEY([RelatedPersonId])
            REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId]);
        ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_RelatedPerson];
    END

    IF OBJECT_ID(N''dbo.CK_ForeignCooperation'', N''C'') IS NULL
    BEGIN
        ALTER TABLE [dbo].[ForeignCooperation] WITH CHECK
            ADD CONSTRAINT [CK_ForeignCooperation] CHECK (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL));
        ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [CK_ForeignCooperation];
    END
END
';

    -- Section 2a: Assessment.LevelComparisonBasis
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.Assessment'', N''LevelComparisonBasis'') IS NULL
BEGIN
    ALTER TABLE [dbo].[Assessment]
        ADD [LevelComparisonBasis] [nvarchar](32) NOT NULL
            CONSTRAINT [DF_Assessment_LevelComparisonBasis] DEFAULT (N''RoundedScore'');
END
';

    -- Section 2b: CK_Assessment_LevelComparisonBasis
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.Assessment'', N''LevelComparisonBasis'') IS NOT NULL
   AND NOT EXISTS (
        SELECT 1 FROM sys.check_constraints
        WHERE name = N''CK_Assessment_LevelComparisonBasis''
          AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
    ALTER TABLE [dbo].[Assessment] WITH CHECK
        ADD CONSTRAINT [CK_Assessment_LevelComparisonBasis]
        CHECK ([LevelComparisonBasis] IN (N''RoundedScore'', N''UnroundedScore''));
END
';

    -- Section 2c: AssessmentLevel.MinInclusive & MaxInclusive
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentLevel'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentLevel'', N''MinInclusive'') IS NULL
BEGIN
    ALTER TABLE [dbo].[AssessmentLevel]
        ADD [MinInclusive] [bit] NOT NULL
            CONSTRAINT [DF_AssessmentLevel_MinInclusive] DEFAULT ((1));
END
IF OBJECT_ID(N''dbo.AssessmentLevel'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentLevel'', N''MaxInclusive'') IS NULL
BEGIN
    ALTER TABLE [dbo].[AssessmentLevel]
        ADD [MaxInclusive] [bit] NOT NULL
            CONSTRAINT [DF_AssessmentLevel_MaxInclusive] DEFAULT ((1));
END
';

    -- Section 3.1 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Assessment definition version and frozen attempt snapshots. Idempotent for existing databases. ******/
IF COL_LENGTH(N''dbo.Assessment'', N''Version'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [Version] [int] NOT NULL
			CONSTRAINT [DF_Assessment_Version] DEFAULT ((1));
END
';

    -- Section 3.2 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_Version''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_Version] CHECK ([Version] >= (1));
END
';

    -- Section 3.3 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''AssessmentVersion'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [AssessmentVersion] [int] NULL;
END
';

    -- Section 3.4 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''AssessmentTitleSnapshot'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [AssessmentTitleSnapshot] [nvarchar](200) NULL;
END
';

    -- Section 3.5 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''AssessmentCategorySnapshot'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [AssessmentCategorySnapshot] [nvarchar](50) NULL;
END
';

    -- Section 3.6 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_AssessmentAttempt_AssessmentVersion''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentAttempt_AssessmentVersion]
		CHECK ([AssessmentVersion] IS NULL OR [AssessmentVersion] >= (1));
END
';

    -- Section 3.7 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Competency catalog, assessment lifecycle, and immutable version lineage. Idempotent for existing databases. ******/
IF OBJECT_ID(N''dbo.Competency'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[Competency](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Category] [nvarchar](50) NOT NULL,
		[Description] [nvarchar](1000) NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_Competency_IsActive] DEFAULT (CAST(1 AS bit)),
		[CreatedAt] [datetime2](7) NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[UpdatedAt] [datetime2](7) NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_Competency] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UQ_Competency_Code] UNIQUE NONCLUSTERED ([Code] ASC)
	);
END
';

    -- Section 3.8 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentDimension'', N''CompetencyId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentDimension]
		ADD [CompetencyId] [uniqueidentifier] NULL;
END
';

    -- Section 3.9 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Competency'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentDimension'', N''CompetencyId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentDimension_Competency''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentDimension''))
BEGIN
	ALTER TABLE [dbo].[AssessmentDimension] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentDimension_Competency] FOREIGN KEY([CompetencyId])
		REFERENCES [dbo].[Competency] ([Id])
		ON DELETE SET NULL;
END
';

    -- Section 3.10 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''Status'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [Status] [nvarchar](20) NOT NULL
			CONSTRAINT [DF_Assessment_Status] DEFAULT (N''Published'');
END
';

    -- Section 3.11 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''ParentAssessmentId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [ParentAssessmentId] [uniqueidentifier] NULL;
END
';

    -- Section 3.12 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''UpdatedAt'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [UpdatedAt] [datetime2](7) NULL;
END
';

    -- Section 3.13 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''UpdatedBy'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [UpdatedBy] [nvarchar](100) NULL;
END
';

    -- Section 3.14 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''PublishedAt'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [PublishedAt] [datetime2](7) NULL;
END
';

    -- Section 3.15 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''RetiredAt'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [RetiredAt] [datetime2](7) NULL;
END
';

    -- Section 3.16 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_Status''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_Status]
		CHECK ([Status] IN (N''Draft'', N''Published'', N''Retired''));
END
';

    -- Section 3.17 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_Assessment_ParentAssessment''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [FK_Assessment_ParentAssessment] FOREIGN KEY([ParentAssessmentId])
		REFERENCES [dbo].[Assessment] ([AssessmentId]);
END
';

    -- Section 3.18 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF EXISTS (
	SELECT 1
	FROM sys.key_constraints
	WHERE name = N''UQ_Assessment_Code''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] DROP CONSTRAINT [UQ_Assessment_Code];
END
';

    -- Section 3.19 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.key_constraints
	WHERE name = N''UQ_Assessment_Code_Version''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
   AND NOT EXISTS (
	SELECT 1
	FROM sys.indexes
	WHERE name = N''UQ_Assessment_Code_Version''
	  AND object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD CONSTRAINT [UQ_Assessment_Code_Version] UNIQUE NONCLUSTERED ([Code] ASC, [Version] ASC);
END
';

    -- Section 3.20 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF NOT EXISTS (
	SELECT 1
	FROM sys.indexes
	WHERE name = N''IX_Assessment_Code''
	  AND object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	CREATE NONCLUSTERED INDEX [IX_Assessment_Code] ON [dbo].[Assessment] ([Code] ASC);
END
';

    -- Section 3.21 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Recovery R1 journal schema (JournalSchema / 20261218122859). Idempotent. FeatureEnabled stays 0. ******/
SET ANSI_NULLS ON
';

    -- Section 3.22 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
SET QUOTED_IDENTIFIER ON
';

    -- Section 3.23 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationGroup'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[DocumentOperationGroup](
		[GroupId] [uniqueidentifier] NOT NULL,
		[IdempotencyKey] [nvarchar](128) NOT NULL,
		[OwnerKind] [nvarchar](16) NOT NULL,
		[OwnerId] [nvarchar](32) NOT NULL,
		[Open] [bit] NOT NULL CONSTRAINT [DF_DocumentOperationGroup_Open] DEFAULT (CAST(1 AS bit)),
		[LeaseOwner] [nvarchar](64) NULL,
		[LeaseUntil] [datetime2] NULL,
		[LeaseVersion] [bigint] NOT NULL CONSTRAINT [DF_DocumentOperationGroup_LeaseVersion] DEFAULT (CAST(0 AS bigint)),
		[RowVersion] [rowversion] NOT NULL,
		[CreatedAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_DocumentOperationGroup] PRIMARY KEY CLUSTERED ([GroupId] ASC),
	 CONSTRAINT [CK_DocumentOperationGroup_OwnerKind] CHECK ([OwnerKind] IN (N''Employee'', N''Department''))
	);
END
';

    -- Section 3.24 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentStorageControl'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[DocumentStorageControl](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[SchemaVersion] [int] NOT NULL CONSTRAINT [DF_DocumentStorageControl_SchemaVersion] DEFAULT ((1)),
		[FeatureEnabled] [bit] NOT NULL CONSTRAINT [DF_DocumentStorageControl_FeatureEnabled] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_DocumentStorageControl] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_DocumentStorageControl_SchemaVersion] CHECK ([SchemaVersion] = 1),
	 CONSTRAINT [CK_DocumentStorageControl_Singleton] CHECK ([Id] = 1)
	);
END
';

    -- Section 3.25 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationItem'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[DocumentOperationItem](
		[ItemId] [uniqueidentifier] NOT NULL,
		[GroupId] [uniqueidentifier] NOT NULL,
		[Kind] [nvarchar](20) NOT NULL,
		[State] [nvarchar](32) NOT NULL,
		[Slot] [nvarchar](80) NOT NULL,
		[StagedRelativePath] [nvarchar](500) NULL,
		[FinalRelativePath] [nvarchar](500) NULL,
		[PendingDeletePath] [nvarchar](500) NULL,
		[ContentHash] [nvarchar](64) NULL,
		[PreallocatedPersonFileId] [uniqueidentifier] NULL,
		[FileTypeId] [tinyint] NULL,
		[OriginalFileName] [nvarchar](260) NULL,
		[SizeBytes] [bigint] NULL,
		[AttemptCount] [int] NOT NULL CONSTRAINT [DF_DocumentOperationItem_AttemptCount] DEFAULT ((0)),
		[LastError] [nvarchar](1000) NULL,
		[CreatedAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_DocumentOperationItem] PRIMARY KEY CLUSTERED ([ItemId] ASC),
	 CONSTRAINT [CK_DocumentOperationItem_Kind] CHECK ([Kind] IN (N''Promote'', N''PhysicalDelete'')),
	 CONSTRAINT [CK_DocumentOperationItem_State] CHECK ([State] IN (N''AwaitingPromotion'', N''Promoted'', N''ReferenceSwitched'', N''DeletionCommitted'', N''Completed'', N''NeedsManualAttention'')),
	 CONSTRAINT [FK_DocumentOperationItem_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[DocumentOperationGroup] ([GroupId]) ON DELETE CASCADE
	);
END
';

    -- Section 3.26 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAlert'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[DocumentOperationAlert](
		[AlertId] [uniqueidentifier] NOT NULL,
		[GroupId] [uniqueidentifier] NOT NULL,
		[ItemId] [uniqueidentifier] NOT NULL,
		[CreatedAt] [datetime2] NOT NULL,
		[Summary] [nvarchar](1000) NOT NULL,
		[ResolvedAt] [datetime2] NULL,
	 CONSTRAINT [PK_DocumentOperationAlert] PRIMARY KEY CLUSTERED ([AlertId] ASC),
	 CONSTRAINT [FK_DocumentOperationAlert_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[DocumentOperationGroup] ([GroupId]),
	 CONSTRAINT [FK_DocumentOperationAlert_DocumentOperationItem_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [dbo].[DocumentOperationItem] ([ItemId])
	);
END
';

    -- Section 3.27 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAudit'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[DocumentOperationAudit](
		[AuditId] [uniqueidentifier] NOT NULL,
		[GroupId] [uniqueidentifier] NOT NULL,
		[ItemId] [uniqueidentifier] NULL,
		[Action] [nvarchar](40) NOT NULL,
		[Actor] [nvarchar](100) NOT NULL,
		[Reason] [nvarchar](1000) NULL,
		[PriorState] [nvarchar](40) NOT NULL,
		[NewState] [nvarchar](40) NOT NULL,
		[LeaseVersion] [bigint] NOT NULL,
		[At] [datetime2] NOT NULL,
	 CONSTRAINT [PK_DocumentOperationAudit] PRIMARY KEY CLUSTERED ([AuditId] ASC),
	 CONSTRAINT [CK_DocumentOperationAudit_Action] CHECK ([Action] IN (N''EnteredNeedsManualAttention'', N''RetryPromotion'', N''ConfirmPromoted'', N''RetryPhysicalDelete'')),
	 CONSTRAINT [FK_DocumentOperationAudit_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [dbo].[DocumentOperationGroup] ([GroupId]),
	 CONSTRAINT [FK_DocumentOperationAudit_DocumentOperationItem_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [dbo].[DocumentOperationItem] ([ItemId])
	);
END
';

    -- Section 3.28 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentStorageControl'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[DocumentStorageControl] WHERE [Id] = 1)
BEGIN
	SET IDENTITY_INSERT [dbo].[DocumentStorageControl] ON;
	INSERT INTO [dbo].[DocumentStorageControl] ([Id], [SchemaVersion], [FeatureEnabled])
	VALUES (1, 1, 0);
	SET IDENTITY_INSERT [dbo].[DocumentStorageControl] OFF;
END
';

    -- Section 3.29 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAlert'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationAlert_GroupId'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationAlert''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationAlert_GroupId] ON [dbo].[DocumentOperationAlert] ([GroupId] ASC);
';

    -- Section 3.30 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAlert'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationAlert_ItemId'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationAlert''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationAlert_ItemId] ON [dbo].[DocumentOperationAlert] ([ItemId] ASC);
';

    -- Section 3.31 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAlert'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationAlert_ResolvedAt'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationAlert''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationAlert_ResolvedAt] ON [dbo].[DocumentOperationAlert] ([ResolvedAt] ASC);
';

    -- Section 3.32 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAudit'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationAudit_GroupId'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationAudit''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationAudit_GroupId] ON [dbo].[DocumentOperationAudit] ([GroupId] ASC);
';

    -- Section 3.33 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationAudit'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationAudit_ItemId'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationAudit''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationAudit_ItemId] ON [dbo].[DocumentOperationAudit] ([ItemId] ASC);
';

    -- Section 3.34 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationGroup'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationGroup_Claim'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationGroup''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationGroup_Claim] ON [dbo].[DocumentOperationGroup] ([Open] ASC, [LeaseUntil] ASC, [CreatedAt] ASC);
';

    -- Section 3.35 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationGroup'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationGroup_IdempotencyKey'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationGroup''))
	CREATE UNIQUE NONCLUSTERED INDEX [IX_DocumentOperationGroup_IdempotencyKey] ON [dbo].[DocumentOperationGroup] ([IdempotencyKey] ASC);
';

    -- Section 3.36 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
SET QUOTED_IDENTIFIER ON
';

    -- Section 3.37 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationGroup'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_DocumentOperationGroup_Owner_Open'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationGroup''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_DocumentOperationGroup_Owner_Open] ON [dbo].[DocumentOperationGroup] ([OwnerKind] ASC, [OwnerId] ASC) WHERE [Open] = 1;
';

    -- Section 3.38 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationItem'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationItem_GroupId_Slot'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationItem''))
	CREATE UNIQUE NONCLUSTERED INDEX [IX_DocumentOperationItem_GroupId_Slot] ON [dbo].[DocumentOperationItem] ([GroupId] ASC, [Slot] ASC);
';

    -- Section 3.39 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DocumentOperationItem'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DocumentOperationItem_GroupId_State'' AND object_id = OBJECT_ID(N''dbo.DocumentOperationItem''))
	CREATE NONCLUSTERED INDEX [IX_DocumentOperationItem_GroupId_State] ON [dbo].[DocumentOperationItem] ([GroupId] ASC, [State] ASC);
';

    -- Section 3.40 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Projects core schema. Idempotent for existing databases. ******/
SET ANSI_NULLS ON
';

    -- Section 3.41 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
SET QUOTED_IDENTIFIER ON
';

    -- Section 3.42 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[Project](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Description] [nvarchar](1000) NULL,
		[DepartmentId] [smallint] NULL,
		[ManagerEmployeeId] [uniqueidentifier] NULL,
		[Status] [nvarchar](20) NOT NULL CONSTRAINT [DF_Project_Status] DEFAULT (N''Planned''),
		[ProgressPercent] [int] NOT NULL CONSTRAINT [DF_Project_ProgressPercent] DEFAULT ((0)),
		[StartDate] [datetime2] NULL,
		[PlannedEndDate] [datetime2] NULL,
		[ActualEndDate] [datetime2] NULL,
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[UpdatedAt] [datetime2] NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_Project] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_Project_Status] CHECK ([Status] IN (N''Planned'', N''Active'', N''OnHold'', N''Completed'', N''Cancelled'')),
	 CONSTRAINT [CK_Project_ProgressPercent] CHECK ([ProgressPercent] >= 0 AND [ProgressPercent] <= 100),
	 CONSTRAINT [FK_Project_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE SET NULL,
	 CONSTRAINT [FK_Project_Employee_ManagerEmployeeId] FOREIGN KEY ([ManagerEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE SET NULL
	);
END
';

    -- Section 3.43 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ProjectMember'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[ProjectMember](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[ProjectId] [int] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[RoleTitle] [nvarchar](100) NOT NULL,
		[AllocationPercent] [int] NOT NULL,
		[JoinedAt] [datetime2] NOT NULL,
		[LeftAt] [datetime2] NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_ProjectMember_IsActive] DEFAULT (CAST(1 AS bit)),
		[Notes] [nvarchar](500) NULL,
	 CONSTRAINT [PK_ProjectMember] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_ProjectMember_AllocationPercent] CHECK ([AllocationPercent] >= 1 AND [AllocationPercent] <= 100),
	 CONSTRAINT [FK_ProjectMember_Project_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Project] ([Id]),
	 CONSTRAINT [FK_ProjectMember_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId])
	);
END
';

    -- Section 3.44 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ProjectRoleRequirement'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[ProjectRoleRequirement](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[ProjectId] [int] NOT NULL,
		[RoleTitle] [nvarchar](100) NOT NULL,
		[CompetencyCode] [nvarchar](64) NOT NULL,
		[MinimumScore] [int] NOT NULL,
		[Weight] [decimal](9, 2) NOT NULL,
		[IsMandatory] [bit] NOT NULL CONSTRAINT [DF_ProjectRoleRequirement_IsMandatory] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_ProjectRoleRequirement] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_ProjectRoleRequirement_MinimumScore] CHECK ([MinimumScore] >= 0 AND [MinimumScore] <= 100),
	 CONSTRAINT [CK_ProjectRoleRequirement_Weight] CHECK ([Weight] > 0),
	 CONSTRAINT [FK_ProjectRoleRequirement_Project_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Project] ([Id])
	);
END
';

    -- Section 3.45 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_Project_Code'' AND object_id = OBJECT_ID(N''dbo.Project''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_Project_Code] ON [dbo].[Project] ([Code] ASC);
';

    -- Section 3.46 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_Project_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.Project''))
	CREATE NONCLUSTERED INDEX [IX_Project_DepartmentId] ON [dbo].[Project] ([DepartmentId] ASC);
';

    -- Section 3.47 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_Project_ManagerEmployeeId'' AND object_id = OBJECT_ID(N''dbo.Project''))
	CREATE NONCLUSTERED INDEX [IX_Project_ManagerEmployeeId] ON [dbo].[Project] ([ManagerEmployeeId] ASC);
';

    -- Section 3.48 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_Project_Status'' AND object_id = OBJECT_ID(N''dbo.Project''))
	CREATE NONCLUSTERED INDEX [IX_Project_Status] ON [dbo].[Project] ([Status] ASC);
';

    -- Section 3.49 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
SET QUOTED_IDENTIFIER ON
';

    -- Section 3.50 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ProjectMember'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_ProjectMember_Active'' AND object_id = OBJECT_ID(N''dbo.ProjectMember''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_ProjectMember_Active] ON [dbo].[ProjectMember] ([ProjectId] ASC, [EmployeeId] ASC, [RoleTitle] ASC) WHERE [IsActive] = 1;
';

    -- Section 3.51 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ProjectMember'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ProjectMember_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.ProjectMember''))
	CREATE NONCLUSTERED INDEX [IX_ProjectMember_EmployeeId] ON [dbo].[ProjectMember] ([EmployeeId] ASC);
';

    -- Section 3.52 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ProjectRoleRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_ProjectRoleRequirement_RoleCompetency'' AND object_id = OBJECT_ID(N''dbo.ProjectRoleRequirement''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_ProjectRoleRequirement_RoleCompetency] ON [dbo].[ProjectRoleRequirement] ([ProjectId] ASC, [RoleTitle] ASC, [CompetencyCode] ASC);
';

    -- Section 3.53 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Assessment execution, evaluation cycles, dimension scores, and project-linked evaluations. Idempotent. ******/
SET ANSI_NULLS ON
';

    -- Section 3.54 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
SET QUOTED_IDENTIFIER ON
';

    -- Section 3.55 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[EvaluationCycle](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[StartDate] [datetime2] NOT NULL,
		[EndDate] [datetime2] NOT NULL,
		[Status] [nvarchar](20) NOT NULL CONSTRAINT [DF_EvaluationCycle_Status] DEFAULT (N''Planned''),
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_EvaluationCycle_IsActive] DEFAULT (CAST(1 AS bit)),
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_EvaluationCycle] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EvaluationCycle_Status] CHECK ([Status] IN (N''Planned'', N''Active'', N''Closed'')),
	 CONSTRAINT [CK_EvaluationCycle_Dates] CHECK ([StartDate] <= [EndDate])
	);
END
';

    -- Section 3.56 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_EvaluationCycle_Code'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_EvaluationCycle_Code] ON [dbo].[EvaluationCycle] ([Code] ASC);
';

    -- Section 3.57 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycle_Status'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycle_Status] ON [dbo].[EvaluationCycle] ([Status] ASC);
';

    -- Section 3.58 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''ValidityDays'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [ValidityDays] [int] NULL;
END
';

    -- Section 3.59 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''MaxAttempts'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [MaxAttempts] [int] NULL;
END
';

    -- Section 3.60 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''RetakeCooldownDays'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [RetakeCooldownDays] [int] NULL;
END
';

    -- Section 3.61 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_ValidityDays''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_ValidityDays]
		CHECK ([ValidityDays] IS NULL OR [ValidityDays] >= 0);
END
';

    -- Section 3.62 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_MaxAttempts''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_MaxAttempts]
		CHECK ([MaxAttempts] IS NULL OR [MaxAttempts] >= 1);
END
';

    -- Section 3.63 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_RetakeCooldownDays''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_RetakeCooldownDays]
		CHECK ([RetakeCooldownDays] IS NULL OR [RetakeCooldownDays] >= 0);
END
';

    -- Section 3.64 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''ProjectId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [ProjectId] [int] NULL;
END
';

    -- Section 3.65 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluatorEmployeeId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [EvaluatorEmployeeId] [uniqueidentifier] NULL;
END
';

    -- Section 3.66 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluationType'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [EvaluationType] [nvarchar](20) NOT NULL
			CONSTRAINT [DF_AssessmentAssignment_EvaluationType] DEFAULT (N''Self'');
END
';

    -- Section 3.67 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluationCycleId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [EvaluationCycleId] [uniqueidentifier] NULL;
END
';

    -- Section 3.68 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''Status'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [Status] [nvarchar](20) NOT NULL
			CONSTRAINT [DF_AssessmentAssignment_Status] DEFAULT (N''Assigned'');
END
';

    -- Section 3.69 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''ExpiresAt'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [ExpiresAt] [datetime2](7) NULL;
END
';

    -- Section 3.70 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''CompletedAttemptId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment]
		ADD [CompletedAttemptId] [uniqueidentifier] NULL;
END
';

    -- Section 3.71 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_AssessmentAssignment_EvaluationType''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentAssignment_EvaluationType]
		CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- Section 3.72 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_AssessmentAssignment_Status''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentAssignment_Status]
		CHECK ([Status] IN (N''Assigned'', N''InProgress'', N''Submitted'', N''Expired'', N''Cancelled''));
END
';

    -- Section 3.73 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''ProjectId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [ProjectId] [int] NULL;
END
';

    -- Section 3.74 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''EvaluatorEmployeeId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [EvaluatorEmployeeId] [uniqueidentifier] NULL;
END
';

    -- Section 3.75 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''EvaluationType'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [EvaluationType] [nvarchar](20) NOT NULL
			CONSTRAINT [DF_AssessmentAttempt_EvaluationType] DEFAULT (N''Self'');
END
';

    -- Section 3.76 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''EvaluationCycleId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [EvaluationCycleId] [uniqueidentifier] NULL;
END
';

    -- Section 3.77 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''AttemptNumber'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [AttemptNumber] [int] NOT NULL
			CONSTRAINT [DF_AssessmentAttempt_AttemptNumber] DEFAULT ((1));
END
';

    -- Section 3.78 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''ValidUntil'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [ValidUntil] [datetime2](7) NULL;
END
';

    -- Section 3.79 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_AssessmentAttempt_EvaluationType''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentAttempt_EvaluationType]
		CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- Section 3.80 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_AssessmentAttempt_AttemptNumber''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentAttempt_AttemptNumber]
		CHECK ([AttemptNumber] >= 1);
END
';

    -- Section 3.81 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AttemptDimensionScore'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[AttemptDimensionScore](
		[Id] [uniqueidentifier] NOT NULL,
		[AttemptId] [uniqueidentifier] NOT NULL,
		[DimensionKey] [nvarchar](50) NOT NULL,
		[CompetencyId] [uniqueidentifier] NULL,
		[RawScore] [float] NOT NULL,
		[MaxScore] [float] NOT NULL,
		[NormalizedScore] [float] NOT NULL,
	 CONSTRAINT [PK_AttemptDimensionScore] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_AttemptDimensionScore_NormalizedScore] CHECK ([NormalizedScore] >= 0 AND [NormalizedScore] <= 100),
	 CONSTRAINT [FK_AttemptDimensionScore_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE CASCADE,
	 CONSTRAINT [FK_AttemptDimensionScore_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id])
	);
END
';

    -- Section 3.82 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AttemptDimensionScore'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_AttemptDimensionScore_AttemptDimension'' AND object_id = OBJECT_ID(N''dbo.AttemptDimensionScore''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_AttemptDimensionScore_AttemptDimension] ON [dbo].[AttemptDimensionScore] ([AttemptId] ASC, [DimensionKey] ASC);
';

    -- Section 3.83 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AttemptDimensionScore'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AttemptDimensionScore_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.AttemptDimensionScore''))
	CREATE NONCLUSTERED INDEX [IX_AttemptDimensionScore_CompetencyId] ON [dbo].[AttemptDimensionScore] ([CompetencyId] ASC);
';

    -- Section 3.84 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''ProjectId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAssignment_Project_ProjectId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAssignment_Project_ProjectId] FOREIGN KEY([ProjectId])
		REFERENCES [dbo].[Project] ([Id]);
END
';

    -- Section 3.85 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluatorEmployeeId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAssignment_Employee_EvaluatorEmployeeId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAssignment_Employee_EvaluatorEmployeeId] FOREIGN KEY([EvaluatorEmployeeId])
		REFERENCES [dbo].[Employee] ([EmployeeId]);
END
';

    -- Section 3.86 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluationCycleId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAssignment_EvaluationCycle_EvaluationCycleId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAssignment_EvaluationCycle_EvaluationCycleId] FOREIGN KEY([EvaluationCycleId])
		REFERENCES [dbo].[EvaluationCycle] ([Id]);
END
';

    -- Section 3.87 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAssignment'', N''CompletedAttemptId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAssignment_AssessmentAttempt_CompletedAttemptId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAssignment_AssessmentAttempt_CompletedAttemptId] FOREIGN KEY([CompletedAttemptId])
		REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]);
END
';

    -- Section 3.88 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Project'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAttempt'', N''ProjectId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAttempt_Project_ProjectId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAttempt_Project_ProjectId] FOREIGN KEY([ProjectId])
		REFERENCES [dbo].[Project] ([Id]);
END
';

    -- Section 3.89 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''EvaluatorEmployeeId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAttempt_Employee_EvaluatorEmployeeId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAttempt_Employee_EvaluatorEmployeeId] FOREIGN KEY([EvaluatorEmployeeId])
		REFERENCES [dbo].[Employee] ([EmployeeId]);
END
';

    -- Section 3.90 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAttempt'', N''EvaluationCycleId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.foreign_keys
	WHERE name = N''FK_AssessmentAttempt_EvaluationCycle_EvaluationCycleId''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAttempt_EvaluationCycle_EvaluationCycleId] FOREIGN KEY([EvaluationCycleId])
		REFERENCES [dbo].[EvaluationCycle] ([Id]);
END
';

    -- Section 3.91 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAssignment_ProjectId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAssignment_ProjectId] ON [dbo].[AssessmentAssignment] ([ProjectId] ASC);
';

    -- Section 3.92 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAssignment_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAssignment_EvaluationCycleId] ON [dbo].[AssessmentAssignment] ([EvaluationCycleId] ASC);
';

    -- Section 3.93 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAssignment_EvaluatorEmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAssignment_EvaluatorEmployeeId] ON [dbo].[AssessmentAssignment] ([EvaluatorEmployeeId] ASC);
';

    -- Section 3.94 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAssignment_CompletedAttemptId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAssignment_CompletedAttemptId] ON [dbo].[AssessmentAssignment] ([CompletedAttemptId] ASC);
';

    -- Drop legacy AssessmentAssignment uniqueness on (EmployeeId, AssessmentId) if present
    EXEC sp_executesql N'
IF EXISTS (
	SELECT 1
	FROM sys.key_constraints
	WHERE name = N''UQ_AssessmentAssignment_Employee''
	  AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAssignment] DROP CONSTRAINT [UQ_AssessmentAssignment_Employee];
END
IF EXISTS (
	SELECT 1
	FROM sys.indexes
	WHERE name = N''UQ_AssessmentAssignment_Employee''
	  AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment'')
	  AND is_unique_constraint = 0)
BEGIN
	DROP INDEX [UQ_AssessmentAssignment_Employee] ON [dbo].[AssessmentAssignment];
END
';

    -- Unfiltered unique AssessmentAssignment context index
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAssignment'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluationCycleId'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluationType'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''EvaluatorEmployeeId'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAssignment'', N''ProjectId'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.indexes
	WHERE name = N''UX_AssessmentAssignment_Context''
	  AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment'')
	  AND is_unique = 1
	  AND filter_definition IS NULL)
BEGIN
	IF EXISTS (
		SELECT 1
		FROM sys.indexes
		WHERE name = N''UX_AssessmentAssignment_Context''
		  AND object_id = OBJECT_ID(N''dbo.AssessmentAssignment''))
	BEGIN
		DROP INDEX [UX_AssessmentAssignment_Context] ON [dbo].[AssessmentAssignment];
	END
	CREATE UNIQUE NONCLUSTERED INDEX [UX_AssessmentAssignment_Context] ON [dbo].[AssessmentAssignment]
	(
		[EmployeeId] ASC,
		[AssessmentId] ASC,
		[EvaluationCycleId] ASC,
		[EvaluationType] ASC,
		[EvaluatorEmployeeId] ASC,
		[ProjectId] ASC
	);
END
';

    -- Section 3.95 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAttempt_ProjectId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAttempt_ProjectId] ON [dbo].[AssessmentAttempt] ([ProjectId] ASC);
';

    -- Section 3.96 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAttempt_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAttempt_EvaluationCycleId] ON [dbo].[AssessmentAttempt] ([EvaluationCycleId] ASC);
';

    -- Section 3.97 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAttempt_EvaluatorEmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAttempt_EvaluatorEmployeeId] ON [dbo].[AssessmentAttempt] ([EvaluatorEmployeeId] ASC);
';

    -- Section 3.98 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[AssessmentEvidence](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[AttemptId] [uniqueidentifier] NULL,
		[ProjectId] [int] NULL,
		[CompetencyId] [uniqueidentifier] NULL,
		[EvidenceType] [nvarchar](32) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Description] [nvarchar](2000) NULL,
		[ReferencePathOrUrl] [nvarchar](500) NULL,
		[RecordedAt] [datetime2] NOT NULL,
		[RecordedBy] [nvarchar](100) NULL,
		[VerificationStatus] [nvarchar](20) NOT NULL CONSTRAINT [DF_AssessmentEvidence_VerificationStatus] DEFAULT (N''Pending''),
		[VerifiedBy] [nvarchar](100) NULL,
		[VerifiedAt] [datetime2] NULL,
		[ValidUntil] [datetime2] NULL,
	 CONSTRAINT [PK_AssessmentEvidence] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_AssessmentEvidence_EvidenceType] CHECK ([EvidenceType] IN (N''WorkSample'', N''ProjectDeliverable'', N''MeetingMinutes'', N''Document'', N''Approval'', N''BehavioralExample'')),
	 CONSTRAINT [CK_AssessmentEvidence_VerificationStatus] CHECK ([VerificationStatus] IN (N''Pending'', N''Verified'', N''Rejected'')),
	 CONSTRAINT [FK_AssessmentEvidence_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentEvidence_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentEvidence_Project_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Project] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentEvidence_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.99 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_EmployeeId] ON [dbo].[AssessmentEvidence] ([EmployeeId] ASC);
';

    -- Section 3.100 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_AttemptId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_AttemptId] ON [dbo].[AssessmentEvidence] ([AttemptId] ASC);
';

    -- Section 3.101 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_ProjectId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_ProjectId] ON [dbo].[AssessmentEvidence] ([ProjectId] ASC);
';

    -- Section 3.102 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_CompetencyId] ON [dbo].[AssessmentEvidence] ([CompetencyId] ASC);
';

    -- Section 3.103 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_VerificationStatus'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_VerificationStatus] ON [dbo].[AssessmentEvidence] ([VerificationStatus] ASC);
';

    -- Section 3.104 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[PerformanceBarrierFactor](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NULL,
		[AttemptId] [uniqueidentifier] NULL,
		[Category] [nvarchar](20) NOT NULL,
		[Severity] [int] NOT NULL,
		[Description] [nvarchar](2000) NOT NULL,
		[ImpactNote] [nvarchar](1000) NULL,
		[RecordedAt] [datetime2] NOT NULL,
		[RecordedBy] [nvarchar](100) NULL,
		[ResolvedAt] [datetime2] NULL,
	 CONSTRAINT [PK_PerformanceBarrierFactor] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_PerformanceBarrierFactor_Category] CHECK ([Category] IN (N''Individual'', N''Managerial'', N''Process'', N''Resource'', N''External'')),
	 CONSTRAINT [CK_PerformanceBarrierFactor_Severity] CHECK ([Severity] >= 1 AND [Severity] <= 5),
	 CONSTRAINT [FK_PerformanceBarrierFactor_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_PerformanceBarrierFactor_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_PerformanceBarrierFactor_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.105 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PerformanceBarrierFactor_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.PerformanceBarrierFactor''))
	CREATE NONCLUSTERED INDEX [IX_PerformanceBarrierFactor_EmployeeId] ON [dbo].[PerformanceBarrierFactor] ([EmployeeId] ASC);
';

    -- Section 3.106 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PerformanceBarrierFactor_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.PerformanceBarrierFactor''))
	CREATE NONCLUSTERED INDEX [IX_PerformanceBarrierFactor_EvaluationCycleId] ON [dbo].[PerformanceBarrierFactor] ([EvaluationCycleId] ASC);
';

    -- Section 3.107 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PerformanceBarrierFactor_AttemptId'' AND object_id = OBJECT_ID(N''dbo.PerformanceBarrierFactor''))
	CREATE NONCLUSTERED INDEX [IX_PerformanceBarrierFactor_AttemptId] ON [dbo].[PerformanceBarrierFactor] ([AttemptId] ASC);
';

    -- Section 3.108 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PerformanceBarrierFactor_Category'' AND object_id = OBJECT_ID(N''dbo.PerformanceBarrierFactor''))
	CREATE NONCLUSTERED INDEX [IX_PerformanceBarrierFactor_Category] ON [dbo].[PerformanceBarrierFactor] ([Category] ASC);
';

    -- Section 3.109 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PerformanceBarrierFactor'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PerformanceBarrierFactor_ResolvedAt'' AND object_id = OBJECT_ID(N''dbo.PerformanceBarrierFactor''))
	CREATE NONCLUSTERED INDEX [IX_PerformanceBarrierFactor_ResolvedAt] ON [dbo].[PerformanceBarrierFactor] ([ResolvedAt] ASC);
';

    -- Section 3.110 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.Assessment'', N''EvaluationAxis'') IS NULL
BEGIN
	ALTER TABLE [dbo].[Assessment]
		ADD [EvaluationAxis] [nvarchar](20) NOT NULL
			CONSTRAINT [DF_Assessment_EvaluationAxis] DEFAULT (N''General'');
END
';

    -- Section 3.111 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.Assessment'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.Assessment'', N''EvaluationAxis'') IS NOT NULL
   AND NOT EXISTS (
	SELECT 1
	FROM sys.check_constraints
	WHERE name = N''CK_Assessment_EvaluationAxis''
	  AND parent_object_id = OBJECT_ID(N''dbo.Assessment''))
BEGIN
	ALTER TABLE [dbo].[Assessment] WITH CHECK
		ADD CONSTRAINT [CK_Assessment_EvaluationAxis]
		CHECK ([EvaluationAxis] IN (N''General'', N''Performance'', N''Potential'', N''Criticality''));
END
';

    -- Section 3.112 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeCriticalityAssessment'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[EmployeeCriticalityAssessment](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[RoleCriticalityLevel] [int] NOT NULL,
		[KnowledgeScarcityLevel] [int] NOT NULL,
		[ReplacementRiskLevel] [int] NOT NULL,
		[SummaryScore] [decimal](5, 2) NOT NULL,
		[Notes] [nvarchar](1000) NULL,
		[AssessedAt] [datetime2](7) NOT NULL,
		[AssessedBy] [nvarchar](100) NULL,
		[ValidUntil] [datetime2](7) NULL,
	 CONSTRAINT [PK_EmployeeCriticalityAssessment] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EmployeeCriticalityAssessment_RoleCriticalityLevel] CHECK ([RoleCriticalityLevel] >= 1 AND [RoleCriticalityLevel] <= 5),
	 CONSTRAINT [CK_EmployeeCriticalityAssessment_KnowledgeScarcityLevel] CHECK ([KnowledgeScarcityLevel] >= 1 AND [KnowledgeScarcityLevel] <= 5),
	 CONSTRAINT [CK_EmployeeCriticalityAssessment_ReplacementRiskLevel] CHECK ([ReplacementRiskLevel] >= 1 AND [ReplacementRiskLevel] <= 5),
	 CONSTRAINT [CK_EmployeeCriticalityAssessment_SummaryScore] CHECK ([SummaryScore] >= 0 AND [SummaryScore] <= 100),
	 CONSTRAINT [FK_EmployeeCriticalityAssessment_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId])
	);
END
';

    -- Section 3.113 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeCriticalityAssessment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EmployeeCriticalityAssessment_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.EmployeeCriticalityAssessment''))
	CREATE NONCLUSTERED INDEX [IX_EmployeeCriticalityAssessment_EmployeeId] ON [dbo].[EmployeeCriticalityAssessment] ([EmployeeId] ASC);
';

    -- Section 3.114 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeCriticalityAssessment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EmployeeCriticalityAssessment_EmployeeAssessedAt'' AND object_id = OBJECT_ID(N''dbo.EmployeeCriticalityAssessment''))
	CREATE NONCLUSTERED INDEX [IX_EmployeeCriticalityAssessment_EmployeeAssessedAt] ON [dbo].[EmployeeCriticalityAssessment] ([EmployeeId] ASC, [AssessedAt] ASC);
';

    -- Section 3.115 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Job profile catalog, 4D productivity KPIs, competency gates, and employee assignments. Idempotent. ******/
IF OBJECT_ID(N''dbo.JobProfile'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[JobProfile](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[JobFamily] [nvarchar](32) NOT NULL,
		[CareerTrack] [nvarchar](32) NOT NULL,
		[Level] [int] NOT NULL,
		[Purpose] [nvarchar](2000) NULL,
		[Responsibilities] [nvarchar](4000) NULL,
		[AuthorityLimits] [nvarchar](2000) NULL,
		[DepartmentId] [smallint] NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_JobProfile_IsActive] DEFAULT (CAST(1 AS bit)),
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[UpdatedAt] [datetime2] NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_JobProfile] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_JobProfile_JobFamily] CHECK ([JobFamily] IN (N''Administrative'', N''Technical'', N''Operational'', N''Service'', N''Management'')),
	 CONSTRAINT [CK_JobProfile_CareerTrack] CHECK ([CareerTrack] IN (N''Specialist'', N''Management'', N''Project'')),
	 CONSTRAINT [CK_JobProfile_Level] CHECK ([Level] >= 1 AND [Level] <= 10),
	 CONSTRAINT [FK_JobProfile_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId])
	);
END
';

    -- Section 3.116 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfile'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfile_Code'' AND object_id = OBJECT_ID(N''dbo.JobProfile''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_JobProfile_Code] ON [dbo].[JobProfile] ([Code] ASC);
';

    -- Section 3.117 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfile'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_JobProfile_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.JobProfile''))
	CREATE NONCLUSTERED INDEX [IX_JobProfile_DepartmentId] ON [dbo].[JobProfile] ([DepartmentId] ASC);
';

    -- Section 3.118 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileKpi'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[JobProfileKpi](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileId] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Dimension] [nvarchar](32) NOT NULL,
		[WeightPercent] [decimal](9, 4) NOT NULL,
		[IsReverseScored] [bit] NOT NULL CONSTRAINT [DF_JobProfileKpi_IsReverseScored] DEFAULT (CAST(0 AS bit)),
		[TargetValue] [decimal](18, 4) NOT NULL,
		[MinAcceptableValue] [decimal](18, 4) NOT NULL,
		[MaxScoreValue] [decimal](18, 4) NOT NULL,
		[DataSource] [nvarchar](200) NULL,
		[MissingDataPolicy] [nvarchar](32) NOT NULL CONSTRAINT [DF_JobProfileKpi_MissingDataPolicy] DEFAULT (N''Zero''),
	 CONSTRAINT [PK_JobProfileKpi] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_JobProfileKpi_Dimension] CHECK ([Dimension] IN (N''Quantity'', N''Quality'', N''Timeliness'', N''OrganizationalImpact'')),
	 CONSTRAINT [CK_JobProfileKpi_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100),
	 CONSTRAINT [CK_JobProfileKpi_MissingDataPolicy] CHECK ([MissingDataPolicy] IN (N''Zero'', N''Skip'', N''Fail'')),
	 CONSTRAINT [FK_JobProfileKpi_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id])
	);
END
';

    -- Section 3.119 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfileKpi_ProfileCode'' AND object_id = OBJECT_ID(N''dbo.JobProfileKpi''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_JobProfileKpi_ProfileCode] ON [dbo].[JobProfileKpi] ([JobProfileId] ASC, [Code] ASC);
';

    -- Section 3.120 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileCompetency'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[JobProfileCompetency](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileId] [uniqueidentifier] NOT NULL,
		[CompetencyId] [uniqueidentifier] NOT NULL,
		[RequiredLevel] [int] NOT NULL,
		[IsCritical] [bit] NOT NULL CONSTRAINT [DF_JobProfileCompetency_IsCritical] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_JobProfileCompetency] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_JobProfileCompetency_RequiredLevel] CHECK ([RequiredLevel] >= 1 AND [RequiredLevel] <= 5),
	 CONSTRAINT [FK_JobProfileCompetency_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id]),
	 CONSTRAINT [FK_JobProfileCompetency_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id])
	);
END
';

    -- Section 3.121 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileCompetency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfileCompetency_ProfileCompetency'' AND object_id = OBJECT_ID(N''dbo.JobProfileCompetency''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_JobProfileCompetency_ProfileCompetency] ON [dbo].[JobProfileCompetency] ([JobProfileId] ASC, [CompetencyId] ASC);
';

    -- Section 3.122 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileCompetency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_JobProfileCompetency_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.JobProfileCompetency''))
	CREATE NONCLUSTERED INDEX [IX_JobProfileCompetency_CompetencyId] ON [dbo].[JobProfileCompetency] ([CompetencyId] ASC);
';

    -- Section 3.123 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeJobAssignment'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[EmployeeJobAssignment](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[JobProfileId] [uniqueidentifier] NOT NULL,
		[EffectiveFrom] [datetime2] NOT NULL,
		[EffectiveTo] [datetime2] NULL,
		[IsPrimary] [bit] NOT NULL CONSTRAINT [DF_EmployeeJobAssignment_IsPrimary] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_EmployeeJobAssignment] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EmployeeJobAssignment_Dates] CHECK ([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]),
	 CONSTRAINT [FK_EmployeeJobAssignment_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]),
	 CONSTRAINT [FK_EmployeeJobAssignment_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id])
	);
END
';

    -- Section 3.124 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeJobAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EmployeeJobAssignment_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.EmployeeJobAssignment''))
	CREATE NONCLUSTERED INDEX [IX_EmployeeJobAssignment_EmployeeId] ON [dbo].[EmployeeJobAssignment] ([EmployeeId] ASC);
';

    -- Section 3.125 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeJobAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EmployeeJobAssignment_JobProfileId'' AND object_id = OBJECT_ID(N''dbo.EmployeeJobAssignment''))
	CREATE NONCLUSTERED INDEX [IX_EmployeeJobAssignment_JobProfileId] ON [dbo].[EmployeeJobAssignment] ([JobProfileId] ASC);
';

    -- Section 3.126 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Object:  Governance, Appeals, Score Calibration & IDP Tables ******/
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[AssessmentAppeal](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[AttemptId] [uniqueidentifier] NOT NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[EvidenceSummary] [nvarchar](1000) NULL,
		[Status] [nvarchar](20) NOT NULL CONSTRAINT [DF_AssessmentAppeal_Status] DEFAULT (N''Submitted''),
		[SubmittedAt] [datetime2] NOT NULL,
		[ReviewerEmployeeId] [uniqueidentifier] NULL,
		[ReviewNotes] [nvarchar](1000) NULL,
		[ResolvedAt] [datetime2] NULL,
		[ResolutionDecision] [nvarchar](500) NULL,
	 CONSTRAINT [PK_AssessmentAppeal] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_AssessmentAppeal_Status] CHECK ([Status] IN (N''Submitted'', N''UnderReview'', N''Upheld'', N''Adjusted'', N''Rejected'')),
	 CONSTRAINT [FK_AssessmentAppeal_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentAppeal_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentAppeal_Employee_ReviewerEmployeeId] FOREIGN KEY ([ReviewerEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.127 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAppeal_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAppeal''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAppeal_EmployeeId] ON [dbo].[AssessmentAppeal] ([EmployeeId] ASC);
';

    -- Section 3.128 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAppeal_AttemptId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAppeal''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAppeal_AttemptId] ON [dbo].[AssessmentAppeal] ([AttemptId] ASC);
';

    -- Section 3.129 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAppeal_ReviewerEmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAppeal''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAppeal_ReviewerEmployeeId] ON [dbo].[AssessmentAppeal] ([ReviewerEmployeeId] ASC);
';

    -- Section 3.130 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAppeal_Status'' AND object_id = OBJECT_ID(N''dbo.AssessmentAppeal''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAppeal_Status] ON [dbo].[AssessmentAppeal] ([Status] ASC);
';

    -- Section 3.131 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ScoreAdjustmentAudit'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[ScoreAdjustmentAudit](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[AttemptId] [uniqueidentifier] NOT NULL,
		[AppealId] [int] NULL,
		[OldScore] [decimal](12, 2) NOT NULL,
		[NewScore] [decimal](12, 2) NOT NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[ChangedBy] [nvarchar](100) NOT NULL,
		[ChangedAt] [datetime2] NOT NULL,
		[ApprovedBy] [nvarchar](100) NULL,
		[IsCalibrationAdjustment] [bit] NOT NULL CONSTRAINT [DF_ScoreAdjustmentAudit_IsCalibrationAdjustment] DEFAULT ((0)),
	 CONSTRAINT [PK_ScoreAdjustmentAudit] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_ScoreAdjustmentAudit_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_ScoreAdjustmentAudit_AssessmentAppeal_AppealId] FOREIGN KEY ([AppealId]) REFERENCES [dbo].[AssessmentAppeal] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.132 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ScoreAdjustmentAudit'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ScoreAdjustmentAudit_AttemptId'' AND object_id = OBJECT_ID(N''dbo.ScoreAdjustmentAudit''))
	CREATE NONCLUSTERED INDEX [IX_ScoreAdjustmentAudit_AttemptId] ON [dbo].[ScoreAdjustmentAudit] ([AttemptId] ASC);
';

    -- Section 3.133 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ScoreAdjustmentAudit'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ScoreAdjustmentAudit_AppealId'' AND object_id = OBJECT_ID(N''dbo.ScoreAdjustmentAudit''))
	CREATE NONCLUSTERED INDEX [IX_ScoreAdjustmentAudit_AppealId] ON [dbo].[ScoreAdjustmentAudit] ([AppealId] ASC);
';

    -- Section 3.134 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ScoreAdjustmentAudit'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ScoreAdjustmentAudit_ChangedAt'' AND object_id = OBJECT_ID(N''dbo.ScoreAdjustmentAudit''))
	CREATE NONCLUSTERED INDEX [IX_ScoreAdjustmentAudit_ChangedAt] ON [dbo].[ScoreAdjustmentAudit] ([ChangedAt] ASC);
';

    -- Section 3.135 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IndividualDevelopmentPlan'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[IndividualDevelopmentPlan](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NULL,
		[TargetRoleTitle] [nvarchar](150) NOT NULL,
		[TargetCareerTrack] [nvarchar](20) NOT NULL CONSTRAINT [DF_IndividualDevelopmentPlan_TargetCareerTrack] DEFAULT (N''Specialist''),
		[ReadinessLevel] [nvarchar](20) NOT NULL CONSTRAINT [DF_IndividualDevelopmentPlan_ReadinessLevel] DEFAULT (N''NotYetAssessed''),
		[Status] [nvarchar](20) NOT NULL CONSTRAINT [DF_IndividualDevelopmentPlan_Status] DEFAULT (N''Draft''),
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NOT NULL,
		[NextReviewDate] [datetime2] NULL,
	 CONSTRAINT [PK_IndividualDevelopmentPlan] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_IndividualDevelopmentPlan_TargetCareerTrack] CHECK ([TargetCareerTrack] IN (N''Specialist'', N''Management'', N''Project'')),
	 CONSTRAINT [CK_IndividualDevelopmentPlan_ReadinessLevel] CHECK ([ReadinessLevel] IN (N''ReadyNow'', N''ReadySoon'', N''Developing'', N''NotYetAssessed'')),
	 CONSTRAINT [CK_IndividualDevelopmentPlan_Status] CHECK ([Status] IN (N''Draft'', N''Active'', N''Completed'', N''Reviewed'')),
	 CONSTRAINT [FK_IndividualDevelopmentPlan_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_IndividualDevelopmentPlan_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.136 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IndividualDevelopmentPlan'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_IndividualDevelopmentPlan_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.IndividualDevelopmentPlan''))
	CREATE NONCLUSTERED INDEX [IX_IndividualDevelopmentPlan_EmployeeId] ON [dbo].[IndividualDevelopmentPlan] ([EmployeeId] ASC);
';

    -- Section 3.137 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IndividualDevelopmentPlan'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_IndividualDevelopmentPlan_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.IndividualDevelopmentPlan''))
	CREATE NONCLUSTERED INDEX [IX_IndividualDevelopmentPlan_EvaluationCycleId] ON [dbo].[IndividualDevelopmentPlan] ([EvaluationCycleId] ASC);
';

    -- Section 3.138 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IndividualDevelopmentPlan'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_IndividualDevelopmentPlan_ReadinessLevel'' AND object_id = OBJECT_ID(N''dbo.IndividualDevelopmentPlan''))
	CREATE NONCLUSTERED INDEX [IX_IndividualDevelopmentPlan_ReadinessLevel] ON [dbo].[IndividualDevelopmentPlan] ([ReadinessLevel] ASC);
';

    -- Section 3.139 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IdpActionItem'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[IdpActionItem](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[PlanId] [int] NOT NULL,
		[CompetencyId] [uniqueidentifier] NULL,
		[CurrentLevel] [int] NOT NULL,
		[TargetLevel] [int] NOT NULL,
		[ActionType] [nvarchar](20) NOT NULL CONSTRAINT [DF_IdpActionItem_ActionType] DEFAULT (N''Training''),
		[Description] [nvarchar](1000) NOT NULL,
		[OwnerName] [nvarchar](100) NULL,
		[DueDate] [datetime2] NULL,
		[SuccessCriteria] [nvarchar](500) NULL,
		[Status] [nvarchar](20) NOT NULL CONSTRAINT [DF_IdpActionItem_Status] DEFAULT (N''Planned''),
		[EffectivenessNote] [nvarchar](1000) NULL,
	 CONSTRAINT [PK_IdpActionItem] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_IdpActionItem_CurrentLevel] CHECK ([CurrentLevel] >= 1 AND [CurrentLevel] <= 5),
	 CONSTRAINT [CK_IdpActionItem_TargetLevel] CHECK ([TargetLevel] >= 1 AND [TargetLevel] <= 5),
	 CONSTRAINT [CK_IdpActionItem_ActionType] CHECK ([ActionType] IN (N''Training'', N''Project'', N''Coaching'', N''Mentoring'', N''JobRotation'')),
	 CONSTRAINT [CK_IdpActionItem_Status] CHECK ([Status] IN (N''Planned'', N''InProgress'', N''Completed'', N''Cancelled'')),
	 CONSTRAINT [FK_IdpActionItem_IndividualDevelopmentPlan_PlanId] FOREIGN KEY ([PlanId]) REFERENCES [dbo].[IndividualDevelopmentPlan] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_IdpActionItem_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- Section 3.140 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IdpActionItem'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_IdpActionItem_PlanId'' AND object_id = OBJECT_ID(N''dbo.IdpActionItem''))
	CREATE NONCLUSTERED INDEX [IX_IdpActionItem_PlanId] ON [dbo].[IdpActionItem] ([PlanId] ASC);
';

    -- Section 3.141 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.IdpActionItem'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_IdpActionItem_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.IdpActionItem''))
	CREATE NONCLUSTERED INDEX [IX_IdpActionItem_CompetencyId] ON [dbo].[IdpActionItem] ([CompetencyId] ASC);
';

    -- Section 3.142 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Org chart positions and department parent safety. Idempotent and backward-compatible. ******/
IF OBJECT_ID(N''dbo.Department'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_Department_NotSelfParent'' AND parent_object_id = OBJECT_ID(N''dbo.Department''))
	ALTER TABLE [dbo].[Department] WITH CHECK ADD CONSTRAINT [CK_Department_NotSelfParent] CHECK ([ParentDepartmentId] IS NULL OR [ParentDepartmentId] <> [DepartmentId]);
';

    -- Section 3.143 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgPosition'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[OrgPosition](
		[Id] [uniqueidentifier] NOT NULL,
		[DepartmentId] [smallint] NOT NULL,
		[Title] [nvarchar](100) NOT NULL,
		[JobProfileId] [uniqueidentifier] NULL,
		[ReportsToPositionId] [uniqueidentifier] NULL,
		[OccupantEmployeeId] [uniqueidentifier] NULL,
		[SortOrder] [int] NOT NULL CONSTRAINT [DF_OrgPosition_SortOrder] DEFAULT ((0)),
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_OrgPosition_IsActive] DEFAULT (CAST(1 AS bit)),
		[Description] [nvarchar](500) NULL,
	 CONSTRAINT [PK_OrgPosition] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_OrgPosition_NotSelfReport] CHECK ([ReportsToPositionId] IS NULL OR [ReportsToPositionId] <> [Id]),
	 CONSTRAINT [FK_OrgPosition_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]),
	 CONSTRAINT [FK_OrgPosition_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id]),
	 CONSTRAINT [FK_OrgPosition_OrgPosition_ReportsToPositionId] FOREIGN KEY ([ReportsToPositionId]) REFERENCES [dbo].[OrgPosition] ([Id]),
	 CONSTRAINT [FK_OrgPosition_Employee_OccupantEmployeeId] FOREIGN KEY ([OccupantEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId])
	);
END
';

    -- Section 3.144 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgPosition'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgPosition_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.OrgPosition''))
	CREATE NONCLUSTERED INDEX [IX_OrgPosition_DepartmentId] ON [dbo].[OrgPosition] ([DepartmentId] ASC);
';

    -- Section 3.145 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgPosition'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgPosition_JobProfileId'' AND object_id = OBJECT_ID(N''dbo.OrgPosition''))
	CREATE NONCLUSTERED INDEX [IX_OrgPosition_JobProfileId] ON [dbo].[OrgPosition] ([JobProfileId] ASC);
';

    -- Section 3.146 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgPosition'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgPosition_ReportsToPositionId'' AND object_id = OBJECT_ID(N''dbo.OrgPosition''))
	CREATE NONCLUSTERED INDEX [IX_OrgPosition_ReportsToPositionId] ON [dbo].[OrgPosition] ([ReportsToPositionId] ASC);
';

    -- Section 3.147 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgPosition'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_OrgPosition_OccupantEmployeeId'' AND object_id = OBJECT_ID(N''dbo.OrgPosition''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgPosition_OccupantEmployeeId] ON [dbo].[OrgPosition] ([OccupantEmployeeId] ASC) WHERE [OccupantEmployeeId] IS NOT NULL;
';

    -- Section 3.148 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Compensation policy rules, snapshots, and automatic adjustment history. Idempotent. ******/
IF OBJECT_ID(N''dbo.CompensationPolicyRule'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[CompensationPolicyRule](
		[Id] [uniqueidentifier] NOT NULL,
		[Name] [nvarchar](200) NOT NULL,
		[RuleType] [nvarchar](40) NOT NULL,
		[CalculationMode] [nvarchar](32) NOT NULL,
		[ElementCode] [nvarchar](40) NOT NULL,
		[ElementTitle] [nvarchar](100) NOT NULL,
		[Amount] [decimal](18, 0) NOT NULL,
		[Percentage] [decimal](9, 4) NOT NULL,
		[Multiplier] [decimal](9, 4) NOT NULL CONSTRAINT [DF_CompensationPolicyRule_Multiplier] DEFAULT ((1)),
		[TiersJson] [nvarchar](4000) NULL,
		[Formula] [nvarchar](500) NULL,
		[FilterJobProfileId] [uniqueidentifier] NULL,
		[FilterDepartmentId] [smallint] NULL,
		[FilterMinGrade] [int] NULL,
		[FilterMaxGrade] [int] NULL,
		[FilterCooperationTypeId] [tinyint] NULL,
		[FilterEmploymentStatus] [nvarchar](20) NULL,
		[FilterJobFamily] [nvarchar](32) NULL,
		[FilterPositionTitleContains] [nvarchar](100) NULL,
		[Priority] [int] NOT NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_CompensationPolicyRule_IsActive] DEFAULT (CAST(1 AS bit)),
		[EffectiveFrom] [datetime2] NOT NULL,
		[EffectiveTo] [datetime2] NULL,
		[Description] [nvarchar](1000) NULL,
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[UpdatedAt] [datetime2] NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_CompensationPolicyRule] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_CompensationPolicyRule_RuleType] CHECK ([RuleType] IN (N''BaseSalaryByPosition'', N''ResponsibilityAllowance'', N''TenureBonus'', N''PerformanceMultiplier'', N''EducationAllowance'', N''HousingOrTransportAllowance'', N''CustomFormula'')),
	 CONSTRAINT [CK_CompensationPolicyRule_CalculationMode] CHECK ([CalculationMode] IN (N''FixedAmount'', N''PercentageOfBase'', N''Multiplier'', N''Tiered'')),
	 CONSTRAINT [CK_CompensationPolicyRule_Priority] CHECK ([Priority] >= 0),
	 CONSTRAINT [CK_CompensationPolicyRule_Dates] CHECK ([EffectiveTo] IS NULL OR [EffectiveTo] >= [EffectiveFrom]),
	 CONSTRAINT [CK_CompensationPolicyRule_Grade] CHECK (([FilterMinGrade] IS NULL OR [FilterMinGrade] >= 1) AND ([FilterMaxGrade] IS NULL OR [FilterMaxGrade] <= 10) AND ([FilterMinGrade] IS NULL OR [FilterMaxGrade] IS NULL OR [FilterMinGrade] <= [FilterMaxGrade])),
	 CONSTRAINT [FK_CompensationPolicyRule_JobProfile_FilterJobProfileId] FOREIGN KEY ([FilterJobProfileId]) REFERENCES [dbo].[JobProfile] ([Id]),
	 CONSTRAINT [FK_CompensationPolicyRule_Department_FilterDepartmentId] FOREIGN KEY ([FilterDepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId])
	);
END
';

    -- Section 3.149 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationPolicyRule'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CompensationPolicyRule_Priority'' AND object_id = OBJECT_ID(N''dbo.CompensationPolicyRule''))
	CREATE NONCLUSTERED INDEX [IX_CompensationPolicyRule_Priority] ON [dbo].[CompensationPolicyRule] ([Priority] ASC);
';

    -- Section 3.150 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationPolicyRule'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CompensationPolicyRule_IsActive'' AND object_id = OBJECT_ID(N''dbo.CompensationPolicyRule''))
	CREATE NONCLUSTERED INDEX [IX_CompensationPolicyRule_IsActive] ON [dbo].[CompensationPolicyRule] ([IsActive] ASC);
';

    -- Section 3.151 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationPolicyRule'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CompensationPolicyRule_RuleType'' AND object_id = OBJECT_ID(N''dbo.CompensationPolicyRule''))
	CREATE NONCLUSTERED INDEX [IX_CompensationPolicyRule_RuleType] ON [dbo].[CompensationPolicyRule] ([RuleType] ASC);
';

    -- Section 3.152 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeCompensationSnapshot'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[EmployeeCompensationSnapshot](
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[BaseSalary] [decimal](18, 0) NOT NULL,
		[TotalPackage] [decimal](18, 0) NOT NULL,
		[PreviousTotal] [decimal](18, 0) NOT NULL,
		[BreakdownJson] [nvarchar](max) NOT NULL,
		[StateFingerprint] [nvarchar](64) NOT NULL,
		[LastTriggerReason] [nvarchar](80) NOT NULL,
		[CalculatedAt] [datetime2] NOT NULL,
		[CalculatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_EmployeeCompensationSnapshot] PRIMARY KEY CLUSTERED ([EmployeeId] ASC),
	 CONSTRAINT [FK_EmployeeCompensationSnapshot_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE CASCADE
	);
END
';

    -- Section 3.153 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationAdjustmentLog'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[CompensationAdjustmentLog](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[TriggerReason] [nvarchar](80) NOT NULL,
		[PreviousTotal] [decimal](18, 0) NOT NULL,
		[NewTotal] [decimal](18, 0) NOT NULL,
		[Delta] [decimal](18, 0) NOT NULL,
		[PreviousSalary] [decimal](18, 0) NOT NULL,
		[NewSalary] [decimal](18, 0) NOT NULL,
		[PreviousBreakdownJson] [nvarchar](max) NOT NULL,
		[NewBreakdownJson] [nvarchar](max) NOT NULL,
		[Explanation] [nvarchar](4000) NULL,
		[OccurredAt] [datetime2] NOT NULL,
		[Actor] [nvarchar](100) NOT NULL,
	 CONSTRAINT [PK_CompensationAdjustmentLog] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_CompensationAdjustmentLog_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE CASCADE
	);
END
';

    -- Section 3.154 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationAdjustmentLog'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CompensationAdjustmentLog_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.CompensationAdjustmentLog''))
	CREATE NONCLUSTERED INDEX [IX_CompensationAdjustmentLog_EmployeeId] ON [dbo].[CompensationAdjustmentLog] ([EmployeeId] ASC);
';

    -- Section 3.155 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationAdjustmentLog'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CompensationAdjustmentLog_OccurredAt'' AND object_id = OBJECT_ID(N''dbo.CompensationAdjustmentLog''))
	CREATE NONCLUSTERED INDEX [IX_CompensationAdjustmentLog_OccurredAt] ON [dbo].[CompensationAdjustmentLog] ([OccurredAt] ASC);
';

    -- Section 3.156 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CompensationPolicyRule'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM [dbo].[CompensationPolicyRule])
BEGIN
	INSERT [dbo].[CompensationPolicyRule] ([Id], [Name], [RuleType], [CalculationMode], [ElementCode], [ElementTitle], [Amount], [Percentage], [Multiplier], [TiersJson], [Formula], [FilterJobProfileId], [FilterDepartmentId], [FilterMinGrade], [FilterMaxGrade], [FilterCooperationTypeId], [FilterEmploymentStatus], [FilterJobFamily], [FilterPositionTitleContains], [Priority], [IsActive], [EffectiveFrom], [EffectiveTo], [Description], [CreatedAt], [CreatedBy], [UpdatedAt], [UpdatedBy])
	VALUES
	(N''c0a1e001-1111-4a01-9c01-000000000001'', N''حقوق پایه بر اساس سطح شغل'', N''BaseSalaryByPosition'', N''Tiered'', N''BaseSalary'', N''حقوق پایه'', CAST(0 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), N''[{"min":1,"max":2,"amount":70000000},{"min":3,"max":4,"amount":95000000},{"min":5,"max":6,"amount":130000000},{"min":7,"max":8,"amount":180000000},{"min":9,"max":10,"amount":240000000}]'', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 10, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''حقوق پایه ماهانه بر اساس سطح شناسنامه شغل.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000002'', N''حق مسئولیت مشاغل مدیریتی'', N''ResponsibilityAllowance'', N''PercentageOfBase'', N''Responsibility'', N''حق سمت / مسئولیت'', CAST(0 AS Decimal(18, 0)), CAST(15 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, N''Management'', NULL, 20, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''پانزده درصد حقوق پایه برای خانواده شغلی مدیریتی.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000003'', N''پایه سنوات سالانه'', N''TenureBonus'', N''FixedAmount'', N''Tenure'', N''پایه سنوات'', CAST(2000000 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 30, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''دو میلیون ریال به ازای هر سال سابقه از تاریخ شروع همکاری.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000004'', N''فوق‌العاده عملکرد'', N''PerformanceMultiplier'', N''Tiered'', N''Performance'', N''فوق‌العاده عملکرد'', CAST(0 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), N''[{"min":0,"max":59.99,"percentage":0},{"min":60,"max":79.99,"percentage":5},{"min":80,"max":100,"percentage":10}]'', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 40, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''درصد از پایه بر اساس آخرین امتیاز ارزیابی.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000005'', N''فوق‌العاده مدرک تحصیلی'', N''EducationAllowance'', N''Tiered'', N''Education'', N''فوق‌العاده مدرک'', CAST(0 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), N''[{"min":4,"max":4,"percentage":5},{"min":5,"max":5,"percentage":10},{"min":6,"max":6,"percentage":15}]'', NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 50, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''کارشناسی ۵٪، کارشناسی ارشد ۱۰٪، دکتری ۱۵٪ حقوق پایه.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000006'', N''حق مسکن'', N''HousingOrTransportAllowance'', N''FixedAmount'', N''Housing'', N''حق مسکن'', CAST(9000000 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 60, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''مبلغ ثابت ماهانه حق مسکن.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL),
	(N''c0a1e001-1111-4a01-9c01-000000000007'', N''حق ایاب و ذهاب'', N''HousingOrTransportAllowance'', N''FixedAmount'', N''Transport'', N''حق ایاب و ذهاب'', CAST(4000000 AS Decimal(18, 0)), CAST(0 AS Decimal(9, 4)), CAST(1 AS Decimal(9, 4)), NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL, 70, 1, CAST(N''2020-01-01T00:00:00'' AS DateTime2), NULL, N''مبلغ ثابت ماهانه ایاب و ذهاب.'', SYSUTCDATETIME(), N''سامانه'', NULL, NULL);
END
';

    -- Section 3.157 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
/****** Fine-grained permission matrix, per-user overrides, and access audit. Idempotent. ******/
IF OBJECT_ID(N''dbo.RolePermissionRule'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[RolePermissionRule](
		[Id] [uniqueidentifier] NOT NULL,
		[RoleName] [nvarchar](32) NOT NULL,
		[PermissionKey] [nvarchar](80) NOT NULL,
		[IsGranted] [bit] NOT NULL,
		[UpdatedAt] [datetime2] NOT NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_RolePermissionRule] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_RolePermissionRule_RoleKey] UNIQUE NONCLUSTERED ([RoleName] ASC, [PermissionKey] ASC)
	);
END
';

    -- Section 3.158 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.UserPermissionOverride'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[UserPermissionOverride](
		[Id] [uniqueidentifier] NOT NULL,
		[AppUserId] [uniqueidentifier] NOT NULL,
		[PermissionKey] [nvarchar](80) NOT NULL,
		[Effect] [nvarchar](16) NOT NULL,
		[UpdatedAt] [datetime2] NOT NULL,
		[UpdatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_UserPermissionOverride] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_UserPermissionOverride_UserKey] UNIQUE NONCLUSTERED ([AppUserId] ASC, [PermissionKey] ASC),
	 CONSTRAINT [CK_UserPermissionOverride_Effect] CHECK ([Effect] IN (N''Inherit'', N''Allow'', N''Deny'')),
	 CONSTRAINT [FK_UserPermissionOverride_AppUser_AppUserId] FOREIGN KEY ([AppUserId]) REFERENCES [dbo].[AppUser] ([AppUserId]) ON DELETE CASCADE
	);
END
';

    -- Section 3.159 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PermissionAuditLog'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[PermissionAuditLog](
		[Id] [uniqueidentifier] NOT NULL,
		[ActorUserId] [uniqueidentifier] NULL,
		[ActorName] [nvarchar](100) NOT NULL,
		[TargetKind] [nvarchar](16) NOT NULL,
		[TargetKey] [nvarchar](80) NOT NULL,
		[PermissionKey] [nvarchar](80) NOT NULL,
		[OldValue] [nvarchar](32) NOT NULL,
		[NewValue] [nvarchar](32) NOT NULL,
		[OccurredAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_PermissionAuditLog] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_PermissionAuditLog_TargetKind] CHECK ([TargetKind] IN (N''Role'', N''User''))
	);
END
';

    -- Section 3.160 (from DbScript.sql upgrade tail)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.PermissionAuditLog'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_PermissionAuditLog_OccurredAt'' AND object_id = OBJECT_ID(N''dbo.PermissionAuditLog''))
	CREATE NONCLUSTERED INDEX [IX_PermissionAuditLog_OccurredAt] ON [dbo].[PermissionAuditLog] ([OccurredAt] DESC);
';

    -- Section 3.161: Approved org chart - dbo.OrgChartVersion (PR #64, replaces Alter-ApprovedOrgChart.sql)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgChartVersion'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[OrgChartVersion](
		[VersionId] [uniqueidentifier] NOT NULL,
		[DepartmentId] [smallint] NOT NULL,
		[VersionNumber] [int] NOT NULL,
		[Status] [tinyint] NOT NULL,
		[CreatedAtUtc] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[ApprovedAtUtc] [datetime2] NULL,
		[ApprovedBy] [nvarchar](100) NULL,
		[ApprovalNote] [nvarchar](500) NULL,
		[ConcurrencyToken] [uniqueidentifier] NOT NULL,
	 CONSTRAINT [PK_OrgChartVersion] PRIMARY KEY CLUSTERED ([VersionId] ASC),
	 CONSTRAINT [CK_OrgChartVersion_Status] CHECK ([Status] IN (0, 1, 2)),
	 CONSTRAINT [FK_OrgChartVersion_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId])
	);
END
';

    -- Section 3.162: dbo.OrgChartVersion indexes (including filtered unique indexes for draft/approved)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgChartVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgChartVersion_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersion''))
	CREATE NONCLUSTERED INDEX [IX_OrgChartVersion_DepartmentId] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC);
IF OBJECT_ID(N''dbo.OrgChartVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_OrgChartVersion_Department_VersionNumber'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersion''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_Department_VersionNumber] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC, [VersionNumber] ASC);
IF OBJECT_ID(N''dbo.OrgChartVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_OrgChartVersion_DepartmentDraft'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersion''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_DepartmentDraft] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC) WHERE [Status] = 0;
IF OBJECT_ID(N''dbo.OrgChartVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_OrgChartVersion_DepartmentApproved'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersion''))
	CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_DepartmentApproved] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC) WHERE [Status] = 1;
';

    -- Section 3.163: Approved org chart - dbo.OrgChartVersionSeat (PR #64)
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgChartVersionSeat'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[OrgChartVersionSeat](
		[VersionId] [uniqueidentifier] NOT NULL,
		[SeatId] [uniqueidentifier] NOT NULL,
		[Title] [nvarchar](100) NOT NULL,
		[ReportsToSeatId] [uniqueidentifier] NULL,
		[JobProfileId] [uniqueidentifier] NULL,
		[Description] [nvarchar](500) NULL,
		[SortOrder] [int] NOT NULL CONSTRAINT [DF_OrgChartVersionSeat_SortOrder] DEFAULT ((0)),
	 CONSTRAINT [PK_OrgChartVersionSeat] PRIMARY KEY CLUSTERED ([VersionId] ASC, [SeatId] ASC),
	 CONSTRAINT [CK_OrgChartVersionSeat_NotSelfReport] CHECK ([ReportsToSeatId] IS NULL OR [ReportsToSeatId] <> [SeatId]),
	 CONSTRAINT [FK_OrgChartVersionSeat_OrgChartVersion_VersionId] FOREIGN KEY ([VersionId]) REFERENCES [dbo].[OrgChartVersion] ([VersionId]) ON DELETE CASCADE
	);
END
';

    -- Section 3.164: dbo.OrgChartVersionSeat indexes
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.OrgChartVersionSeat'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgChartVersionSeat_SeatId'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersionSeat''))
	CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_SeatId] ON [dbo].[OrgChartVersionSeat] ([SeatId] ASC);
IF OBJECT_ID(N''dbo.OrgChartVersionSeat'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgChartVersionSeat_ReportsToSeatId'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersionSeat''))
	CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_ReportsToSeatId] ON [dbo].[OrgChartVersionSeat] ([ReportsToSeatId] ASC);
IF OBJECT_ID(N''dbo.OrgChartVersionSeat'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_OrgChartVersionSeat_JobProfileId'' AND object_id = OBJECT_ID(N''dbo.OrgChartVersionSeat''))
	CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_JobProfileId] ON [dbo].[OrgChartVersionSeat] ([JobProfileId] ASC);
';


    /****** WP-DB v1.1 additive assessment schema. Idempotent. No seed rows. FeatureEnabled stays 0. ******/
    -- WP-DB pre-check FK target tables and key types
    EXEC sp_executesql N'
DECLARE @WpDbBad nvarchar(4000) = NULL;
IF OBJECT_ID(N''dbo.Employee'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.Employee.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.Employee'') AND c.name = N''EmployeeId'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.Employee.EmployeeId is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.AppUser'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.AppUser.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.AppUser'') AND c.name = N''AppUserId'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.AppUser.AppUserId is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.Department'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.Department.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.Department'') AND c.name = N''DepartmentId'' AND t.name = N''smallint'')
    RAISERROR(N''WP-DB pre-check failed: dbo.Department.DepartmentId is missing or is not smallint.'', 16, 1);
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.AssessmentAttempt.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.AssessmentAttempt'') AND c.name = N''AttemptId'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.AssessmentAttempt.AttemptId is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.AssessmentEvidence.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.AssessmentEvidence'') AND c.name = N''Id'' AND t.name = N''int'')
    RAISERROR(N''WP-DB pre-check failed: dbo.AssessmentEvidence.Id is missing or is not int.'', 16, 1);
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.EvaluationCycle.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.EvaluationCycle'') AND c.name = N''Id'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.EvaluationCycle.Id is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.EmployeeSupplement'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.EmployeeSupplement.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.EmployeeSupplement'') AND c.name = N''EmployeeSupplementId'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.EmployeeSupplement.EmployeeSupplementId is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.AssessmentAppeal'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.AssessmentAppeal.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.AssessmentAppeal'') AND c.name = N''Id'' AND t.name = N''int'')
    RAISERROR(N''WP-DB pre-check failed: dbo.AssessmentAppeal.Id is missing or is not int.'', 16, 1);
IF OBJECT_ID(N''dbo.JobProfile'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.JobProfile.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.JobProfile'') AND c.name = N''Id'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.JobProfile.Id is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.Competency'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.Competency.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.Competency'') AND c.name = N''Id'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.Competency.Id is missing or is not uniqueidentifier.'', 16, 1);
IF OBJECT_ID(N''dbo.EmployeeJobAssignment'', N''U'') IS NULL
    RAISERROR(N''WP-DB pre-check failed: missing table dbo.EmployeeJobAssignment.'', 16, 1);
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns c
    INNER JOIN sys.types t ON t.user_type_id = c.user_type_id
    WHERE c.object_id = OBJECT_ID(N''dbo.EmployeeJobAssignment'') AND c.name = N''Id'' AND t.name = N''uniqueidentifier'')
    RAISERROR(N''WP-DB pre-check failed: dbo.EmployeeJobAssignment.Id is missing or is not uniqueidentifier.'', 16, 1);
';

    -- WP-DB table dbo.AggregationPolicy
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicy'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AggregationPolicy](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_AggregationPolicy_IsActive] DEFAULT (CAST(1 AS bit)),
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_AggregationPolicy] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_AggregationPolicy_Code] UNIQUE NONCLUSTERED ([Code] ASC)
	);
END
';

    -- WP-DB table dbo.AggregationPolicyVersion
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AggregationPolicyVersion](
		[Id] [uniqueidentifier] NOT NULL,
		[PolicyId] [uniqueidentifier] NOT NULL,
		[VersionNumber] [int] NOT NULL,
		[EvaluationTypeScope] [nvarchar](20) NOT NULL,
		[MinPeerCount] [int] NOT NULL,
		[MinCoveragePercent] [decimal](9, 4) NOT NULL,
		[MissingSourcePolicy] [nvarchar](20) NOT NULL,
		[LateResponsePolicy] [nvarchar](20) NOT NULL,
		[DisagreementThreshold] [decimal](9, 4) NULL,
		[PublishedAt] [datetime2] NULL,
		[PublishedBy] [nvarchar](100) NULL,
		[IsImmutable] [bit] NOT NULL CONSTRAINT [DF_AggregationPolicyVersion_IsImmutable] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_AggregationPolicyVersion] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_AggregationPolicyVersion_PolicyVersion] UNIQUE NONCLUSTERED ([PolicyId] ASC, [VersionNumber] ASC),
	 CONSTRAINT [CK_AggregationPolicyVersion_VersionNumber] CHECK ([VersionNumber] >= 1),
	 CONSTRAINT [CK_AggregationPolicyVersion_EvaluationTypeScope] CHECK ([EvaluationTypeScope] IN (N''All'', N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam'')),
	 CONSTRAINT [CK_AggregationPolicyVersion_MinPeerCount] CHECK ([MinPeerCount] >= 0),
	 CONSTRAINT [CK_AggregationPolicyVersion_MinCoveragePercent] CHECK ([MinCoveragePercent] >= 0 AND [MinCoveragePercent] <= 100),
	 CONSTRAINT [CK_AggregationPolicyVersion_MissingSourcePolicy] CHECK ([MissingSourcePolicy] IN (N''Fail'', N''Skip'', N''Redistribute'')),
	 CONSTRAINT [CK_AggregationPolicyVersion_LateResponsePolicy] CHECK ([LateResponsePolicy] IN (N''Reject'', N''AcceptUntilClose'')),
	 CONSTRAINT [CK_AggregationPolicyVersion_DisagreementThreshold] CHECK ([DisagreementThreshold] IS NULL OR [DisagreementThreshold] >= 0),
	 CONSTRAINT [FK_AggregationPolicyVersion_AggregationPolicy_PolicyId] FOREIGN KEY ([PolicyId]) REFERENCES [dbo].[AggregationPolicy] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.AggregationPolicySourceWeight
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicySourceWeight'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AggregationPolicySourceWeight](
		[Id] [uniqueidentifier] NOT NULL,
		[PolicyVersionId] [uniqueidentifier] NOT NULL,
		[EvaluationType] [nvarchar](20) NOT NULL,
		[WeightPercent] [decimal](9, 4) NOT NULL,
	 CONSTRAINT [PK_AggregationPolicySourceWeight] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_AggregationPolicySourceWeight_VersionType] UNIQUE NONCLUSTERED ([PolicyVersionId] ASC, [EvaluationType] ASC),
	 CONSTRAINT [CK_AggregationPolicySourceWeight_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam'')),
	 CONSTRAINT [CK_AggregationPolicySourceWeight_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100),
	 CONSTRAINT [FK_AggregationPolicySourceWeight_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.JobProfileVersion
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[JobProfileVersion](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileId] [uniqueidentifier] NOT NULL,
		[VersionNumber] [int] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[JobFamily] [nvarchar](32) NOT NULL,
		[CareerTrack] [nvarchar](32) NOT NULL,
		[Level] [int] NOT NULL,
		[Purpose] [nvarchar](2000) NULL,
		[Responsibilities] [nvarchar](4000) NULL,
		[AuthorityLimits] [nvarchar](2000) NULL,
		[DepartmentId] [smallint] NULL,
		[PublishedAt] [datetime2] NULL,
		[PublishedBy] [nvarchar](100) NULL,
		[ContentHash] [nvarchar](64) NULL,
	 CONSTRAINT [PK_JobProfileVersion] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_JobProfileVersion_ProfileVersion] UNIQUE NONCLUSTERED ([JobProfileId] ASC, [VersionNumber] ASC),
	 CONSTRAINT [CK_JobProfileVersion_JobFamily] CHECK ([JobFamily] IN (N''Administrative'', N''Technical'', N''Operational'', N''Service'', N''Management'')),
	 CONSTRAINT [CK_JobProfileVersion_CareerTrack] CHECK ([CareerTrack] IN (N''Specialist'', N''Management'', N''Project'')),
	 CONSTRAINT [CK_JobProfileVersion_Level] CHECK ([Level] >= 1 AND [Level] <= 10),
	 CONSTRAINT [CK_JobProfileVersion_VersionNumber] CHECK ([VersionNumber] >= 1),
	 CONSTRAINT [FK_JobProfileVersion_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_JobProfileVersion_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.JobProfileVersionKpi
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[JobProfileVersionKpi](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileVersionId] [uniqueidentifier] NOT NULL,
		[SourceKpiId] [uniqueidentifier] NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Dimension] [nvarchar](32) NOT NULL,
		[WeightPercent] [decimal](9, 4) NOT NULL,
		[IsReverseScored] [bit] NOT NULL CONSTRAINT [DF_JobProfileVersionKpi_IsReverseScored] DEFAULT (CAST(0 AS bit)),
		[TargetValue] [decimal](18, 4) NOT NULL,
		[MinAcceptableValue] [decimal](18, 4) NOT NULL,
		[MaxScoreValue] [decimal](18, 4) NOT NULL,
		[DataSource] [nvarchar](200) NULL,
		[Unit] [nvarchar](32) NULL,
		[MissingDataPolicy] [nvarchar](32) NOT NULL,
	 CONSTRAINT [PK_JobProfileVersionKpi] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_JobProfileVersionKpi_VersionCode] UNIQUE NONCLUSTERED ([JobProfileVersionId] ASC, [Code] ASC),
	 CONSTRAINT [CK_JobProfileVersionKpi_Dimension] CHECK ([Dimension] IN (N''Quantity'', N''Quality'', N''Timeliness'', N''OrganizationalImpact'')),
	 CONSTRAINT [CK_JobProfileVersionKpi_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100),
	 CONSTRAINT [CK_JobProfileVersionKpi_MissingDataPolicy] CHECK ([MissingDataPolicy] IN (N''Zero'', N''Skip'', N''Fail'')),
	 CONSTRAINT [FK_JobProfileVersionKpi_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.JobProfileVersionCompetency
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[JobProfileVersionCompetency](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileVersionId] [uniqueidentifier] NOT NULL,
		[CompetencyId] [uniqueidentifier] NOT NULL,
		[RequiredLevel] [int] NOT NULL,
		[IsCritical] [bit] NOT NULL CONSTRAINT [DF_JobProfileVersionCompetency_IsCritical] DEFAULT (CAST(0 AS bit)),
	 CONSTRAINT [PK_JobProfileVersionCompetency] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_JobProfileVersionCompetency_VersionCompetency] UNIQUE NONCLUSTERED ([JobProfileVersionId] ASC, [CompetencyId] ASC),
	 CONSTRAINT [CK_JobProfileVersionCompetency_RequiredLevel] CHECK ([RequiredLevel] >= 1 AND [RequiredLevel] <= 5),
	 CONSTRAINT [FK_JobProfileVersionCompetency_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_JobProfileVersionCompetency_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvaluationCycleSnapshot
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationCycleSnapshot](
		[Id] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[AggregationPolicyVersionId] [uniqueidentifier] NULL,
		[TakenAt] [datetime2] NOT NULL,
		[TakenBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_EvaluationCycleSnapshot] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_EvaluationCycleSnapshot_EvaluationCycleId] UNIQUE NONCLUSTERED ([EvaluationCycleId] ASC),
	 CONSTRAINT [FK_EvaluationCycleSnapshot_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleSnapshot_AggregationPolicyVersion_AggregationPolicyVersionId] FOREIGN KEY ([AggregationPolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB column dbo.EvaluationCycle.LifecycleStatus
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationCycle'', N''LifecycleStatus'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle]
		ADD [LifecycleStatus] [nvarchar](20) NULL;
END
';

    -- WP-DB column dbo.EvaluationCycle.AggregationPolicyVersionId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationCycle'', N''AggregationPolicyVersionId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle]
		ADD [AggregationPolicyVersionId] [uniqueidentifier] NULL;
END
';

    -- WP-DB column dbo.EvaluationCycle.AppealDeadlineDays
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationCycle'', N''AppealDeadlineDays'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle]
		ADD [AppealDeadlineDays] [int] NULL;
END
';

    -- WP-DB column dbo.AssessmentAttempt.ResponseDisposition
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''ResponseDisposition'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [ResponseDisposition] [nvarchar](20) NULL;
END
';

    -- WP-DB column dbo.AssessmentAttempt.RecordedByUserId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAttempt'', N''RecordedByUserId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt]
		ADD [RecordedByUserId] [uniqueidentifier] NULL;
END
';

    -- WP-DB column dbo.AssessmentEvidence.EvaluationCycleId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentEvidence'', N''EvaluationCycleId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence]
		ADD [EvaluationCycleId] [uniqueidentifier] NULL;
END
';

    -- WP-DB column dbo.AssessmentEvidence.CriterionCode
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentEvidence'', N''CriterionCode'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence]
		ADD [CriterionCode] [nvarchar](64) NULL;
END
';

    -- WP-DB column dbo.AssessmentEvidence.ContentVersion
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentEvidence'', N''ContentVersion'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence]
		ADD [ContentVersion] [int] NULL CONSTRAINT [DF_AssessmentEvidence_ContentVersion] DEFAULT ((1));
END
';

    -- WP-DB column dbo.EmployeeSupplement.MatrixManagerEmployeeId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EmployeeSupplement'', N''MatrixManagerEmployeeId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EmployeeSupplement]
		ADD [MatrixManagerEmployeeId] [uniqueidentifier] NULL;
END
';

    -- WP-DB column dbo.AssessmentAppeal.DeadlineAt
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentAppeal'', N''DeadlineAt'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentAppeal]
		ADD [DeadlineAt] [datetime2] NULL;
END
';

    -- WP-DB column dbo.EvaluationCycle.SnapshotId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationCycle'', N''SnapshotId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle]
		ADD [SnapshotId] [uniqueidentifier] NULL;
END
';

    -- WP-DB column dbo.AssessmentEvidence.JobProfileVersionId
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.AssessmentEvidence'', N''JobProfileVersionId'') IS NULL
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence]
		ADD [JobProfileVersionId] [uniqueidentifier] NULL;
END
';

    -- WP-DB table dbo.EvaluationCycleEmployeeSnapshot
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationCycleEmployeeSnapshot](
		[Id] [uniqueidentifier] NOT NULL,
		[CycleSnapshotId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EmployeeJobAssignmentId] [uniqueidentifier] NULL,
		[JobProfileVersionId] [uniqueidentifier] NULL,
		[DirectManagerEmployeeId] [uniqueidentifier] NULL,
		[DepartmentId] [smallint] NULL,
		[EffectiveFrom] [datetime2] NULL,
	 CONSTRAINT [PK_EvaluationCycleEmployeeSnapshot] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_EvaluationCycleEmployeeSnapshot_SnapshotEmployee] UNIQUE NONCLUSTERED ([CycleSnapshotId] ASC, [EmployeeId] ASC),
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_EvaluationCycleSnapshot_CycleSnapshotId] FOREIGN KEY ([CycleSnapshotId]) REFERENCES [dbo].[EvaluationCycleSnapshot] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignment_EmployeeJobAssignmentId] FOREIGN KEY ([EmployeeJobAssignmentId]) REFERENCES [dbo].[EmployeeJobAssignment] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Employee_DirectManagerEmployeeId] FOREIGN KEY ([DirectManagerEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvaluationSourceResult
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationSourceResult](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[PolicyVersionId] [uniqueidentifier] NOT NULL,
		[EvaluationType] [nvarchar](20) NOT NULL,
		[Score] [float] NULL,
		[ValidResponseCount] [int] NOT NULL,
		[ExpectedResponseCount] [int] NOT NULL,
		[CoveragePercent] [decimal](9, 4) NULL,
		[MissingFlag] [bit] NOT NULL CONSTRAINT [DF_EvaluationSourceResult_MissingFlag] DEFAULT (CAST(0 AS bit)),
		[ComputedAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_EvaluationSourceResult] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EvaluationSourceResult_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam'')),
	 CONSTRAINT [CK_EvaluationSourceResult_ValidResponseCount] CHECK ([ValidResponseCount] >= 0),
	 CONSTRAINT [CK_EvaluationSourceResult_ExpectedResponseCount] CHECK ([ExpectedResponseCount] >= 0),
	 CONSTRAINT [CK_EvaluationSourceResult_CoveragePercent] CHECK ([CoveragePercent] IS NULL OR ([CoveragePercent] >= 0 AND [CoveragePercent] <= 100)),
	 CONSTRAINT [FK_EvaluationSourceResult_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationSourceResult_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationSourceResult_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvaluationAggregate
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationAggregate](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[PolicyVersionId] [uniqueidentifier] NOT NULL,
		[JobProfileVersionId] [uniqueidentifier] NULL,
		[Score] [float] NULL,
		[Status] [nvarchar](20) NOT NULL,
		[BreakdownJson] [nvarchar](max) NULL,
		[ComputedAt] [datetime2] NOT NULL,
		[ComputedBy] [nvarchar](100) NULL,
		[PreviousAggregateId] [uniqueidentifier] NULL,
	 CONSTRAINT [PK_EvaluationAggregate] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EvaluationAggregate_Status] CHECK ([Status] IN (N''Draft'', N''Published'', N''Superseded'')),
	 CONSTRAINT [FK_EvaluationAggregate_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationAggregate_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationAggregate_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationAggregate_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationAggregate_EvaluationAggregate_PreviousAggregateId] FOREIGN KEY ([PreviousAggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvaluationAggregateComponent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationAggregateComponent](
		[Id] [uniqueidentifier] NOT NULL,
		[AggregateId] [uniqueidentifier] NOT NULL,
		[AttemptId] [uniqueidentifier] NOT NULL,
		[EvaluationType] [nvarchar](20) NOT NULL,
		[RawScore] [float] NULL,
		[WeightApplied] [decimal](9, 4) NULL,
		[Included] [bit] NOT NULL CONSTRAINT [DF_EvaluationAggregateComponent_Included] DEFAULT (CAST(1 AS bit)),
		[ExcludeReason] [nvarchar](200) NULL,
	 CONSTRAINT [PK_EvaluationAggregateComponent] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EvaluationAggregateComponent_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam'')),
	 CONSTRAINT [FK_EvaluationAggregateComponent_EvaluationAggregate_AggregateId] FOREIGN KEY ([AggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvaluationAggregateComponent_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvidenceRequirement
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvidenceRequirement](
		[Id] [uniqueidentifier] NOT NULL,
		[JobProfileVersionId] [uniqueidentifier] NULL,
		[CompetencyId] [uniqueidentifier] NULL,
		[KpiCode] [nvarchar](64) NULL,
		[CriterionCode] [nvarchar](64) NOT NULL,
		[EvidenceType] [nvarchar](32) NULL,
		[MinimumCount] [int] NOT NULL,
		[MaxAgeDays] [int] NULL,
		[RequiresVerification] [bit] NOT NULL CONSTRAINT [DF_EvidenceRequirement_RequiresVerification] DEFAULT (CAST(0 AS bit)),
		[Sensitivity] [nvarchar](32) NULL,
	 CONSTRAINT [PK_EvidenceRequirement] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_EvidenceRequirement_MinimumCount] CHECK ([MinimumCount] >= 0),
	 CONSTRAINT [CK_EvidenceRequirement_MaxAgeDays] CHECK ([MaxAgeDays] IS NULL OR [MaxAgeDays] >= 0),
	 CONSTRAINT [CK_EvidenceRequirement_EvidenceType] CHECK ([EvidenceType] IS NULL OR [EvidenceType] IN (N''WorkSample'', N''ProjectDeliverable'', N''MeetingMinutes'', N''Document'', N''Approval'', N''BehavioralExample'')),
	 CONSTRAINT [FK_EvidenceRequirement_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvidenceRequirement_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.AssessmentEvidenceCriterionLink
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AssessmentEvidenceCriterionLink](
		[Id] [uniqueidentifier] NOT NULL,
		[EvidenceId] [int] NOT NULL,
		[CriterionCode] [nvarchar](64) NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
	 CONSTRAINT [PK_AssessmentEvidenceCriterionLink] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_AssessmentEvidenceCriterionLink_EvidenceCriterionCycle] UNIQUE NONCLUSTERED ([EvidenceId] ASC, [CriterionCode] ASC, [EvaluationCycleId] ASC),
	 CONSTRAINT [FK_AssessmentEvidenceCriterionLink_AssessmentEvidence_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [dbo].[AssessmentEvidence] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentEvidenceCriterionLink_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentEvidenceCriterionLink_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.AssessmentEvidenceVerificationEvent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AssessmentEvidenceVerificationEvent](
		[Id] [int] IDENTITY(1,1) NOT NULL,
		[EvidenceId] [int] NOT NULL,
		[FromStatus] [nvarchar](20) NULL,
		[ToStatus] [nvarchar](20) NOT NULL,
		[Actor] [nvarchar](100) NULL,
		[Reason] [nvarchar](max) NULL,
		[SelfReviewNote] [nvarchar](max) NULL,
		[OccurredAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_AssessmentEvidenceVerificationEvent] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_AssessmentEvidenceVerificationEvent_FromStatus] CHECK ([FromStatus] IS NULL OR [FromStatus] IN (N''Pending'', N''Verified'', N''Rejected'')),
	 CONSTRAINT [CK_AssessmentEvidenceVerificationEvent_ToStatus] CHECK ([ToStatus] IN (N''Pending'', N''Verified'', N''Rejected'')),
	 CONSTRAINT [FK_AssessmentEvidenceVerificationEvent_AssessmentEvidence_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [dbo].[AssessmentEvidence] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.KpiObservation
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[KpiObservation](
		[Id] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[JobProfileVersionId] [uniqueidentifier] NOT NULL,
		[JobProfileVersionKpiId] [uniqueidentifier] NOT NULL,
		[KpiCode] [nvarchar](64) NOT NULL,
		[PeriodStart] [datetime2] NOT NULL,
		[PeriodEnd] [datetime2] NOT NULL,
		[RawValue] [decimal](18, 4) NULL,
		[Unit] [nvarchar](32) NULL,
		[NormalizedValue] [decimal](18, 4) NULL,
		[SourceKind] [nvarchar](20) NOT NULL,
		[SourceRef] [nvarchar](200) NULL,
		[ObservedAt] [datetime2] NULL,
		[RecordedAt] [datetime2] NOT NULL,
		[RecordedBy] [nvarchar](100) NULL,
		[Status] [nvarchar](20) NOT NULL,
		[VerifiedBy] [nvarchar](100) NULL,
		[VerifiedAt] [datetime2] NULL,
	 CONSTRAINT [PK_KpiObservation] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_KpiObservation_SourceKind] CHECK ([SourceKind] IN (N''Manual'', N''Import'', N''System'')),
	 CONSTRAINT [CK_KpiObservation_Status] CHECK ([Status] IN (N''Missing'', N''PendingValidation'', N''Verified'', N''Rejected'', N''Disputed'', N''Excluded'')),
	 CONSTRAINT [CK_KpiObservation_Period] CHECK ([PeriodStart] <= [PeriodEnd]),
	 CONSTRAINT [FK_KpiObservation_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_KpiObservation_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_KpiObservation_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_KpiObservation_JobProfileVersionKpi_JobProfileVersionKpiId] FOREIGN KEY ([JobProfileVersionKpiId]) REFERENCES [dbo].[JobProfileVersionKpi] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.KpiObservationCorrection
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservationCorrection'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[KpiObservationCorrection](
		[Id] [uniqueidentifier] NOT NULL,
		[ObservationId] [uniqueidentifier] NOT NULL,
		[PreviousRawValue] [decimal](18, 4) NULL,
		[NewRawValue] [decimal](18, 4) NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[ApprovedBy] [nvarchar](100) NULL,
		[CorrectedAt] [datetime2] NOT NULL,
		[CorrectedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_KpiObservationCorrection] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_KpiObservationCorrection_KpiObservation_ObservationId] FOREIGN KEY ([ObservationId]) REFERENCES [dbo].[KpiObservation] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.DecisionCommittee
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommittee'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCommittee](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[Quorum] [int] NOT NULL,
		[MinApproveVotes] [int] NOT NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_DecisionCommittee_IsActive] DEFAULT (CAST(1 AS bit)),
	 CONSTRAINT [PK_DecisionCommittee] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_DecisionCommittee_Code] UNIQUE NONCLUSTERED ([Code] ASC),
	 CONSTRAINT [CK_DecisionCommittee_Quorum] CHECK ([Quorum] >= 1),
	 CONSTRAINT [CK_DecisionCommittee_MinApproveVotes] CHECK ([MinApproveVotes] >= 1)
	);
END
';

    -- WP-DB table dbo.DecisionCommitteeMember
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommitteeMember'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCommitteeMember](
		[Id] [uniqueidentifier] NOT NULL,
		[CommitteeId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[Role] [nvarchar](32) NOT NULL,
		[IsActive] [bit] NOT NULL CONSTRAINT [DF_DecisionCommitteeMember_IsActive] DEFAULT (CAST(1 AS bit)),
	 CONSTRAINT [PK_DecisionCommitteeMember] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_DecisionCommitteeMember_CommitteeEmployee] UNIQUE NONCLUSTERED ([CommitteeId] ASC, [EmployeeId] ASC),
	 CONSTRAINT [FK_DecisionCommitteeMember_DecisionCommittee_CommitteeId] FOREIGN KEY ([CommitteeId]) REFERENCES [dbo].[DecisionCommittee] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCommitteeMember_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.DecisionCase
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCase](
		[Id] [uniqueidentifier] NOT NULL,
		[CommitteeId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NULL,
		[AggregateId] [uniqueidentifier] NULL,
		[CaseType] [nvarchar](20) NOT NULL,
		[Status] [nvarchar](20) NOT NULL,
		[OpenedAt] [datetime2] NOT NULL,
		[OpenedBy] [nvarchar](100) NULL,
		[ClosedAt] [datetime2] NULL,
	 CONSTRAINT [PK_DecisionCase] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_DecisionCase_CaseType] CHECK ([CaseType] IN (N''Promotion'', N''Bonus'', N''Succession'', N''Other'')),
	 CONSTRAINT [CK_DecisionCase_Status] CHECK ([Status] IN (N''Pending'', N''Approved'', N''Rejected'', N''Returned'')),
	 CONSTRAINT [FK_DecisionCase_DecisionCommittee_CommitteeId] FOREIGN KEY ([CommitteeId]) REFERENCES [dbo].[DecisionCommittee] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCase_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCase_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCase_EvaluationAggregate_AggregateId] FOREIGN KEY ([AggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.DecisionCaseConflict
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseConflict'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCaseConflict](
		[Id] [uniqueidentifier] NOT NULL,
		[CaseId] [uniqueidentifier] NOT NULL,
		[MemberEmployeeId] [uniqueidentifier] NOT NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[DeclaredAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_DecisionCaseConflict] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_DecisionCaseConflict_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCaseConflict_Employee_MemberEmployeeId] FOREIGN KEY ([MemberEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.DecisionCaseVote
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCaseVote](
		[Id] [uniqueidentifier] NOT NULL,
		[CaseId] [uniqueidentifier] NOT NULL,
		[MemberEmployeeId] [uniqueidentifier] NOT NULL,
		[Vote] [nvarchar](20) NOT NULL,
		[Reason] [nvarchar](1000) NULL,
		[VotedAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_DecisionCaseVote] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_DecisionCaseVote_CaseMember] UNIQUE NONCLUSTERED ([CaseId] ASC, [MemberEmployeeId] ASC),
	 CONSTRAINT [CK_DecisionCaseVote_Vote] CHECK ([Vote] IN (N''Approve'', N''Reject'', N''Abstain'')),
	 CONSTRAINT [FK_DecisionCaseVote_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_DecisionCaseVote_Employee_MemberEmployeeId] FOREIGN KEY ([MemberEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.DecisionCaseMinutes
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseMinutes'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[DecisionCaseMinutes](
		[Id] [uniqueidentifier] NOT NULL,
		[CaseId] [uniqueidentifier] NOT NULL,
		[Body] [nvarchar](max) NOT NULL,
		[RecordedAt] [datetime2] NOT NULL,
		[RecordedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_DecisionCaseMinutes] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_DecisionCaseMinutes_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.EvaluationCycleEvent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEvent'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[EvaluationCycleEvent](
		[Id] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[FromStatus] [nvarchar](20) NULL,
		[ToStatus] [nvarchar](20) NOT NULL,
		[Reason] [nvarchar](1000) NULL,
		[Actor] [nvarchar](100) NULL,
		[OccurredAt] [datetime2] NOT NULL,
	 CONSTRAINT [PK_EvaluationCycleEvent] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_EvaluationCycleEvent_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.ShadowPayScenario
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[ShadowPayScenario](
		[Id] [uniqueidentifier] NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Title] [nvarchar](200) NOT NULL,
		[PolicyFingerprint] [nvarchar](128) NULL,
		[EvaluationCycleId] [uniqueidentifier] NULL,
		[TargetDepartmentId] [smallint] NULL,
		[CreatedAt] [datetime2] NOT NULL,
		[CreatedBy] [nvarchar](100) NULL,
		[AssumptionsJson] [nvarchar](max) NULL,
	 CONSTRAINT [PK_ShadowPayScenario] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_ShadowPayScenario_Code] UNIQUE NONCLUSTERED ([Code] ASC),
	 CONSTRAINT [FK_ShadowPayScenario_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_ShadowPayScenario_Department_TargetDepartmentId] FOREIGN KEY ([TargetDepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.ShadowPayScenarioEmployee
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[ShadowPayScenarioEmployee](
		[Id] [uniqueidentifier] NOT NULL,
		[ScenarioId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[InputScore] [float] NULL,
		[InputScoreSource] [nvarchar](32) NULL,
		[CurrentSalary] [decimal](18, 0) NULL,
		[SimulatedTotal] [decimal](18, 0) NULL,
		[Delta] [decimal](18, 0) NULL,
		[BreakdownJson] [nvarchar](max) NULL,
	 CONSTRAINT [PK_ShadowPayScenarioEmployee] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_ShadowPayScenarioEmployee_ScenarioEmployee] UNIQUE NONCLUSTERED ([ScenarioId] ASC, [EmployeeId] ASC),
	 CONSTRAINT [CK_ShadowPayScenarioEmployee_InputScoreSource] CHECK ([InputScoreSource] IS NULL OR [InputScoreSource] IN (N''LatestAttempt'', N''PublishedAggregate'')),
	 CONSTRAINT [FK_ShadowPayScenarioEmployee_ShadowPayScenario_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [dbo].[ShadowPayScenario] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_ShadowPayScenarioEmployee_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB table dbo.AssessmentQualityFlag
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NULL
BEGIN

	CREATE TABLE [dbo].[AssessmentQualityFlag](
		[Id] [uniqueidentifier] NOT NULL,
		[AttemptId] [uniqueidentifier] NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NULL,
		[FlagType] [nvarchar](32) NOT NULL,
		[Detail] [nvarchar](2000) NULL,
		[Status] [nvarchar](20) NOT NULL,
		[CreatedAt] [datetime2] NOT NULL,
		[ResolvedAt] [datetime2] NULL,
		[ResolvedBy] [nvarchar](100) NULL,
		[ResolutionReason] [nvarchar](1000) NULL,
	 CONSTRAINT [PK_AssessmentQualityFlag] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [FK_AssessmentQualityFlag_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentQualityFlag_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_AssessmentQualityFlag_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION
	);
END
';

    -- WP-DB FK FK_EvaluationCycle_AggregationPolicyVersion_AggregationPolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.EvaluationCycle'', N''AggregationPolicyVersionId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycle_AggregationPolicyVersion_AggregationPolicyVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle] WITH CHECK
		ADD CONSTRAINT [FK_EvaluationCycle_AggregationPolicyVersion_AggregationPolicyVersionId] FOREIGN KEY ([AggregationPolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB FK FK_AssessmentAttempt_AppUser_RecordedByUserId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AppUser'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentAttempt'', N''RecordedByUserId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentAttempt_AppUser_RecordedByUserId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
BEGIN
	ALTER TABLE [dbo].[AssessmentAttempt] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentAttempt_AppUser_RecordedByUserId] FOREIGN KEY ([RecordedByUserId]) REFERENCES [dbo].[AppUser] ([AppUserId]) ON DELETE NO ACTION;
END
';

    -- WP-DB FK FK_AssessmentEvidence_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentEvidence'', N''EvaluationCycleId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidence_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentEvidence_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB FK FK_EmployeeSupplement_Employee_MatrixManagerEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeSupplement'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.EmployeeSupplement'', N''MatrixManagerEmployeeId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EmployeeSupplement_Employee_MatrixManagerEmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.EmployeeSupplement''))
BEGIN
	ALTER TABLE [dbo].[EmployeeSupplement] WITH CHECK
		ADD CONSTRAINT [FK_EmployeeSupplement_Employee_MatrixManagerEmployeeId] FOREIGN KEY ([MatrixManagerEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB FK FK_EvaluationCycle_EvaluationCycleSnapshot_SnapshotId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.EvaluationCycle'', N''SnapshotId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycle_EvaluationCycleSnapshot_SnapshotId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle] WITH CHECK
		ADD CONSTRAINT [FK_EvaluationCycle_EvaluationCycleSnapshot_SnapshotId] FOREIGN KEY ([SnapshotId]) REFERENCES [dbo].[EvaluationCycleSnapshot] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB FK FK_AssessmentEvidence_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.AssessmentEvidence'', N''JobProfileVersionId'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidence_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence] WITH CHECK
		ADD CONSTRAINT [FK_AssessmentEvidence_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB check CK_EvaluationCycle_LifecycleStatus
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationCycle_LifecycleStatus'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle] WITH CHECK
		ADD CONSTRAINT [CK_EvaluationCycle_LifecycleStatus] CHECK ([LifecycleStatus] IS NULL OR [LifecycleStatus] IN (N''Draft'', N''Open'', N''Submitted'', N''UnderReview'', N''Calibrating'', N''Appealed'', N''Finalized'', N''Superseded'', N''Cancelled''));
END
';

    -- WP-DB check CK_EvaluationCycle_AppealDeadlineDays
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationCycle_AppealDeadlineDays'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycle] WITH CHECK
		ADD CONSTRAINT [CK_EvaluationCycle_AppealDeadlineDays] CHECK ([AppealDeadlineDays] IS NULL OR [AppealDeadlineDays] >= 0);
END
';

    -- WP-DB check CK_AssessmentEvidence_ContentVersion
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AssessmentEvidence_ContentVersion'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidence] WITH CHECK
		ADD CONSTRAINT [CK_AssessmentEvidence_ContentVersion] CHECK ([ContentVersion] IS NULL OR [ContentVersion] >= 1);
END
';

    -- WP-DB index IX_EvaluationCycle_AggregationPolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycle_AggregationPolicyVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycle_AggregationPolicyVersionId] ON [dbo].[EvaluationCycle] ([AggregationPolicyVersionId] ASC);
';

    -- WP-DB index IX_EvaluationCycle_SnapshotId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycle_SnapshotId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycle''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycle_SnapshotId] ON [dbo].[EvaluationCycle] ([SnapshotId] ASC);
';

    -- WP-DB index IX_AssessmentAttempt_RecordedByUserId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentAttempt_RecordedByUserId'' AND object_id = OBJECT_ID(N''dbo.AssessmentAttempt''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentAttempt_RecordedByUserId] ON [dbo].[AssessmentAttempt] ([RecordedByUserId] ASC);
';

    -- WP-DB index IX_AssessmentEvidence_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_EvaluationCycleId] ON [dbo].[AssessmentEvidence] ([EvaluationCycleId] ASC);
';

    -- WP-DB index IX_AssessmentEvidence_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidence_JobProfileVersionId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidence''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidence_JobProfileVersionId] ON [dbo].[AssessmentEvidence] ([JobProfileVersionId] ASC);
';

    -- WP-DB index IX_EmployeeSupplement_MatrixManagerEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EmployeeSupplement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EmployeeSupplement_MatrixManagerEmployeeId'' AND object_id = OBJECT_ID(N''dbo.EmployeeSupplement''))
	CREATE NONCLUSTERED INDEX [IX_EmployeeSupplement_MatrixManagerEmployeeId] ON [dbo].[EmployeeSupplement] ([MatrixManagerEmployeeId] ASC);
';

    -- WP-DB index IX_JobProfileVersion_DepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_JobProfileVersion_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
	CREATE NONCLUSTERED INDEX [IX_JobProfileVersion_DepartmentId] ON [dbo].[JobProfileVersion] ([DepartmentId] ASC);
';

    -- WP-DB index IX_JobProfileVersionCompetency_CompetencyId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_JobProfileVersionCompetency_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.JobProfileVersionCompetency''))
	CREATE NONCLUSTERED INDEX [IX_JobProfileVersionCompetency_CompetencyId] ON [dbo].[JobProfileVersionCompetency] ([CompetencyId] ASC);
';

    -- WP-DB index IX_EvaluationCycleSnapshot_AggregationPolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleSnapshot_AggregationPolicyVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleSnapshot_AggregationPolicyVersionId] ON [dbo].[EvaluationCycleSnapshot] ([AggregationPolicyVersionId] ASC);
';

    -- WP-DB index IX_EvaluationCycleEmployeeSnapshot_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEmployeeSnapshot_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEmployeeSnapshot_EmployeeId] ON [dbo].[EvaluationCycleEmployeeSnapshot] ([EmployeeId] ASC);
';

    -- WP-DB index IX_EvaluationSourceResult_EmployeeCycle
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationSourceResult_EmployeeCycle'' AND object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationSourceResult_EmployeeCycle] ON [dbo].[EvaluationSourceResult] ([EmployeeId] ASC, [EvaluationCycleId] ASC);
';

    -- WP-DB index IX_EvaluationAggregate_EmployeeCycle
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_EmployeeCycle'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_EmployeeCycle] ON [dbo].[EvaluationAggregate] ([EmployeeId] ASC, [EvaluationCycleId] ASC);
';

    -- WP-DB index IX_EvaluationAggregate_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_Status'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_Status] ON [dbo].[EvaluationAggregate] ([Status] ASC);
';

    -- WP-DB index IX_EvaluationAggregateComponent_AggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregateComponent_AggregateId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregateComponent''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregateComponent_AggregateId] ON [dbo].[EvaluationAggregateComponent] ([AggregateId] ASC);
';

    -- WP-DB index IX_EvaluationAggregateComponent_AttemptId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregateComponent_AttemptId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregateComponent''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregateComponent_AttemptId] ON [dbo].[EvaluationAggregateComponent] ([AttemptId] ASC);
';

    -- WP-DB index IX_EvidenceRequirement_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvidenceRequirement_JobProfileVersionId'' AND object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
	CREATE NONCLUSTERED INDEX [IX_EvidenceRequirement_JobProfileVersionId] ON [dbo].[EvidenceRequirement] ([JobProfileVersionId] ASC);
';

    -- WP-DB index IX_EvidenceRequirement_CompetencyId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvidenceRequirement_CompetencyId'' AND object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
	CREATE NONCLUSTERED INDEX [IX_EvidenceRequirement_CompetencyId] ON [dbo].[EvidenceRequirement] ([CompetencyId] ASC);
';

    -- WP-DB index IX_AssessmentEvidenceCriterionLink_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidenceCriterionLink_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidenceCriterionLink_EmployeeId] ON [dbo].[AssessmentEvidenceCriterionLink] ([EmployeeId] ASC);
';

    -- WP-DB index IX_AssessmentEvidenceVerificationEvent_EvidenceId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidenceVerificationEvent_EvidenceId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidenceVerificationEvent_EvidenceId] ON [dbo].[AssessmentEvidenceVerificationEvent] ([EvidenceId] ASC);
';

    -- WP-DB index IX_KpiObservation_EmployeeCycle
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservation_EmployeeCycle'' AND object_id = OBJECT_ID(N''dbo.KpiObservation''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservation_EmployeeCycle] ON [dbo].[KpiObservation] ([EmployeeId] ASC, [EvaluationCycleId] ASC);
';

    -- WP-DB index IX_KpiObservation_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservation_Status'' AND object_id = OBJECT_ID(N''dbo.KpiObservation''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservation_Status] ON [dbo].[KpiObservation] ([Status] ASC);
';

    -- WP-DB index IX_KpiObservationCorrection_ObservationId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservationCorrection'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservationCorrection_ObservationId'' AND object_id = OBJECT_ID(N''dbo.KpiObservationCorrection''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservationCorrection_ObservationId] ON [dbo].[KpiObservationCorrection] ([ObservationId] ASC);
';

    -- WP-DB index IX_DecisionCase_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCase_Status'' AND object_id = OBJECT_ID(N''dbo.DecisionCase''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCase_Status] ON [dbo].[DecisionCase] ([Status] ASC);
';

    -- WP-DB index IX_DecisionCase_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCase_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.DecisionCase''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCase_EmployeeId] ON [dbo].[DecisionCase] ([EmployeeId] ASC);
';

    -- WP-DB index IX_DecisionCaseConflict_CaseId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseConflict'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCaseConflict_CaseId'' AND object_id = OBJECT_ID(N''dbo.DecisionCaseConflict''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCaseConflict_CaseId] ON [dbo].[DecisionCaseConflict] ([CaseId] ASC);
';

    -- WP-DB index IX_DecisionCaseMinutes_CaseId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseMinutes'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCaseMinutes_CaseId'' AND object_id = OBJECT_ID(N''dbo.DecisionCaseMinutes''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCaseMinutes_CaseId] ON [dbo].[DecisionCaseMinutes] ([CaseId] ASC);
';

    -- WP-DB index IX_EvaluationCycleEvent_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEvent_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEvent''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEvent_EvaluationCycleId] ON [dbo].[EvaluationCycleEvent] ([EvaluationCycleId] ASC);
';

    -- WP-DB index IX_AssessmentQualityFlag_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentQualityFlag_Status'' AND object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentQualityFlag_Status] ON [dbo].[AssessmentQualityFlag] ([Status] ASC);
';

    -- WP-DB index IX_AssessmentQualityFlag_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentQualityFlag_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentQualityFlag_EmployeeId] ON [dbo].[AssessmentQualityFlag] ([EmployeeId] ASC);
';

    -- WP-DB repair unique UX_AggregationPolicy_Code
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicy'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_AggregationPolicy_Code'' AND object_id = OBJECT_ID(N''dbo.AggregationPolicy''))
	ALTER TABLE [dbo].[AggregationPolicy] ADD CONSTRAINT [UX_AggregationPolicy_Code] UNIQUE NONCLUSTERED ([Code] ASC);
';

    -- WP-DB repair unique UX_AggregationPolicyVersion_PolicyVersion
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_AggregationPolicyVersion_PolicyVersion'' AND object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
	ALTER TABLE [dbo].[AggregationPolicyVersion] ADD CONSTRAINT [UX_AggregationPolicyVersion_PolicyVersion] UNIQUE NONCLUSTERED ([PolicyId] ASC, [VersionNumber] ASC);
';

    -- WP-DB repair check CK_AggregationPolicyVersion_VersionNumber
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_VersionNumber'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_VersionNumber] CHECK ([VersionNumber] >= 1);
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_EvaluationTypeScope
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_EvaluationTypeScope'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_EvaluationTypeScope] CHECK ([EvaluationTypeScope] IN (N''All'', N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_MinPeerCount
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_MinPeerCount'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_MinPeerCount] CHECK ([MinPeerCount] >= 0);
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_MinCoveragePercent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_MinCoveragePercent'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_MinCoveragePercent] CHECK ([MinCoveragePercent] >= 0 AND [MinCoveragePercent] <= 100);
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_MissingSourcePolicy
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_MissingSourcePolicy'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_MissingSourcePolicy] CHECK ([MissingSourcePolicy] IN (N''Fail'', N''Skip'', N''Redistribute''));
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_LateResponsePolicy
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_LateResponsePolicy'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_LateResponsePolicy] CHECK ([LateResponsePolicy] IN (N''Reject'', N''AcceptUntilClose''));
END
';

    -- WP-DB repair check CK_AggregationPolicyVersion_DisagreementThreshold
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicyVersion_DisagreementThreshold'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicyVersion_DisagreementThreshold] CHECK ([DisagreementThreshold] IS NULL OR [DisagreementThreshold] >= 0);
END
';

    -- WP-DB repair FK FK_AggregationPolicyVersion_AggregationPolicy_PolicyId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicy'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AggregationPolicyVersion_AggregationPolicy_PolicyId'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicyVersion''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicyVersion] WITH CHECK ADD CONSTRAINT [FK_AggregationPolicyVersion_AggregationPolicy_PolicyId] FOREIGN KEY ([PolicyId]) REFERENCES [dbo].[AggregationPolicy] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_AggregationPolicySourceWeight_VersionType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicySourceWeight'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_AggregationPolicySourceWeight_VersionType'' AND object_id = OBJECT_ID(N''dbo.AggregationPolicySourceWeight''))
	ALTER TABLE [dbo].[AggregationPolicySourceWeight] ADD CONSTRAINT [UX_AggregationPolicySourceWeight_VersionType] UNIQUE NONCLUSTERED ([PolicyVersionId] ASC, [EvaluationType] ASC);
';

    -- WP-DB repair check CK_AggregationPolicySourceWeight_EvaluationType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicySourceWeight'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicySourceWeight_EvaluationType'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicySourceWeight''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicySourceWeight] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicySourceWeight_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- WP-DB repair check CK_AggregationPolicySourceWeight_WeightPercent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicySourceWeight'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AggregationPolicySourceWeight_WeightPercent'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicySourceWeight''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicySourceWeight] WITH CHECK ADD CONSTRAINT [CK_AggregationPolicySourceWeight_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100);
END
';

    -- WP-DB repair FK FK_AggregationPolicySourceWeight_AggregationPolicyVersion_PolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AggregationPolicySourceWeight'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AggregationPolicySourceWeight_AggregationPolicyVersion_PolicyVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.AggregationPolicySourceWeight''))
BEGIN
	ALTER TABLE [dbo].[AggregationPolicySourceWeight] WITH CHECK ADD CONSTRAINT [FK_AggregationPolicySourceWeight_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_JobProfileVersion_ProfileVersion
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfileVersion_ProfileVersion'' AND object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
	ALTER TABLE [dbo].[JobProfileVersion] ADD CONSTRAINT [UX_JobProfileVersion_ProfileVersion] UNIQUE NONCLUSTERED ([JobProfileId] ASC, [VersionNumber] ASC);
';

    -- WP-DB repair check CK_JobProfileVersion_JobFamily
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersion_JobFamily'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersion_JobFamily] CHECK ([JobFamily] IN (N''Administrative'', N''Technical'', N''Operational'', N''Service'', N''Management''));
END
';

    -- WP-DB repair check CK_JobProfileVersion_CareerTrack
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersion_CareerTrack'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersion_CareerTrack] CHECK ([CareerTrack] IN (N''Specialist'', N''Management'', N''Project''));
END
';

    -- WP-DB repair check CK_JobProfileVersion_Level
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersion_Level'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersion_Level] CHECK ([Level] >= 1 AND [Level] <= 10);
END
';

    -- WP-DB repair check CK_JobProfileVersion_VersionNumber
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersion_VersionNumber'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersion_VersionNumber] CHECK ([VersionNumber] >= 1);
END
';

    -- WP-DB repair FK FK_JobProfileVersion_JobProfile_JobProfileId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfile'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_JobProfileVersion_JobProfile_JobProfileId'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [FK_JobProfileVersion_JobProfile_JobProfileId] FOREIGN KEY ([JobProfileId]) REFERENCES [dbo].[JobProfile] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_JobProfileVersion_Department_DepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Department'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_JobProfileVersion_Department_DepartmentId'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersion''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersion] WITH CHECK ADD CONSTRAINT [FK_JobProfileVersion_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_JobProfileVersionKpi_VersionCode
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfileVersionKpi_VersionCode'' AND object_id = OBJECT_ID(N''dbo.JobProfileVersionKpi''))
	ALTER TABLE [dbo].[JobProfileVersionKpi] ADD CONSTRAINT [UX_JobProfileVersionKpi_VersionCode] UNIQUE NONCLUSTERED ([JobProfileVersionId] ASC, [Code] ASC);
';

    -- WP-DB repair check CK_JobProfileVersionKpi_Dimension
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersionKpi_Dimension'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionKpi''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionKpi] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersionKpi_Dimension] CHECK ([Dimension] IN (N''Quantity'', N''Quality'', N''Timeliness'', N''OrganizationalImpact''));
END
';

    -- WP-DB repair check CK_JobProfileVersionKpi_WeightPercent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersionKpi_WeightPercent'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionKpi''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionKpi] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersionKpi_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100);
END
';

    -- WP-DB repair check CK_JobProfileVersionKpi_MissingDataPolicy
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersionKpi_MissingDataPolicy'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionKpi''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionKpi] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersionKpi_MissingDataPolicy] CHECK ([MissingDataPolicy] IN (N''Zero'', N''Skip'', N''Fail''));
END
';

    -- WP-DB repair FK FK_JobProfileVersionKpi_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_JobProfileVersionKpi_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionKpi''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionKpi] WITH CHECK ADD CONSTRAINT [FK_JobProfileVersionKpi_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_JobProfileVersionCompetency_VersionCompetency
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_JobProfileVersionCompetency_VersionCompetency'' AND object_id = OBJECT_ID(N''dbo.JobProfileVersionCompetency''))
	ALTER TABLE [dbo].[JobProfileVersionCompetency] ADD CONSTRAINT [UX_JobProfileVersionCompetency_VersionCompetency] UNIQUE NONCLUSTERED ([JobProfileVersionId] ASC, [CompetencyId] ASC);
';

    -- WP-DB repair check CK_JobProfileVersionCompetency_RequiredLevel
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_JobProfileVersionCompetency_RequiredLevel'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionCompetency''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionCompetency] WITH CHECK ADD CONSTRAINT [CK_JobProfileVersionCompetency_RequiredLevel] CHECK ([RequiredLevel] >= 1 AND [RequiredLevel] <= 5);
END
';

    -- WP-DB repair FK FK_JobProfileVersionCompetency_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_JobProfileVersionCompetency_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionCompetency''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionCompetency] WITH CHECK ADD CONSTRAINT [FK_JobProfileVersionCompetency_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_JobProfileVersionCompetency_Competency_CompetencyId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionCompetency'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Competency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_JobProfileVersionCompetency_Competency_CompetencyId'' AND parent_object_id = OBJECT_ID(N''dbo.JobProfileVersionCompetency''))
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionCompetency] WITH CHECK ADD CONSTRAINT [FK_JobProfileVersionCompetency_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_EvaluationCycleSnapshot_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_EvaluationCycleSnapshot_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleSnapshot''))
	ALTER TABLE [dbo].[EvaluationCycleSnapshot] ADD CONSTRAINT [UX_EvaluationCycleSnapshot_EvaluationCycleId] UNIQUE NONCLUSTERED ([EvaluationCycleId] ASC);
';

    -- WP-DB repair FK FK_EvaluationCycleSnapshot_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleSnapshot_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleSnapshot_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleSnapshot_AggregationPolicyVersion_AggregationPolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleSnapshot_AggregationPolicyVersion_AggregationPolicyVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleSnapshot_AggregationPolicyVersion_AggregationPolicyVersionId] FOREIGN KEY ([AggregationPolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_EvaluationCycleEmployeeSnapshot_SnapshotEmployee
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_EvaluationCycleEmployeeSnapshot_SnapshotEmployee'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] ADD CONSTRAINT [UX_EvaluationCycleEmployeeSnapshot_SnapshotEmployee] UNIQUE NONCLUSTERED ([CycleSnapshotId] ASC, [EmployeeId] ASC);
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_EvaluationCycleSnapshot_CycleSnapshotId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycleSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_EvaluationCycleSnapshot_CycleSnapshotId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_EvaluationCycleSnapshot_CycleSnapshotId] FOREIGN KEY ([CycleSnapshotId]) REFERENCES [dbo].[EvaluationCycleSnapshot] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignment_EmployeeJobAssignmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EmployeeJobAssignment'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignment_EmployeeJobAssignmentId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignment_EmployeeJobAssignmentId] FOREIGN KEY ([EmployeeJobAssignmentId]) REFERENCES [dbo].[EmployeeJobAssignment] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_Employee_DirectManagerEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_Employee_DirectManagerEmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Employee_DirectManagerEmployeeId] FOREIGN KEY ([DirectManagerEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEmployeeSnapshot_Department_DepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Department'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEmployeeSnapshot_Department_DepartmentId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEmployeeSnapshot] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEmployeeSnapshot_Department_DepartmentId] FOREIGN KEY ([DepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_EvaluationSourceResult_EvaluationType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationSourceResult_EvaluationType'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [CK_EvaluationSourceResult_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- WP-DB repair check CK_EvaluationSourceResult_ValidResponseCount
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationSourceResult_ValidResponseCount'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [CK_EvaluationSourceResult_ValidResponseCount] CHECK ([ValidResponseCount] >= 0);
END
';

    -- WP-DB repair check CK_EvaluationSourceResult_ExpectedResponseCount
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationSourceResult_ExpectedResponseCount'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [CK_EvaluationSourceResult_ExpectedResponseCount] CHECK ([ExpectedResponseCount] >= 0);
END
';

    -- WP-DB repair check CK_EvaluationSourceResult_CoveragePercent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationSourceResult_CoveragePercent'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [CK_EvaluationSourceResult_CoveragePercent] CHECK ([CoveragePercent] IS NULL OR ([CoveragePercent] >= 0 AND [CoveragePercent] <= 100));
END
';

    -- WP-DB repair FK FK_EvaluationSourceResult_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationSourceResult_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [FK_EvaluationSourceResult_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationSourceResult_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationSourceResult_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [FK_EvaluationSourceResult_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationSourceResult_AggregationPolicyVersion_PolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationSourceResult_AggregationPolicyVersion_PolicyVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
BEGIN
	ALTER TABLE [dbo].[EvaluationSourceResult] WITH CHECK ADD CONSTRAINT [FK_EvaluationSourceResult_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_EvaluationAggregate_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationAggregate_Status'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [CK_EvaluationAggregate_Status] CHECK ([Status] IN (N''Draft'', N''Published'', N''Superseded''));
END
';

    -- WP-DB repair FK FK_EvaluationAggregate_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregate_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregate_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationAggregate_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregate_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregate_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationAggregate_AggregationPolicyVersion_PolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AggregationPolicyVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregate_AggregationPolicyVersion_PolicyVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregate_AggregationPolicyVersion_PolicyVersionId] FOREIGN KEY ([PolicyVersionId]) REFERENCES [dbo].[AggregationPolicyVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationAggregate_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregate_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregate_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationAggregate_EvaluationAggregate_PreviousAggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregate_EvaluationAggregate_PreviousAggregateId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregate_EvaluationAggregate_PreviousAggregateId] FOREIGN KEY ([PreviousAggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_EvaluationAggregateComponent_EvaluationType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvaluationAggregateComponent_EvaluationType'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregateComponent''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregateComponent] WITH CHECK ADD CONSTRAINT [CK_EvaluationAggregateComponent_EvaluationType] CHECK ([EvaluationType] IN (N''Self'', N''Manager'', N''Peer'', N''ThreeSixty'', N''TechnicalExam''));
END
';

    -- WP-DB repair FK FK_EvaluationAggregateComponent_EvaluationAggregate_AggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregateComponent_EvaluationAggregate_AggregateId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregateComponent''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregateComponent] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregateComponent_EvaluationAggregate_AggregateId] FOREIGN KEY ([AggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationAggregateComponent_AssessmentAttempt_AttemptId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregateComponent'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationAggregateComponent_AssessmentAttempt_AttemptId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationAggregateComponent''))
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregateComponent] WITH CHECK ADD CONSTRAINT [FK_EvaluationAggregateComponent_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_EvidenceRequirement_MinimumCount
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvidenceRequirement_MinimumCount'' AND parent_object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
BEGIN
	ALTER TABLE [dbo].[EvidenceRequirement] WITH CHECK ADD CONSTRAINT [CK_EvidenceRequirement_MinimumCount] CHECK ([MinimumCount] >= 0);
END
';

    -- WP-DB repair check CK_EvidenceRequirement_MaxAgeDays
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvidenceRequirement_MaxAgeDays'' AND parent_object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
BEGIN
	ALTER TABLE [dbo].[EvidenceRequirement] WITH CHECK ADD CONSTRAINT [CK_EvidenceRequirement_MaxAgeDays] CHECK ([MaxAgeDays] IS NULL OR [MaxAgeDays] >= 0);
END
';

    -- WP-DB repair check CK_EvidenceRequirement_EvidenceType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_EvidenceRequirement_EvidenceType'' AND parent_object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
BEGIN
	ALTER TABLE [dbo].[EvidenceRequirement] WITH CHECK ADD CONSTRAINT [CK_EvidenceRequirement_EvidenceType] CHECK ([EvidenceType] IS NULL OR [EvidenceType] IN (N''WorkSample'', N''ProjectDeliverable'', N''MeetingMinutes'', N''Document'', N''Approval'', N''BehavioralExample''));
END
';

    -- WP-DB repair FK FK_EvidenceRequirement_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvidenceRequirement_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
BEGIN
	ALTER TABLE [dbo].[EvidenceRequirement] WITH CHECK ADD CONSTRAINT [FK_EvidenceRequirement_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvidenceRequirement_Competency_CompetencyId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirement'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Competency'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvidenceRequirement_Competency_CompetencyId'' AND parent_object_id = OBJECT_ID(N''dbo.EvidenceRequirement''))
BEGIN
	ALTER TABLE [dbo].[EvidenceRequirement] WITH CHECK ADD CONSTRAINT [FK_EvidenceRequirement_Competency_CompetencyId] FOREIGN KEY ([CompetencyId]) REFERENCES [dbo].[Competency] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_AssessmentEvidenceCriterionLink_EvidenceCriterionCycle
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_AssessmentEvidenceCriterionLink_EvidenceCriterionCycle'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
	ALTER TABLE [dbo].[AssessmentEvidenceCriterionLink] ADD CONSTRAINT [UX_AssessmentEvidenceCriterionLink_EvidenceCriterionCycle] UNIQUE NONCLUSTERED ([EvidenceId] ASC, [CriterionCode] ASC, [EvaluationCycleId] ASC);
';

    -- WP-DB repair FK FK_AssessmentEvidenceCriterionLink_AssessmentEvidence_EvidenceId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidenceCriterionLink_AssessmentEvidence_EvidenceId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceCriterionLink] WITH CHECK ADD CONSTRAINT [FK_AssessmentEvidenceCriterionLink_AssessmentEvidence_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [dbo].[AssessmentEvidence] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_AssessmentEvidenceCriterionLink_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidenceCriterionLink_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceCriterionLink] WITH CHECK ADD CONSTRAINT [FK_AssessmentEvidenceCriterionLink_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_AssessmentEvidenceCriterionLink_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidenceCriterionLink_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceCriterionLink] WITH CHECK ADD CONSTRAINT [FK_AssessmentEvidenceCriterionLink_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_AssessmentEvidenceVerificationEvent_FromStatus
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AssessmentEvidenceVerificationEvent_FromStatus'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceVerificationEvent] WITH CHECK ADD CONSTRAINT [CK_AssessmentEvidenceVerificationEvent_FromStatus] CHECK ([FromStatus] IS NULL OR [FromStatus] IN (N''Pending'', N''Verified'', N''Rejected''));
END
';

    -- WP-DB repair check CK_AssessmentEvidenceVerificationEvent_ToStatus
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_AssessmentEvidenceVerificationEvent_ToStatus'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceVerificationEvent] WITH CHECK ADD CONSTRAINT [CK_AssessmentEvidenceVerificationEvent_ToStatus] CHECK ([ToStatus] IN (N''Pending'', N''Verified'', N''Rejected''));
END
';

    -- WP-DB repair FK FK_AssessmentEvidenceVerificationEvent_AssessmentEvidence_EvidenceId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AssessmentEvidence'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentEvidenceVerificationEvent_AssessmentEvidence_EvidenceId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentEvidenceVerificationEvent''))
BEGIN
	ALTER TABLE [dbo].[AssessmentEvidenceVerificationEvent] WITH CHECK ADD CONSTRAINT [FK_AssessmentEvidenceVerificationEvent_AssessmentEvidence_EvidenceId] FOREIGN KEY ([EvidenceId]) REFERENCES [dbo].[AssessmentEvidence] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_KpiObservation_SourceKind
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_KpiObservation_SourceKind'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [CK_KpiObservation_SourceKind] CHECK ([SourceKind] IN (N''Manual'', N''Import'', N''System''));
END
';

    -- WP-DB repair check CK_KpiObservation_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_KpiObservation_Status'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [CK_KpiObservation_Status] CHECK ([Status] IN (N''Missing'', N''PendingValidation'', N''Verified'', N''Rejected'', N''Disputed'', N''Excluded''));
END
';

    -- WP-DB repair check CK_KpiObservation_Period
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_KpiObservation_Period'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [CK_KpiObservation_Period] CHECK ([PeriodStart] <= [PeriodEnd]);
END
';

    -- WP-DB repair FK FK_KpiObservation_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_KpiObservation_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [FK_KpiObservation_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_KpiObservation_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_KpiObservation_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [FK_KpiObservation_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_KpiObservation_JobProfileVersion_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersion'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_KpiObservation_JobProfileVersion_JobProfileVersionId'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [FK_KpiObservation_JobProfileVersion_JobProfileVersionId] FOREIGN KEY ([JobProfileVersionId]) REFERENCES [dbo].[JobProfileVersion] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_KpiObservation_JobProfileVersionKpi_JobProfileVersionKpiId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_KpiObservation_JobProfileVersionKpi_JobProfileVersionKpiId'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservation''))
BEGIN
	ALTER TABLE [dbo].[KpiObservation] WITH CHECK ADD CONSTRAINT [FK_KpiObservation_JobProfileVersionKpi_JobProfileVersionKpiId] FOREIGN KEY ([JobProfileVersionKpiId]) REFERENCES [dbo].[JobProfileVersionKpi] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_KpiObservationCorrection_KpiObservation_ObservationId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservationCorrection'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_KpiObservationCorrection_KpiObservation_ObservationId'' AND parent_object_id = OBJECT_ID(N''dbo.KpiObservationCorrection''))
BEGIN
	ALTER TABLE [dbo].[KpiObservationCorrection] WITH CHECK ADD CONSTRAINT [FK_KpiObservationCorrection_KpiObservation_ObservationId] FOREIGN KEY ([ObservationId]) REFERENCES [dbo].[KpiObservation] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_DecisionCommittee_Code
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommittee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_DecisionCommittee_Code'' AND object_id = OBJECT_ID(N''dbo.DecisionCommittee''))
	ALTER TABLE [dbo].[DecisionCommittee] ADD CONSTRAINT [UX_DecisionCommittee_Code] UNIQUE NONCLUSTERED ([Code] ASC);
';

    -- WP-DB repair check CK_DecisionCommittee_Quorum
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommittee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_DecisionCommittee_Quorum'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCommittee''))
BEGIN
	ALTER TABLE [dbo].[DecisionCommittee] WITH CHECK ADD CONSTRAINT [CK_DecisionCommittee_Quorum] CHECK ([Quorum] >= 1);
END
';

    -- WP-DB repair unique UX_DecisionCommitteeMember_CommitteeEmployee
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommitteeMember'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_DecisionCommitteeMember_CommitteeEmployee'' AND object_id = OBJECT_ID(N''dbo.DecisionCommitteeMember''))
	ALTER TABLE [dbo].[DecisionCommitteeMember] ADD CONSTRAINT [UX_DecisionCommitteeMember_CommitteeEmployee] UNIQUE NONCLUSTERED ([CommitteeId] ASC, [EmployeeId] ASC);
';

    -- WP-DB repair FK FK_DecisionCommitteeMember_DecisionCommittee_CommitteeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommitteeMember'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.DecisionCommittee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCommitteeMember_DecisionCommittee_CommitteeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCommitteeMember''))
BEGIN
	ALTER TABLE [dbo].[DecisionCommitteeMember] WITH CHECK ADD CONSTRAINT [FK_DecisionCommitteeMember_DecisionCommittee_CommitteeId] FOREIGN KEY ([CommitteeId]) REFERENCES [dbo].[DecisionCommittee] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCommitteeMember_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommitteeMember'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCommitteeMember_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCommitteeMember''))
BEGIN
	ALTER TABLE [dbo].[DecisionCommitteeMember] WITH CHECK ADD CONSTRAINT [FK_DecisionCommitteeMember_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair check CK_DecisionCase_CaseType
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_DecisionCase_CaseType'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [CK_DecisionCase_CaseType] CHECK ([CaseType] IN (N''Promotion'', N''Bonus'', N''Succession'', N''Other''));
END
';

    -- WP-DB repair check CK_DecisionCase_Status
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_DecisionCase_Status'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [CK_DecisionCase_Status] CHECK ([Status] IN (N''Pending'', N''Approved'', N''Rejected'', N''Returned''));
END
';

    -- WP-DB repair FK FK_DecisionCase_DecisionCommittee_CommitteeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.DecisionCommittee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCase_DecisionCommittee_CommitteeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [FK_DecisionCase_DecisionCommittee_CommitteeId] FOREIGN KEY ([CommitteeId]) REFERENCES [dbo].[DecisionCommittee] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCase_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCase_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [FK_DecisionCase_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCase_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCase_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [FK_DecisionCase_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCase_EvaluationAggregate_AggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCase_EvaluationAggregate_AggregateId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCase''))
BEGIN
	ALTER TABLE [dbo].[DecisionCase] WITH CHECK ADD CONSTRAINT [FK_DecisionCase_EvaluationAggregate_AggregateId] FOREIGN KEY ([AggregateId]) REFERENCES [dbo].[EvaluationAggregate] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCaseConflict_DecisionCase_CaseId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseConflict'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCaseConflict_DecisionCase_CaseId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseConflict''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseConflict] WITH CHECK ADD CONSTRAINT [FK_DecisionCaseConflict_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCaseConflict_Employee_MemberEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseConflict'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCaseConflict_Employee_MemberEmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseConflict''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseConflict] WITH CHECK ADD CONSTRAINT [FK_DecisionCaseConflict_Employee_MemberEmployeeId] FOREIGN KEY ([MemberEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_DecisionCaseVote_CaseMember
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_DecisionCaseVote_CaseMember'' AND object_id = OBJECT_ID(N''dbo.DecisionCaseVote''))
	ALTER TABLE [dbo].[DecisionCaseVote] ADD CONSTRAINT [UX_DecisionCaseVote_CaseMember] UNIQUE NONCLUSTERED ([CaseId] ASC, [MemberEmployeeId] ASC);
';

    -- WP-DB repair check CK_DecisionCaseVote_Vote
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_DecisionCaseVote_Vote'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseVote''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseVote] WITH CHECK ADD CONSTRAINT [CK_DecisionCaseVote_Vote] CHECK ([Vote] IN (N''Approve'', N''Reject'', N''Abstain''));
END
';

    -- WP-DB repair FK FK_DecisionCaseVote_DecisionCase_CaseId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCaseVote_DecisionCase_CaseId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseVote''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseVote] WITH CHECK ADD CONSTRAINT [FK_DecisionCaseVote_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCaseVote_Employee_MemberEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCaseVote_Employee_MemberEmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseVote''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseVote] WITH CHECK ADD CONSTRAINT [FK_DecisionCaseVote_Employee_MemberEmployeeId] FOREIGN KEY ([MemberEmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_DecisionCaseMinutes_DecisionCase_CaseId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseMinutes'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_DecisionCaseMinutes_DecisionCase_CaseId'' AND parent_object_id = OBJECT_ID(N''dbo.DecisionCaseMinutes''))
BEGIN
	ALTER TABLE [dbo].[DecisionCaseMinutes] WITH CHECK ADD CONSTRAINT [FK_DecisionCaseMinutes_DecisionCase_CaseId] FOREIGN KEY ([CaseId]) REFERENCES [dbo].[DecisionCase] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_EvaluationCycleEvent_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEvent'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_EvaluationCycleEvent_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.EvaluationCycleEvent''))
BEGIN
	ALTER TABLE [dbo].[EvaluationCycleEvent] WITH CHECK ADD CONSTRAINT [FK_EvaluationCycleEvent_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_ShadowPayScenario_Code
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_ShadowPayScenario_Code'' AND object_id = OBJECT_ID(N''dbo.ShadowPayScenario''))
	ALTER TABLE [dbo].[ShadowPayScenario] ADD CONSTRAINT [UX_ShadowPayScenario_Code] UNIQUE NONCLUSTERED ([Code] ASC);
';

    -- WP-DB repair FK FK_ShadowPayScenario_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_ShadowPayScenario_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.ShadowPayScenario''))
BEGIN
	ALTER TABLE [dbo].[ShadowPayScenario] WITH CHECK ADD CONSTRAINT [FK_ShadowPayScenario_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_ShadowPayScenario_Department_TargetDepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Department'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_ShadowPayScenario_Department_TargetDepartmentId'' AND parent_object_id = OBJECT_ID(N''dbo.ShadowPayScenario''))
BEGIN
	ALTER TABLE [dbo].[ShadowPayScenario] WITH CHECK ADD CONSTRAINT [FK_ShadowPayScenario_Department_TargetDepartmentId] FOREIGN KEY ([TargetDepartmentId]) REFERENCES [dbo].[Department] ([DepartmentId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair unique UX_ShadowPayScenarioEmployee_ScenarioEmployee
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''UX_ShadowPayScenarioEmployee_ScenarioEmployee'' AND object_id = OBJECT_ID(N''dbo.ShadowPayScenarioEmployee''))
	ALTER TABLE [dbo].[ShadowPayScenarioEmployee] ADD CONSTRAINT [UX_ShadowPayScenarioEmployee_ScenarioEmployee] UNIQUE NONCLUSTERED ([ScenarioId] ASC, [EmployeeId] ASC);
';

    -- WP-DB repair check CK_ShadowPayScenarioEmployee_InputScoreSource
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N''CK_ShadowPayScenarioEmployee_InputScoreSource'' AND parent_object_id = OBJECT_ID(N''dbo.ShadowPayScenarioEmployee''))
BEGIN
	ALTER TABLE [dbo].[ShadowPayScenarioEmployee] WITH CHECK ADD CONSTRAINT [CK_ShadowPayScenarioEmployee_InputScoreSource] CHECK ([InputScoreSource] IS NULL OR [InputScoreSource] IN (N''LatestAttempt'', N''PublishedAggregate''));
END
';

    -- WP-DB repair FK FK_ShadowPayScenarioEmployee_ShadowPayScenario_ScenarioId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_ShadowPayScenarioEmployee_ShadowPayScenario_ScenarioId'' AND parent_object_id = OBJECT_ID(N''dbo.ShadowPayScenarioEmployee''))
BEGIN
	ALTER TABLE [dbo].[ShadowPayScenarioEmployee] WITH CHECK ADD CONSTRAINT [FK_ShadowPayScenarioEmployee_ShadowPayScenario_ScenarioId] FOREIGN KEY ([ScenarioId]) REFERENCES [dbo].[ShadowPayScenario] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_ShadowPayScenarioEmployee_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_ShadowPayScenarioEmployee_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.ShadowPayScenarioEmployee''))
BEGIN
	ALTER TABLE [dbo].[ShadowPayScenarioEmployee] WITH CHECK ADD CONSTRAINT [FK_ShadowPayScenarioEmployee_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_AssessmentQualityFlag_AssessmentAttempt_AttemptId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.AssessmentAttempt'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentQualityFlag_AssessmentAttempt_AttemptId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
BEGIN
	ALTER TABLE [dbo].[AssessmentQualityFlag] WITH CHECK ADD CONSTRAINT [FK_AssessmentQualityFlag_AssessmentAttempt_AttemptId] FOREIGN KEY ([AttemptId]) REFERENCES [dbo].[AssessmentAttempt] ([AttemptId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_AssessmentQualityFlag_Employee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.Employee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentQualityFlag_Employee_EmployeeId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
BEGIN
	ALTER TABLE [dbo].[AssessmentQualityFlag] WITH CHECK ADD CONSTRAINT [FK_AssessmentQualityFlag_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION;
END
';

    -- WP-DB repair FK FK_AssessmentQualityFlag_EvaluationCycle_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND OBJECT_ID(N''dbo.EvaluationCycle'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N''FK_AssessmentQualityFlag_EvaluationCycle_EvaluationCycleId'' AND parent_object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
BEGIN
	ALTER TABLE [dbo].[AssessmentQualityFlag] WITH CHECK ADD CONSTRAINT [FK_AssessmentQualityFlag_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION;
END
';

    -- WP-DB EF FK index IX_EvaluationSourceResult_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationSourceResult_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationSourceResult_EvaluationCycleId] ON [dbo].[EvaluationSourceResult] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationSourceResult_PolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationSourceResult'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationSourceResult_PolicyVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationSourceResult''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationSourceResult_PolicyVersionId] ON [dbo].[EvaluationSourceResult] ([PolicyVersionId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationAggregate_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_EvaluationCycleId] ON [dbo].[EvaluationAggregate] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationAggregate_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_JobProfileVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_JobProfileVersionId] ON [dbo].[EvaluationAggregate] ([JobProfileVersionId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationAggregate_PolicyVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_PolicyVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_PolicyVersionId] ON [dbo].[EvaluationAggregate] ([PolicyVersionId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationAggregate_PreviousAggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationAggregate'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationAggregate_PreviousAggregateId'' AND object_id = OBJECT_ID(N''dbo.EvaluationAggregate''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationAggregate_PreviousAggregateId] ON [dbo].[EvaluationAggregate] ([PreviousAggregateId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationCycleEmployeeSnapshot_DepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEmployeeSnapshot_DepartmentId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEmployeeSnapshot_DepartmentId] ON [dbo].[EvaluationCycleEmployeeSnapshot] ([DepartmentId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationCycleEmployeeSnapshot_DirectManagerEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEmployeeSnapshot_DirectManagerEmployeeId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEmployeeSnapshot_DirectManagerEmployeeId] ON [dbo].[EvaluationCycleEmployeeSnapshot] ([DirectManagerEmployeeId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignmentId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEmployeeSnapshot_EmployeeJobAssignmentId] ON [dbo].[EvaluationCycleEmployeeSnapshot] ([EmployeeJobAssignmentId] ASC);
';

    -- WP-DB EF FK index IX_EvaluationCycleEmployeeSnapshot_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvaluationCycleEmployeeSnapshot_JobProfileVersionId'' AND object_id = OBJECT_ID(N''dbo.EvaluationCycleEmployeeSnapshot''))
	CREATE NONCLUSTERED INDEX [IX_EvaluationCycleEmployeeSnapshot_JobProfileVersionId] ON [dbo].[EvaluationCycleEmployeeSnapshot] ([JobProfileVersionId] ASC);
';

    -- WP-DB EF FK index IX_AssessmentEvidenceCriterionLink_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentEvidenceCriterionLink_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.AssessmentEvidenceCriterionLink''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentEvidenceCriterionLink_EvaluationCycleId] ON [dbo].[AssessmentEvidenceCriterionLink] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_KpiObservation_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservation_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.KpiObservation''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservation_EvaluationCycleId] ON [dbo].[KpiObservation] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_KpiObservation_JobProfileVersionId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservation_JobProfileVersionId'' AND object_id = OBJECT_ID(N''dbo.KpiObservation''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservation_JobProfileVersionId] ON [dbo].[KpiObservation] ([JobProfileVersionId] ASC);
';

    -- WP-DB EF FK index IX_KpiObservation_JobProfileVersionKpiId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.KpiObservation'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_KpiObservation_JobProfileVersionKpiId'' AND object_id = OBJECT_ID(N''dbo.KpiObservation''))
	CREATE NONCLUSTERED INDEX [IX_KpiObservation_JobProfileVersionKpiId] ON [dbo].[KpiObservation] ([JobProfileVersionKpiId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCommitteeMember_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCommitteeMember'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCommitteeMember_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.DecisionCommitteeMember''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCommitteeMember_EmployeeId] ON [dbo].[DecisionCommitteeMember] ([EmployeeId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCase_AggregateId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCase_AggregateId'' AND object_id = OBJECT_ID(N''dbo.DecisionCase''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCase_AggregateId] ON [dbo].[DecisionCase] ([AggregateId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCase_CommitteeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCase_CommitteeId'' AND object_id = OBJECT_ID(N''dbo.DecisionCase''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCase_CommitteeId] ON [dbo].[DecisionCase] ([CommitteeId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCase_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCase'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCase_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.DecisionCase''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCase_EvaluationCycleId] ON [dbo].[DecisionCase] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCaseConflict_MemberEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseConflict'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCaseConflict_MemberEmployeeId'' AND object_id = OBJECT_ID(N''dbo.DecisionCaseConflict''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCaseConflict_MemberEmployeeId] ON [dbo].[DecisionCaseConflict] ([MemberEmployeeId] ASC);
';

    -- WP-DB EF FK index IX_DecisionCaseVote_MemberEmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.DecisionCaseVote'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_DecisionCaseVote_MemberEmployeeId'' AND object_id = OBJECT_ID(N''dbo.DecisionCaseVote''))
	CREATE NONCLUSTERED INDEX [IX_DecisionCaseVote_MemberEmployeeId] ON [dbo].[DecisionCaseVote] ([MemberEmployeeId] ASC);
';

    -- WP-DB EF FK index IX_ShadowPayScenario_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ShadowPayScenario_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.ShadowPayScenario''))
	CREATE NONCLUSTERED INDEX [IX_ShadowPayScenario_EvaluationCycleId] ON [dbo].[ShadowPayScenario] ([EvaluationCycleId] ASC);
';

    -- WP-DB EF FK index IX_ShadowPayScenario_TargetDepartmentId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenario'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ShadowPayScenario_TargetDepartmentId'' AND object_id = OBJECT_ID(N''dbo.ShadowPayScenario''))
	CREATE NONCLUSTERED INDEX [IX_ShadowPayScenario_TargetDepartmentId] ON [dbo].[ShadowPayScenario] ([TargetDepartmentId] ASC);
';

    -- WP-DB EF FK index IX_ShadowPayScenarioEmployee_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.ShadowPayScenarioEmployee'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_ShadowPayScenarioEmployee_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.ShadowPayScenarioEmployee''))
	CREATE NONCLUSTERED INDEX [IX_ShadowPayScenarioEmployee_EmployeeId] ON [dbo].[ShadowPayScenarioEmployee] ([EmployeeId] ASC);
';

    -- WP-DB EF FK index IX_AssessmentQualityFlag_AttemptId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentQualityFlag_AttemptId'' AND object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentQualityFlag_AttemptId] ON [dbo].[AssessmentQualityFlag] ([AttemptId] ASC);
';

    -- WP-DB EF FK index IX_AssessmentQualityFlag_EvaluationCycleId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.AssessmentQualityFlag'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_AssessmentQualityFlag_EvaluationCycleId'' AND object_id = OBJECT_ID(N''dbo.AssessmentQualityFlag''))
	CREATE NONCLUSTERED INDEX [IX_AssessmentQualityFlag_EvaluationCycleId] ON [dbo].[AssessmentQualityFlag] ([EvaluationCycleId] ASC);
';


    -- WP-L04 column dbo.JobProfileKpi.Unit
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileKpi'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.JobProfileKpi'', N''Unit'') IS NULL
BEGIN
	ALTER TABLE [dbo].[JobProfileKpi]
		ADD [Unit] [nvarchar](32) NULL;
END
';

    -- WP-L04 column dbo.JobProfileVersionKpi.Unit
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.JobProfileVersionKpi'', N''U'') IS NOT NULL
   AND COL_LENGTH(N''dbo.JobProfileVersionKpi'', N''Unit'') IS NULL
BEGIN
	ALTER TABLE [dbo].[JobProfileVersionKpi]
		ADD [Unit] [nvarchar](32) NULL;
END
';


    -- WP-L06 table dbo.EvidenceRequirementWaiver
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirementWaiver'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[EvidenceRequirementWaiver](
		[Id] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[CriterionCode] [nvarchar](64) NOT NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[WaivedAt] [datetime2] NOT NULL,
		[WaivedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_EvidenceRequirementWaiver] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [UX_EvidenceRequirementWaiver_CycleEmployeeCriterion] UNIQUE NONCLUSTERED ([EvaluationCycleId] ASC, [EmployeeId] ASC, [CriterionCode] ASC),
	 CONSTRAINT [FK_EvidenceRequirementWaiver_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_EvidenceRequirementWaiver_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-L06 index IX_EvidenceRequirementWaiver_EmployeeId
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.EvidenceRequirementWaiver'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_EvidenceRequirementWaiver_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.EvidenceRequirementWaiver''))
	CREATE NONCLUSTERED INDEX [IX_EvidenceRequirementWaiver_EmployeeId] ON [dbo].[EvidenceRequirementWaiver] ([EmployeeId] ASC);
';


    -- WP-L06 column dbo.EvaluationAggregate.ResultDecision
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationAggregate'', N''ResultDecision'') IS NULL
BEGIN
	ALTER TABLE [dbo].[EvaluationAggregate]
		ADD [ResultDecision] [nvarchar](20) NULL;
END
';

    -- WP-L06 table dbo.CycleGateWaiverEvent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CycleGateWaiverEvent'', N''U'') IS NULL
BEGIN
	CREATE TABLE [dbo].[CycleGateWaiverEvent](
		[Id] [uniqueidentifier] NOT NULL,
		[EvaluationCycleId] [uniqueidentifier] NOT NULL,
		[EmployeeId] [uniqueidentifier] NOT NULL,
		[Kind] [nvarchar](20) NOT NULL,
		[Code] [nvarchar](64) NOT NULL,
		[Decision] [nvarchar](20) NOT NULL,
		[Reason] [nvarchar](1000) NOT NULL,
		[RecordedAt] [datetime2] NOT NULL,
		[RecordedBy] [nvarchar](100) NULL,
	 CONSTRAINT [PK_CycleGateWaiverEvent] PRIMARY KEY CLUSTERED ([Id] ASC),
	 CONSTRAINT [CK_CycleGateWaiverEvent_Kind] CHECK ([Kind] IN (N''Evidence'', N''Kpi'', N''InsufficientData'')),
	 CONSTRAINT [CK_CycleGateWaiverEvent_Decision] CHECK ([Decision] IN (N''Waived'', N''Missing'', N''InsufficientData'')),
	 CONSTRAINT [FK_CycleGateWaiverEvent_EvaluationCycle_EvaluationCycleId] FOREIGN KEY ([EvaluationCycleId]) REFERENCES [dbo].[EvaluationCycle] ([Id]) ON DELETE NO ACTION,
	 CONSTRAINT [FK_CycleGateWaiverEvent_Employee_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Employee] ([EmployeeId]) ON DELETE NO ACTION
	);
END
';

    -- WP-L06 indexes dbo.CycleGateWaiverEvent
    EXEC sp_executesql N'
IF OBJECT_ID(N''dbo.CycleGateWaiverEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CycleGateWaiverEvent_EmployeeId'' AND object_id = OBJECT_ID(N''dbo.CycleGateWaiverEvent''))
	CREATE NONCLUSTERED INDEX [IX_CycleGateWaiverEvent_EmployeeId] ON [dbo].[CycleGateWaiverEvent] ([EmployeeId] ASC);
IF OBJECT_ID(N''dbo.CycleGateWaiverEvent'', N''U'') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N''IX_CycleGateWaiverEvent_CycleEmployeeKindCode'' AND object_id = OBJECT_ID(N''dbo.CycleGateWaiverEvent''))
	CREATE NONCLUSTERED INDEX [IX_CycleGateWaiverEvent_CycleEmployeeKindCode] ON [dbo].[CycleGateWaiverEvent] ([EvaluationCycleId] ASC, [EmployeeId] ASC, [Kind] ASC, [Code] ASC);
';

    -- WP-L06 idempotent LifecycleStatus backfill. Safe to run twice.
    -- Planned->Draft, Active->Open, Closed->Finalized. Only NULL rows change.
    -- Legacy Active cycles with no snapshot stay Active/Open; the gate treats them as having no in-scope employees.
    EXEC sp_executesql N'
IF COL_LENGTH(N''dbo.EvaluationCycle'', N''LifecycleStatus'') IS NOT NULL
BEGIN
	UPDATE [dbo].[EvaluationCycle]
		SET [LifecycleStatus] = N''Draft''
		WHERE [LifecycleStatus] IS NULL AND [Status] = N''Planned'';
	UPDATE [dbo].[EvaluationCycle]
		SET [LifecycleStatus] = N''Open''
		WHERE [LifecycleStatus] IS NULL AND [Status] = N''Active'';
	UPDATE [dbo].[EvaluationCycle]
		SET [LifecycleStatus] = N''Finalized''
		WHERE [LifecycleStatus] IS NULL AND [Status] = N''Closed'';
END
';

    COMMIT TRANSACTION;
    PRINT N'HR database upgrade completed successfully on [' + @TargetDb + N'].';
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
