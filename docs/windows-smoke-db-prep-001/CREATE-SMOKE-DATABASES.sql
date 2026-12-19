/* ============================================================================
   CREATE-SMOKE-DATABASES.sql
   Disposable SQL Database Preparation Script for Manual WPF Runtime Validation
   Repository: https://github.com/shadowbootloader/HR
   Source Baseline Commit: e36eeb959af3db81482450ddf21d8c0f1d9a9c55
   Source Baseline Tree:   2ce2d1bbaa3bd898cee6b2655ad1103407e1c085
   Canonical Schema Source: HR/DB/DbScript.sql (verbatim 81 tables, 110 FKs,
                            43 UQs, 13 indexes, 12 CHECKs, 34 DEFAULTs)

   SAFETY CHECKS IMPLEMENTED IN THIS SCRIPT:
   - Instance identity guard (fail-closed): execution continues only when the
     sqlcmd target is exactly (localdb)\HRSmoke, SERVERPROPERTY('InstanceName')
     has the LocalDB form LOCALDB#..., the master data file is under
     \AppData\Local\Microsoft\Microsoft SQL Server Local DB\Instances\HRSmoke\,
     and the connection uses Named pipe. Any other or unknown identity sets
     NOEXEC ON before any database is created.
   - The script contains no statement that targets the database [Personnel]
     and no DROP DATABASE statement. It stops if the current database is
     [Personnel]. The client connection itself is opened by sqlcmd before the
     script runs; the script cannot prevent that connection from being opened.
   - Aborts immediately if $(SMOKE_DATE) is missing or invalid (must be YYYYMMDD).
   - Aborts immediately if either target database already exists.
   - Uses default instance data/log paths (compatible with LocalDB).
   - These checks were reviewed statically. This script has not been executed.

   RECOMMENDED USAGE: run this script through Invoke-SmokeDatabases.ps1 in this folder.
   The wrapper validates the date suffix before sqlcmd starts and uses the fixed
   target (localdb)\HRSmoke. Direct sqlcmd execution with an arbitrary SMOKE_DATE
   value is not the recommended procedure, because sqlcmd substitutes the value
   into the script text before T-SQL is parsed.
     powershell -NoProfile -ExecutionPolicy Bypass -File .\Invoke-SmokeDatabases.ps1 -SmokeDate 20261218 -Action Create

   sqlcmd substitutes $(SMOKE_DATE) as text before the T-SQL date check runs.
   The T-SQL date check therefore cannot reject a value that changes the script text.

   TEST-ONLY CREDENTIALS (for HR_SMOKE_$(SMOKE_DATE) ONLY):
     smoke_admin  (Role: Admin)  -> SmokeAdmin#2026!
     smoke_viewer (Role: Viewer) -> SmokeViewer#2026!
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

/* --- SAFETY GUARD 1: Validate $(SMOKE_DATE) placeholder & refuse operational DB --- */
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
IF DB_ID(N'HR_SMOKE_$(SMOKE_DATE)') IS NOT NULL
BEGIN
    RAISERROR(N'ABORTED: Database [HR_SMOKE_$(SMOKE_DATE)] already exists. Choose a fresh date suffix or review before removing manually.', 16, 1);
    SET NOEXEC ON;
END
IF DB_ID(N'HR_SMOKE_EMPTY_$(SMOKE_DATE)') IS NOT NULL
BEGIN
    RAISERROR(N'ABORTED: Database [HR_SMOKE_EMPTY_$(SMOKE_DATE)] already exists. Choose a fresh date suffix or review before removing manually.', 16, 1);
    SET NOEXEC ON;
END
GO

/* ============================================================================
   PART 1: CREATE & INITIALIZE PRIMARY SMOKE DATABASE [HR_SMOKE_$(SMOKE_DATE)]
   ============================================================================ */
USE [master];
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

CREATE DATABASE [HR_SMOKE_$(SMOKE_DATE)];
GO

USE [HR_SMOKE_$(SMOKE_DATE)];
GO

IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Active database identity check failed for [HR_SMOKE_$(SMOKE_DATE)].', 16, 1);
    SET NOEXEC ON;
END
GO

/* --- PART 1A: Schema & Tables (verbatim from HR/DB/DbScript.sql) --- */
/****** Object:  Schema [world]    Script Date: 11/19/2026 12:00:40 AM ******/
CREATE SCHEMA [world]
GO
/****** Object:  Table [dbo].[Ability]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Ability](
	[AbilityId] [int] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
 CONSTRAINT [PK_Ability] PRIMARY KEY CLUSTERED 
(
	[AbilityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AbroadReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AbroadReason](
	[AbroadReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AbroadReason] PRIMARY KEY CLUSTERED 
(
	[AbroadReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AccountTypeBank]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AccountTypeBank](
	[AccountTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AccountType] PRIMARY KEY CLUSTERED 
(
	[AccountTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Address]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Address](
	[AddressId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[PostalCode] [nvarchar](10) NULL,
	[Title] [nvarchar](50) NOT NULL,
	[Address] [nvarchar](500) NOT NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Address] PRIMARY KEY CLUSTERED 
(
	[AddressId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AmountUnit]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AmountUnit](
	[AmountUnitId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AmountUnit] PRIMARY KEY CLUSTERED 
(
	[AmountUnitId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AppUser]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AppUser](
	[AppUserId] [uniqueidentifier] NOT NULL,
	[Username] [nvarchar](64) NOT NULL,
	[DisplayName] [nvarchar](100) NULL,
	[PasswordHash] [varbinary](64) NOT NULL,
	[PasswordSalt] [varbinary](32) NOT NULL,
	[Iterations] [int] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[IsActive] [bit] NOT NULL,
	[FailedAttemptCount] [int] NOT NULL,
	[LockoutEndUtc] [datetime2](7) NULL,
	[LastLoginAt] [datetime2](7) NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
 CONSTRAINT [PK_AppUser] PRIMARY KEY CLUSTERED 
(
	[AppUserId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Assessment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Assessment](
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](64) NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](1000) NULL,
	[Category] [nvarchar](50) NOT NULL,
	[ScoringMode] [nvarchar](32) NOT NULL,
	[NormalizeTo100] [bit] NOT NULL,
	[EstimatedMinutes] [int] NOT NULL,
	[QuestionsPerPage] [int] NOT NULL,
	[IsActive] [bit] NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
	[LevelComparisonBasis] [nvarchar](32) NOT NULL CONSTRAINT [DF_Assessment_LevelComparisonBasis] DEFAULT (N'RoundedScore'),
 CONSTRAINT [PK_Assessment] PRIMARY KEY CLUSTERED 
(
	[AssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAnswer]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAnswer](
	[AnswerId] [uniqueidentifier] NOT NULL,
	[AttemptId] [uniqueidentifier] NOT NULL,
	[QuestionId] [uniqueidentifier] NOT NULL,
	[OptionId] [uniqueidentifier] NULL,
	[NumericValue] [float] NULL,
	[TextValue] [nvarchar](2000) NULL,
	[Score] [float] NOT NULL,
 CONSTRAINT [PK_AssessmentAnswer] PRIMARY KEY CLUSTERED 
(
	[AnswerId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAssignment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAssignment](
	[AssignmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[DueDate] [date] NOT NULL,
	[AssignedAt] [datetime2](7) NOT NULL,
	[AssignedBy] [nvarchar](100) NULL,
 CONSTRAINT [PK_AssessmentAssignment] PRIMARY KEY CLUSTERED 
(
	[AssignmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAttempt]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAttempt](
	[AttemptId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Status] [nvarchar](20) NOT NULL,
	[StartedAt] [datetime2](7) NOT NULL,
	[SubmittedAt] [datetime2](7) NULL,
	[TotalScore] [float] NULL,
	[LevelLabel] [nvarchar](50) NULL,
	[Summary] [nvarchar](500) NULL,
 CONSTRAINT [PK_AssessmentAttempt] PRIMARY KEY CLUSTERED 
(
	[AttemptId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentDimension]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentDimension](
	[DimensionId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Key] [nvarchar](50) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
	[Weight] [float] NOT NULL,
 CONSTRAINT [PK_AssessmentDimension] PRIMARY KEY CLUSTERED 
(
	[DimensionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentLevel](
	[LevelId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[MinScore] [float] NOT NULL,
	[MaxScore] [float] NOT NULL,
	[Label] [nvarchar](50) NOT NULL,
	[ColorHex] [nvarchar](16) NOT NULL,
	[MinInclusive] [bit] NOT NULL CONSTRAINT [DF_AssessmentLevel_MinInclusive] DEFAULT ((1)),
	[MaxInclusive] [bit] NOT NULL CONSTRAINT [DF_AssessmentLevel_MaxInclusive] DEFAULT ((1)),
 CONSTRAINT [PK_AssessmentLevel] PRIMARY KEY CLUSTERED 
(
	[LevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentOption]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentOption](
	[OptionId] [uniqueidentifier] NOT NULL,
	[QuestionId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](16) NOT NULL,
	[Text] [nvarchar](400) NOT NULL,
	[Score] [float] NOT NULL,
	[SortOrder] [int] NOT NULL,
 CONSTRAINT [PK_AssessmentOption] PRIMARY KEY CLUSTERED 
(
	[OptionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentQuestion]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentQuestion](
	[QuestionId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](32) NOT NULL,
	[SortOrder] [int] NOT NULL,
	[QuestionType] [nvarchar](32) NOT NULL,
	[Text] [nvarchar](1000) NOT NULL,
	[HelpText] [nvarchar](500) NULL,
	[IsRequired] [bit] NOT NULL,
	[CountsTowardTotal] [bit] NOT NULL,
	[Weight] [float] NOT NULL,
	[DimensionKey] [nvarchar](50) NULL,
	[MinValue] [int] NULL,
	[MaxValue] [int] NULL,
	[MinLabel] [nvarchar](50) NULL,
	[MaxLabel] [nvarchar](50) NULL,
 CONSTRAINT [PK_AssessmentQuestion] PRIMARY KEY CLUSTERED 
(
	[QuestionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[BackgroundRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[BackgroundRecord](
	[BackgroundRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[RecordTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_BackgroundRecord] PRIMARY KEY CLUSTERED 
(
	[BackgroundRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Bank]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Bank](
	[BankId] [smallint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Bank] PRIMARY KEY CLUSTERED 
(
	[BankId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[BankAccount]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[BankAccount](
	[BankAccountId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[BankId] [smallint] NOT NULL,
	[AccountNumber] [nvarchar](10) NOT NULL,
	[Sheba] [char](26) NOT NULL,
	[CardNumber] [char](16) NOT NULL,
	[AccountTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_BankAccount] PRIMARY KEY CLUSTERED 
(
	[BankAccountId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CenterType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CenterType](
	[CenterTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CenterType] PRIMARY KEY CLUSTERED 
(
	[CenterTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[cities]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[cities](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](255) NOT NULL,
	[state_id] [int] NOT NULL,
	[state_code] [nvarchar](255) NOT NULL,
	[country_id] [int] NOT NULL,
	[country_code] [nchar](2) NOT NULL,
	[type] [nvarchar](191) NULL,
	[level] [int] NULL,
	[parent_id] [int] NULL,
	[latitude] [decimal](10, 8) NOT NULL,
	[longitude] [decimal](11, 8) NOT NULL,
	[native] [nvarchar](255) NULL,
	[population] [bigint] NULL,
	[timezone] [nvarchar](255) NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NOT NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Citizenship]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Citizenship](
	[CitizenshipId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[CountryId] [int] NOT NULL,
	[CitizenshipReasonId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Citizenship] PRIMARY KEY CLUSTERED 
(
	[CitizenshipId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CitizenshipReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CitizenshipReason](
	[CitizenshipReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CitizenshipReason] PRIMARY KEY CLUSTERED 
(
	[CitizenshipReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CooperationType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CooperationType](
	[CooperationTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CooperationType] PRIMARY KEY CLUSTERED 
(
	[CooperationTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[countries]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[countries](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[iso3] [nchar](3) NULL,
	[numeric_code] [nchar](3) NULL,
	[iso2] [nchar](2) NULL,
	[phonecode] [nvarchar](255) NULL,
	[capital] [nvarchar](255) NULL,
	[currency] [nvarchar](255) NULL,
	[currency_name] [nvarchar](255) NULL,
	[currency_symbol] [nvarchar](255) NULL,
	[tld] [nvarchar](255) NULL,
	[native] [nvarchar](255) NULL,
	[region] [nvarchar](255) NULL,
	[region_id] [int] NULL,
	[subregion] [nvarchar](255) NULL,
	[subregion_id] [int] NULL,
	[nationality] [nvarchar](255) NULL,
	[area_sq_km] [bigint] NULL,
	[postal_code_format] [nvarchar](255) NULL,
	[postal_code_regex] [nvarchar](255) NULL,
	[timezones] [nvarchar](max) NULL,
	[translations] [nvarchar](max) NULL,
	[latitude] [decimal](10, 8) NULL,
	[longitude] [decimal](11, 8) NULL,
	[emoji] [nvarchar](191) NULL,
	[emojiU] [nvarchar](191) NULL,
	[population] [bigint] NULL,
	[gdp] [bigint] NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Course]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Course](
	[CourseId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Title] [nvarchar](150) NOT NULL,
	[InstitutionName] [nvarchar](150) NOT NULL,
	[DurationHours] [int] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[Certificate] [uniqueidentifier] NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Training] PRIMARY KEY CLUSTERED 
(
	[CourseId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Denomination]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Denomination](
	[DenominationId] [tinyint] NOT NULL,
	[ReligionId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Denomination] PRIMARY KEY CLUSTERED 
(
	[DenominationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Department]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Department](
	[DepartmentId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
	[ParentDepartmentId] [smallint] NULL,
	[IsActive] [bit] NOT NULL,
	[SecurityLevel] [nvarchar](50) NULL,
	[EstablishedDate] [date] NULL,
	[ApprovedCapacity] [int] NULL,
	[LogoPath] [nvarchar](500) NULL,
	[ManagerEmployeeId] [uniqueidentifier] NULL,
	[DeputyEmployeeId] [uniqueidentifier] NULL,
	[CashCustodianEmployeeId] [uniqueidentifier] NULL,
	[CostCenterCode] [nvarchar](50) NULL,
	[AnnualBudget] [decimal](18, 0) NULL,
	[PettyCashLimit] [decimal](18, 0) NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_Department] PRIMARY KEY CLUSTERED 
(
	[DepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[DepartmentOffice]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[DepartmentOffice](
	[OfficeId] [uniqueidentifier] NOT NULL,
	[DepartmentId] [smallint] NOT NULL,
	[Name] [nvarchar](100) NOT NULL,
	[City] [nvarchar](100) NULL,
	[Address] [nvarchar](500) NULL,
 CONSTRAINT [PK_DepartmentOffice] PRIMARY KEY CLUSTERED 
(
	[OfficeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Document]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Document](
	[DocumentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[DepartmentId] [smallint] NULL,
	[DocumentTypeId] [tinyint] NOT NULL,
	[OriginalFileName] [nvarchar](260) NOT NULL,
	[StoredRelativePath] [nvarchar](500) NOT NULL,
	[ContentType] [nvarchar](127) NOT NULL,
	[SizeBytes] [bigint] NOT NULL,
	[Sha256] [char](64) NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
	[IsDeleted] [bit] NOT NULL,
 CONSTRAINT [PK_Document] PRIMARY KEY CLUSTERED 
(
	[DocumentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[DocumentType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[DocumentType](
	[DocumentTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_DocumentType] PRIMARY KEY CLUSTERED 
(
	[DocumentTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Education]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Education](
	[EducationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[StatusId] [tinyint] NOT NULL,
	[DegreeId] [tinyint] NOT NULL,
	[FieldOfStudy] [nvarchar](150) NOT NULL,
	[InstitutionName] [nvarchar](150) NOT NULL,
	[GPA] [decimal](20, 0) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[ThesisTitle] [nvarchar](500) NULL,
	[Description] [nvarchar](250) NULL,
	[EducationLocationNode] [hierarchyid] NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Education] PRIMARY KEY CLUSTERED 
(
	[EducationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EducationDegree]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EducationDegree](
	[DegreeId] [tinyint] NOT NULL,
	[Title] [nvarchar](20) NOT NULL,
 CONSTRAINT [PK_EducationDegree] PRIMARY KEY CLUSTERED 
(
	[DegreeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EducationStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EducationStatus](
	[StatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](20) NOT NULL,
 CONSTRAINT [PK_EducationStatus] PRIMARY KEY CLUSTERED 
(
	[StatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Employee]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Employee](
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[FatherName] [nvarchar](50) NOT NULL,
	[NationalCode] [nvarchar](10) NOT NULL,
	[BirthCertificateNumber] [nvarchar](10) NOT NULL,
	[BirthDate] [date] NOT NULL,
	[IssueDate] [date] NOT NULL,
	[Email] [nvarchar](254) NOT NULL,
	[ChildrenCount] [tinyint] NOT NULL,
	[InsuranceNumber] [nvarchar](10) NOT NULL,
	[Description] [nvarchar](250) NULL,
	[IsDeleted] [bit] NOT NULL,
	[GenderId] [tinyint] NOT NULL,
	[MaritalStatusId] [tinyint] NOT NULL,
	[MilitaryStatusId] [tinyint] NULL,
	[ExemptionTypeId] [tinyint] NULL,
	[ExemptionReasonId] [tinyint] NULL,
	[IssueNode] [hierarchyid] NULL,
	[BirthNode] [hierarchyid] NULL,
	[ResidenceNode] [hierarchyid] NULL,
	[ReligionId] [tinyint] NULL,
	[DenominationId] [tinyint] NULL,
 CONSTRAINT [PK_Employee] PRIMARY KEY CLUSTERED 
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeAbility]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeAbility](
	[EmployeeAbilityId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[AbilityId] [int] NOT NULL,
	[SkillLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeAbility] PRIMARY KEY CLUSTERED 
(
	[EmployeeAbilityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeLanguage]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeLanguage](
	[EmployeeLanguageId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[LanguageId] [smallint] NOT NULL,
	[ReadingLevelId] [tinyint] NOT NULL,
	[WritingLevelId] [tinyint] NOT NULL,
	[ComprehensionLevelId] [tinyint] NOT NULL,
	[SpeakingLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeLanguage] PRIMARY KEY CLUSTERED 
(
	[EmployeeLanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSelfAssessment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSelfAssessment](
	[EmployeeSelfAssessmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Discipline] [tinyint] NOT NULL,
	[Speed] [tinyint] NOT NULL,
	[Effort] [tinyint] NOT NULL,
	[Negotiation] [tinyint] NOT NULL,
	[Patience] [tinyint] NOT NULL,
	[Creativity] [tinyint] NOT NULL,
	[Punctuality] [tinyint] NOT NULL,
	[Teamwork] [tinyint] NOT NULL,
	[Accuracy] [tinyint] NOT NULL,
	[Planning] [tinyint] NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeSelfAssessment] PRIMARY KEY CLUSTERED 
(
	[EmployeeSelfAssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSoftware]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSoftware](
	[EmployeeSoftwareId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SoftwareId] [smallint] NOT NULL,
	[SkillLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeSoftware] PRIMARY KEY CLUSTERED 
(
	[EmployeeSoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSupplement]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSupplement](
	[EmployeeSupplementId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[PositionTitle] [nvarchar](100) NOT NULL,
	[InsuranceTypeId] [tinyint] NOT NULL,
	[CooperationTypeId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[Salary] [decimal](18, 0) NOT NULL,
	[BankAccountId] [uniqueidentifier] NULL,
	[ResumeFileId] [uniqueidentifier] NULL,
	[PersonnelCode] [nvarchar](20) NOT NULL,
	[DepartmentId] [smallint] NULL,
	[DirectManagerEmployeeId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeSupplement] PRIMARY KEY CLUSTERED 
(
	[EmployeeSupplementId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeWorkInterest]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeWorkInterest](
	[EmployeeWorkInterestId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[InterestLevelId] [tinyint] NOT NULL,
	[Title] [nvarchar](150) NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeWorkInterest] PRIMARY KEY CLUSTERED 
(
	[EmployeeWorkInterestId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmploymentEndReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmploymentEndReason](
	[EndReasonId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_EmploymentEndReason] PRIMARY KEY CLUSTERED 
(
	[EndReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmploymentHistory]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmploymentHistory](
	[EmploymentHistoryId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[WorkplaceName] [nvarchar](200) NOT NULL,
	[JobTitle] [nvarchar](150) NOT NULL,
	[PhoneNumber] [nvarchar](11) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[EndReasonId] [tinyint] NULL,
	[Description] [nvarchar](250) NOT NULL,
 CONSTRAINT [PK_EmploymentHistory] PRIMARY KEY CLUSTERED 
(
	[EmploymentHistoryId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ExemptionReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ExemptionReason](
	[ExemptionReasonId] [tinyint] NOT NULL,
	[ExemptionTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_ExemptionReason] PRIMARY KEY CLUSTERED 
(
	[ExemptionReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ExemptionType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ExemptionType](
	[ExemptionTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_ExemptionType] PRIMARY KEY CLUSTERED 
(
	[ExemptionTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[FileType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[FileType](
	[FileTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_FileType] PRIMARY KEY CLUSTERED 
(
	[FileTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignCooperation]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignCooperation](
	[ForeignCooperationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[RelatedPersonId] [uniqueidentifier] NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[CenterName] [nvarchar](200) NOT NULL,
	[CenterTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_ForeignCooperation] PRIMARY KEY CLUSTERED 
(
	[ForeignCooperationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignRelative]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignRelative](
	[ForeignRelativeId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[AbroadReasonId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[GeoLocation] [hierarchyid] NULL,
 CONSTRAINT [PK_ForeignRelative] PRIMARY KEY CLUSTERED 
(
	[ForeignRelativeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignTravel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignTravel](
	[ForeignTravelId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[TravelReasonId] [tinyint] NOT NULL,
	[DepartureDate] [date] NOT NULL,
	[ReturnDate] [date] NOT NULL,
	[TransportTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[GeoOrigin] [hierarchyid] NULL,
	[GeoDestination] [hierarchyid] NULL,
 CONSTRAINT [PK_ForeignTravel] PRIMARY KEY CLUSTERED 
(
	[ForeignTravelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Gender]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Gender](
	[GenderId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Gender] PRIMARY KEY CLUSTERED 
(
	[GenderId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Geo]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Geo](
	[GeoId] [int] IDENTITY(1,1) NOT NULL,
	[Node] [hierarchyid] NOT NULL,
	[GeoTypeId] [tinyint] NOT NULL,
	[SourceId] [int] NOT NULL,
	[Name] [nvarchar](255) NOT NULL,
	[NativeName] [nvarchar](255) NULL,
	[CountryCode] [nchar](2) NULL,
	[Level]  AS ([Node].[GetLevel]()) PERSISTED,
 CONSTRAINT [PK_Geo] PRIMARY KEY CLUSTERED 
(
	[GeoId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[GeoType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[GeoType](
	[GeoTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](30) NOT NULL,
 CONSTRAINT [PK_GeoType] PRIMARY KEY CLUSTERED 
(
	[GeoTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[HiringRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[HiringRecord](
	[HiringRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SectorTypeId] [tinyint] NOT NULL,
	[OrganizationName] [nvarchar](200) NOT NULL,
	[HiringResultId] [tinyint] NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_HiringRecord] PRIMARY KEY CLUSTERED 
(
	[HiringRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[HiringResult]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[HiringResult](
	[HiringResultId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_HiringResult] PRIMARY KEY CLUSTERED 
(
	[HiringResultId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InsuranceType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InsuranceType](
	[InsuranceTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_InsuranceType] PRIMARY KEY CLUSTERED 
(
	[InsuranceTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InterestLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InterestLevel](
	[InterestLevelId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_InterestLevel] PRIMARY KEY CLUSTERED 
(
	[InterestLevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InterviewRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InterviewRecord](
	[InterviewId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[HeldOn] [date] NOT NULL,
	[Interviewer] [nvarchar](100) NOT NULL,
	[Notes] [nvarchar](500) NULL,
	[TranscriptPath] [nvarchar](500) NULL,
	[AudioPath] [nvarchar](500) NULL,
 CONSTRAINT [PK_InterviewRecord] PRIMARY KEY CLUSTERED 
(
	[InterviewId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Language]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Language](
	[LanguageId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Language] PRIMARY KEY CLUSTERED 
(
	[LanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[LeaveRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[LeaveRecord](
	[LeaveId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[LeaveType] [nvarchar](30) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NOT NULL,
	[IsCancelled] [bit] NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
 CONSTRAINT [PK_LeaveRecord] PRIMARY KEY CLUSTERED 
(
	[LeaveId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[MaritalStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[MaritalStatus](
	[MaritalStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_MaritalStatus] PRIMARY KEY CLUSTERED 
(
	[MaritalStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[MilitaryStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[MilitaryStatus](
	[MilitaryStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_MilitaryStatus] PRIMARY KEY CLUSTERED 
(
	[MilitaryStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[OrganizationCooperation]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[OrganizationCooperation](
	[OrganizationCooperationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[OrganizationName] [nvarchar](200) NOT NULL,
	[SectorTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_OrganizationCooperation] PRIMARY KEY CLUSTERED 
(
	[OrganizationCooperationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[OtherActivity]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[OtherActivity](
	[OtherActivityId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[ExecutionPlace] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_OtherActivity] PRIMARY KEY CLUSTERED 
(
	[OtherActivityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PersonFile]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PersonFile](
	[PersonFileId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[FileTypeId] [tinyint] NOT NULL,
	[FileAddress] [nvarchar](500) NOT NULL,
	[FileSize] [bigint] NOT NULL,
 CONSTRAINT [PK_PersonFile] PRIMARY KEY CLUSTERED 
(
	[PersonFileId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneNumber]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneNumber](
	[PhoneNumberId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[Number] [nvarchar](11) NOT NULL,
	[OwnerFirstName] [nvarchar](50) NOT NULL,
	[OwnerLastName] [nvarchar](50) NOT NULL,
	[PhoneNumberStatus] [tinyint] NOT NULL,
	[PhoneNumberType] [tinyint] NOT NULL,
	[StartDate] [date] NULL,
	[EndDate] [date] NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_PhoneNumber] PRIMARY KEY CLUSTERED 
(
	[PhoneNumberId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneStatus](
	[PhoneStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](10) NOT NULL,
 CONSTRAINT [PK_PhoneStatus_1] PRIMARY KEY CLUSTERED 
(
	[PhoneStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneType](
	[PhoneTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](5) NOT NULL,
 CONSTRAINT [PK_PhoneType_1] PRIMARY KEY CLUSTERED 
(
	[PhoneTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[RecordType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[RecordType](
	[RecordTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_RecordType] PRIMARY KEY CLUSTERED 
(
	[RecordTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[regions]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[regions](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[RelatedPerson]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[RelatedPerson](
	[RelatedPersonId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[FatherName] [nvarchar](50) NULL,
	[NationalCode] [nvarchar](10) NULL,
	[BirthCertificateNumber] [nvarchar](10) NULL,
	[BirthDate] [date] NULL,
	[IssueDate] [date] NULL,
	[JobTitle] [nvarchar](50) NULL,
	[Relationship] [nvarchar](50) NOT NULL,
	[PersonRole] [tinyint] NOT NULL,
	[PhoneNumber] [nvarchar](11) NULL,
	[Address] [nvarchar](300) NULL,
	[Description] [nvarchar](250) NULL,
	[IssueCity] [hierarchyid] NULL,
	[BirthCity] [hierarchyid] NULL,
 CONSTRAINT [PK_RelatedPerson] PRIMARY KEY CLUSTERED 
(
	[RelatedPersonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Religion]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Religion](
	[ReligionId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Religion] PRIMARY KEY CLUSTERED 
(
	[ReligionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Role]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Role](
	[RoleId] [tinyint] NOT NULL,
	[Name] [nvarchar](32) NOT NULL,
 CONSTRAINT [PK_Role] PRIMARY KEY CLUSTERED 
(
	[RoleId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeRecord](
	[SacrificeRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SacrificeRelationshipId] [tinyint] NOT NULL,
	[SacrificeTypeId] [tinyint] NOT NULL,
	[Amount] [decimal](6, 2) NOT NULL,
	[AmountUnitId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[RelatedPersonID] [uniqueidentifier] NULL,
 CONSTRAINT [PK_SacrificeRecord] PRIMARY KEY CLUSTERED 
(
	[SacrificeRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeRelationship]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeRelationship](
	[SacrificeRelationshipId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SacrificeRelationship] PRIMARY KEY CLUSTERED 
(
	[SacrificeRelationshipId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeType](
	[SacrificeTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SacrificeType] PRIMARY KEY CLUSTERED 
(
	[SacrificeTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SectorType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SectorType](
	[SectorTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SectorType] PRIMARY KEY CLUSTERED 
(
	[SectorTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SkillLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SkillLevel](
	[SkillLevelId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](30) NOT NULL,
 CONSTRAINT [PK_LanguageLevel] PRIMARY KEY CLUSTERED 
(
	[SkillLevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Software]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Software](
	[SoftwareId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
 CONSTRAINT [PK_Software] PRIMARY KEY CLUSTERED 
(
	[SoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[states]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[states](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](255) NOT NULL,
	[country_id] [int] NOT NULL,
	[country_code] [nchar](2) NOT NULL,
	[fips_code] [nvarchar](255) NULL,
	[iso2] [nvarchar](255) NULL,
	[iso3166_2] [nvarchar](10) NULL,
	[type] [nvarchar](191) NULL,
	[level] [int] NULL,
	[parent_id] [int] NULL,
	[native] [nvarchar](255) NULL,
	[latitude] [decimal](10, 8) NULL,
	[longitude] [decimal](11, 8) NULL,
	[timezone] [nvarchar](255) NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
	[population] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[subregions]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[subregions](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[translations] [nvarchar](max) NULL,
	[region_id] [int] NOT NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[TransportType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[TransportType](
	[TransportTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_TransportType] PRIMARY KEY CLUSTERED 
(
	[TransportTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[TravelReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[TravelReason](
	[TravelReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_TravelReason] PRIMARY KEY CLUSTERED 
(
	[TravelReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[UserRole]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[UserRole](
	[AppUserId] [uniqueidentifier] NOT NULL,
	[RoleId] [tinyint] NOT NULL,
 CONSTRAINT [PK_UserRole] PRIMARY KEY CLUSTERED 
(
	[AppUserId] ASC,
	[RoleId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/* --- PART 1B: Closed Lookups, Role, Geo & Assessment Catalog (verbatim from HR/DB/DbScript.sql) --- */
