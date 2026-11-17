using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

using Serilog;

namespace ElmoSimulator.SDKServer.Diagnostics;

/// <summary>
/// TEMPORARY, route-scoped request diagnostics for <c>POST /configs/{channelId}</c>.
///
/// Added in Phase 99 to find out what the client actually sends to the one endpoint it keeps
/// retrying. It is deliberately confined to a single route and logs <b>shape only, never
/// values</b>: field names and JSON value kinds, header names without header values, and body
/// length. No token, cookie, authorization value or credential-bearing string is ever emitted.
///
/// Delete this file and the single call in <see cref="Controllers.ConfigController"/> to remove
/// the diagnostics entirely; nothing else depends on it.
/// </summary>
public static class ConfigsRequestDiagnostics
{
    private const int MaxBodyBytes = 8192;
    private const int MaxDepth = 4;
    private const int MaxFields = 40;

    public static async Task LogRequestAsync(HttpContext http, string channelId)
    {
        var request = http.Request;

        var bodyBytes = 0;
        var bodyShape = "(none)";

        if (request.ContentLength is > 0)
        {
            request.EnableBuffering();

            var buffer = new byte[Math.Min(MaxBodyBytes, (int)Math.Max(0, request.ContentLength.Value))];
            bodyBytes = await request.Body.ReadAsync(buffer);

            // Never leave the stream consumed for the endpoint itself.
            request.Body.Position = 0;

            bodyShape = ShapeOf(buffer.AsSpan(0, bodyBytes));
        }

        Log.Information(
            "DIAG configs request: channel={Channel} method={Method} path={Path} query={Query} "
            + "contentType={ContentType} contentLength={ContentLength} bodyBytes={BodyBytes} "
            + "bodyShape={BodyShape} headerNames={HeaderNames}",
            channelId,
            request.Method,
            request.Path.Value,
            string.IsNullOrEmpty(request.QueryString.Value) ? "(none)" : request.QueryString.Value,
            request.ContentType ?? "(none)",
            request.ContentLength?.ToString() ?? "(none)",
            bodyBytes,
            bodyShape,
            HeaderNames(request));
    }

    public static void LogResponse(string channelId)
    {
        var keys = typeof(Models.ConfigDto)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? p.Name);

        Log.Information(
            "DIAG configs response: channel={Channel} status=200 contentType=application/json "
            + "topLevelKeys={Keys}",
            channelId,
            string.Join(",", keys));
    }

    /// <summary>Header <b>names</b> only — values are never read into the log.</summary>
    private static string HeaderNames(HttpRequest request)
    {
        var names = request.Headers.Keys
            .Select(k => k.ToLowerInvariant())
            .OrderBy(k => k, StringComparer.Ordinal);

        return string.Join(",", names);
    }

    /// <summary>JSON shape with names and value kinds; values are discarded.</summary>
    private static string ShapeOf(ReadOnlySpan<byte> body)
    {
        if (body.IsEmpty)
        {
            return "(empty)";
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body.ToArray());
        }
        catch (JsonException)
        {
            return $"(non-json, {body.Length} bytes)";
        }

        using (document)
        {
            var fields = 0;
            return Walk(document.RootElement, 0, ref fields);
        }
    }

    private static string Walk(JsonElement element, int depth, ref int fields)
    {
        if (fields >= MaxFields)
        {
            return "…";
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (depth >= MaxDepth)
                {
                    fields++;
                    return "{…}";
                }

                var parts = new List<string>();
                foreach (var property in element.EnumerateObject())
                {
                    if (fields >= MaxFields)
                    {
                        parts.Add("…");
                        break;
                    }

                    fields++;
                    parts.Add($"{property.Name}:{Walk(property.Value, depth + 1, ref fields)}");
                }

                return "{" + string.Join(",", parts) + "}";

            case JsonValueKind.Array:
                fields++;
                return element.GetArrayLength() == 0
                    ? "[0]"
                    : $"[{element.GetArrayLength()}x{KindOfFirst(element)}]";

            default:
                fields++;
                return element.ValueKind switch
                {
                    JsonValueKind.String => "string",
                    JsonValueKind.Number => "number",
                    JsonValueKind.True or JsonValueKind.False => "bool",
                    JsonValueKind.Null => "null",
                    _ => element.ValueKind.ToString(),
                };
        }
    }

    private static string KindOfFirst(JsonElement array)
    {
        foreach (var item in array.EnumerateArray())
        {
            return item.ValueKind.ToString().ToLowerInvariant();
        }

        return "empty";
    }
}
