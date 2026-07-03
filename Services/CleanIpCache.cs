using System.Collections.Concurrent;

namespace CloudflareWorkerBot.Services;

public sealed class CleanIpCache
{
    private readonly List<string> _ips = [];
    public IReadOnlyList<string> Ips => _ips.AsReadOnly();
    public DateTime LastUpdated { get; private set; }
    public bool IsRunning { get; set; }
    public string LastError { get; set; } = "";

    public void Update(IEnumerable<string> ips)
    {
        _ips.Clear();
        _ips.AddRange(ips);
        LastUpdated = DateTime.UtcNow;
        LastError = "";
    }
}
