using System.Text.Json;

namespace QuarterHour.Infrastructure.Storage;

/// <summary>
/// The optional <c>graph.json</c> in the data directory: the tenant's app registration for Microsoft Graph, e.g.
/// <c>{ "TenantId": "contoso.onmicrosoft.com", "ClientId": "…" }</c>. Whoever owns the registration shares the file once
/// and it survives upgrades, unlike an edited appsettings.json next to the executable. Neither value is a secret.
/// </summary>
public static class GraphFile
{
    public const string FileName = "graph.json";

    private static readonly string[] Keys = ["TenantId", "ClientId"];

    /// <summary>
    /// The registration as configuration keys under <c>QuarterHour:Graph</c>. A missing file gives nothing; a file that
    /// can't be read gives nothing and says why in <paramref name="problem"/>, so a typo never stops the app starting.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> Read(string path, out string? problem)
    {
        problem = null;
        Dictionary<string, string?> values = [];
        if (!File.Exists(path))
        {
            return values;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                problem = $"{path} should hold an object with TenantId and ClientId.";
                return values;
            }

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                string? key = Keys.FirstOrDefault(known => string.Equals(known, property.Name, StringComparison.OrdinalIgnoreCase));
                if (key is not null && property.Value.ValueKind == JsonValueKind.String && property.Value.GetString() is { } value
                    && !string.IsNullOrWhiteSpace(value))
                {
                    values[$"QuarterHour:Graph:{key}"] = value.Trim();
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            problem = $"{path} couldn't be read, so it was ignored: {exception.Message}";
            values.Clear();
        }

        return values;
    }
}
