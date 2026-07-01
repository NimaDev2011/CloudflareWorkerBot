using CloudflareWorkerBot.State;

namespace CloudflareWorkerBot.Templates;

public static class WorkerScript
{
    public static string GetScript(DeploymentType type)
    {
        var fileName = type == DeploymentType.Bpb ? "bpb.js" : "edge_tunnel.js";
        var path = Path.Combine(AppContext.BaseDirectory, fileName);
        if (!File.Exists(path))
            path = Path.Combine(Directory.GetCurrentDirectory(), fileName);

        return File.ReadAllText(path);
    }

    public static string GetMetadataJson(DeploymentType type, string? kvNamespaceId = null)
    {
        var bindingName = type == DeploymentType.Bpb ? "kv" : "KV";
        var bindings = kvNamespaceId is not null
            ? $"\"bindings\":[{{\"name\":\"{bindingName}\",\"type\":\"kv_namespace\",\"namespace_id\":\"{kvNamespaceId}\"}}]"
            : "\"bindings\":[]";

        return $$"""
            {
              "main_module": "worker.js",
              "compatibility_date": "{{DateTime.UtcNow:yyyy-MM-dd}}",
              {{bindings}}
            }
            """;
    }

    public static string GenerateUuid()
    {
        var bytes = new byte[16];
        Random.Shared.NextBytes(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return Convert.ToHexString(bytes).ToLowerInvariant()
            .Insert(8, "-").Insert(13, "-").Insert(18, "-").Insert(23, "-");
    }

    public static string GenerateTrPass()
    {
        var bytes = new byte[32];
        Random.Shared.NextBytes(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    public static string GenerateSubPath()
    {
        var bytes = new byte[16];
        Random.Shared.NextBytes(bytes);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
