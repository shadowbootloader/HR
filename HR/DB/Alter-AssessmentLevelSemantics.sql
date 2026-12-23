/*
    TASK-BE-002 — Assessment level semantics.
    STATUS: written for review. Do NOT execute until a backup is taken and GPT-6 approves the run.

    Adds, idempotently:
      dbo.Assessment.LevelComparisonBasis nvarchar(32) NOT NULL DEFAULT N'RoundedScore'
      dbo.AssessmentLevel.MinInclusive bit NOT NULL DEFAULT 1
      dbo.AssessmentLevel.MaxInclusive bit NOT NULL DEFAULT 1
      CK_Assessment_LevelComparisonBasis

    Does not UPDATE existing rows beyond the column defaults.
    Does not INSERT level rows.
    Does not touch dbo.AssessmentAttempt.

    BACKUP (required before the statements below):
      Take a full database backup first.
      Also export dbo.Assessment, dbo.AssessmentLevel, and dbo.AssessmentAttempt.

    ROLLBACK is in the comment block at the bottom. It is not executable as part of this script.
    If any row was later given UnroundedScore or an open bound, restoring the backup is the rollback.
    DROP COLUMN alone discards that meaning.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH(N'dbo.Assessment', N'LevelComparisonBasis') IS NULL
BEGIN
    ALTER TABLE dbo.Assessment
        ADD LevelComparisonBasis nvarchar(32) NOT NULL
            CONSTRAINT DF_Assessment_LevelComparisonBasis DEFAULT (N'RoundedScore');
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.check_constraints
    WHERE name = N'CK_Assessment_LevelComparisonBasis'
      AND parent_object_id = OBJECT_ID(N'dbo.Assessment'))
BEGIN
    ALTER TABLE dbo.Assessment WITH CHECK
        ADD CONSTRAINT CK_Assessment_LevelComparisonBasis
        CHECK (LevelComparisonBasis IN (N'RoundedScore', N'UnroundedScore'));
END
GO

IF COL_LENGTH(N'dbo.AssessmentLevel', N'MinInclusive') IS NULL
BEGIN
    ALTER TABLE dbo.AssessmentLevel
        ADD MinInclusive bit NOT NULL
            CONSTRAINT DF_AssessmentLevel_MinInclusive DEFAULT ((1));
END
GO

IF COL_LENGTH(N'dbo.AssessmentLevel', N'MaxInclusive') IS NULL
BEGIN
    ALTER TABLE dbo.AssessmentLevel
        ADD MaxInclusive bit NOT NULL
            CONSTRAINT DF_AssessmentLevel_MaxInclusive DEFAULT ((1));
END
GO

/*
ROLLBACK — text only. Do not run this block with the forward script.
Run it only after the backup above exists, and only if no stored meaning must be kept.

ALTER TABLE dbo.Assessment DROP CONSTRAINT CK_Assessment_LevelComparisonBasis;
ALTER TABLE dbo.Assessment DROP CONSTRAINT DF_Assessment_LevelComparisonBasis;
ALTER TABLE dbo.Assessment DROP COLUMN LevelComparisonBasis;

ALTER TABLE dbo.AssessmentLevel DROP CONSTRAINT DF_AssessmentLevel_MinInclusive;
ALTER TABLE dbo.AssessmentLevel DROP COLUMN MinInclusive;

ALTER TABLE dbo.AssessmentLevel DROP CONSTRAINT DF_AssessmentLevel_MaxInclusive;
ALTER TABLE dbo.AssessmentLevel DROP COLUMN MaxInclusive;
*/
