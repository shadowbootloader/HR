using HR.Data;

namespace HR.Tests;

public class DocumentStorageSchemaTests
{
    [Fact]
    public void Accepts_schema_version_1()
    {
        DocumentStorageSchema.RequireSupportedVersion(1);
        Assert.Equal(1, DocumentStorageSchema.SupportedVersion);
        Assert.Equal("[SchemaVersion] = 1", DocumentStorageSchema.SchemaVersionCheckSql);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void Rejects_every_value_other_than_1(int? schemaVersion)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => DocumentStorageSchema.RequireSupportedVersion(schemaVersion));
        Assert.Contains("must equal 1", error.Message);
    }
}
