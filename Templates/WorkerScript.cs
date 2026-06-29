using System.Text.Json;

namespace CloudflareWorkerBot.Templates;

public static class WorkerScript
{
    public static string GetScript()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "worker.js");
        if (!File.Exists(path))
            path = Path.Combine(Directory.GetCurrentDirectory(), "worker.js");

        return File.ReadAllText(path);
    }

    public static string GetMetadataJson(string? kvNamespaceId = null, string kvBindingName = "MY_KV", string? adminValue = null)
    {
        var bindings = kvNamespaceId is not null
            ? $"\"bindings\":[{{\"name\":\"{kvBindingName}\",\"type\":\"kv_namespace\",\"namespace_id\":\"{kvNamespaceId}\"}}]"
            : "\"bindings\":[]";

        var adminVar = adminValue is not null
            ? $",\"vars\":{{\"ADMIN\":\"{adminValue.Replace("\"", "\\\"")}\"}}"
            : "";

        return $$"""
            {
              "main_module": "worker.js",
              "compatibility_date": "{{DateTime.UtcNow:yyyy-MM-dd}}",
              {{bindings}}{{adminVar}}
            }
            """;
    }
}
