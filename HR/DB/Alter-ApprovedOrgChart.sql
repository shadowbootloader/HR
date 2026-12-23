/*
    Approved org chart (چارت مصوب).
    Idempotent and additive. Safe to run repeatedly on an existing database.
    Safe to run after HR/DB/DbScript.sql. Fresh create and the upgrade tail
    of DbScript.sql also create these tables.

    Adds:
      dbo.OrgChartVersion
      dbo.OrgChartVersionSeat

    SeatId is the same identifier as dbo.OrgPosition.Id and is stored without a
    foreign key so deleting a live position cannot break version history.
    Occupants are never stored on a version.

    One open draft (Status = 0) and one current approved version (Status = 1)
    per department are enforced with filtered unique indexes.
*/

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.OrgChartVersion', N'U') IS NULL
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
GO

IF OBJECT_ID(N'dbo.OrgChartVersion', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrgChartVersion_DepartmentId' AND object_id = OBJECT_ID(N'dbo.OrgChartVersion'))
    CREATE NONCLUSTERED INDEX [IX_OrgChartVersion_DepartmentId] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC);
GO

IF OBJECT_ID(N'dbo.OrgChartVersion', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_OrgChartVersion_Department_VersionNumber' AND object_id = OBJECT_ID(N'dbo.OrgChartVersion'))
    CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_Department_VersionNumber] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC, [VersionNumber] ASC);
GO

IF OBJECT_ID(N'dbo.OrgChartVersion', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_OrgChartVersion_DepartmentDraft' AND object_id = OBJECT_ID(N'dbo.OrgChartVersion'))
    CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_DepartmentDraft] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC) WHERE [Status] = 0;
GO

IF OBJECT_ID(N'dbo.OrgChartVersion', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_OrgChartVersion_DepartmentApproved' AND object_id = OBJECT_ID(N'dbo.OrgChartVersion'))
    CREATE UNIQUE NONCLUSTERED INDEX [UX_OrgChartVersion_DepartmentApproved] ON [dbo].[OrgChartVersion] ([DepartmentId] ASC) WHERE [Status] = 1;
GO

IF OBJECT_ID(N'dbo.OrgChartVersionSeat', N'U') IS NULL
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
GO

IF OBJECT_ID(N'dbo.OrgChartVersionSeat', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrgChartVersionSeat_SeatId' AND object_id = OBJECT_ID(N'dbo.OrgChartVersionSeat'))
    CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_SeatId] ON [dbo].[OrgChartVersionSeat] ([SeatId] ASC);
GO

IF OBJECT_ID(N'dbo.OrgChartVersionSeat', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrgChartVersionSeat_ReportsToSeatId' AND object_id = OBJECT_ID(N'dbo.OrgChartVersionSeat'))
    CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_ReportsToSeatId] ON [dbo].[OrgChartVersionSeat] ([ReportsToSeatId] ASC);
GO

IF OBJECT_ID(N'dbo.OrgChartVersionSeat', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrgChartVersionSeat_JobProfileId' AND object_id = OBJECT_ID(N'dbo.OrgChartVersionSeat'))
    CREATE NONCLUSTERED INDEX [IX_OrgChartVersionSeat_JobProfileId] ON [dbo].[OrgChartVersionSeat] ([JobProfileId] ASC);
GO