SET IDENTITY_INSERT [dbo].[AbroadReason] ON 

INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (3, N'اقامت')
INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (1, N'تحصیل')
INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (2, N'کار')
SET IDENTITY_INSERT [dbo].[AbroadReason] OFF
GO
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (1, N'جاری')
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (2, N'پس‌انداز')
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (3, N'قرض‌الحسنه')
GO
SET IDENTITY_INSERT [dbo].[AmountUnit] ON 

INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (1, N'درصد')
INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (3, N'روز')
INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (2, N'ماه')
SET IDENTITY_INSERT [dbo].[AmountUnit] OFF
GO
GO
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'eq-short', N'هوش هیجانی (کوتاه)', N'فرم کوتاه خودسنجی هیجان', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7713149' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'mbti-style', N'ترجیح‌های شخصیتی', N'چهار دوگانگی؛ نتیجه کد تیپ نیست و فقط قطب غالب را نشان می‌دهد', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7539917' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'big-five-short', N'پنج عامل بزرگ (کوتاه)', N'فرم کوتاه بر اساس گویه‌های عمومی IPIP', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.6791428' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'riasec-short', N'علاقه شغلی هالند', N'شش تیپ علاقه؛ نمره هر تیپ جداست', N'رغبت شغلی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7701374' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'disc-short', N'سبک رفتاری DISC', N'فرم کوتاه چهار سبک رفتاری', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7679014' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N'self-sliders', N'خودارزیابی', N'امتیاز هر مورد از ۰ تا ۱۰۰', N'خودارزیابی', N'weightedSum', 1, 5, 2, 1, CAST(N'2026-11-18T07:58:43.4769675' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'manager-eval', N'ارزیابی مدیر', N'ارزیابی مهارت‌های مدیریتی', N'مهارتی', N'dimensionWeighted', 1, 15, 2, 1, CAST(N'2026-11-18T07:58:43.2881784' AS DateTime2), N'admin')
GO
GO
GO
GO
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'cd16f42c-df65-4761-9523-0cfe7c7a9396', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'EI', N'انرژی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'75128901-f437-4170-a63c-35b9136d3e46', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'SN', N'اطلاعات', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'3783d477-dee4-459c-bda1-3996b29a16ba', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'C', N'قراردادی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'fe333bd6-75b8-41d6-b8ae-451f45311485', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'S', N'اجتماعی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'1ee68b0c-bad4-444b-ada7-512c4587f461', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'N', N'روان‌رنجوری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'086bb5c9-2d68-4e21-b843-5781e2f73ba3', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'communication', N'ارتباطات', 0.4)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'38b35588-df1e-4838-98ee-5f73394468e9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'EQ', N'هوش هیجانی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'814dbd89-19e1-4686-a4a0-7438972f362a', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'C', N'وظیفه‌شناسی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'49a4edc8-902d-4f97-94de-78d5493e9b2c', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'C', N'دقت', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'1991d7c4-f244-4062-a399-7e0fd24326ed', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'JP', N'سبک زندگی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'ca7b09cc-effa-4e56-aebe-8f5fb3816d74', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'R', N'واقع‌گرا', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'541d4a62-169e-4a17-8738-9089c43bb269', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'E', N'برون‌گرایی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'b74a952c-614e-45c5-9fe9-9deddec11906', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'leadership', N'رهبری', 0.6)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'f8a5ef8b-9956-4f5e-a72f-a6f0d2c0b9a0', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'E', N'متهور', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'142830fe-314d-4c5d-b64b-ab2c1db78414', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'A', N'هنری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'5070aa3c-6d11-4d87-82df-b69c7cad7258', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'I', N'تأثیرگذاری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'e6ff02b6-1771-471f-a9ec-d53e4bdcfbd3', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'A', N'سازگاری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'8354bb58-613b-47d2-9f5b-d7861ca11743', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'S', N'ثبات', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'50c53e2d-477a-400d-b6ae-e08d3391a41a', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'I', N'جستجوگر', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'32bd9e85-912f-49ff-95b9-e181bc3eb089', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'D', N'سلطه‌گری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'a935b7b6-b392-4ba3-8672-e5335ac3e11e', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'TF', N'تصمیم', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'55a64389-89ea-4bb9-9b69-f1f038aeb81f', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'O', N'گشودگی', 1)
GO
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2c2a99c7-b3c5-443f-98dd-011f3823f65c', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c1070a81-230f-46b7-a286-032344005f03', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2c8716e4-4d53-4844-b9c9-2d7cd03edfc2', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 75, 100, N'قوی', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c587d86c-025c-483f-8106-3c1a82b52170', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'58b57763-659f-437a-86d0-448ce52e2068', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'485633eb-65c7-4cc3-832f-4d9dee2c446b', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 0, 49.99, N'نیاز به توسعه', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'10422cb2-0d92-41f8-b6b3-6a7c9663cd47', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'619c2325-74e1-4d45-9efd-786defba10fc', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'ec35bba8-5e0c-416d-8aea-8d7fed5e696b', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c63d5626-3ebe-47b5-a572-99865bd039e2', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'ec1447c5-80a2-4bcf-9752-a979ed3e7e0a', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'8de23bc7-e89f-4d30-a9c3-ae21e7fc0d05', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'f649d8bb-2227-43db-af0f-aefe8639f8a0', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2a0767c4-e0c2-4ef6-9cb1-b25ac6730cfe', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'd5ae354f-044b-4ddf-8259-b786cdb1144d', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 50, 74.99, N'قابل قبول', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'440b0807-1ab2-47fa-bde7-becd27d71cac', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'd3bed747-5a13-4df0-853d-c90d6aa3de52', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'b216f41a-8fc1-45b1-bfed-e104b8f0afa9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 70, 100, N'بالا', N'#34D399')
GO
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'349a8493-43f4-4c84-9fae-1371fc92cd76', N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'b', N'الگو و امکان‌های آینده', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'8f3c7591-348a-46aa-ab9e-257bd8b7d62c', N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'b', N'اثر تصمیم بر افراد', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'a655a8fe-f2cf-4b70-a7a3-2fc9a2addb96', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'b', N'مشارکتی', 3, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'850fa121-e556-4c39-b3e2-312b6abe92df', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'a', N'دستوری', 1, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'72c7a167-63d3-423a-bb59-65277f42dba8', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'c', N'تفویضی', 2, 3)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'5fb0036d-e1b2-47b8-aa56-d7c04555833c', N'b5a46849-f627-4109-858d-a4f07301d286', N'a', N'فهرست و موعد مشخص', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'abc0e2c8-3289-4cd0-ac3b-e2a79075df80', N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'b', N'از معاشرت و گفتگو', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'0f2edd4e-8322-40a7-86ef-eeb3ba3b971c', N'b5a46849-f627-4109-858d-a4f07301d286', N'b', N'انعطاف و تصمیم لحظه‌ای', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'4a90128c-c729-48d3-8029-f3bd18895778', N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'a', N'منطق و معیار', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'979d0fcb-93bd-4c19-881a-f71f6cb3dea6', N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'a', N'از تنهایی و تمرکز', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'7588dedf-b489-4e75-a2b6-fb516a597d54', N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'a', N'واقعیت‌های ملموس', 20, 1)
GO
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cf112d22-7f76-45f7-9dce-00f176776cf5', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's8', 8, N'Scale', N'کار گروهی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'ffb38885-3137-470b-aa6f-04385e3193ec', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's5', 5, N'Scale', N'صبر و شکیبایی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'671229f7-32ca-463b-8f6a-10adb1c8f87e', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q6', 6, N'Likert', N'به قول‌های زمانی خود پایبندم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f87e2c68-a21d-44bc-9190-123a629fee6a', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q10', 10, N'Likert', N'از تجربه راه‌های ناآشنا استقبال می‌کنم', NULL, 1, 1, 1, N'O', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'17e2b3df-0ac0-4208-9571-202bee5dd1ad', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's10', 10, N'Scale', N'برنامه‌ریزی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q2', 2, N'SingleChoice', N'به چه نوع اطلاعات بیشتر تکیه می‌کنید؟', NULL, 1, 1, 1, N'SN', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a8486679-141e-493a-b15a-33c98584885f', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q4', 4, N'Likert', N'کمک به یادگیری یا حال دیگران را ترجیح می‌دهم', NULL, 1, 1, 1, N'S', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'15ab8e37-1cf6-4d71-9d76-3481d7906082', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q4', 4, N'Likert', N'قبل از اقدام، جزئیات و کیفیت را چک می‌کنم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'6b818f35-275f-40a1-bbfa-36509b02a21d', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q2', 2, N'Likert', N'بودن کنار دیگران به من انرژی می‌دهد', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'c2aa1147-db84-46a9-9390-3ee84279702d', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q1', 1, N'Likert', N'در جمع به‌راحتی گفتگو را شروع می‌کنم', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cda5f8a9-a7a7-4e09-be5d-3f7922e15eb3', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q1', 1, N'Likert', N'هیجان خود را همان لحظه درست نام می‌برم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'1291a65f-ac30-48f0-be65-4c4da8bb4d0f', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q5', 5, N'Scale', N'کیفیت ارتباط نوشتاری تیم را چقدر ارزیابی می‌کنید؟', NULL, 1, 1, 1, N'communication', 0, 10, N'ضعیف', N'عالی')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd2be1e05-9ff3-4379-8764-51502a5888c8', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q3', 3, N'Likert', N'به احساس دیگران توجه می‌کنم', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'58bfbc63-8db1-4d7d-96c9-51761fe48246', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q3', 3, N'Scale', N'توانایی اولویت‌بندی کارهای تیم را چقدر ارزیابی می‌کنید؟', NULL, 1, 1, 1.2, N'leadership', 0, 10, N'ضعیف', N'عالی')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'5ffb696d-9ddc-4aac-8fad-57cf5934fbc9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q3', 3, N'Likert', N'حال دیگران را از لحن و رفتارشان می‌فهمم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'685f5e87-e84e-4374-b607-595135a4d197', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's6', 6, N'Scale', N'خلاقیت', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd9e339f5-b28c-4b94-9586-59fe7e77be0a', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's4', 4, N'Scale', N'قدرت مذاکره', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'6d1886d1-a831-468f-8f12-5deebadfac72', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q7', 7, N'Likert', N'در فشار، زود مضطرب می‌شوم', NULL, 1, 1, 1, N'N', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a2657eb8-8fe2-49c9-8853-5ea6ca4350b4', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q8', 8, N'Likert', N'نگرانی را سخت از ذهنم بیرون می‌کنم', NULL, 1, 1, 1, N'N', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'891bf137-b753-47c9-8fac-5f37caafa62f', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q1', 1, N'Likert', N'کار با ابزار و ساختن چیز ملموس را دوست دارم', NULL, 1, 1, 1, N'R', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'b5c09f12-ee44-4211-8826-62ab91095f5c', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's7', 7, N'Scale', N'وقت‌شناسی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'65344bbd-9feb-4fbc-9a06-63b5645f8de7', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q3', 3, N'Likert', N'خلق کردن و بیان شخصی به من انگیزه می‌دهد', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'da6a53d3-9936-4d22-96ac-6cc2870c2c7b', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's3', 3, N'Scale', N'تلاش و پشتکار', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'4820873b-5311-457a-bf2e-8c92dbe17195', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q5', 5, N'Likert', N'کارها را تا پایان منظم پیش می‌برم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cefb70c1-7bef-4330-9f08-912bf1a55e80', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's1', 1, N'Scale', N'نظم', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f244676a-ea94-4749-83a9-993a6252abc7', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q5', 5, N'Likert', N'متقاعد کردن و راهبری یک کار را دوست دارم', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a957eaae-81d5-413b-bfe1-a41dfde85216', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q2', 2, N'Likert', N'وقتی ناراحتم، واکنش را به تعویق می‌اندازم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'b5a46849-f627-4109-858d-a4f07301d286', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q4', 4, N'SingleChoice', N'برنامه‌ریزی روز را چطور دوست دارید؟', NULL, 1, 1, 1, N'JP', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'0e787bc3-d889-40ff-bf49-a800925ab2a0', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q4', 4, N'Likert', N'بازخورد سازنده را شفاف و بدون تنش منتقل می‌کنم', NULL, 1, 1, 1, N'communication', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'1f17f0d1-50a0-47d8-ba90-aa42ccafabbb', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q4', 4, N'Likert', N'در اختلاف، دنبال راه‌حل منصفانه می‌گردم', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f4ba20de-d97f-4d65-b255-b11d671498e3', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q4', 4, N'Likert', N'در تنش، رابطه را بدون تحقیر نگه می‌دارم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'52b61eaa-784a-4160-9ad9-bbd0f98aa44b', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's2', 2, N'Scale', N'سرعت انجام امور', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'e42b4c48-f28f-49a2-a82e-bc5d63a27c34', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q2', 2, N'Likert', N'با اشتیاق دیگران را همراه می‌کنم', NULL, 1, 1, 1, N'I', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'88b5398a-16b7-4f18-a653-ca597b184270', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q9', 9, N'Likert', N'ایده‌های تازه برایم جذاب است', NULL, 1, 1, 1, N'O', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q2', 2, N'SingleChoice', N'سبک مدیریتی غالب شما کدام است؟', NULL, 1, 1, 1, N'leadership', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'93d03a4b-3868-4983-8314-ce923e9d56ea', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's9', 9, N'Scale', N'دقت و ریزبینی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q1', 1, N'SingleChoice', N'انرژی خود را بیشتر از کجا می‌گیرید؟', NULL, 1, 1, 1, N'EI', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q3', 3, N'SingleChoice', N'در تصمیم مهم کدام وزن بیشتری دارد؟', NULL, 1, 1, 1, N'TF', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'78a75452-0791-4fbc-8999-d9c474e59bb2', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q6', 6, N'TextLong', N'یک موقعیت اخیر را شرح دهید که بازخورد سازنده دادید', NULL, 1, 0, 1, N'communication', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'40a85776-2123-4f0f-bfb2-dc989187abf5', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q1', 1, N'Likert', N'در تصمیم‌گیری‌های تیمی مشارکت فعال دارم', N'نزدیک‌ترین گزینه را انتخاب کنید', 1, 1, 1, N'leadership', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'15ee4a15-4b48-4d69-84d3-def0cf54a129', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q6', 6, N'Likert', N'نظم، داده و رویه مشخص برایم راحت است', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a0bd1afe-ecc1-488e-ab2c-e00a11c5652e', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q2', 2, N'Likert', N'تحلیل مسئله و پیدا کردن علت برایم جذاب است', NULL, 1, 1, 1, N'I', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'37f40d11-55a3-4538-ba77-eb5d5fbc71d0', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q1', 1, N'Likert', N'در بحث، سریع موضع می‌گیرم و نتیجه را جلو می‌برم', NULL, 1, 1, 1, N'D', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'8234fef4-042c-4bd8-90e4-ebc000fd7d6f', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q3', 3, N'Likert', N'ثبات و هماهنگی گروه برایم مهم است', NULL, 1, 1, 1, N'S', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
GO
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (1, N'بانک ملی ایران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (2, N'بانک سپه')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (3, N'بانک تجارت')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (4, N'بانک ملت')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (5, N'بانک صادرات ایران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (6, N'بانک کشاورزی')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (7, N'بانک مسکن')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (8, N'بانک رفاه کارگران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (9, N'بانک پارسیان')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (10, N'بانک پاسارگاد')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (11, N'پست بانک ایران')
GO
SET IDENTITY_INSERT [dbo].[CenterType] ON 

INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (1, N'دانشگاه')
INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (3, N'سازمان دولتی')
INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (2, N'شرکت')
SET IDENTITY_INSERT [dbo].[CenterType] OFF
GO
SET IDENTITY_INSERT [dbo].[CitizenshipReason] ON 

INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (2, N'ازدواج')
INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (3, N'تابعیت اکتسابی')
INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (1, N'تولد')
SET IDENTITY_INSERT [dbo].[CitizenshipReason] OFF
GO
SET IDENTITY_INSERT [dbo].[CooperationType] ON 

INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (2, N'پاره‌وقت')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (3, N'پیمانی')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (1, N'تمام‌وقت')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (4, N'رسمی')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (5, N'قراردادی')
SET IDENTITY_INSERT [dbo].[CooperationType] OFF
GO
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (2, 1, N'سنی')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (1, 1, N'شیعه')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (3, 2, N'ارمنی')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (4, 3, N'کلیمی')
GO

GO
GO
SET IDENTITY_INSERT [dbo].[DocumentType] ON 

INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (4, N'پایان خدمت')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (5, N'رزومه')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (3, N'شناسنامه')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (1, N'عکس پرسنلی')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (8, N'لوگوی دپارتمان')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (6, N'مدرک تحصیلی')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (7, N'مدرک دوره')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (2, N'کارت ملی')
SET IDENTITY_INSERT [dbo].[DocumentType] OFF
GO
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (1, N'زیر دیپلم')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (2, N'دیپلم')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (3, N'کاردانی')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (4, N'کارشناسی')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (5, N'کارشناسی ارشد')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (6, N'دکتری')
GO
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (1, N'در حال تحصیل')
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (2, N'فارغ‌التحصیل')
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (3, N'انصراف')
GO
GO
GO
GO
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (1, N'استعفا')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (2, N'بازنشستگی')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (3, N'پایان قرارداد')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (4, N'اخراج')
GO
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (1, 1, N'کفالت پدر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (5, 1, N'کفالت خواهر یا برادر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (2, 1, N'کفالت مادر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (3, 2, N'بیماری')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (7, 2, N'بیماری روانی')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (6, 2, N'نقص عضو')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (4, 3, N'اشتغال به تحصیل')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (12, 3, N'تحصیل در حوزه علمیه')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (11, 4, N'آزاده')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (9, 4, N'برادر شهید')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (10, 4, N'جانباز')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (8, 4, N'فرزند شهید')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (13, 5, N'سن بالاتر از حد مقرر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (14, 6, N'سایر موارد')
GO
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (4, N'ایثارگری')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (2, N'پزشکی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (3, N'تحصیلی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (6, N'سایر')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (5, N'سنی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (1, N'کفالت')
GO
SET IDENTITY_INSERT [dbo].[FileType] ON 

INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (4, N'پایان خدمت')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (5, N'رزومه')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (3, N'شناسنامه')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (1, N'عکس پرسنلی')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (6, N'مدرک تحصیلی')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (7, N'مدرک دوره')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (2, N'کارت ملی')
SET IDENTITY_INSERT [dbo].[FileType] OFF
GO
INSERT [dbo].[Gender] ([GenderId], [Title]) VALUES (2, N'زن')
INSERT [dbo].[Gender] ([GenderId], [Title]) VALUES (1, N'مرد')
GO
SET IDENTITY_INSERT [dbo].[Geo] ON 

INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (1, N'/1/', 1, 1, N'ایران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (2, N'/2/', 1, 2, N'افغانستان', NULL, N'AF')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (3, N'/3/', 1, 3, N'عراق', NULL, N'IQ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (4, N'/4/', 1, 4, N'ترکیه', NULL, N'TR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (5, N'/5/', 1, 5, N'آذربایجان', NULL, N'AZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (6, N'/6/', 1, 6, N'ارمنستان', NULL, N'AM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (7, N'/7/', 1, 7, N'ترکمنستان', NULL, N'TM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (8, N'/8/', 1, 8, N'پاکستان', NULL, N'PK')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (9, N'/9/', 1, 9, N'عربستان سعودی', NULL, N'SA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (10, N'/10/', 1, 10, N'امارات متحده عربی', NULL, N'AE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (11, N'/11/', 1, 11, N'قطر', NULL, N'QA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (12, N'/12/', 1, 12, N'کویت', NULL, N'KW')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (13, N'/13/', 1, 13, N'بحرین', NULL, N'BH')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (14, N'/14/', 1, 14, N'عمان', NULL, N'OM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (15, N'/15/', 1, 15, N'سوریه', NULL, N'SY')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (16, N'/16/', 1, 16, N'لبنان', NULL, N'LB')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (17, N'/17/', 1, 17, N'روسیه', NULL, N'RU')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (18, N'/18/', 1, 18, N'چین', NULL, N'CN')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (19, N'/19/', 1, 19, N'هند', NULL, N'IN')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (20, N'/20/', 1, 20, N'ژاپن', NULL, N'JP')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (21, N'/21/', 1, 21, N'کره جنوبی', NULL, N'KR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (22, N'/22/', 1, 22, N'مالزی', NULL, N'MY')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (23, N'/23/', 1, 23, N'ازبکستان', NULL, N'UZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (24, N'/24/', 1, 24, N'تاجیکستان', NULL, N'TJ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (25, N'/25/', 1, 25, N'قزاقستان', NULL, N'KZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (26, N'/26/', 1, 26, N'مصر', NULL, N'EG')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (27, N'/27/', 1, 27, N'آلمان', NULL, N'DE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (28, N'/28/', 1, 28, N'فرانسه', NULL, N'FR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (29, N'/29/', 1, 29, N'انگلستان', NULL, N'GB')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (30, N'/30/', 1, 30, N'ایتالیا', NULL, N'IT')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (31, N'/31/', 1, 31, N'اسپانیا', NULL, N'ES')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (32, N'/32/', 1, 32, N'هلند', NULL, N'NL')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (33, N'/33/', 1, 33, N'سوئد', NULL, N'SE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (34, N'/34/', 1, 34, N'سوئیس', NULL, N'CH')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (35, N'/35/', 1, 35, N'کانادا', NULL, N'CA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (36, N'/36/', 1, 36, N'ایالات متحده آمریکا', NULL, N'US')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (37, N'/37/', 1, 37, N'استرالیا', NULL, N'AU')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (38, N'/38/', 1, 38, N'برزیل', NULL, N'BR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (39, N'/1/1/', 2, 1, N'آذربایجان شرقی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (40, N'/1/2/', 2, 2, N'آذربایجان غربی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (41, N'/1/3/', 2, 3, N'اردبیل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (42, N'/1/4/', 2, 4, N'اصفهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (43, N'/1/5/', 2, 5, N'البرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (44, N'/1/6/', 2, 6, N'ایلام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (45, N'/1/7/', 2, 7, N'بوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (46, N'/1/8/', 2, 8, N'تهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (47, N'/1/9/', 2, 9, N'چهارمحال و بختیاری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (48, N'/1/10/', 2, 10, N'خراسان جنوبی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (49, N'/1/11/', 2, 11, N'خراسان رضوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (50, N'/1/12/', 2, 12, N'خراسان شمالی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (51, N'/1/13/', 2, 13, N'خوزستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (52, N'/1/14/', 2, 14, N'زنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (53, N'/1/15/', 2, 15, N'سمنان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (54, N'/1/16/', 2, 16, N'سیستان و بلوچستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (55, N'/1/17/', 2, 17, N'فارس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (56, N'/1/18/', 2, 18, N'قزوین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (57, N'/1/19/', 2, 19, N'قم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (58, N'/1/20/', 2, 20, N'کردستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (59, N'/1/21/', 2, 21, N'کرمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (60, N'/1/22/', 2, 22, N'کرمانشاه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (61, N'/1/23/', 2, 23, N'کهگیلویه و بویراحمد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (62, N'/1/24/', 2, 24, N'گلستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (63, N'/1/25/', 2, 25, N'گیلان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (64, N'/1/26/', 2, 26, N'لرستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (65, N'/1/27/', 2, 27, N'مازندران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (66, N'/1/28/', 2, 28, N'مرکزی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (67, N'/1/29/', 2, 29, N'هرمزگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (68, N'/1/30/', 2, 30, N'همدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (69, N'/1/31/', 2, 31, N'یزد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (70, N'/1/1/1/', 3, 1, N'تبریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (71, N'/1/1/2/', 3, 2, N'مراغه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (72, N'/1/1/3/', 3, 3, N'مرند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (73, N'/1/1/4/', 3, 4, N'اهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (74, N'/1/1/5/', 3, 5, N'میانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (75, N'/1/1/6/', 3, 6, N'سراب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (76, N'/1/1/7/', 3, 7, N'بناب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (77, N'/1/1/8/', 3, 8, N'شبستر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (78, N'/1/2/1/', 3, 9, N'ارومیه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (79, N'/1/2/2/', 3, 10, N'خوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (80, N'/1/2/3/', 3, 11, N'مهاباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (81, N'/1/2/4/', 3, 12, N'بوکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (82, N'/1/2/5/', 3, 13, N'میاندوآب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (83, N'/1/2/6/', 3, 14, N'سلماس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (84, N'/1/2/7/', 3, 15, N'پیرانشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (85, N'/1/2/8/', 3, 16, N'نقده', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (86, N'/1/3/1/', 3, 17, N'اردبیل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (87, N'/1/3/2/', 3, 18, N'پارس‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (88, N'/1/3/3/', 3, 19, N'مشگین‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (89, N'/1/3/4/', 3, 20, N'خلخال', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (90, N'/1/3/5/', 3, 21, N'گرمی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (91, N'/1/4/1/', 3, 22, N'اصفهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (92, N'/1/4/2/', 3, 23, N'کاشان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (93, N'/1/4/3/', 3, 24, N'خمینی‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (94, N'/1/4/4/', 3, 25, N'نجف‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (95, N'/1/4/5/', 3, 26, N'شاهین‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (96, N'/1/4/6/', 3, 27, N'شهرضا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (97, N'/1/4/7/', 3, 28, N'فلاورجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (98, N'/1/4/8/', 3, 29, N'گلپایگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (99, N'/1/4/9/', 3, 30, N'نطنز', NULL, N'IR')
GO
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (100, N'/1/5/1/', 3, 31, N'کرج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (101, N'/1/5/2/', 3, 32, N'نظرآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (102, N'/1/5/3/', 3, 33, N'فردیس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (103, N'/1/5/4/', 3, 34, N'محمدشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (104, N'/1/5/5/', 3, 35, N'ساوجبلاغ', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (105, N'/1/5/6/', 3, 36, N'اشتهارد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (106, N'/1/6/1/', 3, 37, N'ایلام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (107, N'/1/6/2/', 3, 38, N'دهلران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (108, N'/1/6/3/', 3, 39, N'آبدانان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (109, N'/1/6/4/', 3, 40, N'مهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (110, N'/1/6/5/', 3, 41, N'دره‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (111, N'/1/7/1/', 3, 42, N'بوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (112, N'/1/7/2/', 3, 43, N'برازجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (113, N'/1/7/3/', 3, 44, N'گناوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (114, N'/1/7/4/', 3, 45, N'کنگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (115, N'/1/7/5/', 3, 46, N'جم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (116, N'/1/7/6/', 3, 47, N'عسلویه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (117, N'/1/8/1/', 3, 48, N'تهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (118, N'/1/8/2/', 3, 49, N'شهریار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (119, N'/1/8/3/', 3, 50, N'اسلامشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (120, N'/1/8/4/', 3, 51, N'ورامین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (121, N'/1/8/5/', 3, 52, N'پاکدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (122, N'/1/8/6/', 3, 53, N'قدس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (123, N'/1/8/7/', 3, 54, N'ری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (124, N'/1/8/8/', 3, 55, N'دماوند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (125, N'/1/8/9/', 3, 56, N'پردیس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (126, N'/1/8/10/', 3, 57, N'ملارد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (127, N'/1/8/11/', 3, 58, N'بهارستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (128, N'/1/9/1/', 3, 59, N'شهرکرد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (129, N'/1/9/2/', 3, 60, N'بروجن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (130, N'/1/9/3/', 3, 61, N'فارسان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (131, N'/1/9/4/', 3, 62, N'لردگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (132, N'/1/9/5/', 3, 63, N'فرخ‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (133, N'/1/10/1/', 3, 64, N'بیرجند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (134, N'/1/10/2/', 3, 65, N'قائنات', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (135, N'/1/10/3/', 3, 66, N'طبس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (136, N'/1/10/4/', 3, 67, N'فردوس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (137, N'/1/10/5/', 3, 68, N'نهبندان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (138, N'/1/11/1/', 3, 69, N'مشهد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (139, N'/1/11/2/', 3, 70, N'نیشابور', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (140, N'/1/11/3/', 3, 71, N'سبزوار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (141, N'/1/11/4/', 3, 72, N'تربت حیدریه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (142, N'/1/11/5/', 3, 73, N'قوچان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (143, N'/1/11/6/', 3, 74, N'کاشمر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (144, N'/1/11/7/', 3, 75, N'گناباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (145, N'/1/11/8/', 3, 76, N'تربت جام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (146, N'/1/12/1/', 3, 77, N'بجنورد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (147, N'/1/12/2/', 3, 78, N'شیروان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (148, N'/1/12/3/', 3, 79, N'اسفراین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (149, N'/1/12/4/', 3, 80, N'آشخانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (150, N'/1/12/5/', 3, 81, N'جاجرم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (151, N'/1/13/1/', 3, 82, N'اهواز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (152, N'/1/13/2/', 3, 83, N'آبادان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (153, N'/1/13/3/', 3, 84, N'خرمشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (154, N'/1/13/4/', 3, 85, N'دزفول', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (155, N'/1/13/5/', 3, 86, N'اندیمشک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (156, N'/1/13/6/', 3, 87, N'ماهشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (157, N'/1/13/7/', 3, 88, N'شوشتر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (158, N'/1/13/8/', 3, 89, N'بهبهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (159, N'/1/13/9/', 3, 90, N'ایذه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (160, N'/1/13/10/', 3, 91, N'مسجد سلیمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (161, N'/1/14/1/', 3, 92, N'زنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (162, N'/1/14/2/', 3, 93, N'ابهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (163, N'/1/14/3/', 3, 94, N'خرمدره', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (164, N'/1/14/4/', 3, 95, N'قیدار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (165, N'/1/14/5/', 3, 96, N'خدابنده', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (166, N'/1/15/1/', 3, 97, N'سمنان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (167, N'/1/15/2/', 3, 98, N'شاهرود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (168, N'/1/15/3/', 3, 99, N'دامغان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (169, N'/1/15/4/', 3, 100, N'گرمسار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (170, N'/1/15/5/', 3, 101, N'مهدی‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (171, N'/1/16/1/', 3, 102, N'زاهدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (172, N'/1/16/2/', 3, 103, N'چابهار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (173, N'/1/16/3/', 3, 104, N'ایرانشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (174, N'/1/16/4/', 3, 105, N'زابل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (175, N'/1/16/5/', 3, 106, N'سراوان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (176, N'/1/16/6/', 3, 107, N'خاش', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (177, N'/1/16/7/', 3, 108, N'کنارک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (178, N'/1/17/1/', 3, 109, N'شیراز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (179, N'/1/17/2/', 3, 110, N'مرودشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (180, N'/1/17/3/', 3, 111, N'جهرم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (181, N'/1/17/4/', 3, 112, N'فسا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (182, N'/1/17/5/', 3, 113, N'کازرون', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (183, N'/1/17/6/', 3, 114, N'لار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (184, N'/1/17/7/', 3, 115, N'داراب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (185, N'/1/17/8/', 3, 116, N'فیروزآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (186, N'/1/17/9/', 3, 117, N'نی‌ریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (187, N'/1/18/1/', 3, 118, N'قزوین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (188, N'/1/18/2/', 3, 119, N'البرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (189, N'/1/18/3/', 3, 120, N'تاکستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (190, N'/1/18/4/', 3, 121, N'بوئین‌زهرا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (191, N'/1/18/5/', 3, 122, N'آبیک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (192, N'/1/19/1/', 3, 123, N'قم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (193, N'/1/20/1/', 3, 124, N'سنندج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (194, N'/1/20/2/', 3, 125, N'سقز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (195, N'/1/20/3/', 3, 126, N'بانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (196, N'/1/20/4/', 3, 127, N'مریوان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (197, N'/1/20/5/', 3, 128, N'قروه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (198, N'/1/20/6/', 3, 129, N'بیجار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (199, N'/1/20/7/', 3, 130, N'کامیاران', NULL, N'IR')
GO
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (200, N'/1/21/1/', 3, 131, N'کرمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (201, N'/1/21/2/', 3, 132, N'رفسنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (202, N'/1/21/3/', 3, 133, N'سیرجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (203, N'/1/21/4/', 3, 134, N'جیرفت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (204, N'/1/21/5/', 3, 135, N'بم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (205, N'/1/21/6/', 3, 136, N'زرند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (206, N'/1/21/7/', 3, 137, N'کهنوج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (207, N'/1/22/1/', 3, 138, N'کرمانشاه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (208, N'/1/22/2/', 3, 139, N'اسلام‌آباد غرب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (209, N'/1/22/3/', 3, 140, N'سرپل ذهاب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (210, N'/1/22/4/', 3, 141, N'کنگاور', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (211, N'/1/22/5/', 3, 142, N'هرسین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (212, N'/1/22/6/', 3, 143, N'سنقر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (213, N'/1/22/7/', 3, 144, N'پاوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (214, N'/1/23/1/', 3, 145, N'یاسوج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (215, N'/1/23/2/', 3, 146, N'گچساران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (216, N'/1/23/3/', 3, 147, N'دهدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (217, N'/1/23/4/', 3, 148, N'دوگنبدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (218, N'/1/23/5/', 3, 149, N'سی‌سخت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (219, N'/1/24/1/', 3, 150, N'گرگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (220, N'/1/24/2/', 3, 151, N'گنبد کاووس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (221, N'/1/24/3/', 3, 152, N'علی‌آباد کتول', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (222, N'/1/24/4/', 3, 153, N'آق‌قلا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (223, N'/1/24/5/', 3, 154, N'بندر ترکمن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (224, N'/1/24/6/', 3, 155, N'کردکوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (225, N'/1/24/7/', 3, 156, N'مینودشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (226, N'/1/25/1/', 3, 157, N'رشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (227, N'/1/25/2/', 3, 158, N'بندر انزلی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (228, N'/1/25/3/', 3, 159, N'لاهیجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (229, N'/1/25/4/', 3, 160, N'لنگرود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (230, N'/1/25/5/', 3, 161, N'رودسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (231, N'/1/25/6/', 3, 162, N'آستارا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (232, N'/1/25/7/', 3, 163, N'فومن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (233, N'/1/25/8/', 3, 164, N'صومعه‌سرا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (234, N'/1/26/1/', 3, 165, N'خرم‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (235, N'/1/26/2/', 3, 166, N'بروجرد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (236, N'/1/26/3/', 3, 167, N'دورود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (237, N'/1/26/4/', 3, 168, N'الیگودرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (238, N'/1/26/5/', 3, 169, N'کوهدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (239, N'/1/26/6/', 3, 170, N'ازنا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (240, N'/1/26/7/', 3, 171, N'نورآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (241, N'/1/27/1/', 3, 172, N'ساری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (242, N'/1/27/2/', 3, 173, N'بابل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (243, N'/1/27/3/', 3, 174, N'آمل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (244, N'/1/27/4/', 3, 175, N'قائم‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (245, N'/1/27/5/', 3, 176, N'بابلسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (246, N'/1/27/6/', 3, 177, N'نوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (247, N'/1/27/7/', 3, 178, N'چالوس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (248, N'/1/27/8/', 3, 179, N'تنکابن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (249, N'/1/27/9/', 3, 180, N'رامسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (250, N'/1/28/1/', 3, 181, N'اراک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (251, N'/1/28/2/', 3, 182, N'ساوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (252, N'/1/28/3/', 3, 183, N'خمین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (253, N'/1/28/4/', 3, 184, N'محلات', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (254, N'/1/28/5/', 3, 185, N'شازند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (255, N'/1/28/6/', 3, 186, N'دلیجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (256, N'/1/29/1/', 3, 187, N'بندرعباس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (257, N'/1/29/2/', 3, 188, N'میناب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (258, N'/1/29/3/', 3, 189, N'قشم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (259, N'/1/29/4/', 3, 190, N'بندر لنگه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (260, N'/1/29/5/', 3, 191, N'کیش', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (261, N'/1/29/6/', 3, 192, N'بستک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (262, N'/1/29/7/', 3, 193, N'جاسک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (263, N'/1/30/1/', 3, 194, N'همدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (264, N'/1/30/2/', 3, 195, N'ملایر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (265, N'/1/30/3/', 3, 196, N'نهاوند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (266, N'/1/30/4/', 3, 197, N'تویسرکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (267, N'/1/30/5/', 3, 198, N'اسدآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (268, N'/1/30/6/', 3, 199, N'کبودرآهنگ', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (269, N'/1/31/1/', 3, 200, N'یزد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (270, N'/1/31/2/', 3, 201, N'میبد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (271, N'/1/31/3/', 3, 202, N'اردکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (272, N'/1/31/4/', 3, 203, N'ابرکوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (273, N'/1/31/5/', 3, 204, N'مهریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (274, N'/1/31/6/', 3, 205, N'بافق', NULL, N'IR')
SET IDENTITY_INSERT [dbo].[Geo] OFF
GO
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (2, N'استان')
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (3, N'شهر')
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (1, N'کشور')
GO
SET IDENTITY_INSERT [dbo].[HiringResult] ON 

INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (1, N'پذیرفته')
INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (3, N'در انتظار')
INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (2, N'رد شده')
SET IDENTITY_INSERT [dbo].[HiringResult] OFF
GO
SET IDENTITY_INSERT [dbo].[InsuranceType] ON 

INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (2, N'بیمه سلامت')
INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (1, N'تامین اجتماعی')
INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (3, N'خدمات درمانی نیروهای مسلح')
SET IDENTITY_INSERT [dbo].[InsuranceType] OFF
GO
SET IDENTITY_INSERT [dbo].[InterestLevel] ON 

INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (3, N'زیاد')
INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (2, N'متوسط')
INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (1, N'کم')
SET IDENTITY_INSERT [dbo].[InterestLevel] OFF
GO
SET IDENTITY_INSERT [dbo].[Language] ON 

INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (7, N'آلمانی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (2, N'انگلیسی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (4, N'ترکی آذربایجانی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (3, N'عربی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (1, N'فارسی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (6, N'فرانسه')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (5, N'کردی')
SET IDENTITY_INSERT [dbo].[Language] OFF
GO
INSERT [dbo].[MaritalStatus] ([MaritalStatusId], [Title]) VALUES (2, N'متأهل')
INSERT [dbo].[MaritalStatus] ([MaritalStatusId], [Title]) VALUES (1, N'مجرد')
GO
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (2, N'پایان خدمت')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (3, N'در حال خدمت')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (4, N'مشمول')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (1, N'معاف')
GO
GO
INSERT [dbo].[PhoneStatus] ([PhoneStatusId], [Title]) VALUES (1, N'فعال')
INSERT [dbo].[PhoneStatus] ([PhoneStatusId], [Title]) VALUES (2, N'غیرفعال')
GO
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (1, N'همراه')
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (2, N'ثابت')
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (3, N'اداری')
GO
SET IDENTITY_INSERT [dbo].[RecordType] ON 

INSERT [dbo].[RecordType] ([RecordTypeId], [Title]) VALUES (2, N'برائت')
INSERT [dbo].[RecordType] ([RecordTypeId], [Title]) VALUES (1, N'محکومیت')
SET IDENTITY_INSERT [dbo].[RecordType] OFF
GO
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (1, N'اسلام')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (4, N'زرتشتی')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (2, N'مسیحیت')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (3, N'یهودیت')
GO
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (1, N'Admin')
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (2, N'HR')
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (3, N'Viewer')
GO
SET IDENTITY_INSERT [dbo].[SacrificeRelationship] ON 

INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (2, N'پدر')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (1, N'خود فرد')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (5, N'فرزند')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (3, N'مادر')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (4, N'همسر')
SET IDENTITY_INSERT [dbo].[SacrificeRelationship] OFF
GO
SET IDENTITY_INSERT [dbo].[SacrificeType] ON 

INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (2, N'آزاده')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (1, N'جانباز')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (4, N'رزمنده')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (3, N'شهید')
SET IDENTITY_INSERT [dbo].[SacrificeType] OFF
GO
SET IDENTITY_INSERT [dbo].[SectorType] ON 

INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (2, N'خصوصی')
INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (1, N'دولتی')
INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (3, N'عمومی غیردولتی')
SET IDENTITY_INSERT [dbo].[SectorType] OFF
GO
SET IDENTITY_INSERT [dbo].[SkillLevel] ON 

INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (3, N'پیشرفته')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (4, N'حرفه‌ای')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (2, N'متوسط')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (1, N'مقدماتی')
SET IDENTITY_INSERT [dbo].[SkillLevel] OFF
GO
SET IDENTITY_INSERT [dbo].[Software] ON 

INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (7, N'AutoCAD')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (9, N'Illustrator')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (14, N'MATLAB')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (5, N'Microsoft Access')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (2, N'Microsoft Excel')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (4, N'Microsoft Outlook')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (3, N'Microsoft PowerPoint')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (6, N'Microsoft Project')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (1, N'Microsoft Word')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (8, N'Photoshop')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (12, N'Power BI')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (13, N'SPSS')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (10, N'SQL Server')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (11, N'Visual Studio')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (17, N'راهکاران')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (15, N'سپیدار')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (16, N'هلو')
SET IDENTITY_INSERT [dbo].[Software] OFF
GO
SET IDENTITY_INSERT [dbo].[TransportType] ON 

INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (3, N'دریایی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (4, N'ریلی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (2, N'زمینی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (1, N'هوایی')
SET IDENTITY_INSERT [dbo].[TransportType] OFF
GO
SET IDENTITY_INSERT [dbo].[TravelReason] ON 

INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (3, N'تحصیلی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (4, N'درمانی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (5, N'زیارتی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (1, N'گردشگری')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (2, N'کاری')
SET IDENTITY_INSERT [dbo].[TravelReason] OFF
GO
GO
/* --- PART 1C: Indexes, Unique/Default/Foreign-Key/Check Constraints (verbatim from HR/DB/DbScript.sql) --- */
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_Ability_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Ability_Title] ON [dbo].[Ability]
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ReturnReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AbroadReason] ADD  CONSTRAINT [UQ_ReturnReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_AmountUnit_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AmountUnit] ADD  CONSTRAINT [UQ_AmountUnit_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_AppUser_Username]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [UQ_AppUser_Username] UNIQUE NONCLUSTERED 
(
	[Username] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Assessment_Code]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [UQ_Assessment_Code] UNIQUE NONCLUSTERED 
(
	[Code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
ALTER TABLE [dbo].[Assessment]  WITH CHECK ADD  CONSTRAINT [CK_Assessment_LevelComparisonBasis] CHECK  (([LevelComparisonBasis]=N'RoundedScore' OR [LevelComparisonBasis]=N'UnroundedScore'))
GO
ALTER TABLE [dbo].[Assessment] CHECK CONSTRAINT [CK_Assessment_LevelComparisonBasis]
GO
/****** Object:  Index [UQ_AssessmentAssignment_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AssessmentAssignment] ADD  CONSTRAINT [UQ_AssessmentAssignment_Employee] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[AssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_BankAccount_Bank_AccountNumber]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [UQ_BankAccount_Bank_AccountNumber] UNIQUE NONCLUSTERED 
(
	[AccountNumber] ASC,
	[BankId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_BankAccount_Sheba]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [UQ_BankAccount_Sheba] UNIQUE NONCLUSTERED 
(
	[Sheba] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_BankAccount_CardNumber]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_BankAccount_CardNumber] ON [dbo].[BankAccount]
(
	[CardNumber] ASC
)
WHERE ([CardNumber] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CenterType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CenterType] ADD  CONSTRAINT [UQ_CenterType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_Citizenship_Employee_Country]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Citizenship_Employee_Country] ON [dbo].[Citizenship]
(
	[EmployeeId] ASC,
	[CountryId] ASC
)
WHERE ([EmployeeId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_Citizenship_Related_Country]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Citizenship_Related_Country] ON [dbo].[Citizenship]
(
	[RelatedPersonId] ASC,
	[CountryId] ASC
)
WHERE ([RelatedPersonId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CitizenshipReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CitizenshipReason] ADD  CONSTRAINT [UQ_CitizenshipReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CooperationType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CooperationType] ADD  CONSTRAINT [UQ_CooperationType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Denomination_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Denomination] ADD  CONSTRAINT [UQ_Denomination_Title] UNIQUE NONCLUSTERED 
(
	[ReligionId] ASC,
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Denomination_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Denomination] ADD  CONSTRAINT [UQ_Denomination_Type] UNIQUE NONCLUSTERED 
(
	[DenominationId] ASC,
	[ReligionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Department_Title_Parent]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Department] ADD  CONSTRAINT [UQ_Department_Title_Parent] UNIQUE NONCLUSTERED 
(
	[Title] ASC,
	[ParentDepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_Document_Department]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Department] ON [dbo].[Document]
(
	[DepartmentId] ASC
)
WHERE ([DepartmentId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_Document_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Employee] ON [dbo].[Document]
(
	[EmployeeId] ASC
)
WHERE ([EmployeeId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [IX_Document_Sha256]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Sha256] ON [dbo].[Document]
(
	[Sha256] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_DocumentType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[DocumentType] ADD  CONSTRAINT [UQ_DocumentType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Employee_NationalCode]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UQ_Employee_NationalCode] ON [dbo].[Employee]
(
	[NationalCode] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeLanguage_Employee_Language]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeLanguage] ADD  CONSTRAINT [UQ_EmployeeLanguage_Employee_Language] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[LanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_EmployeeSelfAssessment_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_EmployeeSelfAssessment_Employee] ON [dbo].[EmployeeSelfAssessment]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeSoftware_Employee_Software]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSoftware] ADD  CONSTRAINT [UQ_EmployeeSoftware_Employee_Software] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[SoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeSupplement_EmployeeId]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [UQ_EmployeeSupplement_EmployeeId] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_EmployeeSupplement_PersonnelCode]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [UQ_EmployeeSupplement_PersonnelCode] UNIQUE NONCLUSTERED 
(
	[PersonnelCode] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_EmployeeSupplement_DepartmentId]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_EmployeeSupplement_DepartmentId] ON [dbo].[EmployeeSupplement]
(
	[DepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ExemptionReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionReason] ADD  CONSTRAINT [UQ_ExemptionReason_Title] UNIQUE NONCLUSTERED 
(
	[ExemptionTypeId] ASC,
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_ExemptionReason_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionReason] ADD  CONSTRAINT [UQ_ExemptionReason_Type] UNIQUE NONCLUSTERED 
(
	[ExemptionReasonId] ASC,
	[ExemptionTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ExemptionType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionType] ADD  CONSTRAINT [UQ_ExemptionType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_FileType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[FileType] ADD  CONSTRAINT [UQ_FileType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Gender_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Gender] ADD  CONSTRAINT [UQ_Gender_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Id_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Id_Type] UNIQUE NONCLUSTERED 
(
	[GeoId] ASC,
	[GeoTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Node]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Node] UNIQUE NONCLUSTERED 
(
	[Node] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Type_Source]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Type_Source] UNIQUE NONCLUSTERED 
(
	[GeoTypeId] ASC,
	[SourceId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_GeoType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[GeoType] ADD  CONSTRAINT [UQ_GeoType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_HiringResult_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[HiringResult] ADD  CONSTRAINT [UQ_HiringResult_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_InsuranceType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[InsuranceType] ADD  CONSTRAINT [UQ_InsuranceType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_InterestLevel_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_InterestLevel_Title] ON [dbo].[InterestLevel]
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_InterviewRecord_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_InterviewRecord_Employee] ON [dbo].[InterviewRecord]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Language_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Language] ADD  CONSTRAINT [UQ_Language_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_LeaveRecord_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_LeaveRecord_Employee] ON [dbo].[LeaveRecord]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_MaritalStatus_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[MaritalStatus] ADD  CONSTRAINT [UQ_MaritalStatus_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_MilitaryStatus_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[MilitaryStatus] ADD  CONSTRAINT [UQ_MilitaryStatus_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_RecordType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[RecordType] ADD  CONSTRAINT [UQ_RecordType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Religion_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Religion] ADD  CONSTRAINT [UQ_Religion_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Role_Name]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Role] ADD  CONSTRAINT [UQ_Role_Name] UNIQUE NONCLUSTERED 
(
	[Name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_SacrificeRecord]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeRecord] ADD  CONSTRAINT [UQ_SacrificeRecord] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[SacrificeRelationshipId] ASC,
	[SacrificeTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SacrificeRelationship_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeRelationship] ADD  CONSTRAINT [UQ_SacrificeRelationship_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SacrificeType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeType] ADD  CONSTRAINT [UQ_SacrificeType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SectorType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SectorType] ADD  CONSTRAINT [UQ_SectorType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_LanguageLevel_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SkillLevel] ADD  CONSTRAINT [UQ_LanguageLevel_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Software_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Software] ADD  CONSTRAINT [UQ_Software_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_TransportType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[TransportType] ADD  CONSTRAINT [UQ_TransportType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_TravelReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[TravelReason] ADD  CONSTRAINT [UQ_TravelReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
ALTER TABLE [dbo].[Address] ADD  CONSTRAINT [DF_Address_AddressId]  DEFAULT (newsequentialid()) FOR [AddressId]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_IsActive]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_Failed]  DEFAULT ((0)) FOR [FailedAttemptCount]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Normalize]  DEFAULT ((1)) FOR [NormalizeTo100]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Minutes]  DEFAULT ((0)) FOR [EstimatedMinutes]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Page]  DEFAULT ((2)) FOR [QuestionsPerPage]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Active]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[AssessmentAssignment] ADD  CONSTRAINT [DF_AssessmentAssignment_AssignedAt]  DEFAULT (sysutcdatetime()) FOR [AssignedAt]
GO
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [DF_BankAccount_BankAccountId]  DEFAULT (newsequentialid()) FOR [BankAccountId]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT ('2014-01-01 12:01:01') FOR [created_at]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Citizenship] ADD  CONSTRAINT [DF_Citizenship_CitizenshipId]  DEFAULT (newsequentialid()) FOR [CitizenshipId]
GO
ALTER TABLE [dbo].[countries] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[countries] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Department] ADD  CONSTRAINT [DF_Department_IsActive]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[DepartmentOffice] ADD  CONSTRAINT [DF_DepartmentOffice_Id]  DEFAULT (newsequentialid()) FOR [OfficeId]
GO
ALTER TABLE [dbo].[Document] ADD  CONSTRAINT [DF_Document_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[Document] ADD  CONSTRAINT [DF_Document_IsDeleted]  DEFAULT ((0)) FOR [IsDeleted]
GO
ALTER TABLE [dbo].[Education] ADD  CONSTRAINT [DF_Education_EducationId]  DEFAULT (newsequentialid()) FOR [EducationId]
GO
ALTER TABLE [dbo].[Employee] ADD  CONSTRAINT [DF_Employee_EmployeeId]  DEFAULT (newsequentialid()) FOR [EmployeeId]
GO
ALTER TABLE [dbo].[Employee] ADD  CONSTRAINT [DF_Employee_IsDeleted]  DEFAULT ((0)) FOR [IsDeleted]
GO
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [DF_EmployeeSupplement_EmployeeSupplementId]  DEFAULT (newsequentialid()) FOR [EmployeeSupplementId]
GO
ALTER TABLE [dbo].[ForeignRelative] ADD  CONSTRAINT [DF_ForeignRelative_ForeignRelativeId]  DEFAULT (newsequentialid()) FOR [ForeignRelativeId]
GO
ALTER TABLE [dbo].[ForeignTravel] ADD  CONSTRAINT [DF_ForeignTravel_ForeignTravelId]  DEFAULT (newsequentialid()) FOR [ForeignTravelId]
GO
ALTER TABLE [dbo].[HiringRecord] ADD  CONSTRAINT [DF_HiringRecord_HiringRecordId]  DEFAULT (newsequentialid()) FOR [HiringRecordId]
GO
ALTER TABLE [dbo].[LeaveRecord] ADD  CONSTRAINT [DF_LeaveRecord_IsCancelled]  DEFAULT ((0)) FOR [IsCancelled]
GO
ALTER TABLE [dbo].[LeaveRecord] ADD  CONSTRAINT [DF_LeaveRecord_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[OrganizationCooperation] ADD  CONSTRAINT [DF_OrganizationCooperation_OrganizationCooperationId]  DEFAULT (newsequentialid()) FOR [OrganizationCooperationId]
GO
ALTER TABLE [dbo].[OtherActivity] ADD  CONSTRAINT [DF_OtherActivity_OtherActivityId]  DEFAULT (newsequentialid()) FOR [OtherActivityId]
GO
ALTER TABLE [dbo].[PersonFile] ADD  CONSTRAINT [DF_PersonFile_PersonFileId]  DEFAULT (newsequentialid()) FOR [PersonFileId]
GO
ALTER TABLE [dbo].[regions] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[regions] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[RelatedPerson] ADD  CONSTRAINT [DF_RelatedPerson_RelatedPersonId]  DEFAULT (newsequentialid()) FOR [RelatedPersonId]
GO
ALTER TABLE [dbo].[RelatedPerson] ADD  CONSTRAINT [DF_RelatedPerson_PersonRole]  DEFAULT ((0)) FOR [PersonRole]
GO
ALTER TABLE [dbo].[SacrificeRecord] ADD  CONSTRAINT [DF_SacrificeRecord_SacrificeRecordId]  DEFAULT (newsequentialid()) FOR [SacrificeRecordId]
GO
ALTER TABLE [dbo].[states] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[states] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[subregions] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[subregions] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [FK_Address_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [FK_Address_Employee]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [FK_Address_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [FK_Address_RelatedPerson]
GO
ALTER TABLE [dbo].[AppUser]  WITH CHECK ADD  CONSTRAINT [FK_AppUser_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE SET NULL
GO
ALTER TABLE [dbo].[AppUser] CHECK CONSTRAINT [FK_AppUser_Employee]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Attempt] FOREIGN KEY([AttemptId])
REFERENCES [dbo].[AssessmentAttempt] ([AttemptId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Attempt]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Option] FOREIGN KEY([OptionId])
REFERENCES [dbo].[AssessmentOption] ([OptionId])
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Option]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Question] FOREIGN KEY([QuestionId])
REFERENCES [dbo].[AssessmentQuestion] ([QuestionId])
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Question]
GO
ALTER TABLE [dbo].[AssessmentAssignment]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAssignment_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAssignment] CHECK CONSTRAINT [FK_AssessmentAssignment_Assessment]
GO
ALTER TABLE [dbo].[AssessmentAssignment]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAssignment_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAssignment] CHECK CONSTRAINT [FK_AssessmentAssignment_Employee]
GO
ALTER TABLE [dbo].[AssessmentAttempt]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAttempt_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
GO
ALTER TABLE [dbo].[AssessmentAttempt] CHECK CONSTRAINT [FK_AssessmentAttempt_Assessment]
GO
ALTER TABLE [dbo].[AssessmentAttempt]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAttempt_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAttempt] CHECK CONSTRAINT [FK_AssessmentAttempt_Employee]
GO
ALTER TABLE [dbo].[AssessmentDimension]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentDimension_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentDimension] CHECK CONSTRAINT [FK_AssessmentDimension_Assessment]
GO
ALTER TABLE [dbo].[AssessmentLevel]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentLevel_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentLevel] CHECK CONSTRAINT [FK_AssessmentLevel_Assessment]
GO
ALTER TABLE [dbo].[AssessmentOption]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentOption_Question] FOREIGN KEY([QuestionId])
REFERENCES [dbo].[AssessmentQuestion] ([QuestionId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentOption] CHECK CONSTRAINT [FK_AssessmentOption_Question]
GO
ALTER TABLE [dbo].[AssessmentQuestion]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentQuestion_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentQuestion] CHECK CONSTRAINT [FK_AssessmentQuestion_Assessment]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_Employee]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_RecordType] FOREIGN KEY([RecordTypeId])
REFERENCES [dbo].[RecordType] ([RecordTypeId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_RecordType]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_RelatedPerson]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_AccountType] FOREIGN KEY([AccountTypeId])
REFERENCES [dbo].[AccountTypeBank] ([AccountTypeId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_AccountType]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_Bank] FOREIGN KEY([BankId])
REFERENCES [dbo].[Bank] ([BankId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_Bank]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_Employee]
GO
ALTER TABLE [dbo].[cities]  WITH CHECK ADD  CONSTRAINT [FK_cities_countries] FOREIGN KEY([country_id])
REFERENCES [dbo].[countries] ([id])
GO
ALTER TABLE [dbo].[cities] CHECK CONSTRAINT [FK_cities_countries]
GO
ALTER TABLE [dbo].[cities]  WITH CHECK ADD  CONSTRAINT [FK_cities_states] FOREIGN KEY([state_id])
REFERENCES [dbo].[states] ([id])
GO
ALTER TABLE [dbo].[cities] CHECK CONSTRAINT [FK_cities_states]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_CitizenshipReason] FOREIGN KEY([CitizenshipReasonId])
REFERENCES [dbo].[CitizenshipReason] ([CitizenshipReasonId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_CitizenshipReason]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_Employee]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_Geo] FOREIGN KEY([CountryId])
REFERENCES [dbo].[Geo] ([GeoId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_Geo]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_RelatedPerson]
GO
ALTER TABLE [dbo].[countries]  WITH CHECK ADD  CONSTRAINT [FK_countries_regions] FOREIGN KEY([region_id])
REFERENCES [dbo].[regions] ([id])
GO
ALTER TABLE [dbo].[countries] CHECK CONSTRAINT [FK_countries_regions]
GO
ALTER TABLE [dbo].[countries]  WITH CHECK ADD  CONSTRAINT [FK_countries_subregions] FOREIGN KEY([subregion_id])
REFERENCES [dbo].[subregions] ([id])
GO
ALTER TABLE [dbo].[countries] CHECK CONSTRAINT [FK_countries_subregions]
GO
ALTER TABLE [dbo].[Course]  WITH CHECK ADD  CONSTRAINT [FK_Course_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[Course] CHECK CONSTRAINT [FK_Course_CertificateFile]
GO
ALTER TABLE [dbo].[Course]  WITH CHECK ADD  CONSTRAINT [FK_Training_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Course] CHECK CONSTRAINT [FK_Training_Employee]
GO
ALTER TABLE [dbo].[Denomination]  WITH CHECK ADD  CONSTRAINT [FK_Denomination_Religion] FOREIGN KEY([ReligionId])
REFERENCES [dbo].[Religion] ([ReligionId])
GO
ALTER TABLE [dbo].[Denomination] CHECK CONSTRAINT [FK_Denomination_Religion]
GO
ALTER TABLE [dbo].[DepartmentOffice]  WITH CHECK ADD  CONSTRAINT [FK_DepartmentOffice_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[DepartmentOffice] CHECK CONSTRAINT [FK_DepartmentOffice_Department]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_Department]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_DocumentType] FOREIGN KEY([DocumentTypeId])
REFERENCES [dbo].[DocumentType] ([DocumentTypeId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_DocumentType]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_Employee]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_CertificateFile]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_EducationDegree] FOREIGN KEY([DegreeId])
REFERENCES [dbo].[EducationDegree] ([DegreeId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_EducationDegree]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_EducationStatus] FOREIGN KEY([StatusId])
REFERENCES [dbo].[EducationStatus] ([StatusId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_EducationStatus]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_Employee]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_Geo] FOREIGN KEY([EducationLocationNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_Geo]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Denomination] FOREIGN KEY([DenominationId], [ReligionId])
REFERENCES [dbo].[Denomination] ([DenominationId], [ReligionId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Denomination]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_ExemptionReason] FOREIGN KEY([ExemptionReasonId], [ExemptionTypeId])
REFERENCES [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_ExemptionReason]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Gender] FOREIGN KEY([GenderId])
REFERENCES [dbo].[Gender] ([GenderId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Gender]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo] FOREIGN KEY([IssueNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo1] FOREIGN KEY([BirthNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo1]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo2] FOREIGN KEY([ResidenceNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo2]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_MaritalStatus] FOREIGN KEY([MaritalStatusId])
REFERENCES [dbo].[MaritalStatus] ([MaritalStatusId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_MaritalStatus]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_MilitaryStatus] FOREIGN KEY([MilitaryStatusId])
REFERENCES [dbo].[MilitaryStatus] ([MilitaryStatusId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_MilitaryStatus]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Religion] FOREIGN KEY([ReligionId])
REFERENCES [dbo].[Religion] ([ReligionId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Religion]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_Ability] FOREIGN KEY([AbilityId])
REFERENCES [dbo].[Ability] ([AbilityId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_Ability]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_Employee]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_SkillLevel] FOREIGN KEY([SkillLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_SkillLevel]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_CertificateFile]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_Employee]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_EmployeeLanguage1] FOREIGN KEY([LanguageId])
REFERENCES [dbo].[Language] ([LanguageId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_EmployeeLanguage1]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel] FOREIGN KEY([ReadingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel1] FOREIGN KEY([WritingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel1]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel2] FOREIGN KEY([ComprehensionLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel2]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel3] FOREIGN KEY([SpeakingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel3]
GO
ALTER TABLE [dbo].[EmployeeSelfAssessment]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSelfAssessment_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSelfAssessment] CHECK CONSTRAINT [FK_EmployeeSelfAssessment_Employee]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_CertificateFile]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_Employee]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_SkillLevel] FOREIGN KEY([SkillLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_SkillLevel]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_Software] FOREIGN KEY([SoftwareId])
REFERENCES [dbo].[Software] ([SoftwareId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_Software]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_BankAccount] FOREIGN KEY([BankAccountId])
REFERENCES [dbo].[BankAccount] ([BankAccountId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_BankAccount]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_CooperationType] FOREIGN KEY([CooperationTypeId])
REFERENCES [dbo].[CooperationType] ([CooperationTypeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_CooperationType]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_Department]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_DirectManager] FOREIGN KEY([DirectManagerEmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_DirectManager]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_Employee]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_InsuranceType] FOREIGN KEY([InsuranceTypeId])
REFERENCES [dbo].[InsuranceType] ([InsuranceTypeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_InsuranceType]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_ResumeFile] FOREIGN KEY([ResumeFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_ResumeFile]
GO
ALTER TABLE [dbo].[EmployeeWorkInterest]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeWorkInterest_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeWorkInterest] CHECK CONSTRAINT [FK_EmployeeWorkInterest_Employee]
GO
ALTER TABLE [dbo].[EmployeeWorkInterest]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeWorkInterest_InterestLevel] FOREIGN KEY([InterestLevelId])
REFERENCES [dbo].[InterestLevel] ([InterestLevelId])
GO
ALTER TABLE [dbo].[EmployeeWorkInterest] CHECK CONSTRAINT [FK_EmployeeWorkInterest_InterestLevel]
GO
ALTER TABLE [dbo].[EmploymentHistory]  WITH CHECK ADD  CONSTRAINT [FK_EmploymentHistory_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmploymentHistory] CHECK CONSTRAINT [FK_EmploymentHistory_Employee]
GO
ALTER TABLE [dbo].[EmploymentHistory]  WITH CHECK ADD  CONSTRAINT [FK_EmploymentHistory_EmploymentEndReason] FOREIGN KEY([EndReasonId])
REFERENCES [dbo].[EmploymentEndReason] ([EndReasonId])
GO
ALTER TABLE [dbo].[EmploymentHistory] CHECK CONSTRAINT [FK_EmploymentHistory_EmploymentEndReason]
GO
ALTER TABLE [dbo].[ExemptionReason]  WITH CHECK ADD  CONSTRAINT [FK_ExemptionReason_ExemptionType] FOREIGN KEY([ExemptionTypeId])
REFERENCES [dbo].[ExemptionType] ([ExemptionTypeId])
GO
ALTER TABLE [dbo].[ExemptionReason] CHECK CONSTRAINT [FK_ExemptionReason_ExemptionType]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_CenterType] FOREIGN KEY([CenterTypeId])
REFERENCES [dbo].[CenterType] ([CenterTypeId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_CenterType]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_Employee]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_RelatedPerson]
GO
ALTER TABLE [dbo].[ForeignRelative]  WITH CHECK ADD  CONSTRAINT [FK_ForeignRelative_AbroadReason] FOREIGN KEY([AbroadReasonId])
REFERENCES [dbo].[AbroadReason] ([AbroadReasonId])
GO
ALTER TABLE [dbo].[ForeignRelative] CHECK CONSTRAINT [FK_ForeignRelative_AbroadReason]
GO
ALTER TABLE [dbo].[ForeignRelative]  WITH CHECK ADD  CONSTRAINT [FK_ForeignRelative_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[ForeignRelative] CHECK CONSTRAINT [FK_ForeignRelative_Employee]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [FK_ForeignTravel_TransportType] FOREIGN KEY([TransportTypeId])
REFERENCES [dbo].[TransportType] ([TransportTypeId])
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [FK_ForeignTravel_TransportType]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [FK_ForeignTravel_TravelReason] FOREIGN KEY([TravelReasonId])
REFERENCES [dbo].[TravelReason] ([TravelReasonId])
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [FK_ForeignTravel_TravelReason]
GO
ALTER TABLE [dbo].[Geo]  WITH CHECK ADD  CONSTRAINT [FK_Geo_GeoType] FOREIGN KEY([GeoTypeId])
REFERENCES [dbo].[GeoType] ([GeoTypeId])
GO
ALTER TABLE [dbo].[Geo] CHECK CONSTRAINT [FK_Geo_GeoType]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_Employee]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_HiringResult] FOREIGN KEY([HiringResultId])
REFERENCES [dbo].[HiringResult] ([HiringResultId])
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_HiringResult]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_SectorType] FOREIGN KEY([SectorTypeId])
REFERENCES [dbo].[SectorType] ([SectorTypeId])
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_SectorType]
GO
ALTER TABLE [dbo].[InterviewRecord]  WITH CHECK ADD  CONSTRAINT [FK_InterviewRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[InterviewRecord] CHECK CONSTRAINT [FK_InterviewRecord_Employee]
GO
ALTER TABLE [dbo].[LeaveRecord]  WITH CHECK ADD  CONSTRAINT [FK_LeaveRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[LeaveRecord] CHECK CONSTRAINT [FK_LeaveRecord_Employee]
GO
ALTER TABLE [dbo].[OrganizationCooperation]  WITH CHECK ADD  CONSTRAINT [FK_OrganizationCooperation_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[OrganizationCooperation] CHECK CONSTRAINT [FK_OrganizationCooperation_Employee]
GO
ALTER TABLE [dbo].[OrganizationCooperation]  WITH CHECK ADD  CONSTRAINT [FK_OrganizationCooperation_SectorType] FOREIGN KEY([SectorTypeId])
REFERENCES [dbo].[SectorType] ([SectorTypeId])
GO
ALTER TABLE [dbo].[OrganizationCooperation] CHECK CONSTRAINT [FK_OrganizationCooperation_SectorType]
GO
ALTER TABLE [dbo].[OtherActivity]  WITH CHECK ADD  CONSTRAINT [FK_OtherActivity_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[OtherActivity] CHECK CONSTRAINT [FK_OtherActivity_Employee]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_Employee]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_FileType] FOREIGN KEY([FileTypeId])
REFERENCES [dbo].[FileType] ([FileTypeId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_FileType]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_RelatedPerson]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_Employee]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_PhoneStatus] FOREIGN KEY([PhoneNumberStatus])
REFERENCES [dbo].[PhoneStatus] ([PhoneStatusId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_PhoneStatus]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_PhoneType] FOREIGN KEY([PhoneNumberType])
REFERENCES [dbo].[PhoneType] ([PhoneTypeId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_PhoneType]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_RelatedPerson]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Employee]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Geo] FOREIGN KEY([BirthCity])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Geo]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Geo1] FOREIGN KEY([IssueCity])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Geo1]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_AmountUnit] FOREIGN KEY([AmountUnitId])
REFERENCES [dbo].[AmountUnit] ([AmountUnitId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_AmountUnit]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_Employee]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_SacrificeRelationship] FOREIGN KEY([SacrificeRelationshipId])
REFERENCES [dbo].[SacrificeRelationship] ([SacrificeRelationshipId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_SacrificeRelationship]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_SacrificeType] FOREIGN KEY([SacrificeTypeId])
REFERENCES [dbo].[SacrificeType] ([SacrificeTypeId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_SacrificeType]
GO
ALTER TABLE [dbo].[states]  WITH CHECK ADD  CONSTRAINT [FK_states_countries] FOREIGN KEY([country_id])
REFERENCES [dbo].[countries] ([id])
GO
ALTER TABLE [dbo].[states] CHECK CONSTRAINT [FK_states_countries]
GO
ALTER TABLE [dbo].[subregions]  WITH CHECK ADD  CONSTRAINT [FK_subregions_regions] FOREIGN KEY([region_id])
REFERENCES [dbo].[regions] ([id])
GO
ALTER TABLE [dbo].[subregions] CHECK CONSTRAINT [FK_subregions_regions]
GO
ALTER TABLE [dbo].[UserRole]  WITH CHECK ADD  CONSTRAINT [FK_UserRole_Role] FOREIGN KEY([RoleId])
REFERENCES [dbo].[Role] ([RoleId])
GO
ALTER TABLE [dbo].[UserRole] CHECK CONSTRAINT [FK_UserRole_Role]
GO
ALTER TABLE [dbo].[UserRole]  WITH CHECK ADD  CONSTRAINT [FK_UserRole_User] FOREIGN KEY([AppUserId])
REFERENCES [dbo].[AppUser] ([AppUserId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[UserRole] CHECK CONSTRAINT [FK_UserRole_User]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [CK_Address_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [CK_Address_Person]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [CK_BackgroundRecord] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [CK_BackgroundRecord]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [CK_Citizenship_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [CK_Citizenship_Person]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [CK_Document_OneOwner] CHECK  (([EmployeeId] IS NOT NULL AND [DepartmentId] IS NULL OR [EmployeeId] IS NULL AND [DepartmentId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [CK_Document_OneOwner]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [CK_Employee_Military] CHECK  (([GenderId]=(2) AND [MilitaryStatusId] IS NULL AND [ExemptionTypeId] IS NULL AND [ExemptionReasonId] IS NULL OR [GenderId]=(1) AND [MilitaryStatusId] IS NOT NULL AND ([MilitaryStatusId]=(1) AND [ExemptionTypeId] IS NOT NULL AND [ExemptionReasonId] IS NOT NULL OR [MilitaryStatusId]<>(1) AND [ExemptionTypeId] IS NULL AND [ExemptionReasonId] IS NULL)))
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [CK_Employee_Military]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [CK_EmployeeSupplement_Date] CHECK  (([EndDate] IS NULL OR [EndDate]>=[StartDate]))
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [CK_EmployeeSupplement_Date]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [CK_ForeignCooperation] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [CK_ForeignCooperation]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [CK_ForeignCooperation_1] CHECK  (([EndDate] IS NULL OR [EndDate]>=[StartDate]))
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [CK_ForeignCooperation_1]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [CK_ForeignTravel] CHECK  (([ReturnDate] IS NULL OR [ReturnDate]>=[DepartureDate]))
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [CK_ForeignTravel]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [CK_PersonFile_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [CK_PersonFile_Person]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [CK_PhoneNumber] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [CK_PhoneNumber]
GO

/* ============================================================================
   PART 1D: DETERMINISTIC SMOKE SEED DATA FOR [HR_SMOKE_$(SMOKE_DATE)]
   - Users: smoke_admin (Admin), smoke_viewer (Viewer)
   - Departments: ستاد مرکزی (root), SMOKE-A (5), SMOKE-DELETE (2),
                  SMOKE-EMPTY (0), SMOKE-PAGING (60)
   - Total active employees: 67, deleted: 0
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

IF DB_NAME() <> N'HR_SMOKE_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Active database identity check failed before smoke seed.', 16, 1);
    SET NOEXEC ON;
END
GO

/* --- Test-Only Users (PBKDF2-HMAC-SHA256, 16-byte salt, 32-byte hash, 100,000 iterations) --- */
INSERT INTO [dbo].[AppUser]
    ([AppUserId], [Username], [DisplayName], [PasswordHash], [PasswordSalt], [Iterations],
     [EmployeeId], [IsActive], [FailedAttemptCount], [LockoutEndUtc], [LastLoginAt], [CreatedAt])
VALUES
    (N'11111111-1111-4111-8111-000000000001', N'smoke_admin',  N'مدیر آزمایشی Smoke',   0x6C54441FE36D455CEDB8DB7C8F611A3BD22321C7921A4283592F37A5CC375734,  0x534D4F4B4541444D494E53414C543031,  100000, NULL, 1, 0, NULL, NULL, CAST(N'2026-12-18T00:00:00.0000000' AS datetime2)),
    (N'11111111-1111-4111-8111-000000000002', N'smoke_viewer', N'بیننده آزمایشی Smoke', 0xB1A719D115F7F2FCCF7A93B4BE09E47B5D3132E21A14792A4C39A39CEFC94C47, 0x534D4F4B4556494557455253414C5432, 100000, NULL, 1, 0, NULL, NULL, CAST(N'2026-12-18T00:00:00.0000000' AS datetime2));
GO

INSERT INTO [dbo].[UserRole] ([AppUserId], [RoleId])
VALUES
    (N'11111111-1111-4111-8111-000000000001', 1), -- Admin
    (N'11111111-1111-4111-8111-000000000002', 3); -- Viewer
GO

/* --- Deterministic Smoke Departments (including Org Chart root ستاد مرکزی) --- */
SET IDENTITY_INSERT [dbo].[Department] ON;
INSERT INTO [dbo].[Department]
    ([DepartmentId], [Title], [ParentDepartmentId], [IsActive], [SecurityLevel], [EstablishedDate],
     [ApprovedCapacity], [LogoPath], [ManagerEmployeeId], [DeputyEmployeeId], [CashCustodianEmployeeId],
     [CostCenterCode], [AnnualBudget], [PettyCashLimit], [Description])
VALUES
    (1, N'ستاد مرکزی',   NULL, 1, NULL, CAST(N'2020-01-01' AS date),  0, NULL, NULL, NULL, NULL, N'SMK-HQ',   NULL, NULL, N'Org chart root for smoke validation'),
    (2, N'SMOKE-A',      1,    1, NULL, CAST(N'2020-01-01' AS date), 10, NULL, NULL, NULL, NULL, N'SMK-A',    NULL, NULL, N'Smoke group A: exactly 5 active employees (A1..A5)'),
    (3, N'SMOKE-DELETE', 1,    1, NULL, CAST(N'2020-01-01' AS date),  5, NULL, NULL, NULL, NULL, N'SMK-DEL',  NULL, NULL, N'Smoke permanent-delete group: exactly 2 active employees (D1, D2)'),
    (4, N'SMOKE-EMPTY',  1,    1, NULL, CAST(N'2020-01-01' AS date),  5, NULL, NULL, NULL, NULL, N'SMK-EMP',  NULL, NULL, N'Smoke empty-state group: 0 employees'),
    (5, N'SMOKE-PAGING', 1,    1, NULL, CAST(N'2020-01-01' AS date), 70, NULL, NULL, NULL, NULL, N'SMK-PAGE', NULL, NULL, N'Smoke paging group: 60 active employees (P01..P60)');
SET IDENTITY_INSERT [dbo].[Department] OFF;
GO

/* --- Deterministic Smoke Employees (67 active, 0 deleted) --- */
-- Department: SMOKE-A (DepartmentId = 2, 5 active employees)
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000200000001', N'کارمند', N'A1', N'آزمایشی', N'0099000016', N'100001', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.a1@example.test', 0, N'90000001', N'Smoke test seed (SMOKE-A)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000200000002', N'کارمند', N'A2', N'آزمایشی', N'0099000024', N'100002', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.a2@example.test', 0, N'90000002', N'Smoke test seed (SMOKE-A)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000200000003', N'کارمند', N'A3', N'آزمایشی', N'0099000032', N'100003', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.a3@example.test', 0, N'90000003', N'Smoke test seed (SMOKE-A)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000200000004', N'کارمند', N'A4', N'آزمایشی', N'0099000040', N'100004', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.a4@example.test', 0, N'90000004', N'Smoke test seed (SMOKE-A)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000200000005', N'کارمند', N'A5', N'آزمایشی', N'0099000059', N'100005', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.a5@example.test', 0, N'90000005', N'Smoke test seed (SMOKE-A)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
-- Department: SMOKE-DELETE (DepartmentId = 3, 2 active employees)
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000300000001', N'کارمند', N'D1', N'آزمایشی', N'0099001012', N'100006', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.d1@example.test', 0, N'90000006', N'Smoke test seed (SMOKE-DELETE)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000300000002', N'کارمند', N'D2', N'آزمایشی', N'0099001020', N'100007', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.d2@example.test', 0, N'90000007', N'Smoke test seed (SMOKE-DELETE)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
-- Department: SMOKE-PAGING (DepartmentId = 5, 60 active employees)
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000001', N'کارمند', N'P01', N'آزمایشی', N'0099002019', N'100008', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p01@example.test', 0, N'90000008', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000002', N'کارمند', N'P02', N'آزمایشی', N'0099002027', N'100009', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p02@example.test', 0, N'90000009', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000003', N'کارمند', N'P03', N'آزمایشی', N'0099002035', N'100010', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p03@example.test', 0, N'90000010', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000004', N'کارمند', N'P04', N'آزمایشی', N'0099002043', N'100011', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p04@example.test', 0, N'90000011', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000005', N'کارمند', N'P05', N'آزمایشی', N'0099002051', N'100012', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p05@example.test', 0, N'90000012', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000006', N'کارمند', N'P06', N'آزمایشی', N'0099002061', N'100013', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p06@example.test', 0, N'90000013', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000007', N'کارمند', N'P07', N'آزمایشی', N'0099002078', N'100014', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p07@example.test', 0, N'90000014', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000008', N'کارمند', N'P08', N'آزمایشی', N'0099002086', N'100015', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p08@example.test', 0, N'90000015', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000009', N'کارمند', N'P09', N'آزمایشی', N'0099002094', N'100016', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p09@example.test', 0, N'90000016', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000010', N'کارمند', N'P10', N'آزمایشی', N'0099002108', N'100017', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p10@example.test', 0, N'90000017', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000011', N'کارمند', N'P11', N'آزمایشی', N'0099002116', N'100018', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p11@example.test', 0, N'90000018', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000012', N'کارمند', N'P12', N'آزمایشی', N'0099002124', N'100019', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p12@example.test', 0, N'90000019', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000013', N'کارمند', N'P13', N'آزمایشی', N'0099002132', N'100020', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p13@example.test', 0, N'90000020', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000014', N'کارمند', N'P14', N'آزمایشی', N'0099002140', N'100021', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p14@example.test', 0, N'90000021', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000015', N'کارمند', N'P15', N'آزمایشی', N'0099002159', N'100022', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p15@example.test', 0, N'90000022', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000016', N'کارمند', N'P16', N'آزمایشی', N'0099002167', N'100023', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p16@example.test', 0, N'90000023', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000017', N'کارمند', N'P17', N'آزمایشی', N'0099002175', N'100024', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p17@example.test', 0, N'90000024', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000018', N'کارمند', N'P18', N'آزمایشی', N'0099002183', N'100025', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p18@example.test', 0, N'90000025', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000019', N'کارمند', N'P19', N'آزمایشی', N'0099002191', N'100026', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p19@example.test', 0, N'90000026', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000020', N'کارمند', N'P20', N'آزمایشی', N'0099002205', N'100027', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p20@example.test', 0, N'90000027', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000021', N'کارمند', N'P21', N'آزمایشی', N'0099002213', N'100028', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p21@example.test', 0, N'90000028', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000022', N'کارمند', N'P22', N'آزمایشی', N'0099002221', N'100029', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p22@example.test', 0, N'90000029', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000023', N'کارمند', N'P23', N'آزمایشی', N'0099002231', N'100030', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p23@example.test', 0, N'90000030', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000024', N'کارمند', N'P24', N'آزمایشی', N'0099002248', N'100031', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p24@example.test', 0, N'90000031', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000025', N'کارمند', N'P25', N'آزمایشی', N'0099002256', N'100032', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p25@example.test', 0, N'90000032', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000026', N'کارمند', N'P26', N'آزمایشی', N'0099002264', N'100033', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p26@example.test', 0, N'90000033', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000027', N'کارمند', N'P27', N'آزمایشی', N'0099002272', N'100034', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p27@example.test', 0, N'90000034', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000028', N'کارمند', N'P28', N'آزمایشی', N'0099002280', N'100035', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p28@example.test', 0, N'90000035', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000029', N'کارمند', N'P29', N'آزمایشی', N'0099002299', N'100036', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p29@example.test', 0, N'90000036', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000030', N'کارمند', N'P30', N'آزمایشی', N'0099002302', N'100037', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p30@example.test', 0, N'90000037', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000031', N'کارمند', N'P31', N'آزمایشی', N'0099002310', N'100038', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p31@example.test', 0, N'90000038', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000032', N'کارمند', N'P32', N'آزمایشی', N'0099002329', N'100039', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p32@example.test', 0, N'90000039', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000033', N'کارمند', N'P33', N'آزمایشی', N'0099002337', N'100040', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p33@example.test', 0, N'90000040', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000034', N'کارمند', N'P34', N'آزمایشی', N'0099002345', N'100041', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p34@example.test', 0, N'90000041', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000035', N'کارمند', N'P35', N'آزمایشی', N'0099002353', N'100042', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p35@example.test', 0, N'90000042', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000036', N'کارمند', N'P36', N'آزمایشی', N'0099002361', N'100043', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p36@example.test', 0, N'90000043', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000037', N'کارمند', N'P37', N'آزمایشی', N'0099002371', N'100044', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p37@example.test', 0, N'90000044', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000038', N'کارمند', N'P38', N'آزمایشی', N'0099002388', N'100045', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p38@example.test', 0, N'90000045', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000039', N'کارمند', N'P39', N'آزمایشی', N'0099002396', N'100046', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p39@example.test', 0, N'90000046', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000040', N'کارمند', N'P40', N'آزمایشی', N'0099002401', N'100047', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p40@example.test', 0, N'90000047', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000041', N'کارمند', N'P41', N'آزمایشی', N'0099002418', N'100048', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p41@example.test', 0, N'90000048', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000042', N'کارمند', N'P42', N'آزمایشی', N'0099002426', N'100049', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p42@example.test', 0, N'90000049', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000043', N'کارمند', N'P43', N'آزمایشی', N'0099002434', N'100050', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p43@example.test', 0, N'90000050', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000044', N'کارمند', N'P44', N'آزمایشی', N'0099002442', N'100051', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p44@example.test', 0, N'90000051', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000045', N'کارمند', N'P45', N'آزمایشی', N'0099002450', N'100052', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p45@example.test', 0, N'90000052', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000046', N'کارمند', N'P46', N'آزمایشی', N'0099002469', N'100053', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p46@example.test', 0, N'90000053', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000047', N'کارمند', N'P47', N'آزمایشی', N'0099002477', N'100054', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p47@example.test', 0, N'90000054', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000048', N'کارمند', N'P48', N'آزمایشی', N'0099002485', N'100055', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p48@example.test', 0, N'90000055', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000049', N'کارمند', N'P49', N'آزمایشی', N'0099002493', N'100056', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p49@example.test', 0, N'90000056', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000050', N'کارمند', N'P50', N'آزمایشی', N'0099002507', N'100057', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p50@example.test', 0, N'90000057', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000051', N'کارمند', N'P51', N'آزمایشی', N'0099002515', N'100058', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p51@example.test', 0, N'90000058', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000052', N'کارمند', N'P52', N'آزمایشی', N'0099002523', N'100059', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p52@example.test', 0, N'90000059', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000053', N'کارمند', N'P53', N'آزمایشی', N'0099002531', N'100060', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p53@example.test', 0, N'90000060', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000054', N'کارمند', N'P54', N'آزمایشی', N'0099002541', N'100061', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p54@example.test', 0, N'90000061', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000055', N'کارمند', N'P55', N'آزمایشی', N'0099002558', N'100062', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p55@example.test', 0, N'90000062', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000056', N'کارمند', N'P56', N'آزمایشی', N'0099002566', N'100063', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p56@example.test', 0, N'90000063', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000057', N'کارمند', N'P57', N'آزمایشی', N'0099002574', N'100064', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p57@example.test', 0, N'90000064', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000058', N'کارمند', N'P58', N'آزمایشی', N'0099002582', N'100065', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p58@example.test', 0, N'90000065', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000059', N'کارمند', N'P59', N'آزمایشی', N'0099002590', N'100066', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p59@example.test', 0, N'90000066', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
INSERT INTO [dbo].[Employee] ([EmployeeId], [FirstName], [LastName], [FatherName], [NationalCode], [BirthCertificateNumber], [BirthDate], [IssueDate], [Email], [ChildrenCount], [InsuranceNumber], [Description], [IsDeleted], [GenderId], [MaritalStatusId], [MilitaryStatusId], [ExemptionTypeId], [ExemptionReasonId], [IssueNode], [BirthNode], [ResidenceNode], [ReligionId], [DenominationId]) VALUES (N'22222222-2222-4222-8222-000500000060', N'کارمند', N'P60', N'آزمایشی', N'0099002604', N'100067', CAST(N'1990-01-01' AS date), CAST(N'1990-01-15' AS date), N'smoke.p60@example.test', 0, N'90000067', N'Smoke test seed (SMOKE-PAGING)', 0, 1, 1, 2, NULL, NULL, NULL, NULL, NULL, 1, 1);
GO

/* --- Deterministic Smoke EmployeeSupplements (67 rows) --- */
-- Department: SMOKE-A (DepartmentId = 2, 5 supplements)
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000200000001', N'22222222-2222-4222-8222-000200000001', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-A-01', 2, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000200000002', N'22222222-2222-4222-8222-000200000002', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-A-02', 2, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000200000003', N'22222222-2222-4222-8222-000200000003', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-A-03', 2, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000200000004', N'22222222-2222-4222-8222-000200000004', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-A-04', 2, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000200000005', N'22222222-2222-4222-8222-000200000005', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-A-05', 2, NULL);
-- Department: SMOKE-DELETE (DepartmentId = 3, 2 supplements)
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000300000001', N'22222222-2222-4222-8222-000300000001', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-D-01', 3, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000300000002', N'22222222-2222-4222-8222-000300000002', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-D-02', 3, NULL);
-- Department: SMOKE-PAGING (DepartmentId = 5, 60 supplements)
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000001', N'22222222-2222-4222-8222-000500000001', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-01', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000002', N'22222222-2222-4222-8222-000500000002', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-02', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000003', N'22222222-2222-4222-8222-000500000003', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-03', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000004', N'22222222-2222-4222-8222-000500000004', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-04', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000005', N'22222222-2222-4222-8222-000500000005', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-05', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000006', N'22222222-2222-4222-8222-000500000006', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-06', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000007', N'22222222-2222-4222-8222-000500000007', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-07', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000008', N'22222222-2222-4222-8222-000500000008', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-08', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000009', N'22222222-2222-4222-8222-000500000009', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-09', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000010', N'22222222-2222-4222-8222-000500000010', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-10', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000011', N'22222222-2222-4222-8222-000500000011', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-11', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000012', N'22222222-2222-4222-8222-000500000012', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-12', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000013', N'22222222-2222-4222-8222-000500000013', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-13', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000014', N'22222222-2222-4222-8222-000500000014', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-14', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000015', N'22222222-2222-4222-8222-000500000015', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-15', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000016', N'22222222-2222-4222-8222-000500000016', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-16', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000017', N'22222222-2222-4222-8222-000500000017', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-17', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000018', N'22222222-2222-4222-8222-000500000018', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-18', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000019', N'22222222-2222-4222-8222-000500000019', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-19', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000020', N'22222222-2222-4222-8222-000500000020', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-20', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000021', N'22222222-2222-4222-8222-000500000021', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-21', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000022', N'22222222-2222-4222-8222-000500000022', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-22', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000023', N'22222222-2222-4222-8222-000500000023', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-23', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000024', N'22222222-2222-4222-8222-000500000024', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-24', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000025', N'22222222-2222-4222-8222-000500000025', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-25', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000026', N'22222222-2222-4222-8222-000500000026', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-26', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000027', N'22222222-2222-4222-8222-000500000027', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-27', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000028', N'22222222-2222-4222-8222-000500000028', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-28', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000029', N'22222222-2222-4222-8222-000500000029', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-29', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000030', N'22222222-2222-4222-8222-000500000030', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-30', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000031', N'22222222-2222-4222-8222-000500000031', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-31', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000032', N'22222222-2222-4222-8222-000500000032', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-32', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000033', N'22222222-2222-4222-8222-000500000033', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-33', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000034', N'22222222-2222-4222-8222-000500000034', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-34', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000035', N'22222222-2222-4222-8222-000500000035', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-35', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000036', N'22222222-2222-4222-8222-000500000036', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-36', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000037', N'22222222-2222-4222-8222-000500000037', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-37', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000038', N'22222222-2222-4222-8222-000500000038', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-38', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000039', N'22222222-2222-4222-8222-000500000039', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-39', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000040', N'22222222-2222-4222-8222-000500000040', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-40', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000041', N'22222222-2222-4222-8222-000500000041', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-41', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000042', N'22222222-2222-4222-8222-000500000042', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-42', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000043', N'22222222-2222-4222-8222-000500000043', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-43', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000044', N'22222222-2222-4222-8222-000500000044', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-44', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000045', N'22222222-2222-4222-8222-000500000045', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-45', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000046', N'22222222-2222-4222-8222-000500000046', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-46', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000047', N'22222222-2222-4222-8222-000500000047', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-47', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000048', N'22222222-2222-4222-8222-000500000048', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-48', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000049', N'22222222-2222-4222-8222-000500000049', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-49', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000050', N'22222222-2222-4222-8222-000500000050', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-50', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000051', N'22222222-2222-4222-8222-000500000051', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-51', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000052', N'22222222-2222-4222-8222-000500000052', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-52', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000053', N'22222222-2222-4222-8222-000500000053', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-53', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000054', N'22222222-2222-4222-8222-000500000054', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-54', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000055', N'22222222-2222-4222-8222-000500000055', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-55', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000056', N'22222222-2222-4222-8222-000500000056', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-56', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000057', N'22222222-2222-4222-8222-000500000057', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-57', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000058', N'22222222-2222-4222-8222-000500000058', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-58', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000059', N'22222222-2222-4222-8222-000500000059', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-59', 5, NULL);
INSERT INTO [dbo].[EmployeeSupplement] ([EmployeeSupplementId], [EmployeeId], [PositionTitle], [InsuranceTypeId], [CooperationTypeId], [StartDate], [EndDate], [Salary], [BankAccountId], [ResumeFileId], [PersonnelCode], [DepartmentId], [DirectManagerEmployeeId]) VALUES (N'33333333-3333-4333-8333-000500000060', N'22222222-2222-4222-8222-000500000060', N'کارشناس آزمایشی', 1, 1, CAST(N'2024-01-01' AS date), NULL, CAST(150000000 AS decimal(18, 0)), NULL, NULL, N'SMK-P-60', 5, NULL);
GO


/* ============================================================================
   PART 2: CREATE & INITIALIZE EMPTY-USER SMOKE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)]
   (For Checklist G0.5 / E5: full schema + closed lookups + Role catalog,
    strictly 0 AppUser, 0 UserRole, 0 Department, 0 Employee rows)
   ============================================================================ */
USE [master];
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

CREATE DATABASE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];
GO

USE [HR_SMOKE_EMPTY_$(SMOKE_DATE)];
GO

IF DB_NAME() <> N'HR_SMOKE_EMPTY_$(SMOKE_DATE)' OR DB_NAME() = N'Personnel'
BEGIN
    RAISERROR(N'ABORTED: Active database identity check failed for [HR_SMOKE_EMPTY_$(SMOKE_DATE)].', 16, 1);
    SET NOEXEC ON;
END
GO

/* --- PART 2A: Schema & Tables (verbatim from HR/DB/DbScript.sql) --- */
/****** Object:  Schema [world]    Script Date: 11/19/2026 12:00:40 AM ******/
CREATE SCHEMA [world]
GO
/****** Object:  Table [dbo].[Ability]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Ability](
	[AbilityId] [int] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
 CONSTRAINT [PK_Ability] PRIMARY KEY CLUSTERED 
(
	[AbilityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AbroadReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AbroadReason](
	[AbroadReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AbroadReason] PRIMARY KEY CLUSTERED 
(
	[AbroadReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AccountTypeBank]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AccountTypeBank](
	[AccountTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AccountType] PRIMARY KEY CLUSTERED 
(
	[AccountTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Address]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Address](
	[AddressId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[PostalCode] [nvarchar](10) NULL,
	[Title] [nvarchar](50) NOT NULL,
	[Address] [nvarchar](500) NOT NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Address] PRIMARY KEY CLUSTERED 
(
	[AddressId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AmountUnit]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AmountUnit](
	[AmountUnitId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_AmountUnit] PRIMARY KEY CLUSTERED 
(
	[AmountUnitId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AppUser]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AppUser](
	[AppUserId] [uniqueidentifier] NOT NULL,
	[Username] [nvarchar](64) NOT NULL,
	[DisplayName] [nvarchar](100) NULL,
	[PasswordHash] [varbinary](64) NOT NULL,
	[PasswordSalt] [varbinary](32) NOT NULL,
	[Iterations] [int] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[IsActive] [bit] NOT NULL,
	[FailedAttemptCount] [int] NOT NULL,
	[LockoutEndUtc] [datetime2](7) NULL,
	[LastLoginAt] [datetime2](7) NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
 CONSTRAINT [PK_AppUser] PRIMARY KEY CLUSTERED 
(
	[AppUserId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Assessment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Assessment](
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](64) NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](1000) NULL,
	[Category] [nvarchar](50) NOT NULL,
	[ScoringMode] [nvarchar](32) NOT NULL,
	[NormalizeTo100] [bit] NOT NULL,
	[EstimatedMinutes] [int] NOT NULL,
	[QuestionsPerPage] [int] NOT NULL,
	[IsActive] [bit] NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
	[LevelComparisonBasis] [nvarchar](32) NOT NULL CONSTRAINT [DF_Assessment_LevelComparisonBasis] DEFAULT (N'RoundedScore'),
 CONSTRAINT [PK_Assessment] PRIMARY KEY CLUSTERED 
(
	[AssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAnswer]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAnswer](
	[AnswerId] [uniqueidentifier] NOT NULL,
	[AttemptId] [uniqueidentifier] NOT NULL,
	[QuestionId] [uniqueidentifier] NOT NULL,
	[OptionId] [uniqueidentifier] NULL,
	[NumericValue] [float] NULL,
	[TextValue] [nvarchar](2000) NULL,
	[Score] [float] NOT NULL,
 CONSTRAINT [PK_AssessmentAnswer] PRIMARY KEY CLUSTERED 
(
	[AnswerId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAssignment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAssignment](
	[AssignmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[DueDate] [date] NOT NULL,
	[AssignedAt] [datetime2](7) NOT NULL,
	[AssignedBy] [nvarchar](100) NULL,
 CONSTRAINT [PK_AssessmentAssignment] PRIMARY KEY CLUSTERED 
(
	[AssignmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentAttempt]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentAttempt](
	[AttemptId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Status] [nvarchar](20) NOT NULL,
	[StartedAt] [datetime2](7) NOT NULL,
	[SubmittedAt] [datetime2](7) NULL,
	[TotalScore] [float] NULL,
	[LevelLabel] [nvarchar](50) NULL,
	[Summary] [nvarchar](500) NULL,
 CONSTRAINT [PK_AssessmentAttempt] PRIMARY KEY CLUSTERED 
(
	[AttemptId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentDimension]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentDimension](
	[DimensionId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Key] [nvarchar](50) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
	[Weight] [float] NOT NULL,
 CONSTRAINT [PK_AssessmentDimension] PRIMARY KEY CLUSTERED 
(
	[DimensionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentLevel](
	[LevelId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[MinScore] [float] NOT NULL,
	[MaxScore] [float] NOT NULL,
	[Label] [nvarchar](50) NOT NULL,
	[ColorHex] [nvarchar](16) NOT NULL,
	[MinInclusive] [bit] NOT NULL CONSTRAINT [DF_AssessmentLevel_MinInclusive] DEFAULT ((1)),
	[MaxInclusive] [bit] NOT NULL CONSTRAINT [DF_AssessmentLevel_MaxInclusive] DEFAULT ((1)),
 CONSTRAINT [PK_AssessmentLevel] PRIMARY KEY CLUSTERED 
(
	[LevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentOption]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentOption](
	[OptionId] [uniqueidentifier] NOT NULL,
	[QuestionId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](16) NOT NULL,
	[Text] [nvarchar](400) NOT NULL,
	[Score] [float] NOT NULL,
	[SortOrder] [int] NOT NULL,
 CONSTRAINT [PK_AssessmentOption] PRIMARY KEY CLUSTERED 
(
	[OptionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[AssessmentQuestion]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[AssessmentQuestion](
	[QuestionId] [uniqueidentifier] NOT NULL,
	[AssessmentId] [uniqueidentifier] NOT NULL,
	[Code] [nvarchar](32) NOT NULL,
	[SortOrder] [int] NOT NULL,
	[QuestionType] [nvarchar](32) NOT NULL,
	[Text] [nvarchar](1000) NOT NULL,
	[HelpText] [nvarchar](500) NULL,
	[IsRequired] [bit] NOT NULL,
	[CountsTowardTotal] [bit] NOT NULL,
	[Weight] [float] NOT NULL,
	[DimensionKey] [nvarchar](50) NULL,
	[MinValue] [int] NULL,
	[MaxValue] [int] NULL,
	[MinLabel] [nvarchar](50) NULL,
	[MaxLabel] [nvarchar](50) NULL,
 CONSTRAINT [PK_AssessmentQuestion] PRIMARY KEY CLUSTERED 
(
	[QuestionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[BackgroundRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[BackgroundRecord](
	[BackgroundRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[RecordTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_BackgroundRecord] PRIMARY KEY CLUSTERED 
(
	[BackgroundRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Bank]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Bank](
	[BankId] [smallint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Bank] PRIMARY KEY CLUSTERED 
(
	[BankId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[BankAccount]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[BankAccount](
	[BankAccountId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[BankId] [smallint] NOT NULL,
	[AccountNumber] [nvarchar](10) NOT NULL,
	[Sheba] [char](26) NOT NULL,
	[CardNumber] [char](16) NOT NULL,
	[AccountTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_BankAccount] PRIMARY KEY CLUSTERED 
(
	[BankAccountId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CenterType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CenterType](
	[CenterTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CenterType] PRIMARY KEY CLUSTERED 
(
	[CenterTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[cities]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[cities](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](255) NOT NULL,
	[state_id] [int] NOT NULL,
	[state_code] [nvarchar](255) NOT NULL,
	[country_id] [int] NOT NULL,
	[country_code] [nchar](2) NOT NULL,
	[type] [nvarchar](191) NULL,
	[level] [int] NULL,
	[parent_id] [int] NULL,
	[latitude] [decimal](10, 8) NOT NULL,
	[longitude] [decimal](11, 8) NOT NULL,
	[native] [nvarchar](255) NULL,
	[population] [bigint] NULL,
	[timezone] [nvarchar](255) NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NOT NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Citizenship]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Citizenship](
	[CitizenshipId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[CountryId] [int] NOT NULL,
	[CitizenshipReasonId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Citizenship] PRIMARY KEY CLUSTERED 
(
	[CitizenshipId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CitizenshipReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CitizenshipReason](
	[CitizenshipReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CitizenshipReason] PRIMARY KEY CLUSTERED 
(
	[CitizenshipReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[CooperationType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[CooperationType](
	[CooperationTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_CooperationType] PRIMARY KEY CLUSTERED 
(
	[CooperationTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[countries]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[countries](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[iso3] [nchar](3) NULL,
	[numeric_code] [nchar](3) NULL,
	[iso2] [nchar](2) NULL,
	[phonecode] [nvarchar](255) NULL,
	[capital] [nvarchar](255) NULL,
	[currency] [nvarchar](255) NULL,
	[currency_name] [nvarchar](255) NULL,
	[currency_symbol] [nvarchar](255) NULL,
	[tld] [nvarchar](255) NULL,
	[native] [nvarchar](255) NULL,
	[region] [nvarchar](255) NULL,
	[region_id] [int] NULL,
	[subregion] [nvarchar](255) NULL,
	[subregion_id] [int] NULL,
	[nationality] [nvarchar](255) NULL,
	[area_sq_km] [bigint] NULL,
	[postal_code_format] [nvarchar](255) NULL,
	[postal_code_regex] [nvarchar](255) NULL,
	[timezones] [nvarchar](max) NULL,
	[translations] [nvarchar](max) NULL,
	[latitude] [decimal](10, 8) NULL,
	[longitude] [decimal](11, 8) NULL,
	[emoji] [nvarchar](191) NULL,
	[emojiU] [nvarchar](191) NULL,
	[population] [bigint] NULL,
	[gdp] [bigint] NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Course]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Course](
	[CourseId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Title] [nvarchar](150) NOT NULL,
	[InstitutionName] [nvarchar](150) NOT NULL,
	[DurationHours] [int] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[Certificate] [uniqueidentifier] NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Training] PRIMARY KEY CLUSTERED 
(
	[CourseId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Denomination]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Denomination](
	[DenominationId] [tinyint] NOT NULL,
	[ReligionId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Denomination] PRIMARY KEY CLUSTERED 
(
	[DenominationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Department]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Department](
	[DepartmentId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
	[ParentDepartmentId] [smallint] NULL,
	[IsActive] [bit] NOT NULL,
	[SecurityLevel] [nvarchar](50) NULL,
	[EstablishedDate] [date] NULL,
	[ApprovedCapacity] [int] NULL,
	[LogoPath] [nvarchar](500) NULL,
	[ManagerEmployeeId] [uniqueidentifier] NULL,
	[DeputyEmployeeId] [uniqueidentifier] NULL,
	[CashCustodianEmployeeId] [uniqueidentifier] NULL,
	[CostCenterCode] [nvarchar](50) NULL,
	[AnnualBudget] [decimal](18, 0) NULL,
	[PettyCashLimit] [decimal](18, 0) NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_Department] PRIMARY KEY CLUSTERED 
(
	[DepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[DepartmentOffice]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[DepartmentOffice](
	[OfficeId] [uniqueidentifier] NOT NULL,
	[DepartmentId] [smallint] NOT NULL,
	[Name] [nvarchar](100) NOT NULL,
	[City] [nvarchar](100) NULL,
	[Address] [nvarchar](500) NULL,
 CONSTRAINT [PK_DepartmentOffice] PRIMARY KEY CLUSTERED 
(
	[OfficeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Document]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Document](
	[DocumentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[DepartmentId] [smallint] NULL,
	[DocumentTypeId] [tinyint] NOT NULL,
	[OriginalFileName] [nvarchar](260) NOT NULL,
	[StoredRelativePath] [nvarchar](500) NOT NULL,
	[ContentType] [nvarchar](127) NOT NULL,
	[SizeBytes] [bigint] NOT NULL,
	[Sha256] [char](64) NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
	[IsDeleted] [bit] NOT NULL,
 CONSTRAINT [PK_Document] PRIMARY KEY CLUSTERED 
(
	[DocumentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[DocumentType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[DocumentType](
	[DocumentTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_DocumentType] PRIMARY KEY CLUSTERED 
(
	[DocumentTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Education]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Education](
	[EducationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[StatusId] [tinyint] NOT NULL,
	[DegreeId] [tinyint] NOT NULL,
	[FieldOfStudy] [nvarchar](150) NOT NULL,
	[InstitutionName] [nvarchar](150) NOT NULL,
	[GPA] [decimal](20, 0) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[ThesisTitle] [nvarchar](500) NULL,
	[Description] [nvarchar](250) NULL,
	[EducationLocationNode] [hierarchyid] NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_Education] PRIMARY KEY CLUSTERED 
(
	[EducationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EducationDegree]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EducationDegree](
	[DegreeId] [tinyint] NOT NULL,
	[Title] [nvarchar](20) NOT NULL,
 CONSTRAINT [PK_EducationDegree] PRIMARY KEY CLUSTERED 
(
	[DegreeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EducationStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EducationStatus](
	[StatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](20) NOT NULL,
 CONSTRAINT [PK_EducationStatus] PRIMARY KEY CLUSTERED 
(
	[StatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Employee]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Employee](
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[FatherName] [nvarchar](50) NOT NULL,
	[NationalCode] [nvarchar](10) NOT NULL,
	[BirthCertificateNumber] [nvarchar](10) NOT NULL,
	[BirthDate] [date] NOT NULL,
	[IssueDate] [date] NOT NULL,
	[Email] [nvarchar](254) NOT NULL,
	[ChildrenCount] [tinyint] NOT NULL,
	[InsuranceNumber] [nvarchar](10) NOT NULL,
	[Description] [nvarchar](250) NULL,
	[IsDeleted] [bit] NOT NULL,
	[GenderId] [tinyint] NOT NULL,
	[MaritalStatusId] [tinyint] NOT NULL,
	[MilitaryStatusId] [tinyint] NULL,
	[ExemptionTypeId] [tinyint] NULL,
	[ExemptionReasonId] [tinyint] NULL,
	[IssueNode] [hierarchyid] NULL,
	[BirthNode] [hierarchyid] NULL,
	[ResidenceNode] [hierarchyid] NULL,
	[ReligionId] [tinyint] NULL,
	[DenominationId] [tinyint] NULL,
 CONSTRAINT [PK_Employee] PRIMARY KEY CLUSTERED 
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeAbility]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeAbility](
	[EmployeeAbilityId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[AbilityId] [int] NOT NULL,
	[SkillLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeAbility] PRIMARY KEY CLUSTERED 
(
	[EmployeeAbilityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeLanguage]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeLanguage](
	[EmployeeLanguageId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[LanguageId] [smallint] NOT NULL,
	[ReadingLevelId] [tinyint] NOT NULL,
	[WritingLevelId] [tinyint] NOT NULL,
	[ComprehensionLevelId] [tinyint] NOT NULL,
	[SpeakingLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeLanguage] PRIMARY KEY CLUSTERED 
(
	[EmployeeLanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSelfAssessment]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSelfAssessment](
	[EmployeeSelfAssessmentId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Discipline] [tinyint] NOT NULL,
	[Speed] [tinyint] NOT NULL,
	[Effort] [tinyint] NOT NULL,
	[Negotiation] [tinyint] NOT NULL,
	[Patience] [tinyint] NOT NULL,
	[Creativity] [tinyint] NOT NULL,
	[Punctuality] [tinyint] NOT NULL,
	[Teamwork] [tinyint] NOT NULL,
	[Accuracy] [tinyint] NOT NULL,
	[Planning] [tinyint] NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeSelfAssessment] PRIMARY KEY CLUSTERED 
(
	[EmployeeSelfAssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSoftware]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSoftware](
	[EmployeeSoftwareId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SoftwareId] [smallint] NOT NULL,
	[SkillLevelId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[CertificateFileId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeSoftware] PRIMARY KEY CLUSTERED 
(
	[EmployeeSoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeSupplement]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeSupplement](
	[EmployeeSupplementId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[PositionTitle] [nvarchar](100) NOT NULL,
	[InsuranceTypeId] [tinyint] NOT NULL,
	[CooperationTypeId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[Salary] [decimal](18, 0) NOT NULL,
	[BankAccountId] [uniqueidentifier] NULL,
	[ResumeFileId] [uniqueidentifier] NULL,
	[PersonnelCode] [nvarchar](20) NOT NULL,
	[DepartmentId] [smallint] NULL,
	[DirectManagerEmployeeId] [uniqueidentifier] NULL,
 CONSTRAINT [PK_EmployeeSupplement] PRIMARY KEY CLUSTERED 
(
	[EmployeeSupplementId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmployeeWorkInterest]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmployeeWorkInterest](
	[EmployeeWorkInterestId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[InterestLevelId] [tinyint] NOT NULL,
	[Title] [nvarchar](150) NOT NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_EmployeeWorkInterest] PRIMARY KEY CLUSTERED 
(
	[EmployeeWorkInterestId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmploymentEndReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmploymentEndReason](
	[EndReasonId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_EmploymentEndReason] PRIMARY KEY CLUSTERED 
(
	[EndReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[EmploymentHistory]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[EmploymentHistory](
	[EmploymentHistoryId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[WorkplaceName] [nvarchar](200) NOT NULL,
	[JobTitle] [nvarchar](150) NOT NULL,
	[PhoneNumber] [nvarchar](11) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[EndReasonId] [tinyint] NULL,
	[Description] [nvarchar](250) NOT NULL,
 CONSTRAINT [PK_EmploymentHistory] PRIMARY KEY CLUSTERED 
(
	[EmploymentHistoryId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ExemptionReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ExemptionReason](
	[ExemptionReasonId] [tinyint] NOT NULL,
	[ExemptionTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_ExemptionReason] PRIMARY KEY CLUSTERED 
(
	[ExemptionReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ExemptionType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ExemptionType](
	[ExemptionTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_ExemptionType] PRIMARY KEY CLUSTERED 
(
	[ExemptionTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[FileType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[FileType](
	[FileTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_FileType] PRIMARY KEY CLUSTERED 
(
	[FileTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignCooperation]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignCooperation](
	[ForeignCooperationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[RelatedPersonId] [uniqueidentifier] NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NULL,
	[CenterName] [nvarchar](200) NOT NULL,
	[CenterTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_ForeignCooperation] PRIMARY KEY CLUSTERED 
(
	[ForeignCooperationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignRelative]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignRelative](
	[ForeignRelativeId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[AbroadReasonId] [tinyint] NOT NULL,
	[StartDate] [date] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[GeoLocation] [hierarchyid] NULL,
 CONSTRAINT [PK_ForeignRelative] PRIMARY KEY CLUSTERED 
(
	[ForeignRelativeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[ForeignTravel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[ForeignTravel](
	[ForeignTravelId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[TravelReasonId] [tinyint] NOT NULL,
	[DepartureDate] [date] NOT NULL,
	[ReturnDate] [date] NOT NULL,
	[TransportTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[GeoOrigin] [hierarchyid] NULL,
	[GeoDestination] [hierarchyid] NULL,
 CONSTRAINT [PK_ForeignTravel] PRIMARY KEY CLUSTERED 
(
	[ForeignTravelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Gender]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Gender](
	[GenderId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Gender] PRIMARY KEY CLUSTERED 
(
	[GenderId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Geo]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Geo](
	[GeoId] [int] IDENTITY(1,1) NOT NULL,
	[Node] [hierarchyid] NOT NULL,
	[GeoTypeId] [tinyint] NOT NULL,
	[SourceId] [int] NOT NULL,
	[Name] [nvarchar](255) NOT NULL,
	[NativeName] [nvarchar](255) NULL,
	[CountryCode] [nchar](2) NULL,
	[Level]  AS ([Node].[GetLevel]()) PERSISTED,
 CONSTRAINT [PK_Geo] PRIMARY KEY CLUSTERED 
(
	[GeoId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[GeoType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[GeoType](
	[GeoTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](30) NOT NULL,
 CONSTRAINT [PK_GeoType] PRIMARY KEY CLUSTERED 
(
	[GeoTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[HiringRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[HiringRecord](
	[HiringRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SectorTypeId] [tinyint] NOT NULL,
	[OrganizationName] [nvarchar](200) NOT NULL,
	[HiringResultId] [tinyint] NULL,
	[Description] [nvarchar](500) NULL,
 CONSTRAINT [PK_HiringRecord] PRIMARY KEY CLUSTERED 
(
	[HiringRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[HiringResult]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[HiringResult](
	[HiringResultId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_HiringResult] PRIMARY KEY CLUSTERED 
(
	[HiringResultId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InsuranceType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InsuranceType](
	[InsuranceTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_InsuranceType] PRIMARY KEY CLUSTERED 
(
	[InsuranceTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InterestLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InterestLevel](
	[InterestLevelId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_InterestLevel] PRIMARY KEY CLUSTERED 
(
	[InterestLevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[InterviewRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[InterviewRecord](
	[InterviewId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[HeldOn] [date] NOT NULL,
	[Interviewer] [nvarchar](100) NOT NULL,
	[Notes] [nvarchar](500) NULL,
	[TranscriptPath] [nvarchar](500) NULL,
	[AudioPath] [nvarchar](500) NULL,
 CONSTRAINT [PK_InterviewRecord] PRIMARY KEY CLUSTERED 
(
	[InterviewId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Language]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Language](
	[LanguageId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Language] PRIMARY KEY CLUSTERED 
(
	[LanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[LeaveRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[LeaveRecord](
	[LeaveId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[LeaveType] [nvarchar](30) NOT NULL,
	[StartDate] [date] NOT NULL,
	[EndDate] [date] NOT NULL,
	[IsCancelled] [bit] NOT NULL,
	[CreatedAt] [datetime2](7) NOT NULL,
	[CreatedBy] [nvarchar](100) NULL,
 CONSTRAINT [PK_LeaveRecord] PRIMARY KEY CLUSTERED 
(
	[LeaveId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[MaritalStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[MaritalStatus](
	[MaritalStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_MaritalStatus] PRIMARY KEY CLUSTERED 
(
	[MaritalStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[MilitaryStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[MilitaryStatus](
	[MilitaryStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_MilitaryStatus] PRIMARY KEY CLUSTERED 
(
	[MilitaryStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[OrganizationCooperation]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[OrganizationCooperation](
	[OrganizationCooperationId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[OrganizationName] [nvarchar](200) NOT NULL,
	[SectorTypeId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_OrganizationCooperation] PRIMARY KEY CLUSTERED 
(
	[OrganizationCooperationId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[OtherActivity]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[OtherActivity](
	[OtherActivityId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[Title] [nvarchar](200) NOT NULL,
	[ExecutionPlace] [nvarchar](200) NOT NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_OtherActivity] PRIMARY KEY CLUSTERED 
(
	[OtherActivityId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PersonFile]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PersonFile](
	[PersonFileId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[FileTypeId] [tinyint] NOT NULL,
	[FileAddress] [nvarchar](500) NOT NULL,
	[FileSize] [bigint] NOT NULL,
 CONSTRAINT [PK_PersonFile] PRIMARY KEY CLUSTERED 
(
	[PersonFileId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneNumber]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneNumber](
	[PhoneNumberId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NULL,
	[RelatedPersonId] [uniqueidentifier] NULL,
	[Number] [nvarchar](11) NOT NULL,
	[OwnerFirstName] [nvarchar](50) NOT NULL,
	[OwnerLastName] [nvarchar](50) NOT NULL,
	[PhoneNumberStatus] [tinyint] NOT NULL,
	[PhoneNumberType] [tinyint] NOT NULL,
	[StartDate] [date] NULL,
	[EndDate] [date] NULL,
	[Description] [nvarchar](250) NULL,
 CONSTRAINT [PK_PhoneNumber] PRIMARY KEY CLUSTERED 
(
	[PhoneNumberId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneStatus]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneStatus](
	[PhoneStatusId] [tinyint] NOT NULL,
	[Title] [nvarchar](10) NOT NULL,
 CONSTRAINT [PK_PhoneStatus_1] PRIMARY KEY CLUSTERED 
(
	[PhoneStatusId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[PhoneType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[PhoneType](
	[PhoneTypeId] [tinyint] NOT NULL,
	[Title] [nvarchar](5) NOT NULL,
 CONSTRAINT [PK_PhoneType_1] PRIMARY KEY CLUSTERED 
(
	[PhoneTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[RecordType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[RecordType](
	[RecordTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_RecordType] PRIMARY KEY CLUSTERED 
(
	[RecordTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[regions]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[regions](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[RelatedPerson]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[RelatedPerson](
	[RelatedPersonId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[FirstName] [nvarchar](50) NOT NULL,
	[LastName] [nvarchar](50) NOT NULL,
	[FatherName] [nvarchar](50) NULL,
	[NationalCode] [nvarchar](10) NULL,
	[BirthCertificateNumber] [nvarchar](10) NULL,
	[BirthDate] [date] NULL,
	[IssueDate] [date] NULL,
	[JobTitle] [nvarchar](50) NULL,
	[Relationship] [nvarchar](50) NOT NULL,
	[PersonRole] [tinyint] NOT NULL,
	[PhoneNumber] [nvarchar](11) NULL,
	[Address] [nvarchar](300) NULL,
	[Description] [nvarchar](250) NULL,
	[IssueCity] [hierarchyid] NULL,
	[BirthCity] [hierarchyid] NULL,
 CONSTRAINT [PK_RelatedPerson] PRIMARY KEY CLUSTERED 
(
	[RelatedPersonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Religion]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Religion](
	[ReligionId] [tinyint] NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_Religion] PRIMARY KEY CLUSTERED 
(
	[ReligionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Role]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Role](
	[RoleId] [tinyint] NOT NULL,
	[Name] [nvarchar](32) NOT NULL,
 CONSTRAINT [PK_Role] PRIMARY KEY CLUSTERED 
(
	[RoleId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeRecord]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeRecord](
	[SacrificeRecordId] [uniqueidentifier] NOT NULL,
	[EmployeeId] [uniqueidentifier] NOT NULL,
	[SacrificeRelationshipId] [tinyint] NOT NULL,
	[SacrificeTypeId] [tinyint] NOT NULL,
	[Amount] [decimal](6, 2) NOT NULL,
	[AmountUnitId] [tinyint] NOT NULL,
	[Description] [nvarchar](250) NULL,
	[RelatedPersonID] [uniqueidentifier] NULL,
 CONSTRAINT [PK_SacrificeRecord] PRIMARY KEY CLUSTERED 
(
	[SacrificeRecordId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeRelationship]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeRelationship](
	[SacrificeRelationshipId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SacrificeRelationship] PRIMARY KEY CLUSTERED 
(
	[SacrificeRelationshipId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SacrificeType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SacrificeType](
	[SacrificeTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SacrificeType] PRIMARY KEY CLUSTERED 
(
	[SacrificeTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SectorType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SectorType](
	[SectorTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_SectorType] PRIMARY KEY CLUSTERED 
(
	[SectorTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[SkillLevel]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[SkillLevel](
	[SkillLevelId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](30) NOT NULL,
 CONSTRAINT [PK_LanguageLevel] PRIMARY KEY CLUSTERED 
(
	[SkillLevelId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[Software]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[Software](
	[SoftwareId] [smallint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](100) NOT NULL,
 CONSTRAINT [PK_Software] PRIMARY KEY CLUSTERED 
(
	[SoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[states]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[states](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](255) NOT NULL,
	[country_id] [int] NOT NULL,
	[country_code] [nchar](2) NOT NULL,
	[fips_code] [nvarchar](255) NULL,
	[iso2] [nvarchar](255) NULL,
	[iso3166_2] [nvarchar](10) NULL,
	[type] [nvarchar](191) NULL,
	[level] [int] NULL,
	[parent_id] [int] NULL,
	[native] [nvarchar](255) NULL,
	[latitude] [decimal](10, 8) NULL,
	[longitude] [decimal](11, 8) NULL,
	[timezone] [nvarchar](255) NULL,
	[translations] [nvarchar](max) NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
	[population] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[subregions]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[subregions](
	[id] [int] IDENTITY(1,1) NOT NULL,
	[name] [nvarchar](100) NOT NULL,
	[translations] [nvarchar](max) NULL,
	[region_id] [int] NOT NULL,
	[created_at] [datetime2](7) NULL,
	[updated_at] [datetime2](7) NOT NULL,
	[flag] [bit] NOT NULL,
	[wikiDataId] [nvarchar](255) NULL,
PRIMARY KEY CLUSTERED 
(
	[id] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
GO
/****** Object:  Table [dbo].[TransportType]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[TransportType](
	[TransportTypeId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_TransportType] PRIMARY KEY CLUSTERED 
(
	[TransportTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[TravelReason]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[TravelReason](
	[TravelReasonId] [tinyint] IDENTITY(1,1) NOT NULL,
	[Title] [nvarchar](50) NOT NULL,
 CONSTRAINT [PK_TravelReason] PRIMARY KEY CLUSTERED 
(
	[TravelReasonId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/****** Object:  Table [dbo].[UserRole]    Script Date: 11/19/2026 12:00:40 AM ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
CREATE TABLE [dbo].[UserRole](
	[AppUserId] [uniqueidentifier] NOT NULL,
	[RoleId] [tinyint] NOT NULL,
 CONSTRAINT [PK_UserRole] PRIMARY KEY CLUSTERED 
(
	[AppUserId] ASC,
	[RoleId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
) ON [PRIMARY]
GO
/* --- PART 2B: Closed Lookups, Role, Geo & Assessment Catalog (0 users, 0 departments, 0 employees) --- */
SET IDENTITY_INSERT [dbo].[AbroadReason] ON 

INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (3, N'اقامت')
INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (1, N'تحصیل')
INSERT [dbo].[AbroadReason] ([AbroadReasonId], [Title]) VALUES (2, N'کار')
SET IDENTITY_INSERT [dbo].[AbroadReason] OFF
GO
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (1, N'جاری')
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (2, N'پس‌انداز')
INSERT [dbo].[AccountTypeBank] ([AccountTypeId], [Title]) VALUES (3, N'قرض‌الحسنه')
GO
SET IDENTITY_INSERT [dbo].[AmountUnit] ON 

INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (1, N'درصد')
INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (3, N'روز')
INSERT [dbo].[AmountUnit] ([AmountUnitId], [Title]) VALUES (2, N'ماه')
SET IDENTITY_INSERT [dbo].[AmountUnit] OFF
GO
GO
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'eq-short', N'هوش هیجانی (کوتاه)', N'فرم کوتاه خودسنجی هیجان', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7713149' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'mbti-style', N'ترجیح‌های شخصیتی', N'چهار دوگانگی؛ نتیجه کد تیپ نیست و فقط قطب غالب را نشان می‌دهد', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7539917' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'big-five-short', N'پنج عامل بزرگ (کوتاه)', N'فرم کوتاه بر اساس گویه‌های عمومی IPIP', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.6791428' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'riasec-short', N'علاقه شغلی هالند', N'شش تیپ علاقه؛ نمره هر تیپ جداست', N'رغبت شغلی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7701374' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'disc-short', N'سبک رفتاری DISC', N'فرم کوتاه چهار سبک رفتاری', N'شخصیتی', N'dimensionWeighted', 1, 8, 2, 1, CAST(N'2026-11-18T11:24:46.7679014' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N'self-sliders', N'خودارزیابی', N'امتیاز هر مورد از ۰ تا ۱۰۰', N'خودارزیابی', N'weightedSum', 1, 5, 2, 1, CAST(N'2026-11-18T07:58:43.4769675' AS DateTime2), N'admin')
INSERT [dbo].[Assessment] ([AssessmentId], [Code], [Title], [Description], [Category], [ScoringMode], [NormalizeTo100], [EstimatedMinutes], [QuestionsPerPage], [IsActive], [CreatedAt], [CreatedBy]) VALUES (N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'manager-eval', N'ارزیابی مدیر', N'ارزیابی مهارت‌های مدیریتی', N'مهارتی', N'dimensionWeighted', 1, 15, 2, 1, CAST(N'2026-11-18T07:58:43.2881784' AS DateTime2), N'admin')
GO
GO
GO
GO
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'cd16f42c-df65-4761-9523-0cfe7c7a9396', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'EI', N'انرژی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'75128901-f437-4170-a63c-35b9136d3e46', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'SN', N'اطلاعات', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'3783d477-dee4-459c-bda1-3996b29a16ba', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'C', N'قراردادی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'fe333bd6-75b8-41d6-b8ae-451f45311485', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'S', N'اجتماعی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'1ee68b0c-bad4-444b-ada7-512c4587f461', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'N', N'روان‌رنجوری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'086bb5c9-2d68-4e21-b843-5781e2f73ba3', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'communication', N'ارتباطات', 0.4)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'38b35588-df1e-4838-98ee-5f73394468e9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'EQ', N'هوش هیجانی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'814dbd89-19e1-4686-a4a0-7438972f362a', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'C', N'وظیفه‌شناسی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'49a4edc8-902d-4f97-94de-78d5493e9b2c', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'C', N'دقت', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'1991d7c4-f244-4062-a399-7e0fd24326ed', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'JP', N'سبک زندگی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'ca7b09cc-effa-4e56-aebe-8f5fb3816d74', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'R', N'واقع‌گرا', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'541d4a62-169e-4a17-8738-9089c43bb269', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'E', N'برون‌گرایی', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'b74a952c-614e-45c5-9fe9-9deddec11906', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'leadership', N'رهبری', 0.6)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'f8a5ef8b-9956-4f5e-a72f-a6f0d2c0b9a0', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'E', N'متهور', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'142830fe-314d-4c5d-b64b-ab2c1db78414', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'A', N'هنری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'5070aa3c-6d11-4d87-82df-b69c7cad7258', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'I', N'تأثیرگذاری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'e6ff02b6-1771-471f-a9ec-d53e4bdcfbd3', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'A', N'سازگاری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'8354bb58-613b-47d2-9f5b-d7861ca11743', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'S', N'ثبات', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'50c53e2d-477a-400d-b6ae-e08d3391a41a', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'I', N'جستجوگر', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'32bd9e85-912f-49ff-95b9-e181bc3eb089', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'D', N'سلطه‌گری', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'a935b7b6-b392-4ba3-8672-e5335ac3e11e', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'TF', N'تصمیم', 1)
INSERT [dbo].[AssessmentDimension] ([DimensionId], [AssessmentId], [Key], [Title], [Weight]) VALUES (N'55a64389-89ea-4bb9-9b69-f1f038aeb81f', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'O', N'گشودگی', 1)
GO
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2c2a99c7-b3c5-443f-98dd-011f3823f65c', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c1070a81-230f-46b7-a286-032344005f03', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2c8716e4-4d53-4844-b9c9-2d7cd03edfc2', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 75, 100, N'قوی', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c587d86c-025c-483f-8106-3c1a82b52170', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'58b57763-659f-437a-86d0-448ce52e2068', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'485633eb-65c7-4cc3-832f-4d9dee2c446b', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 0, 49.99, N'نیاز به توسعه', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'10422cb2-0d92-41f8-b6b3-6a7c9663cd47', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'619c2325-74e1-4d45-9efd-786defba10fc', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'ec35bba8-5e0c-416d-8aea-8d7fed5e696b', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'c63d5626-3ebe-47b5-a572-99865bd039e2', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'ec1447c5-80a2-4bcf-9752-a979ed3e7e0a', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'8de23bc7-e89f-4d30-a9c3-ae21e7fc0d05', N'bbedaa19-fecf-426b-82c5-56b819f62e12', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'f649d8bb-2227-43db-af0f-aefe8639f8a0', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'2a0767c4-e0c2-4ef6-9cb1-b25ac6730cfe', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 0, 39.99, N'پایین', N'#FB7185')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'd5ae354f-044b-4ddf-8259-b786cdb1144d', N'b86faeb2-59c4-4ea3-811d-fde171678a88', 50, 74.99, N'قابل قبول', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'440b0807-1ab2-47fa-bde7-becd27d71cac', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', 70, 100, N'بالا', N'#34D399')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'd3bed747-5a13-4df0-853d-c90d6aa3de52', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', 40, 69.99, N'متوسط', N'#FBBF24')
INSERT [dbo].[AssessmentLevel] ([LevelId], [AssessmentId], [MinScore], [MaxScore], [Label], [ColorHex]) VALUES (N'b216f41a-8fc1-45b1-bfed-e104b8f0afa9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', 70, 100, N'بالا', N'#34D399')
GO
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'349a8493-43f4-4c84-9fae-1371fc92cd76', N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'b', N'الگو و امکان‌های آینده', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'8f3c7591-348a-46aa-ab9e-257bd8b7d62c', N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'b', N'اثر تصمیم بر افراد', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'a655a8fe-f2cf-4b70-a7a3-2fc9a2addb96', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'b', N'مشارکتی', 3, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'850fa121-e556-4c39-b3e2-312b6abe92df', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'a', N'دستوری', 1, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'72c7a167-63d3-423a-bb59-65277f42dba8', N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'c', N'تفویضی', 2, 3)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'5fb0036d-e1b2-47b8-aa56-d7c04555833c', N'b5a46849-f627-4109-858d-a4f07301d286', N'a', N'فهرست و موعد مشخص', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'abc0e2c8-3289-4cd0-ac3b-e2a79075df80', N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'b', N'از معاشرت و گفتگو', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'0f2edd4e-8322-40a7-86ef-eeb3ba3b971c', N'b5a46849-f627-4109-858d-a4f07301d286', N'b', N'انعطاف و تصمیم لحظه‌ای', 80, 2)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'4a90128c-c729-48d3-8029-f3bd18895778', N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'a', N'منطق و معیار', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'979d0fcb-93bd-4c19-881a-f71f6cb3dea6', N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'a', N'از تنهایی و تمرکز', 20, 1)
INSERT [dbo].[AssessmentOption] ([OptionId], [QuestionId], [Code], [Text], [Score], [SortOrder]) VALUES (N'7588dedf-b489-4e75-a2b6-fb516a597d54', N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'a', N'واقعیت‌های ملموس', 20, 1)
GO
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cf112d22-7f76-45f7-9dce-00f176776cf5', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's8', 8, N'Scale', N'کار گروهی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'ffb38885-3137-470b-aa6f-04385e3193ec', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's5', 5, N'Scale', N'صبر و شکیبایی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'671229f7-32ca-463b-8f6a-10adb1c8f87e', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q6', 6, N'Likert', N'به قول‌های زمانی خود پایبندم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f87e2c68-a21d-44bc-9190-123a629fee6a', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q10', 10, N'Likert', N'از تجربه راه‌های ناآشنا استقبال می‌کنم', NULL, 1, 1, 1, N'O', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'17e2b3df-0ac0-4208-9571-202bee5dd1ad', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's10', 10, N'Scale', N'برنامه‌ریزی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd5a5560a-f73f-4cd5-b9f1-30dc89c5cc47', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q2', 2, N'SingleChoice', N'به چه نوع اطلاعات بیشتر تکیه می‌کنید؟', NULL, 1, 1, 1, N'SN', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a8486679-141e-493a-b15a-33c98584885f', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q4', 4, N'Likert', N'کمک به یادگیری یا حال دیگران را ترجیح می‌دهم', NULL, 1, 1, 1, N'S', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'15ab8e37-1cf6-4d71-9d76-3481d7906082', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q4', 4, N'Likert', N'قبل از اقدام، جزئیات و کیفیت را چک می‌کنم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'6b818f35-275f-40a1-bbfa-36509b02a21d', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q2', 2, N'Likert', N'بودن کنار دیگران به من انرژی می‌دهد', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'c2aa1147-db84-46a9-9390-3ee84279702d', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q1', 1, N'Likert', N'در جمع به‌راحتی گفتگو را شروع می‌کنم', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cda5f8a9-a7a7-4e09-be5d-3f7922e15eb3', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q1', 1, N'Likert', N'هیجان خود را همان لحظه درست نام می‌برم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'1291a65f-ac30-48f0-be65-4c4da8bb4d0f', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q5', 5, N'Scale', N'کیفیت ارتباط نوشتاری تیم را چقدر ارزیابی می‌کنید؟', NULL, 1, 1, 1, N'communication', 0, 10, N'ضعیف', N'عالی')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd2be1e05-9ff3-4379-8764-51502a5888c8', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q3', 3, N'Likert', N'به احساس دیگران توجه می‌کنم', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'58bfbc63-8db1-4d7d-96c9-51761fe48246', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q3', 3, N'Scale', N'توانایی اولویت‌بندی کارهای تیم را چقدر ارزیابی می‌کنید؟', NULL, 1, 1, 1.2, N'leadership', 0, 10, N'ضعیف', N'عالی')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'5ffb696d-9ddc-4aac-8fad-57cf5934fbc9', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q3', 3, N'Likert', N'حال دیگران را از لحن و رفتارشان می‌فهمم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'685f5e87-e84e-4374-b607-595135a4d197', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's6', 6, N'Scale', N'خلاقیت', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'd9e339f5-b28c-4b94-9586-59fe7e77be0a', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's4', 4, N'Scale', N'قدرت مذاکره', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'6d1886d1-a831-468f-8f12-5deebadfac72', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q7', 7, N'Likert', N'در فشار، زود مضطرب می‌شوم', NULL, 1, 1, 1, N'N', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a2657eb8-8fe2-49c9-8853-5ea6ca4350b4', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q8', 8, N'Likert', N'نگرانی را سخت از ذهنم بیرون می‌کنم', NULL, 1, 1, 1, N'N', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'891bf137-b753-47c9-8fac-5f37caafa62f', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q1', 1, N'Likert', N'کار با ابزار و ساختن چیز ملموس را دوست دارم', NULL, 1, 1, 1, N'R', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'b5c09f12-ee44-4211-8826-62ab91095f5c', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's7', 7, N'Scale', N'وقت‌شناسی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'65344bbd-9feb-4fbc-9a06-63b5645f8de7', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q3', 3, N'Likert', N'خلق کردن و بیان شخصی به من انگیزه می‌دهد', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'da6a53d3-9936-4d22-96ac-6cc2870c2c7b', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's3', 3, N'Scale', N'تلاش و پشتکار', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'4820873b-5311-457a-bf2e-8c92dbe17195', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q5', 5, N'Likert', N'کارها را تا پایان منظم پیش می‌برم', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'cefb70c1-7bef-4330-9f08-912bf1a55e80', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's1', 1, N'Scale', N'نظم', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f244676a-ea94-4749-83a9-993a6252abc7', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q5', 5, N'Likert', N'متقاعد کردن و راهبری یک کار را دوست دارم', NULL, 1, 1, 1, N'E', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a957eaae-81d5-413b-bfe1-a41dfde85216', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q2', 2, N'Likert', N'وقتی ناراحتم، واکنش را به تعویق می‌اندازم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'b5a46849-f627-4109-858d-a4f07301d286', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q4', 4, N'SingleChoice', N'برنامه‌ریزی روز را چطور دوست دارید؟', NULL, 1, 1, 1, N'JP', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'0e787bc3-d889-40ff-bf49-a800925ab2a0', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q4', 4, N'Likert', N'بازخورد سازنده را شفاف و بدون تنش منتقل می‌کنم', NULL, 1, 1, 1, N'communication', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'1f17f0d1-50a0-47d8-ba90-aa42ccafabbb', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q4', 4, N'Likert', N'در اختلاف، دنبال راه‌حل منصفانه می‌گردم', NULL, 1, 1, 1, N'A', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'f4ba20de-d97f-4d65-b255-b11d671498e3', N'91f6a150-ac0c-417b-bba5-1a279ef3ed29', N'q4', 4, N'Likert', N'در تنش، رابطه را بدون تحقیر نگه می‌دارم', NULL, 1, 1, 1, N'EQ', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'52b61eaa-784a-4160-9ad9-bbd0f98aa44b', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's2', 2, N'Scale', N'سرعت انجام امور', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'e42b4c48-f28f-49a2-a82e-bc5d63a27c34', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q2', 2, N'Likert', N'با اشتیاق دیگران را همراه می‌کنم', NULL, 1, 1, 1, N'I', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'88b5398a-16b7-4f18-a653-ca597b184270', N'bbedaa19-fecf-426b-82c5-56b819f62e12', N'q9', 9, N'Likert', N'ایده‌های تازه برایم جذاب است', NULL, 1, 1, 1, N'O', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'2dbacf79-b5a4-40a2-8322-ccb33d58abe8', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q2', 2, N'SingleChoice', N'سبک مدیریتی غالب شما کدام است؟', NULL, 1, 1, 1, N'leadership', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'93d03a4b-3868-4983-8314-ce923e9d56ea', N'f414b211-487d-4ee4-a9b1-dc5110f12aae', N's9', 9, N'Scale', N'دقت و ریزبینی', NULL, 1, 1, 1, NULL, 0, 100, N'۰', N'۱۰۰')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'37fb386e-26c1-457c-88f9-d1d3bc63e3e2', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q1', 1, N'SingleChoice', N'انرژی خود را بیشتر از کجا می‌گیرید؟', NULL, 1, 1, 1, N'EI', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'c72c2c13-29f4-4a75-8d6b-d91e2e45ddf0', N'8eef8e28-acaa-46a9-9bc0-21b0e1218646', N'q3', 3, N'SingleChoice', N'در تصمیم مهم کدام وزن بیشتری دارد؟', NULL, 1, 1, 1, N'TF', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'78a75452-0791-4fbc-8999-d9c474e59bb2', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q6', 6, N'TextLong', N'یک موقعیت اخیر را شرح دهید که بازخورد سازنده دادید', NULL, 1, 0, 1, N'communication', NULL, NULL, NULL, NULL)
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'40a85776-2123-4f0f-bfb2-dc989187abf5', N'b86faeb2-59c4-4ea3-811d-fde171678a88', N'q1', 1, N'Likert', N'در تصمیم‌گیری‌های تیمی مشارکت فعال دارم', N'نزدیک‌ترین گزینه را انتخاب کنید', 1, 1, 1, N'leadership', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'15ee4a15-4b48-4d69-84d3-def0cf54a129', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q6', 6, N'Likert', N'نظم، داده و رویه مشخص برایم راحت است', NULL, 1, 1, 1, N'C', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'a0bd1afe-ecc1-488e-ab2c-e00a11c5652e', N'a6c05a2d-5e8d-4185-a390-6501ad1e3713', N'q2', 2, N'Likert', N'تحلیل مسئله و پیدا کردن علت برایم جذاب است', NULL, 1, 1, 1, N'I', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'37f40d11-55a3-4538-ba77-eb5d5fbc71d0', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q1', 1, N'Likert', N'در بحث، سریع موضع می‌گیرم و نتیجه را جلو می‌برم', NULL, 1, 1, 1, N'D', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
INSERT [dbo].[AssessmentQuestion] ([QuestionId], [AssessmentId], [Code], [SortOrder], [QuestionType], [Text], [HelpText], [IsRequired], [CountsTowardTotal], [Weight], [DimensionKey], [MinValue], [MaxValue], [MinLabel], [MaxLabel]) VALUES (N'8234fef4-042c-4bd8-90e4-ebc000fd7d6f', N'66b17dc9-ecbd-449d-a8fe-c6231a3821e9', N'q3', 3, N'Likert', N'ثبات و هماهنگی گروه برایم مهم است', NULL, 1, 1, 1, N'S', 1, 5, N'کاملاً مخالفم', N'کاملاً موافقم')
GO
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (1, N'بانک ملی ایران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (2, N'بانک سپه')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (3, N'بانک تجارت')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (4, N'بانک ملت')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (5, N'بانک صادرات ایران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (6, N'بانک کشاورزی')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (7, N'بانک مسکن')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (8, N'بانک رفاه کارگران')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (9, N'بانک پارسیان')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (10, N'بانک پاسارگاد')
INSERT [dbo].[Bank] ([BankId], [Title]) VALUES (11, N'پست بانک ایران')
GO
SET IDENTITY_INSERT [dbo].[CenterType] ON 

INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (1, N'دانشگاه')
INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (3, N'سازمان دولتی')
INSERT [dbo].[CenterType] ([CenterTypeId], [Title]) VALUES (2, N'شرکت')
SET IDENTITY_INSERT [dbo].[CenterType] OFF
GO
SET IDENTITY_INSERT [dbo].[CitizenshipReason] ON 

INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (2, N'ازدواج')
INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (3, N'تابعیت اکتسابی')
INSERT [dbo].[CitizenshipReason] ([CitizenshipReasonId], [Title]) VALUES (1, N'تولد')
SET IDENTITY_INSERT [dbo].[CitizenshipReason] OFF
GO
SET IDENTITY_INSERT [dbo].[CooperationType] ON 

INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (2, N'پاره‌وقت')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (3, N'پیمانی')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (1, N'تمام‌وقت')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (4, N'رسمی')
INSERT [dbo].[CooperationType] ([CooperationTypeId], [Title]) VALUES (5, N'قراردادی')
SET IDENTITY_INSERT [dbo].[CooperationType] OFF
GO
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (2, 1, N'سنی')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (1, 1, N'شیعه')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (3, 2, N'ارمنی')
INSERT [dbo].[Denomination] ([DenominationId], [ReligionId], [Title]) VALUES (4, 3, N'کلیمی')
GO

GO
GO
SET IDENTITY_INSERT [dbo].[DocumentType] ON 

INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (4, N'پایان خدمت')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (5, N'رزومه')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (3, N'شناسنامه')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (1, N'عکس پرسنلی')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (8, N'لوگوی دپارتمان')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (6, N'مدرک تحصیلی')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (7, N'مدرک دوره')
INSERT [dbo].[DocumentType] ([DocumentTypeId], [Title]) VALUES (2, N'کارت ملی')
SET IDENTITY_INSERT [dbo].[DocumentType] OFF
GO
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (1, N'زیر دیپلم')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (2, N'دیپلم')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (3, N'کاردانی')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (4, N'کارشناسی')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (5, N'کارشناسی ارشد')
INSERT [dbo].[EducationDegree] ([DegreeId], [Title]) VALUES (6, N'دکتری')
GO
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (1, N'در حال تحصیل')
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (2, N'فارغ‌التحصیل')
INSERT [dbo].[EducationStatus] ([StatusId], [Title]) VALUES (3, N'انصراف')
GO
GO
GO
GO
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (1, N'استعفا')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (2, N'بازنشستگی')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (3, N'پایان قرارداد')
INSERT [dbo].[EmploymentEndReason] ([EndReasonId], [Title]) VALUES (4, N'اخراج')
GO
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (1, 1, N'کفالت پدر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (5, 1, N'کفالت خواهر یا برادر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (2, 1, N'کفالت مادر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (3, 2, N'بیماری')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (7, 2, N'بیماری روانی')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (6, 2, N'نقص عضو')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (4, 3, N'اشتغال به تحصیل')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (12, 3, N'تحصیل در حوزه علمیه')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (11, 4, N'آزاده')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (9, 4, N'برادر شهید')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (10, 4, N'جانباز')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (8, 4, N'فرزند شهید')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (13, 5, N'سن بالاتر از حد مقرر')
INSERT [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId], [Title]) VALUES (14, 6, N'سایر موارد')
GO
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (4, N'ایثارگری')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (2, N'پزشکی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (3, N'تحصیلی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (6, N'سایر')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (5, N'سنی')
INSERT [dbo].[ExemptionType] ([ExemptionTypeId], [Title]) VALUES (1, N'کفالت')
GO
SET IDENTITY_INSERT [dbo].[FileType] ON 

INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (4, N'پایان خدمت')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (5, N'رزومه')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (3, N'شناسنامه')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (1, N'عکس پرسنلی')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (6, N'مدرک تحصیلی')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (7, N'مدرک دوره')
INSERT [dbo].[FileType] ([FileTypeId], [Title]) VALUES (2, N'کارت ملی')
SET IDENTITY_INSERT [dbo].[FileType] OFF
GO
INSERT [dbo].[Gender] ([GenderId], [Title]) VALUES (2, N'زن')
INSERT [dbo].[Gender] ([GenderId], [Title]) VALUES (1, N'مرد')
GO
SET IDENTITY_INSERT [dbo].[Geo] ON 

INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (1, N'/1/', 1, 1, N'ایران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (2, N'/2/', 1, 2, N'افغانستان', NULL, N'AF')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (3, N'/3/', 1, 3, N'عراق', NULL, N'IQ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (4, N'/4/', 1, 4, N'ترکیه', NULL, N'TR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (5, N'/5/', 1, 5, N'آذربایجان', NULL, N'AZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (6, N'/6/', 1, 6, N'ارمنستان', NULL, N'AM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (7, N'/7/', 1, 7, N'ترکمنستان', NULL, N'TM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (8, N'/8/', 1, 8, N'پاکستان', NULL, N'PK')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (9, N'/9/', 1, 9, N'عربستان سعودی', NULL, N'SA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (10, N'/10/', 1, 10, N'امارات متحده عربی', NULL, N'AE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (11, N'/11/', 1, 11, N'قطر', NULL, N'QA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (12, N'/12/', 1, 12, N'کویت', NULL, N'KW')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (13, N'/13/', 1, 13, N'بحرین', NULL, N'BH')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (14, N'/14/', 1, 14, N'عمان', NULL, N'OM')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (15, N'/15/', 1, 15, N'سوریه', NULL, N'SY')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (16, N'/16/', 1, 16, N'لبنان', NULL, N'LB')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (17, N'/17/', 1, 17, N'روسیه', NULL, N'RU')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (18, N'/18/', 1, 18, N'چین', NULL, N'CN')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (19, N'/19/', 1, 19, N'هند', NULL, N'IN')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (20, N'/20/', 1, 20, N'ژاپن', NULL, N'JP')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (21, N'/21/', 1, 21, N'کره جنوبی', NULL, N'KR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (22, N'/22/', 1, 22, N'مالزی', NULL, N'MY')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (23, N'/23/', 1, 23, N'ازبکستان', NULL, N'UZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (24, N'/24/', 1, 24, N'تاجیکستان', NULL, N'TJ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (25, N'/25/', 1, 25, N'قزاقستان', NULL, N'KZ')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (26, N'/26/', 1, 26, N'مصر', NULL, N'EG')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (27, N'/27/', 1, 27, N'آلمان', NULL, N'DE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (28, N'/28/', 1, 28, N'فرانسه', NULL, N'FR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (29, N'/29/', 1, 29, N'انگلستان', NULL, N'GB')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (30, N'/30/', 1, 30, N'ایتالیا', NULL, N'IT')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (31, N'/31/', 1, 31, N'اسپانیا', NULL, N'ES')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (32, N'/32/', 1, 32, N'هلند', NULL, N'NL')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (33, N'/33/', 1, 33, N'سوئد', NULL, N'SE')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (34, N'/34/', 1, 34, N'سوئیس', NULL, N'CH')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (35, N'/35/', 1, 35, N'کانادا', NULL, N'CA')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (36, N'/36/', 1, 36, N'ایالات متحده آمریکا', NULL, N'US')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (37, N'/37/', 1, 37, N'استرالیا', NULL, N'AU')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (38, N'/38/', 1, 38, N'برزیل', NULL, N'BR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (39, N'/1/1/', 2, 1, N'آذربایجان شرقی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (40, N'/1/2/', 2, 2, N'آذربایجان غربی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (41, N'/1/3/', 2, 3, N'اردبیل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (42, N'/1/4/', 2, 4, N'اصفهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (43, N'/1/5/', 2, 5, N'البرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (44, N'/1/6/', 2, 6, N'ایلام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (45, N'/1/7/', 2, 7, N'بوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (46, N'/1/8/', 2, 8, N'تهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (47, N'/1/9/', 2, 9, N'چهارمحال و بختیاری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (48, N'/1/10/', 2, 10, N'خراسان جنوبی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (49, N'/1/11/', 2, 11, N'خراسان رضوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (50, N'/1/12/', 2, 12, N'خراسان شمالی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (51, N'/1/13/', 2, 13, N'خوزستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (52, N'/1/14/', 2, 14, N'زنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (53, N'/1/15/', 2, 15, N'سمنان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (54, N'/1/16/', 2, 16, N'سیستان و بلوچستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (55, N'/1/17/', 2, 17, N'فارس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (56, N'/1/18/', 2, 18, N'قزوین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (57, N'/1/19/', 2, 19, N'قم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (58, N'/1/20/', 2, 20, N'کردستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (59, N'/1/21/', 2, 21, N'کرمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (60, N'/1/22/', 2, 22, N'کرمانشاه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (61, N'/1/23/', 2, 23, N'کهگیلویه و بویراحمد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (62, N'/1/24/', 2, 24, N'گلستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (63, N'/1/25/', 2, 25, N'گیلان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (64, N'/1/26/', 2, 26, N'لرستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (65, N'/1/27/', 2, 27, N'مازندران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (66, N'/1/28/', 2, 28, N'مرکزی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (67, N'/1/29/', 2, 29, N'هرمزگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (68, N'/1/30/', 2, 30, N'همدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (69, N'/1/31/', 2, 31, N'یزد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (70, N'/1/1/1/', 3, 1, N'تبریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (71, N'/1/1/2/', 3, 2, N'مراغه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (72, N'/1/1/3/', 3, 3, N'مرند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (73, N'/1/1/4/', 3, 4, N'اهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (74, N'/1/1/5/', 3, 5, N'میانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (75, N'/1/1/6/', 3, 6, N'سراب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (76, N'/1/1/7/', 3, 7, N'بناب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (77, N'/1/1/8/', 3, 8, N'شبستر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (78, N'/1/2/1/', 3, 9, N'ارومیه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (79, N'/1/2/2/', 3, 10, N'خوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (80, N'/1/2/3/', 3, 11, N'مهاباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (81, N'/1/2/4/', 3, 12, N'بوکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (82, N'/1/2/5/', 3, 13, N'میاندوآب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (83, N'/1/2/6/', 3, 14, N'سلماس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (84, N'/1/2/7/', 3, 15, N'پیرانشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (85, N'/1/2/8/', 3, 16, N'نقده', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (86, N'/1/3/1/', 3, 17, N'اردبیل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (87, N'/1/3/2/', 3, 18, N'پارس‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (88, N'/1/3/3/', 3, 19, N'مشگین‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (89, N'/1/3/4/', 3, 20, N'خلخال', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (90, N'/1/3/5/', 3, 21, N'گرمی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (91, N'/1/4/1/', 3, 22, N'اصفهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (92, N'/1/4/2/', 3, 23, N'کاشان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (93, N'/1/4/3/', 3, 24, N'خمینی‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (94, N'/1/4/4/', 3, 25, N'نجف‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (95, N'/1/4/5/', 3, 26, N'شاهین‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (96, N'/1/4/6/', 3, 27, N'شهرضا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (97, N'/1/4/7/', 3, 28, N'فلاورجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (98, N'/1/4/8/', 3, 29, N'گلپایگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (99, N'/1/4/9/', 3, 30, N'نطنز', NULL, N'IR')
GO
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (100, N'/1/5/1/', 3, 31, N'کرج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (101, N'/1/5/2/', 3, 32, N'نظرآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (102, N'/1/5/3/', 3, 33, N'فردیس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (103, N'/1/5/4/', 3, 34, N'محمدشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (104, N'/1/5/5/', 3, 35, N'ساوجبلاغ', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (105, N'/1/5/6/', 3, 36, N'اشتهارد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (106, N'/1/6/1/', 3, 37, N'ایلام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (107, N'/1/6/2/', 3, 38, N'دهلران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (108, N'/1/6/3/', 3, 39, N'آبدانان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (109, N'/1/6/4/', 3, 40, N'مهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (110, N'/1/6/5/', 3, 41, N'دره‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (111, N'/1/7/1/', 3, 42, N'بوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (112, N'/1/7/2/', 3, 43, N'برازجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (113, N'/1/7/3/', 3, 44, N'گناوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (114, N'/1/7/4/', 3, 45, N'کنگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (115, N'/1/7/5/', 3, 46, N'جم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (116, N'/1/7/6/', 3, 47, N'عسلویه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (117, N'/1/8/1/', 3, 48, N'تهران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (118, N'/1/8/2/', 3, 49, N'شهریار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (119, N'/1/8/3/', 3, 50, N'اسلامشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (120, N'/1/8/4/', 3, 51, N'ورامین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (121, N'/1/8/5/', 3, 52, N'پاکدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (122, N'/1/8/6/', 3, 53, N'قدس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (123, N'/1/8/7/', 3, 54, N'ری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (124, N'/1/8/8/', 3, 55, N'دماوند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (125, N'/1/8/9/', 3, 56, N'پردیس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (126, N'/1/8/10/', 3, 57, N'ملارد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (127, N'/1/8/11/', 3, 58, N'بهارستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (128, N'/1/9/1/', 3, 59, N'شهرکرد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (129, N'/1/9/2/', 3, 60, N'بروجن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (130, N'/1/9/3/', 3, 61, N'فارسان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (131, N'/1/9/4/', 3, 62, N'لردگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (132, N'/1/9/5/', 3, 63, N'فرخ‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (133, N'/1/10/1/', 3, 64, N'بیرجند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (134, N'/1/10/2/', 3, 65, N'قائنات', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (135, N'/1/10/3/', 3, 66, N'طبس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (136, N'/1/10/4/', 3, 67, N'فردوس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (137, N'/1/10/5/', 3, 68, N'نهبندان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (138, N'/1/11/1/', 3, 69, N'مشهد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (139, N'/1/11/2/', 3, 70, N'نیشابور', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (140, N'/1/11/3/', 3, 71, N'سبزوار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (141, N'/1/11/4/', 3, 72, N'تربت حیدریه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (142, N'/1/11/5/', 3, 73, N'قوچان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (143, N'/1/11/6/', 3, 74, N'کاشمر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (144, N'/1/11/7/', 3, 75, N'گناباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (145, N'/1/11/8/', 3, 76, N'تربت جام', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (146, N'/1/12/1/', 3, 77, N'بجنورد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (147, N'/1/12/2/', 3, 78, N'شیروان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (148, N'/1/12/3/', 3, 79, N'اسفراین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (149, N'/1/12/4/', 3, 80, N'آشخانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (150, N'/1/12/5/', 3, 81, N'جاجرم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (151, N'/1/13/1/', 3, 82, N'اهواز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (152, N'/1/13/2/', 3, 83, N'آبادان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (153, N'/1/13/3/', 3, 84, N'خرمشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (154, N'/1/13/4/', 3, 85, N'دزفول', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (155, N'/1/13/5/', 3, 86, N'اندیمشک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (156, N'/1/13/6/', 3, 87, N'ماهشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (157, N'/1/13/7/', 3, 88, N'شوشتر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (158, N'/1/13/8/', 3, 89, N'بهبهان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (159, N'/1/13/9/', 3, 90, N'ایذه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (160, N'/1/13/10/', 3, 91, N'مسجد سلیمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (161, N'/1/14/1/', 3, 92, N'زنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (162, N'/1/14/2/', 3, 93, N'ابهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (163, N'/1/14/3/', 3, 94, N'خرمدره', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (164, N'/1/14/4/', 3, 95, N'قیدار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (165, N'/1/14/5/', 3, 96, N'خدابنده', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (166, N'/1/15/1/', 3, 97, N'سمنان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (167, N'/1/15/2/', 3, 98, N'شاهرود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (168, N'/1/15/3/', 3, 99, N'دامغان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (169, N'/1/15/4/', 3, 100, N'گرمسار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (170, N'/1/15/5/', 3, 101, N'مهدی‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (171, N'/1/16/1/', 3, 102, N'زاهدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (172, N'/1/16/2/', 3, 103, N'چابهار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (173, N'/1/16/3/', 3, 104, N'ایرانشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (174, N'/1/16/4/', 3, 105, N'زابل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (175, N'/1/16/5/', 3, 106, N'سراوان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (176, N'/1/16/6/', 3, 107, N'خاش', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (177, N'/1/16/7/', 3, 108, N'کنارک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (178, N'/1/17/1/', 3, 109, N'شیراز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (179, N'/1/17/2/', 3, 110, N'مرودشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (180, N'/1/17/3/', 3, 111, N'جهرم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (181, N'/1/17/4/', 3, 112, N'فسا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (182, N'/1/17/5/', 3, 113, N'کازرون', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (183, N'/1/17/6/', 3, 114, N'لار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (184, N'/1/17/7/', 3, 115, N'داراب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (185, N'/1/17/8/', 3, 116, N'فیروزآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (186, N'/1/17/9/', 3, 117, N'نی‌ریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (187, N'/1/18/1/', 3, 118, N'قزوین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (188, N'/1/18/2/', 3, 119, N'البرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (189, N'/1/18/3/', 3, 120, N'تاکستان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (190, N'/1/18/4/', 3, 121, N'بوئین‌زهرا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (191, N'/1/18/5/', 3, 122, N'آبیک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (192, N'/1/19/1/', 3, 123, N'قم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (193, N'/1/20/1/', 3, 124, N'سنندج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (194, N'/1/20/2/', 3, 125, N'سقز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (195, N'/1/20/3/', 3, 126, N'بانه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (196, N'/1/20/4/', 3, 127, N'مریوان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (197, N'/1/20/5/', 3, 128, N'قروه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (198, N'/1/20/6/', 3, 129, N'بیجار', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (199, N'/1/20/7/', 3, 130, N'کامیاران', NULL, N'IR')
GO
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (200, N'/1/21/1/', 3, 131, N'کرمان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (201, N'/1/21/2/', 3, 132, N'رفسنجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (202, N'/1/21/3/', 3, 133, N'سیرجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (203, N'/1/21/4/', 3, 134, N'جیرفت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (204, N'/1/21/5/', 3, 135, N'بم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (205, N'/1/21/6/', 3, 136, N'زرند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (206, N'/1/21/7/', 3, 137, N'کهنوج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (207, N'/1/22/1/', 3, 138, N'کرمانشاه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (208, N'/1/22/2/', 3, 139, N'اسلام‌آباد غرب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (209, N'/1/22/3/', 3, 140, N'سرپل ذهاب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (210, N'/1/22/4/', 3, 141, N'کنگاور', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (211, N'/1/22/5/', 3, 142, N'هرسین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (212, N'/1/22/6/', 3, 143, N'سنقر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (213, N'/1/22/7/', 3, 144, N'پاوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (214, N'/1/23/1/', 3, 145, N'یاسوج', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (215, N'/1/23/2/', 3, 146, N'گچساران', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (216, N'/1/23/3/', 3, 147, N'دهدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (217, N'/1/23/4/', 3, 148, N'دوگنبدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (218, N'/1/23/5/', 3, 149, N'سی‌سخت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (219, N'/1/24/1/', 3, 150, N'گرگان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (220, N'/1/24/2/', 3, 151, N'گنبد کاووس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (221, N'/1/24/3/', 3, 152, N'علی‌آباد کتول', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (222, N'/1/24/4/', 3, 153, N'آق‌قلا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (223, N'/1/24/5/', 3, 154, N'بندر ترکمن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (224, N'/1/24/6/', 3, 155, N'کردکوی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (225, N'/1/24/7/', 3, 156, N'مینودشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (226, N'/1/25/1/', 3, 157, N'رشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (227, N'/1/25/2/', 3, 158, N'بندر انزلی', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (228, N'/1/25/3/', 3, 159, N'لاهیجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (229, N'/1/25/4/', 3, 160, N'لنگرود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (230, N'/1/25/5/', 3, 161, N'رودسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (231, N'/1/25/6/', 3, 162, N'آستارا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (232, N'/1/25/7/', 3, 163, N'فومن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (233, N'/1/25/8/', 3, 164, N'صومعه‌سرا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (234, N'/1/26/1/', 3, 165, N'خرم‌آباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (235, N'/1/26/2/', 3, 166, N'بروجرد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (236, N'/1/26/3/', 3, 167, N'دورود', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (237, N'/1/26/4/', 3, 168, N'الیگودرز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (238, N'/1/26/5/', 3, 169, N'کوهدشت', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (239, N'/1/26/6/', 3, 170, N'ازنا', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (240, N'/1/26/7/', 3, 171, N'نورآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (241, N'/1/27/1/', 3, 172, N'ساری', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (242, N'/1/27/2/', 3, 173, N'بابل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (243, N'/1/27/3/', 3, 174, N'آمل', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (244, N'/1/27/4/', 3, 175, N'قائم‌شهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (245, N'/1/27/5/', 3, 176, N'بابلسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (246, N'/1/27/6/', 3, 177, N'نوشهر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (247, N'/1/27/7/', 3, 178, N'چالوس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (248, N'/1/27/8/', 3, 179, N'تنکابن', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (249, N'/1/27/9/', 3, 180, N'رامسر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (250, N'/1/28/1/', 3, 181, N'اراک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (251, N'/1/28/2/', 3, 182, N'ساوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (252, N'/1/28/3/', 3, 183, N'خمین', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (253, N'/1/28/4/', 3, 184, N'محلات', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (254, N'/1/28/5/', 3, 185, N'شازند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (255, N'/1/28/6/', 3, 186, N'دلیجان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (256, N'/1/29/1/', 3, 187, N'بندرعباس', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (257, N'/1/29/2/', 3, 188, N'میناب', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (258, N'/1/29/3/', 3, 189, N'قشم', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (259, N'/1/29/4/', 3, 190, N'بندر لنگه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (260, N'/1/29/5/', 3, 191, N'کیش', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (261, N'/1/29/6/', 3, 192, N'بستک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (262, N'/1/29/7/', 3, 193, N'جاسک', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (263, N'/1/30/1/', 3, 194, N'همدان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (264, N'/1/30/2/', 3, 195, N'ملایر', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (265, N'/1/30/3/', 3, 196, N'نهاوند', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (266, N'/1/30/4/', 3, 197, N'تویسرکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (267, N'/1/30/5/', 3, 198, N'اسدآباد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (268, N'/1/30/6/', 3, 199, N'کبودرآهنگ', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (269, N'/1/31/1/', 3, 200, N'یزد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (270, N'/1/31/2/', 3, 201, N'میبد', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (271, N'/1/31/3/', 3, 202, N'اردکان', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (272, N'/1/31/4/', 3, 203, N'ابرکوه', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (273, N'/1/31/5/', 3, 204, N'مهریز', NULL, N'IR')
INSERT [dbo].[Geo] ([GeoId], [Node], [GeoTypeId], [SourceId], [Name], [NativeName], [CountryCode]) VALUES (274, N'/1/31/6/', 3, 205, N'بافق', NULL, N'IR')
SET IDENTITY_INSERT [dbo].[Geo] OFF
GO
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (2, N'استان')
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (3, N'شهر')
INSERT [dbo].[GeoType] ([GeoTypeId], [Title]) VALUES (1, N'کشور')
GO
SET IDENTITY_INSERT [dbo].[HiringResult] ON 

INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (1, N'پذیرفته')
INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (3, N'در انتظار')
INSERT [dbo].[HiringResult] ([HiringResultId], [Title]) VALUES (2, N'رد شده')
SET IDENTITY_INSERT [dbo].[HiringResult] OFF
GO
SET IDENTITY_INSERT [dbo].[InsuranceType] ON 

INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (2, N'بیمه سلامت')
INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (1, N'تامین اجتماعی')
INSERT [dbo].[InsuranceType] ([InsuranceTypeId], [Title]) VALUES (3, N'خدمات درمانی نیروهای مسلح')
SET IDENTITY_INSERT [dbo].[InsuranceType] OFF
GO
SET IDENTITY_INSERT [dbo].[InterestLevel] ON 

INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (3, N'زیاد')
INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (2, N'متوسط')
INSERT [dbo].[InterestLevel] ([InterestLevelId], [Title]) VALUES (1, N'کم')
SET IDENTITY_INSERT [dbo].[InterestLevel] OFF
GO
SET IDENTITY_INSERT [dbo].[Language] ON 

INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (7, N'آلمانی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (2, N'انگلیسی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (4, N'ترکی آذربایجانی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (3, N'عربی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (1, N'فارسی')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (6, N'فرانسه')
INSERT [dbo].[Language] ([LanguageId], [Title]) VALUES (5, N'کردی')
SET IDENTITY_INSERT [dbo].[Language] OFF
GO
INSERT [dbo].[MaritalStatus] ([MaritalStatusId], [Title]) VALUES (2, N'متأهل')
INSERT [dbo].[MaritalStatus] ([MaritalStatusId], [Title]) VALUES (1, N'مجرد')
GO
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (2, N'پایان خدمت')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (3, N'در حال خدمت')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (4, N'مشمول')
INSERT [dbo].[MilitaryStatus] ([MilitaryStatusId], [Title]) VALUES (1, N'معاف')
GO
GO
INSERT [dbo].[PhoneStatus] ([PhoneStatusId], [Title]) VALUES (1, N'فعال')
INSERT [dbo].[PhoneStatus] ([PhoneStatusId], [Title]) VALUES (2, N'غیرفعال')
GO
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (1, N'همراه')
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (2, N'ثابت')
INSERT [dbo].[PhoneType] ([PhoneTypeId], [Title]) VALUES (3, N'اداری')
GO
SET IDENTITY_INSERT [dbo].[RecordType] ON 

INSERT [dbo].[RecordType] ([RecordTypeId], [Title]) VALUES (2, N'برائت')
INSERT [dbo].[RecordType] ([RecordTypeId], [Title]) VALUES (1, N'محکومیت')
SET IDENTITY_INSERT [dbo].[RecordType] OFF
GO
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (1, N'اسلام')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (4, N'زرتشتی')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (2, N'مسیحیت')
INSERT [dbo].[Religion] ([ReligionId], [Title]) VALUES (3, N'یهودیت')
GO
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (1, N'Admin')
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (2, N'HR')
INSERT [dbo].[Role] ([RoleId], [Name]) VALUES (3, N'Viewer')
GO
SET IDENTITY_INSERT [dbo].[SacrificeRelationship] ON 

INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (2, N'پدر')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (1, N'خود فرد')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (5, N'فرزند')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (3, N'مادر')
INSERT [dbo].[SacrificeRelationship] ([SacrificeRelationshipId], [Title]) VALUES (4, N'همسر')
SET IDENTITY_INSERT [dbo].[SacrificeRelationship] OFF
GO
SET IDENTITY_INSERT [dbo].[SacrificeType] ON 

INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (2, N'آزاده')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (1, N'جانباز')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (4, N'رزمنده')
INSERT [dbo].[SacrificeType] ([SacrificeTypeId], [Title]) VALUES (3, N'شهید')
SET IDENTITY_INSERT [dbo].[SacrificeType] OFF
GO
SET IDENTITY_INSERT [dbo].[SectorType] ON 

INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (2, N'خصوصی')
INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (1, N'دولتی')
INSERT [dbo].[SectorType] ([SectorTypeId], [Title]) VALUES (3, N'عمومی غیردولتی')
SET IDENTITY_INSERT [dbo].[SectorType] OFF
GO
SET IDENTITY_INSERT [dbo].[SkillLevel] ON 

INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (3, N'پیشرفته')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (4, N'حرفه‌ای')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (2, N'متوسط')
INSERT [dbo].[SkillLevel] ([SkillLevelId], [Title]) VALUES (1, N'مقدماتی')
SET IDENTITY_INSERT [dbo].[SkillLevel] OFF
GO
SET IDENTITY_INSERT [dbo].[Software] ON 

INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (7, N'AutoCAD')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (9, N'Illustrator')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (14, N'MATLAB')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (5, N'Microsoft Access')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (2, N'Microsoft Excel')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (4, N'Microsoft Outlook')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (3, N'Microsoft PowerPoint')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (6, N'Microsoft Project')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (1, N'Microsoft Word')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (8, N'Photoshop')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (12, N'Power BI')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (13, N'SPSS')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (10, N'SQL Server')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (11, N'Visual Studio')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (17, N'راهکاران')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (15, N'سپیدار')
INSERT [dbo].[Software] ([SoftwareId], [Title]) VALUES (16, N'هلو')
SET IDENTITY_INSERT [dbo].[Software] OFF
GO
SET IDENTITY_INSERT [dbo].[TransportType] ON 

INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (3, N'دریایی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (4, N'ریلی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (2, N'زمینی')
INSERT [dbo].[TransportType] ([TransportTypeId], [Title]) VALUES (1, N'هوایی')
SET IDENTITY_INSERT [dbo].[TransportType] OFF
GO
SET IDENTITY_INSERT [dbo].[TravelReason] ON 

INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (3, N'تحصیلی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (4, N'درمانی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (5, N'زیارتی')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (1, N'گردشگری')
INSERT [dbo].[TravelReason] ([TravelReasonId], [Title]) VALUES (2, N'کاری')
SET IDENTITY_INSERT [dbo].[TravelReason] OFF
GO
GO
/* --- PART 2C: Indexes, Unique/Default/Foreign-Key/Check Constraints (verbatim from HR/DB/DbScript.sql) --- */
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_Ability_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Ability_Title] ON [dbo].[Ability]
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ReturnReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AbroadReason] ADD  CONSTRAINT [UQ_ReturnReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_AmountUnit_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AmountUnit] ADD  CONSTRAINT [UQ_AmountUnit_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_AppUser_Username]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [UQ_AppUser_Username] UNIQUE NONCLUSTERED 
(
	[Username] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Assessment_Code]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [UQ_Assessment_Code] UNIQUE NONCLUSTERED 
(
	[Code] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
ALTER TABLE [dbo].[Assessment]  WITH CHECK ADD  CONSTRAINT [CK_Assessment_LevelComparisonBasis] CHECK  (([LevelComparisonBasis]=N'RoundedScore' OR [LevelComparisonBasis]=N'UnroundedScore'))
GO
ALTER TABLE [dbo].[Assessment] CHECK CONSTRAINT [CK_Assessment_LevelComparisonBasis]
GO
/****** Object:  Index [UQ_AssessmentAssignment_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[AssessmentAssignment] ADD  CONSTRAINT [UQ_AssessmentAssignment_Employee] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[AssessmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_BankAccount_Bank_AccountNumber]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [UQ_BankAccount_Bank_AccountNumber] UNIQUE NONCLUSTERED 
(
	[AccountNumber] ASC,
	[BankId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_BankAccount_Sheba]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [UQ_BankAccount_Sheba] UNIQUE NONCLUSTERED 
(
	[Sheba] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_BankAccount_CardNumber]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_BankAccount_CardNumber] ON [dbo].[BankAccount]
(
	[CardNumber] ASC
)
WHERE ([CardNumber] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CenterType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CenterType] ADD  CONSTRAINT [UQ_CenterType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_Citizenship_Employee_Country]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Citizenship_Employee_Country] ON [dbo].[Citizenship]
(
	[EmployeeId] ASC,
	[CountryId] ASC
)
WHERE ([EmployeeId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_Citizenship_Related_Country]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_Citizenship_Related_Country] ON [dbo].[Citizenship]
(
	[RelatedPersonId] ASC,
	[CountryId] ASC
)
WHERE ([RelatedPersonId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CitizenshipReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CitizenshipReason] ADD  CONSTRAINT [UQ_CitizenshipReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_CooperationType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[CooperationType] ADD  CONSTRAINT [UQ_CooperationType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Denomination_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Denomination] ADD  CONSTRAINT [UQ_Denomination_Title] UNIQUE NONCLUSTERED 
(
	[ReligionId] ASC,
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Denomination_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Denomination] ADD  CONSTRAINT [UQ_Denomination_Type] UNIQUE NONCLUSTERED 
(
	[DenominationId] ASC,
	[ReligionId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Department_Title_Parent]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Department] ADD  CONSTRAINT [UQ_Department_Title_Parent] UNIQUE NONCLUSTERED 
(
	[Title] ASC,
	[ParentDepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_Document_Department]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Department] ON [dbo].[Document]
(
	[DepartmentId] ASC
)
WHERE ([DepartmentId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_Document_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Employee] ON [dbo].[Document]
(
	[EmployeeId] ASC
)
WHERE ([EmployeeId] IS NOT NULL)
WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [IX_Document_Sha256]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_Document_Sha256] ON [dbo].[Document]
(
	[Sha256] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_DocumentType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[DocumentType] ADD  CONSTRAINT [UQ_DocumentType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Employee_NationalCode]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UQ_Employee_NationalCode] ON [dbo].[Employee]
(
	[NationalCode] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeLanguage_Employee_Language]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeLanguage] ADD  CONSTRAINT [UQ_EmployeeLanguage_Employee_Language] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[LanguageId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UX_EmployeeSelfAssessment_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_EmployeeSelfAssessment_Employee] ON [dbo].[EmployeeSelfAssessment]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeSoftware_Employee_Software]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSoftware] ADD  CONSTRAINT [UQ_EmployeeSoftware_Employee_Software] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[SoftwareId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_EmployeeSupplement_EmployeeId]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [UQ_EmployeeSupplement_EmployeeId] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_EmployeeSupplement_PersonnelCode]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [UQ_EmployeeSupplement_PersonnelCode] UNIQUE NONCLUSTERED 
(
	[PersonnelCode] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_EmployeeSupplement_DepartmentId]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_EmployeeSupplement_DepartmentId] ON [dbo].[EmployeeSupplement]
(
	[DepartmentId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ExemptionReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionReason] ADD  CONSTRAINT [UQ_ExemptionReason_Title] UNIQUE NONCLUSTERED 
(
	[ExemptionTypeId] ASC,
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_ExemptionReason_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionReason] ADD  CONSTRAINT [UQ_ExemptionReason_Type] UNIQUE NONCLUSTERED 
(
	[ExemptionReasonId] ASC,
	[ExemptionTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_ExemptionType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[ExemptionType] ADD  CONSTRAINT [UQ_ExemptionType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_FileType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[FileType] ADD  CONSTRAINT [UQ_FileType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Gender_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Gender] ADD  CONSTRAINT [UQ_Gender_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Id_Type]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Id_Type] UNIQUE NONCLUSTERED 
(
	[GeoId] ASC,
	[GeoTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Node]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Node] UNIQUE NONCLUSTERED 
(
	[Node] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_Geo_Type_Source]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Geo] ADD  CONSTRAINT [UQ_Geo_Type_Source] UNIQUE NONCLUSTERED 
(
	[GeoTypeId] ASC,
	[SourceId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_GeoType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[GeoType] ADD  CONSTRAINT [UQ_GeoType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_HiringResult_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[HiringResult] ADD  CONSTRAINT [UQ_HiringResult_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_InsuranceType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[InsuranceType] ADD  CONSTRAINT [UQ_InsuranceType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UX_InterestLevel_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE UNIQUE NONCLUSTERED INDEX [UX_InterestLevel_Title] ON [dbo].[InterestLevel]
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_InterviewRecord_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_InterviewRecord_Employee] ON [dbo].[InterviewRecord]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Language_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Language] ADD  CONSTRAINT [UQ_Language_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [IX_LeaveRecord_Employee]    Script Date: 11/19/2026 12:00:42 AM ******/
CREATE NONCLUSTERED INDEX [IX_LeaveRecord_Employee] ON [dbo].[LeaveRecord]
(
	[EmployeeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_MaritalStatus_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[MaritalStatus] ADD  CONSTRAINT [UQ_MaritalStatus_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_MilitaryStatus_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[MilitaryStatus] ADD  CONSTRAINT [UQ_MilitaryStatus_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_RecordType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[RecordType] ADD  CONSTRAINT [UQ_RecordType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Religion_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Religion] ADD  CONSTRAINT [UQ_Religion_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Role_Name]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Role] ADD  CONSTRAINT [UQ_Role_Name] UNIQUE NONCLUSTERED 
(
	[Name] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
/****** Object:  Index [UQ_SacrificeRecord]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeRecord] ADD  CONSTRAINT [UQ_SacrificeRecord] UNIQUE NONCLUSTERED 
(
	[EmployeeId] ASC,
	[SacrificeRelationshipId] ASC,
	[SacrificeTypeId] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SacrificeRelationship_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeRelationship] ADD  CONSTRAINT [UQ_SacrificeRelationship_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SacrificeType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SacrificeType] ADD  CONSTRAINT [UQ_SacrificeType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_SectorType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SectorType] ADD  CONSTRAINT [UQ_SectorType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_LanguageLevel_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[SkillLevel] ADD  CONSTRAINT [UQ_LanguageLevel_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_Software_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[Software] ADD  CONSTRAINT [UQ_Software_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_TransportType_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[TransportType] ADD  CONSTRAINT [UQ_TransportType_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
SET ANSI_PADDING ON
GO
/****** Object:  Index [UQ_TravelReason_Title]    Script Date: 11/19/2026 12:00:42 AM ******/
ALTER TABLE [dbo].[TravelReason] ADD  CONSTRAINT [UQ_TravelReason_Title] UNIQUE NONCLUSTERED 
(
	[Title] ASC
)WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
GO
ALTER TABLE [dbo].[Address] ADD  CONSTRAINT [DF_Address_AddressId]  DEFAULT (newsequentialid()) FOR [AddressId]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_IsActive]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_Failed]  DEFAULT ((0)) FOR [FailedAttemptCount]
GO
ALTER TABLE [dbo].[AppUser] ADD  CONSTRAINT [DF_AppUser_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Normalize]  DEFAULT ((1)) FOR [NormalizeTo100]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Minutes]  DEFAULT ((0)) FOR [EstimatedMinutes]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Page]  DEFAULT ((2)) FOR [QuestionsPerPage]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_Active]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[Assessment] ADD  CONSTRAINT [DF_Assessment_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[AssessmentAssignment] ADD  CONSTRAINT [DF_AssessmentAssignment_AssignedAt]  DEFAULT (sysutcdatetime()) FOR [AssignedAt]
GO
ALTER TABLE [dbo].[BankAccount] ADD  CONSTRAINT [DF_BankAccount_BankAccountId]  DEFAULT (newsequentialid()) FOR [BankAccountId]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT ('2014-01-01 12:01:01') FOR [created_at]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[cities] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Citizenship] ADD  CONSTRAINT [DF_Citizenship_CitizenshipId]  DEFAULT (newsequentialid()) FOR [CitizenshipId]
GO
ALTER TABLE [dbo].[countries] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[countries] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Department] ADD  CONSTRAINT [DF_Department_IsActive]  DEFAULT ((1)) FOR [IsActive]
GO
ALTER TABLE [dbo].[DepartmentOffice] ADD  CONSTRAINT [DF_DepartmentOffice_Id]  DEFAULT (newsequentialid()) FOR [OfficeId]
GO
ALTER TABLE [dbo].[Document] ADD  CONSTRAINT [DF_Document_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[Document] ADD  CONSTRAINT [DF_Document_IsDeleted]  DEFAULT ((0)) FOR [IsDeleted]
GO
ALTER TABLE [dbo].[Education] ADD  CONSTRAINT [DF_Education_EducationId]  DEFAULT (newsequentialid()) FOR [EducationId]
GO
ALTER TABLE [dbo].[Employee] ADD  CONSTRAINT [DF_Employee_EmployeeId]  DEFAULT (newsequentialid()) FOR [EmployeeId]
GO
ALTER TABLE [dbo].[Employee] ADD  CONSTRAINT [DF_Employee_IsDeleted]  DEFAULT ((0)) FOR [IsDeleted]
GO
ALTER TABLE [dbo].[EmployeeSupplement] ADD  CONSTRAINT [DF_EmployeeSupplement_EmployeeSupplementId]  DEFAULT (newsequentialid()) FOR [EmployeeSupplementId]
GO
ALTER TABLE [dbo].[ForeignRelative] ADD  CONSTRAINT [DF_ForeignRelative_ForeignRelativeId]  DEFAULT (newsequentialid()) FOR [ForeignRelativeId]
GO
ALTER TABLE [dbo].[ForeignTravel] ADD  CONSTRAINT [DF_ForeignTravel_ForeignTravelId]  DEFAULT (newsequentialid()) FOR [ForeignTravelId]
GO
ALTER TABLE [dbo].[HiringRecord] ADD  CONSTRAINT [DF_HiringRecord_HiringRecordId]  DEFAULT (newsequentialid()) FOR [HiringRecordId]
GO
ALTER TABLE [dbo].[LeaveRecord] ADD  CONSTRAINT [DF_LeaveRecord_IsCancelled]  DEFAULT ((0)) FOR [IsCancelled]
GO
ALTER TABLE [dbo].[LeaveRecord] ADD  CONSTRAINT [DF_LeaveRecord_CreatedAt]  DEFAULT (sysutcdatetime()) FOR [CreatedAt]
GO
ALTER TABLE [dbo].[OrganizationCooperation] ADD  CONSTRAINT [DF_OrganizationCooperation_OrganizationCooperationId]  DEFAULT (newsequentialid()) FOR [OrganizationCooperationId]
GO
ALTER TABLE [dbo].[OtherActivity] ADD  CONSTRAINT [DF_OtherActivity_OtherActivityId]  DEFAULT (newsequentialid()) FOR [OtherActivityId]
GO
ALTER TABLE [dbo].[PersonFile] ADD  CONSTRAINT [DF_PersonFile_PersonFileId]  DEFAULT (newsequentialid()) FOR [PersonFileId]
GO
ALTER TABLE [dbo].[regions] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[regions] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[RelatedPerson] ADD  CONSTRAINT [DF_RelatedPerson_RelatedPersonId]  DEFAULT (newsequentialid()) FOR [RelatedPersonId]
GO
ALTER TABLE [dbo].[RelatedPerson] ADD  CONSTRAINT [DF_RelatedPerson_PersonRole]  DEFAULT ((0)) FOR [PersonRole]
GO
ALTER TABLE [dbo].[SacrificeRecord] ADD  CONSTRAINT [DF_SacrificeRecord_SacrificeRecordId]  DEFAULT (newsequentialid()) FOR [SacrificeRecordId]
GO
ALTER TABLE [dbo].[states] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[states] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[subregions] ADD  DEFAULT (getdate()) FOR [updated_at]
GO
ALTER TABLE [dbo].[subregions] ADD  DEFAULT ((1)) FOR [flag]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [FK_Address_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [FK_Address_Employee]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [FK_Address_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [FK_Address_RelatedPerson]
GO
ALTER TABLE [dbo].[AppUser]  WITH CHECK ADD  CONSTRAINT [FK_AppUser_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE SET NULL
GO
ALTER TABLE [dbo].[AppUser] CHECK CONSTRAINT [FK_AppUser_Employee]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Attempt] FOREIGN KEY([AttemptId])
REFERENCES [dbo].[AssessmentAttempt] ([AttemptId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Attempt]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Option] FOREIGN KEY([OptionId])
REFERENCES [dbo].[AssessmentOption] ([OptionId])
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Option]
GO
ALTER TABLE [dbo].[AssessmentAnswer]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAnswer_Question] FOREIGN KEY([QuestionId])
REFERENCES [dbo].[AssessmentQuestion] ([QuestionId])
GO
ALTER TABLE [dbo].[AssessmentAnswer] CHECK CONSTRAINT [FK_AssessmentAnswer_Question]
GO
ALTER TABLE [dbo].[AssessmentAssignment]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAssignment_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAssignment] CHECK CONSTRAINT [FK_AssessmentAssignment_Assessment]
GO
ALTER TABLE [dbo].[AssessmentAssignment]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAssignment_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAssignment] CHECK CONSTRAINT [FK_AssessmentAssignment_Employee]
GO
ALTER TABLE [dbo].[AssessmentAttempt]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAttempt_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
GO
ALTER TABLE [dbo].[AssessmentAttempt] CHECK CONSTRAINT [FK_AssessmentAttempt_Assessment]
GO
ALTER TABLE [dbo].[AssessmentAttempt]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentAttempt_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentAttempt] CHECK CONSTRAINT [FK_AssessmentAttempt_Employee]
GO
ALTER TABLE [dbo].[AssessmentDimension]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentDimension_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentDimension] CHECK CONSTRAINT [FK_AssessmentDimension_Assessment]
GO
ALTER TABLE [dbo].[AssessmentLevel]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentLevel_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentLevel] CHECK CONSTRAINT [FK_AssessmentLevel_Assessment]
GO
ALTER TABLE [dbo].[AssessmentOption]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentOption_Question] FOREIGN KEY([QuestionId])
REFERENCES [dbo].[AssessmentQuestion] ([QuestionId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentOption] CHECK CONSTRAINT [FK_AssessmentOption_Question]
GO
ALTER TABLE [dbo].[AssessmentQuestion]  WITH CHECK ADD  CONSTRAINT [FK_AssessmentQuestion_Assessment] FOREIGN KEY([AssessmentId])
REFERENCES [dbo].[Assessment] ([AssessmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[AssessmentQuestion] CHECK CONSTRAINT [FK_AssessmentQuestion_Assessment]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_Employee]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_RecordType] FOREIGN KEY([RecordTypeId])
REFERENCES [dbo].[RecordType] ([RecordTypeId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_RecordType]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [FK_BackgroundRecord_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [FK_BackgroundRecord_RelatedPerson]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_AccountType] FOREIGN KEY([AccountTypeId])
REFERENCES [dbo].[AccountTypeBank] ([AccountTypeId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_AccountType]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_Bank] FOREIGN KEY([BankId])
REFERENCES [dbo].[Bank] ([BankId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_Bank]
GO
ALTER TABLE [dbo].[BankAccount]  WITH CHECK ADD  CONSTRAINT [FK_BankAccount_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[BankAccount] CHECK CONSTRAINT [FK_BankAccount_Employee]
GO
ALTER TABLE [dbo].[cities]  WITH CHECK ADD  CONSTRAINT [FK_cities_countries] FOREIGN KEY([country_id])
REFERENCES [dbo].[countries] ([id])
GO
ALTER TABLE [dbo].[cities] CHECK CONSTRAINT [FK_cities_countries]
GO
ALTER TABLE [dbo].[cities]  WITH CHECK ADD  CONSTRAINT [FK_cities_states] FOREIGN KEY([state_id])
REFERENCES [dbo].[states] ([id])
GO
ALTER TABLE [dbo].[cities] CHECK CONSTRAINT [FK_cities_states]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_CitizenshipReason] FOREIGN KEY([CitizenshipReasonId])
REFERENCES [dbo].[CitizenshipReason] ([CitizenshipReasonId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_CitizenshipReason]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_Employee]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_Geo] FOREIGN KEY([CountryId])
REFERENCES [dbo].[Geo] ([GeoId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_Geo]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [FK_Citizenship_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [FK_Citizenship_RelatedPerson]
GO
ALTER TABLE [dbo].[countries]  WITH CHECK ADD  CONSTRAINT [FK_countries_regions] FOREIGN KEY([region_id])
REFERENCES [dbo].[regions] ([id])
GO
ALTER TABLE [dbo].[countries] CHECK CONSTRAINT [FK_countries_regions]
GO
ALTER TABLE [dbo].[countries]  WITH CHECK ADD  CONSTRAINT [FK_countries_subregions] FOREIGN KEY([subregion_id])
REFERENCES [dbo].[subregions] ([id])
GO
ALTER TABLE [dbo].[countries] CHECK CONSTRAINT [FK_countries_subregions]
GO
ALTER TABLE [dbo].[Course]  WITH CHECK ADD  CONSTRAINT [FK_Course_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[Course] CHECK CONSTRAINT [FK_Course_CertificateFile]
GO
ALTER TABLE [dbo].[Course]  WITH CHECK ADD  CONSTRAINT [FK_Training_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Course] CHECK CONSTRAINT [FK_Training_Employee]
GO
ALTER TABLE [dbo].[Denomination]  WITH CHECK ADD  CONSTRAINT [FK_Denomination_Religion] FOREIGN KEY([ReligionId])
REFERENCES [dbo].[Religion] ([ReligionId])
GO
ALTER TABLE [dbo].[Denomination] CHECK CONSTRAINT [FK_Denomination_Religion]
GO
ALTER TABLE [dbo].[DepartmentOffice]  WITH CHECK ADD  CONSTRAINT [FK_DepartmentOffice_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[DepartmentOffice] CHECK CONSTRAINT [FK_DepartmentOffice_Department]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_Department]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_DocumentType] FOREIGN KEY([DocumentTypeId])
REFERENCES [dbo].[DocumentType] ([DocumentTypeId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_DocumentType]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [FK_Document_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [FK_Document_Employee]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_CertificateFile]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_EducationDegree] FOREIGN KEY([DegreeId])
REFERENCES [dbo].[EducationDegree] ([DegreeId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_EducationDegree]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_EducationStatus] FOREIGN KEY([StatusId])
REFERENCES [dbo].[EducationStatus] ([StatusId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_EducationStatus]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_Employee]
GO
ALTER TABLE [dbo].[Education]  WITH CHECK ADD  CONSTRAINT [FK_Education_Geo] FOREIGN KEY([EducationLocationNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Education] CHECK CONSTRAINT [FK_Education_Geo]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Denomination] FOREIGN KEY([DenominationId], [ReligionId])
REFERENCES [dbo].[Denomination] ([DenominationId], [ReligionId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Denomination]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_ExemptionReason] FOREIGN KEY([ExemptionReasonId], [ExemptionTypeId])
REFERENCES [dbo].[ExemptionReason] ([ExemptionReasonId], [ExemptionTypeId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_ExemptionReason]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Gender] FOREIGN KEY([GenderId])
REFERENCES [dbo].[Gender] ([GenderId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Gender]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo] FOREIGN KEY([IssueNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo1] FOREIGN KEY([BirthNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo1]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Geo2] FOREIGN KEY([ResidenceNode])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Geo2]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_MaritalStatus] FOREIGN KEY([MaritalStatusId])
REFERENCES [dbo].[MaritalStatus] ([MaritalStatusId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_MaritalStatus]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_MilitaryStatus] FOREIGN KEY([MilitaryStatusId])
REFERENCES [dbo].[MilitaryStatus] ([MilitaryStatusId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_MilitaryStatus]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [FK_Employee_Religion] FOREIGN KEY([ReligionId])
REFERENCES [dbo].[Religion] ([ReligionId])
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [FK_Employee_Religion]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_Ability] FOREIGN KEY([AbilityId])
REFERENCES [dbo].[Ability] ([AbilityId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_Ability]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_Employee]
GO
ALTER TABLE [dbo].[EmployeeAbility]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeAbility_SkillLevel] FOREIGN KEY([SkillLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeAbility] CHECK CONSTRAINT [FK_EmployeeAbility_SkillLevel]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_CertificateFile]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_Employee]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_EmployeeLanguage1] FOREIGN KEY([LanguageId])
REFERENCES [dbo].[Language] ([LanguageId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_EmployeeLanguage1]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel] FOREIGN KEY([ReadingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel1] FOREIGN KEY([WritingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel1]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel2] FOREIGN KEY([ComprehensionLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel2]
GO
ALTER TABLE [dbo].[EmployeeLanguage]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeLanguage_LanguageLevel3] FOREIGN KEY([SpeakingLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeLanguage] CHECK CONSTRAINT [FK_EmployeeLanguage_LanguageLevel3]
GO
ALTER TABLE [dbo].[EmployeeSelfAssessment]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSelfAssessment_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSelfAssessment] CHECK CONSTRAINT [FK_EmployeeSelfAssessment_Employee]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_CertificateFile] FOREIGN KEY([CertificateFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_CertificateFile]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_Employee]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_SkillLevel] FOREIGN KEY([SkillLevelId])
REFERENCES [dbo].[SkillLevel] ([SkillLevelId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_SkillLevel]
GO
ALTER TABLE [dbo].[EmployeeSoftware]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSoftware_Software] FOREIGN KEY([SoftwareId])
REFERENCES [dbo].[Software] ([SoftwareId])
GO
ALTER TABLE [dbo].[EmployeeSoftware] CHECK CONSTRAINT [FK_EmployeeSoftware_Software]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_BankAccount] FOREIGN KEY([BankAccountId])
REFERENCES [dbo].[BankAccount] ([BankAccountId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_BankAccount]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_CooperationType] FOREIGN KEY([CooperationTypeId])
REFERENCES [dbo].[CooperationType] ([CooperationTypeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_CooperationType]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_Department] FOREIGN KEY([DepartmentId])
REFERENCES [dbo].[Department] ([DepartmentId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_Department]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_DirectManager] FOREIGN KEY([DirectManagerEmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_DirectManager]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_Employee]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_InsuranceType] FOREIGN KEY([InsuranceTypeId])
REFERENCES [dbo].[InsuranceType] ([InsuranceTypeId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_InsuranceType]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeSupplement_ResumeFile] FOREIGN KEY([ResumeFileId])
REFERENCES [dbo].[PersonFile] ([PersonFileId])
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [FK_EmployeeSupplement_ResumeFile]
GO
ALTER TABLE [dbo].[EmployeeWorkInterest]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeWorkInterest_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmployeeWorkInterest] CHECK CONSTRAINT [FK_EmployeeWorkInterest_Employee]
GO
ALTER TABLE [dbo].[EmployeeWorkInterest]  WITH CHECK ADD  CONSTRAINT [FK_EmployeeWorkInterest_InterestLevel] FOREIGN KEY([InterestLevelId])
REFERENCES [dbo].[InterestLevel] ([InterestLevelId])
GO
ALTER TABLE [dbo].[EmployeeWorkInterest] CHECK CONSTRAINT [FK_EmployeeWorkInterest_InterestLevel]
GO
ALTER TABLE [dbo].[EmploymentHistory]  WITH CHECK ADD  CONSTRAINT [FK_EmploymentHistory_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[EmploymentHistory] CHECK CONSTRAINT [FK_EmploymentHistory_Employee]
GO
ALTER TABLE [dbo].[EmploymentHistory]  WITH CHECK ADD  CONSTRAINT [FK_EmploymentHistory_EmploymentEndReason] FOREIGN KEY([EndReasonId])
REFERENCES [dbo].[EmploymentEndReason] ([EndReasonId])
GO
ALTER TABLE [dbo].[EmploymentHistory] CHECK CONSTRAINT [FK_EmploymentHistory_EmploymentEndReason]
GO
ALTER TABLE [dbo].[ExemptionReason]  WITH CHECK ADD  CONSTRAINT [FK_ExemptionReason_ExemptionType] FOREIGN KEY([ExemptionTypeId])
REFERENCES [dbo].[ExemptionType] ([ExemptionTypeId])
GO
ALTER TABLE [dbo].[ExemptionReason] CHECK CONSTRAINT [FK_ExemptionReason_ExemptionType]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_CenterType] FOREIGN KEY([CenterTypeId])
REFERENCES [dbo].[CenterType] ([CenterTypeId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_CenterType]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_Employee]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [FK_ForeignCooperation_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [FK_ForeignCooperation_RelatedPerson]
GO
ALTER TABLE [dbo].[ForeignRelative]  WITH CHECK ADD  CONSTRAINT [FK_ForeignRelative_AbroadReason] FOREIGN KEY([AbroadReasonId])
REFERENCES [dbo].[AbroadReason] ([AbroadReasonId])
GO
ALTER TABLE [dbo].[ForeignRelative] CHECK CONSTRAINT [FK_ForeignRelative_AbroadReason]
GO
ALTER TABLE [dbo].[ForeignRelative]  WITH CHECK ADD  CONSTRAINT [FK_ForeignRelative_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[ForeignRelative] CHECK CONSTRAINT [FK_ForeignRelative_Employee]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [FK_ForeignTravel_TransportType] FOREIGN KEY([TransportTypeId])
REFERENCES [dbo].[TransportType] ([TransportTypeId])
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [FK_ForeignTravel_TransportType]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [FK_ForeignTravel_TravelReason] FOREIGN KEY([TravelReasonId])
REFERENCES [dbo].[TravelReason] ([TravelReasonId])
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [FK_ForeignTravel_TravelReason]
GO
ALTER TABLE [dbo].[Geo]  WITH CHECK ADD  CONSTRAINT [FK_Geo_GeoType] FOREIGN KEY([GeoTypeId])
REFERENCES [dbo].[GeoType] ([GeoTypeId])
GO
ALTER TABLE [dbo].[Geo] CHECK CONSTRAINT [FK_Geo_GeoType]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_Employee]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_HiringResult] FOREIGN KEY([HiringResultId])
REFERENCES [dbo].[HiringResult] ([HiringResultId])
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_HiringResult]
GO
ALTER TABLE [dbo].[HiringRecord]  WITH CHECK ADD  CONSTRAINT [FK_HiringRecord_SectorType] FOREIGN KEY([SectorTypeId])
REFERENCES [dbo].[SectorType] ([SectorTypeId])
GO
ALTER TABLE [dbo].[HiringRecord] CHECK CONSTRAINT [FK_HiringRecord_SectorType]
GO
ALTER TABLE [dbo].[InterviewRecord]  WITH CHECK ADD  CONSTRAINT [FK_InterviewRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[InterviewRecord] CHECK CONSTRAINT [FK_InterviewRecord_Employee]
GO
ALTER TABLE [dbo].[LeaveRecord]  WITH CHECK ADD  CONSTRAINT [FK_LeaveRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[LeaveRecord] CHECK CONSTRAINT [FK_LeaveRecord_Employee]
GO
ALTER TABLE [dbo].[OrganizationCooperation]  WITH CHECK ADD  CONSTRAINT [FK_OrganizationCooperation_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[OrganizationCooperation] CHECK CONSTRAINT [FK_OrganizationCooperation_Employee]
GO
ALTER TABLE [dbo].[OrganizationCooperation]  WITH CHECK ADD  CONSTRAINT [FK_OrganizationCooperation_SectorType] FOREIGN KEY([SectorTypeId])
REFERENCES [dbo].[SectorType] ([SectorTypeId])
GO
ALTER TABLE [dbo].[OrganizationCooperation] CHECK CONSTRAINT [FK_OrganizationCooperation_SectorType]
GO
ALTER TABLE [dbo].[OtherActivity]  WITH CHECK ADD  CONSTRAINT [FK_OtherActivity_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[OtherActivity] CHECK CONSTRAINT [FK_OtherActivity_Employee]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_Employee]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_FileType] FOREIGN KEY([FileTypeId])
REFERENCES [dbo].[FileType] ([FileTypeId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_FileType]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [FK_PersonFile_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [FK_PersonFile_RelatedPerson]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_Employee]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_PhoneStatus] FOREIGN KEY([PhoneNumberStatus])
REFERENCES [dbo].[PhoneStatus] ([PhoneStatusId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_PhoneStatus]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_PhoneType] FOREIGN KEY([PhoneNumberType])
REFERENCES [dbo].[PhoneType] ([PhoneTypeId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_PhoneType]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [FK_PhoneNumber_RelatedPerson] FOREIGN KEY([RelatedPersonId])
REFERENCES [dbo].[RelatedPerson] ([RelatedPersonId])
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [FK_PhoneNumber_RelatedPerson]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Employee]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Geo] FOREIGN KEY([BirthCity])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Geo]
GO
ALTER TABLE [dbo].[RelatedPerson]  WITH CHECK ADD  CONSTRAINT [FK_RelatedPerson_Geo1] FOREIGN KEY([IssueCity])
REFERENCES [dbo].[Geo] ([Node])
GO
ALTER TABLE [dbo].[RelatedPerson] CHECK CONSTRAINT [FK_RelatedPerson_Geo1]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_AmountUnit] FOREIGN KEY([AmountUnitId])
REFERENCES [dbo].[AmountUnit] ([AmountUnitId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_AmountUnit]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_Employee] FOREIGN KEY([EmployeeId])
REFERENCES [dbo].[Employee] ([EmployeeId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_Employee]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_SacrificeRelationship] FOREIGN KEY([SacrificeRelationshipId])
REFERENCES [dbo].[SacrificeRelationship] ([SacrificeRelationshipId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_SacrificeRelationship]
GO
ALTER TABLE [dbo].[SacrificeRecord]  WITH CHECK ADD  CONSTRAINT [FK_SacrificeRecord_SacrificeType] FOREIGN KEY([SacrificeTypeId])
REFERENCES [dbo].[SacrificeType] ([SacrificeTypeId])
GO
ALTER TABLE [dbo].[SacrificeRecord] CHECK CONSTRAINT [FK_SacrificeRecord_SacrificeType]
GO
ALTER TABLE [dbo].[states]  WITH CHECK ADD  CONSTRAINT [FK_states_countries] FOREIGN KEY([country_id])
REFERENCES [dbo].[countries] ([id])
GO
ALTER TABLE [dbo].[states] CHECK CONSTRAINT [FK_states_countries]
GO
ALTER TABLE [dbo].[subregions]  WITH CHECK ADD  CONSTRAINT [FK_subregions_regions] FOREIGN KEY([region_id])
REFERENCES [dbo].[regions] ([id])
GO
ALTER TABLE [dbo].[subregions] CHECK CONSTRAINT [FK_subregions_regions]
GO
ALTER TABLE [dbo].[UserRole]  WITH CHECK ADD  CONSTRAINT [FK_UserRole_Role] FOREIGN KEY([RoleId])
REFERENCES [dbo].[Role] ([RoleId])
GO
ALTER TABLE [dbo].[UserRole] CHECK CONSTRAINT [FK_UserRole_Role]
GO
ALTER TABLE [dbo].[UserRole]  WITH CHECK ADD  CONSTRAINT [FK_UserRole_User] FOREIGN KEY([AppUserId])
REFERENCES [dbo].[AppUser] ([AppUserId])
ON DELETE CASCADE
GO
ALTER TABLE [dbo].[UserRole] CHECK CONSTRAINT [FK_UserRole_User]
GO
ALTER TABLE [dbo].[Address]  WITH CHECK ADD  CONSTRAINT [CK_Address_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Address] CHECK CONSTRAINT [CK_Address_Person]
GO
ALTER TABLE [dbo].[BackgroundRecord]  WITH CHECK ADD  CONSTRAINT [CK_BackgroundRecord] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[BackgroundRecord] CHECK CONSTRAINT [CK_BackgroundRecord]
GO
ALTER TABLE [dbo].[Citizenship]  WITH CHECK ADD  CONSTRAINT [CK_Citizenship_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Citizenship] CHECK CONSTRAINT [CK_Citizenship_Person]
GO
ALTER TABLE [dbo].[Document]  WITH CHECK ADD  CONSTRAINT [CK_Document_OneOwner] CHECK  (([EmployeeId] IS NOT NULL AND [DepartmentId] IS NULL OR [EmployeeId] IS NULL AND [DepartmentId] IS NOT NULL))
GO
ALTER TABLE [dbo].[Document] CHECK CONSTRAINT [CK_Document_OneOwner]
GO
ALTER TABLE [dbo].[Employee]  WITH CHECK ADD  CONSTRAINT [CK_Employee_Military] CHECK  (([GenderId]=(2) AND [MilitaryStatusId] IS NULL AND [ExemptionTypeId] IS NULL AND [ExemptionReasonId] IS NULL OR [GenderId]=(1) AND [MilitaryStatusId] IS NOT NULL AND ([MilitaryStatusId]=(1) AND [ExemptionTypeId] IS NOT NULL AND [ExemptionReasonId] IS NOT NULL OR [MilitaryStatusId]<>(1) AND [ExemptionTypeId] IS NULL AND [ExemptionReasonId] IS NULL)))
GO
ALTER TABLE [dbo].[Employee] CHECK CONSTRAINT [CK_Employee_Military]
GO
ALTER TABLE [dbo].[EmployeeSupplement]  WITH CHECK ADD  CONSTRAINT [CK_EmployeeSupplement_Date] CHECK  (([EndDate] IS NULL OR [EndDate]>=[StartDate]))
GO
ALTER TABLE [dbo].[EmployeeSupplement] CHECK CONSTRAINT [CK_EmployeeSupplement_Date]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [CK_ForeignCooperation] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [CK_ForeignCooperation]
GO
ALTER TABLE [dbo].[ForeignCooperation]  WITH CHECK ADD  CONSTRAINT [CK_ForeignCooperation_1] CHECK  (([EndDate] IS NULL OR [EndDate]>=[StartDate]))
GO
ALTER TABLE [dbo].[ForeignCooperation] CHECK CONSTRAINT [CK_ForeignCooperation_1]
GO
ALTER TABLE [dbo].[ForeignTravel]  WITH CHECK ADD  CONSTRAINT [CK_ForeignTravel] CHECK  (([ReturnDate] IS NULL OR [ReturnDate]>=[DepartureDate]))
GO
ALTER TABLE [dbo].[ForeignTravel] CHECK CONSTRAINT [CK_ForeignTravel]
GO
ALTER TABLE [dbo].[PersonFile]  WITH CHECK ADD  CONSTRAINT [CK_PersonFile_Person] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[PersonFile] CHECK CONSTRAINT [CK_PersonFile_Person]
GO
ALTER TABLE [dbo].[PhoneNumber]  WITH CHECK ADD  CONSTRAINT [CK_PhoneNumber] CHECK  (([EmployeeId] IS NOT NULL AND [RelatedPersonId] IS NULL OR [EmployeeId] IS NULL AND [RelatedPersonId] IS NOT NULL))
GO
ALTER TABLE [dbo].[PhoneNumber] CHECK CONSTRAINT [CK_PhoneNumber]
GO

USE [master];
GO
PRINT N'SUCCESS: Disposable smoke databases [HR_SMOKE_$(SMOKE_DATE)] and [HR_SMOKE_EMPTY_$(SMOKE_DATE)] created and initialized.';
GO
