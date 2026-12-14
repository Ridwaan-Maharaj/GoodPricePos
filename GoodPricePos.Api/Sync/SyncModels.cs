namespace GoodPricePos.Api.Sync;

public sealed class CloudSyncOptions
{
    public const string SectionName = "CloudSync";
    public bool Enabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 10;
    public int BatchSize { get; set; } = 50;
    public string ProbeHost { get; set; } = "8.8.8.8";
    public int ProbePort { get; set; } = 53;
    public int ProbeTimeoutMs { get; set; } = 1500;
}

public sealed class SyncOutboxItem
{
    public long Id { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Operation { get; set; } = "Upsert";
    public string PayloadJson { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; }
    public DateTime? SyncedUtc { get; set; }
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
}