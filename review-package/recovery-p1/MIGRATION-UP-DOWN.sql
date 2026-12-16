IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
CREATE TABLE [DocumentOperationGroup] (
    [GroupId] uniqueidentifier NOT NULL,
    [IdempotencyKey] nvarchar(128) NOT NULL,
    [OwnerKind] nvarchar(16) NOT NULL,
    [OwnerId] nvarchar(32) NOT NULL,
    [Open] bit NOT NULL DEFAULT CAST(1 AS bit),
    [LeaseOwner] nvarchar(64) NULL,
    [LeaseUntil] datetime2 NULL,
    [LeaseVersion] bigint NOT NULL DEFAULT CAST(0 AS bigint),
    [RowVersion] rowversion NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_DocumentOperationGroup] PRIMARY KEY ([GroupId]),
    CONSTRAINT [CK_DocumentOperationGroup_OwnerKind] CHECK ([OwnerKind] IN (N'Employee', N'Department'))
);

CREATE TABLE [DocumentStorageControl] (
    [Id] int NOT NULL IDENTITY,
    [SchemaVersion] int NOT NULL DEFAULT 1,
    [FeatureEnabled] bit NOT NULL DEFAULT CAST(0 AS bit),
    CONSTRAINT [PK_DocumentStorageControl] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_DocumentStorageControl_Singleton] CHECK ([Id] = 1)
);

CREATE TABLE [DocumentOperationItem] (
    [ItemId] uniqueidentifier NOT NULL,
    [GroupId] uniqueidentifier NOT NULL,
    [Kind] nvarchar(20) NOT NULL,
    [State] nvarchar(32) NOT NULL,
    [Slot] nvarchar(80) NOT NULL,
    [StagedRelativePath] nvarchar(500) NULL,
    [FinalRelativePath] nvarchar(500) NULL,
    [PendingDeletePath] nvarchar(500) NULL,
    [ContentHash] nvarchar(64) NULL,
    [PreallocatedPersonFileId] uniqueidentifier NULL,
    [FileTypeId] tinyint NULL,
    [OriginalFileName] nvarchar(260) NULL,
    [SizeBytes] bigint NULL,
    [AttemptCount] int NOT NULL DEFAULT 0,
    [LastError] nvarchar(1000) NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_DocumentOperationItem] PRIMARY KEY ([ItemId]),
    CONSTRAINT [CK_DocumentOperationItem_Kind] CHECK ([Kind] IN (N'Promote', N'PhysicalDelete')),
    CONSTRAINT [CK_DocumentOperationItem_State] CHECK ([State] IN (N'AwaitingPromotion', N'Promoted', N'ReferenceSwitched', N'DeletionCommitted', N'Completed', N'NeedsManualAttention')),
    CONSTRAINT [FK_DocumentOperationItem_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [DocumentOperationGroup] ([GroupId]) ON DELETE CASCADE
);

CREATE TABLE [DocumentOperationAlert] (
    [AlertId] uniqueidentifier NOT NULL,
    [GroupId] uniqueidentifier NOT NULL,
    [ItemId] uniqueidentifier NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    [Summary] nvarchar(1000) NOT NULL,
    [ResolvedAt] datetime2 NULL,
    CONSTRAINT [PK_DocumentOperationAlert] PRIMARY KEY ([AlertId]),
    CONSTRAINT [FK_DocumentOperationAlert_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [DocumentOperationGroup] ([GroupId]),
    CONSTRAINT [FK_DocumentOperationAlert_DocumentOperationItem_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [DocumentOperationItem] ([ItemId])
);

CREATE TABLE [DocumentOperationAudit] (
    [AuditId] uniqueidentifier NOT NULL,
    [GroupId] uniqueidentifier NOT NULL,
    [ItemId] uniqueidentifier NULL,
    [Action] nvarchar(40) NOT NULL,
    [Actor] nvarchar(100) NOT NULL,
    [Reason] nvarchar(1000) NULL,
    [PriorState] nvarchar(40) NOT NULL,
    [NewState] nvarchar(40) NOT NULL,
    [LeaseVersion] bigint NOT NULL,
    [At] datetime2 NOT NULL,
    CONSTRAINT [PK_DocumentOperationAudit] PRIMARY KEY ([AuditId]),
    CONSTRAINT [CK_DocumentOperationAudit_Action] CHECK ([Action] IN (N'EnteredNeedsManualAttention', N'RetryPromotion', N'ConfirmPromoted', N'RetryPhysicalDelete')),
    CONSTRAINT [FK_DocumentOperationAudit_DocumentOperationGroup_GroupId] FOREIGN KEY ([GroupId]) REFERENCES [DocumentOperationGroup] ([GroupId]),
    CONSTRAINT [FK_DocumentOperationAudit_DocumentOperationItem_ItemId] FOREIGN KEY ([ItemId]) REFERENCES [DocumentOperationItem] ([ItemId])
);

IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'FeatureEnabled', N'SchemaVersion') AND [object_id] = OBJECT_ID(N'[DocumentStorageControl]'))
    SET IDENTITY_INSERT [DocumentStorageControl] ON;
INSERT INTO [DocumentStorageControl] ([Id], [FeatureEnabled], [SchemaVersion])
VALUES (1, CAST(0 AS bit), 1);
IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'FeatureEnabled', N'SchemaVersion') AND [object_id] = OBJECT_ID(N'[DocumentStorageControl]'))
    SET IDENTITY_INSERT [DocumentStorageControl] OFF;

CREATE INDEX [IX_DocumentOperationAlert_GroupId] ON [DocumentOperationAlert] ([GroupId]);

CREATE INDEX [IX_DocumentOperationAlert_ItemId] ON [DocumentOperationAlert] ([ItemId]);

CREATE INDEX [IX_DocumentOperationAlert_ResolvedAt] ON [DocumentOperationAlert] ([ResolvedAt]);

CREATE INDEX [IX_DocumentOperationAudit_GroupId] ON [DocumentOperationAudit] ([GroupId]);

CREATE INDEX [IX_DocumentOperationAudit_ItemId] ON [DocumentOperationAudit] ([ItemId]);

CREATE INDEX [IX_DocumentOperationGroup_Claim] ON [DocumentOperationGroup] ([Open], [LeaseUntil], [CreatedAt]);

CREATE UNIQUE INDEX [IX_DocumentOperationGroup_IdempotencyKey] ON [DocumentOperationGroup] ([IdempotencyKey]);

CREATE UNIQUE INDEX [UX_DocumentOperationGroup_Owner_Open] ON [DocumentOperationGroup] ([OwnerKind], [OwnerId]) WHERE [Open] = 1;

CREATE UNIQUE INDEX [IX_DocumentOperationItem_GroupId_Slot] ON [DocumentOperationItem] ([GroupId], [Slot]);

CREATE INDEX [IX_DocumentOperationItem_GroupId_State] ON [DocumentOperationItem] ([GroupId], [State]);

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261216222427_JournalSchema', N'10.0.15');

COMMIT;
GO


-- ===== DOWN =====
BEGIN TRANSACTION;
DROP TABLE [DocumentOperationAlert];

DROP TABLE [DocumentOperationAudit];

DROP TABLE [DocumentOperationItem];

DROP TABLE [DocumentOperationGroup];

DROP TABLE [DocumentStorageControl];

DELETE FROM [__EFMigrationsHistory]
WHERE [MigrationId] = N'20261216222427_JournalSchema';

COMMIT;
GO

