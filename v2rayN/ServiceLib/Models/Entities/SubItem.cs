namespace ServiceLib.Models.Entities;

public class SubItem
{
    [PrimaryKey]
    public string Id { get; set; }

    public string Remarks { get; set; }

    public string Url { get; set; }

    public string MoreUrl { get; set; }

    public bool Enabled { get; set; } = true;

    public string UserAgent { get; set; } = string.Empty;

    public string? RequestHeaders { get; set; }

    public string? DeviceIdScope { get; set; }

    [Ignore]
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SendDeviceId
    {
        get => DeviceIdScope != null && DeviceIdScope == SubscriptionImport.Scope(Url);
        set => DeviceIdScope = value ? SubscriptionImport.Scope(Url) : null;
    }

    public int Sort { get; set; }

    public string? Filter { get; set; }

    public int AutoUpdateInterval { get; set; }

    public long UpdateTime { get; set; }

    public string? ConvertTarget { get; set; }

    public string? PrevProfile { get; set; }

    public string? NextProfile { get; set; }

    public int? PreSocksPort { get; set; }

    public string? Memo { get; set; }

    public ECoreType? CustomCoreType { get; set; }

    public string? PreResolver { get; set; }

    #region Provider metadata (response headers of the subscription URL)

    public long? UploadBytes { get; set; }

    public long? DownloadBytes { get; set; }

    /// <summary>Traffic quota in bytes; 0 means unlimited.</summary>
    public long? TotalBytes { get; set; }

    /// <summary>Expiry as unix seconds.</summary>
    public long? ExpireAt { get; set; }

    public string? ProfileTitle { get; set; }

    public string? SupportUrl { get; set; }

    public string? WebPageUrl { get; set; }

    /// <summary>Unix seconds of the last update that carried metadata.</summary>
    public long? MetaUpdatedAt { get; set; }

    [Ignore]
    [JsonIgnore]
    public string UsageDisplay => SubscriptionMetadataFormatter.FormatUsage(this, DateTimeOffset.Now);

    [Ignore]
    [JsonIgnore]
    public bool IsUsageWarning => SubscriptionMetadataFormatter.IsWarning(this, DateTimeOffset.Now);

    [Ignore]
    [JsonIgnore]
    public bool HasSupportUrl => SupportUrl.IsNotEmpty();

    #endregion Provider metadata
}
