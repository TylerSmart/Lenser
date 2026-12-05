namespace App.Data.Entities;

public sealed class SourceMapArtifact : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ApplicationId { get; set; }

    public Application Application { get; set; } = null!;

    public string AppVersion { get; set; } = string.Empty;

    public string MinifiedFilePath { get; set; } = string.Empty;

    public string Sha256Hash { get; set; } = string.Empty;

    public long FileSizeBytes { get; set; }

    public string StoragePath { get; set; } = string.Empty;

    public DateTimeOffset UploadedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
