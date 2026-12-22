using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HR.Data.Migrations
{
    /// <summary>
    /// Phase 1 journal tables only. The personnel database already exists outside EF,
    /// so this migration does not create or drop operational tables.
    /// The model snapshot still describes the full context so a later migration does not
    /// try to recreate those tables.
    /// </summary>
    public partial class JournalSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DocumentOperationGroup",
                columns: table => new
                {
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OwnerKind = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    OwnerId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Open = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                    LeaseOwner = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    LeaseUntil = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeaseVersion = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentOperationGroup", x => x.GroupId);
                    table.CheckConstraint("CK_DocumentOperationGroup_OwnerKind", "[OwnerKind] IN (N'Employee', N'Department')");
                });

            migrationBuilder.CreateTable(
                name: "DocumentStorageControl",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SchemaVersion = table.Column<int>(type: "int", nullable: false, defaultValue: 1),
                    FeatureEnabled = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentStorageControl", x => x.Id);
                    table.CheckConstraint("CK_DocumentStorageControl_SchemaVersion", "[SchemaVersion] = 1");
                    table.CheckConstraint("CK_DocumentStorageControl_Singleton", "[Id] = 1");
                });

            migrationBuilder.CreateTable(
                name: "DocumentOperationItem",
                columns: table => new
                {
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Slot = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    StagedRelativePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FinalRelativePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PendingDeletePath = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    PreallocatedPersonFileId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    FileTypeId = table.Column<byte>(type: "tinyint", nullable: true),
                    OriginalFileName = table.Column<string>(type: "nvarchar(260)", maxLength: 260, nullable: true),
                    SizeBytes = table.Column<long>(type: "bigint", nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    LastError = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentOperationItem", x => x.ItemId);
                    table.CheckConstraint("CK_DocumentOperationItem_Kind", "[Kind] IN (N'Promote', N'PhysicalDelete')");
                    table.CheckConstraint("CK_DocumentOperationItem_State", "[State] IN (N'AwaitingPromotion', N'Promoted', N'ReferenceSwitched', N'DeletionCommitted', N'Completed', N'NeedsManualAttention')");
                    table.ForeignKey(
                        name: "FK_DocumentOperationItem_DocumentOperationGroup_GroupId",
                        column: x => x.GroupId,
                        principalTable: "DocumentOperationGroup",
                        principalColumn: "GroupId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DocumentOperationAlert",
                columns: table => new
                {
                    AlertId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentOperationAlert", x => x.AlertId);
                    table.ForeignKey(
                        name: "FK_DocumentOperationAlert_DocumentOperationGroup_GroupId",
                        column: x => x.GroupId,
                        principalTable: "DocumentOperationGroup",
                        principalColumn: "GroupId");
                    table.ForeignKey(
                        name: "FK_DocumentOperationAlert_DocumentOperationItem_ItemId",
                        column: x => x.ItemId,
                        principalTable: "DocumentOperationItem",
                        principalColumn: "ItemId");
                });

            migrationBuilder.CreateTable(
                name: "DocumentOperationAudit",
                columns: table => new
                {
                    AuditId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    GroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ItemId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Action = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Actor = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    PriorState = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    NewState = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    LeaseVersion = table.Column<long>(type: "bigint", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentOperationAudit", x => x.AuditId);
                    table.CheckConstraint("CK_DocumentOperationAudit_Action", "[Action] IN (N'EnteredNeedsManualAttention', N'RetryPromotion', N'ConfirmPromoted', N'RetryPhysicalDelete')");
                    table.ForeignKey(
                        name: "FK_DocumentOperationAudit_DocumentOperationGroup_GroupId",
                        column: x => x.GroupId,
                        principalTable: "DocumentOperationGroup",
                        principalColumn: "GroupId");
                    table.ForeignKey(
                        name: "FK_DocumentOperationAudit_DocumentOperationItem_ItemId",
                        column: x => x.ItemId,
                        principalTable: "DocumentOperationItem",
                        principalColumn: "ItemId");
                });

            migrationBuilder.InsertData(
                table: "DocumentStorageControl",
                columns: new[] { "Id", "FeatureEnabled", "SchemaVersion" },
                values: new object[] { 1, false, 1 });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationAlert_GroupId",
                table: "DocumentOperationAlert",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationAlert_ItemId",
                table: "DocumentOperationAlert",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationAlert_ResolvedAt",
                table: "DocumentOperationAlert",
                column: "ResolvedAt");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationAudit_GroupId",
                table: "DocumentOperationAudit",
                column: "GroupId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationAudit_ItemId",
                table: "DocumentOperationAudit",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationGroup_Claim",
                table: "DocumentOperationGroup",
                columns: new[] { "Open", "LeaseUntil", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationGroup_IdempotencyKey",
                table: "DocumentOperationGroup",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_DocumentOperationGroup_Owner_Open",
                table: "DocumentOperationGroup",
                columns: new[] { "OwnerKind", "OwnerId" },
                unique: true,
                filter: "[Open] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationItem_GroupId_Slot",
                table: "DocumentOperationItem",
                columns: new[] { "GroupId", "Slot" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DocumentOperationItem_GroupId_State",
                table: "DocumentOperationItem",
                columns: new[] { "GroupId", "State" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DocumentOperationAlert");
            migrationBuilder.DropTable(name: "DocumentOperationAudit");
            migrationBuilder.DropTable(name: "DocumentOperationItem");
            migrationBuilder.DropTable(name: "DocumentOperationGroup");
            migrationBuilder.DropTable(name: "DocumentStorageControl");
        }
    }
}
