using System.Diagnostics;

namespace CloudflareWorkerBot.Services;

public sealed class CleanIpScannerService : BackgroundService
{
    private readonly CleanIpCache _cache;
    private readonly ILogger<CleanIpScannerService> _logger;
    private static readonly TimeSpan ScanInterval = TimeSpan.FromHours(1);
    private static readonly string OutputPath = Path.Combine(AppContext.BaseDirectory, "clean_ips.txt");

    public CleanIpScannerService(CleanIpCache cache, ILogger<CleanIpScannerService> logger)
    {
        _cache = cache;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configUrl = Environment.GetEnvironmentVariable("CLEANIP_CONFIG_URL");
        if (string.IsNullOrWhiteSpace(configUrl))
        {
            _logger.LogWarning("CLEANIP_CONFIG_URL not set — Clean IP scanner is disabled");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunScanAsync(stoppingToken);
            await Task.Delay(ScanInterval, stoppingToken);
        }
    }

    public async Task RunScanAsync(CancellationToken ct)
    {
        if (_cache.IsRunning)
        {
            _logger.LogInformation("Scan already in progress, skipping");
            return;
        }

        _cache.IsRunning = true;

        try
        {
            _logger.LogInformation("Starting clean IP scan...");

            var psi = new ProcessStartInfo
            {
                FileName = FindScannerPath(),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                Environment =
                {
                    ["CLEANIP_CONFIG_URL"] = Environment.GetEnvironmentVariable("CLEANIP_CONFIG_URL"),
                    ["CLEANIP_OUTPUT_PATH"] = OutputPath,
                },
            };

            using var process = new Process { StartInfo = psi };
            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync(ct);
            var errorTask = process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            var output = await outputTask;
            var error = await errorTask;

            _logger.LogInformation("Scanner exited with code {Code}", process.ExitCode);

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                _logger.LogInformation("[scanner] {Line}", line.TrimEnd());

            if (process.ExitCode != 0)
            {
                _cache.LastError = error;
                _logger.LogError("Scanner failed: {Error}", error);
                return;
            }

            if (File.Exists(OutputPath))
            {
                var lines = await File.ReadAllLinesAsync(OutputPath, ct);
                var ips = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();

                _cache.Update(ips);
                _logger.LogInformation("Scan complete: {Count} clean IPs found", ips.Count);
            }
            else
            {
                _cache.LastError = "Output file not found";
                _logger.LogError("Scan completed but output file not found at {Path}", OutputPath);
            }
        }
        catch (Exception ex)
        {
            _cache.LastError = ex.Message;
            _logger.LogError(ex, "Clean IP scan failed");
        }
        finally
        {
            _cache.IsRunning = false;
        }
    }

    private static string FindScannerPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "scanner"),
            Path.Combine(Directory.GetCurrentDirectory(), "scanner"),
            "/app/scanner",
            "scanner",
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c))
                return Path.GetFullPath(c);
        }

        return "/app/scanner";
    }
}
