namespace ServiceLib.Models.Entities;

public class ProfileExItem
{
    [PrimaryKey]
    public string IndexId { get; set; }

    public string? RecentProbes { get; set; }
    public long ProbeTime { get; set; }
    public int Delay { get; set; }
    public decimal Speed { get; set; }
    public int Sort { get; set; }
    public string? Message { get; set; }
    public string? IpInfo { get; set; }
}
