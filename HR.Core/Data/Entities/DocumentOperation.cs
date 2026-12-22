using System;
using System.Collections.Generic;
using HR.Data;

namespace HR.Data.Entities
{
    /// <summary>One row. Schema version and the file-recovery feature flag.</summary>
    public class DocumentStorageControl
    {
        public int Id { get; set; }
        public int SchemaVersion { get; set; } = DocumentStorageSchema.SupportedVersion;
        public bool FeatureEnabled { get; set; }
    }

    /// <summary>One save or delete for one employee or department. No foreign key to the owner.</summary>
    public class DocumentOperationGroup
    {
        public Guid GroupId { get; set; }
        public string IdempotencyKey { get; set; } = string.Empty;
        public string OwnerKind { get; set; } = string.Empty;
        public string OwnerId { get; set; } = string.Empty;
        public bool Open { get; set; } = true;
        public string? LeaseOwner { get; set; }
        public DateTime? LeaseUntil { get; set; }
        public long LeaseVersion { get; set; }
        public byte[] RowVersion { get; set; } = null!;
        public DateTime CreatedAt { get; set; }

        public ICollection<DocumentOperationItem> Items { get; set; } = new List<DocumentOperationItem>();
    }

    /// <summary>One file inside a group.</summary>
    public class DocumentOperationItem
    {
        public Guid ItemId { get; set; }
        public Guid GroupId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public string State { get; set; } = string.Empty;
        public string Slot { get; set; } = string.Empty;
        public string? StagedRelativePath { get; set; }
        public string? FinalRelativePath { get; set; }
        public string? PendingDeletePath { get; set; }
        public string? ContentHash { get; set; }
        public Guid? PreallocatedPersonFileId { get; set; }
        public byte? FileTypeId { get; set; }
        public string? OriginalFileName { get; set; }
        public long? SizeBytes { get; set; }
        public int AttemptCount { get; set; }
        public string? LastError { get; set; }
        public DateTime CreatedAt { get; set; }

        public DocumentOperationGroup Group { get; set; } = null!;
    }

    /// <summary>Persistent administrator alert. Resolved rows are kept.</summary>
    public class DocumentOperationAlert
    {
        public Guid AlertId { get; set; }
        public Guid GroupId { get; set; }
        public Guid ItemId { get; set; }
        public DateTime CreatedAt { get; set; }
        public string Summary { get; set; } = string.Empty;
        public DateTime? ResolvedAt { get; set; }

        public DocumentOperationGroup Group { get; set; } = null!;
        public DocumentOperationItem Item { get; set; } = null!;
    }

    /// <summary>Append-only recovery audit row.</summary>
    public class DocumentOperationAudit
    {
        public Guid AuditId { get; set; }
        public Guid GroupId { get; set; }
        public Guid? ItemId { get; set; }
        public string Action { get; set; } = string.Empty;
        public string Actor { get; set; } = string.Empty;
        public string? Reason { get; set; }
        public string PriorState { get; set; } = string.Empty;
        public string NewState { get; set; } = string.Empty;
        public long LeaseVersion { get; set; }
        public DateTime At { get; set; }

        public DocumentOperationGroup Group { get; set; } = null!;
        public DocumentOperationItem? Item { get; set; }
    }
}
