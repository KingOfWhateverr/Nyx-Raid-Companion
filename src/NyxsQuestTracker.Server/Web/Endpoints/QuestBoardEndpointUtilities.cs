using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using NyxsQuestTracker.Server.Indexing;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardEndpointUtilities
{
    internal const int MaxJsonRequestBodyBytes = 1024 * 1024;

    public static readonly JsonSerializerOptions DumpJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static async Task<JsonDocument?> TryParseJsonBodyAsync(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return null;
        }

        if (context.Request.ContentLength is null || context.Request.ContentLength == 0)
        {
            return null;
        }

        if (context.Request.ContentLength > MaxJsonRequestBodyBytes)
        {
            return null;
        }

        var ct = context.Request.ContentType;
        if (ct is null || !ct.Contains("application/json", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        context.Request.EnableBuffering();
        try
        {
            using var buffer = new MemoryStream(
                context.Request.ContentLength is > 0 and <= MaxJsonRequestBodyBytes
                    ? (int)context.Request.ContentLength.Value
                    : 0);
            var chunk = new byte[81920];
            while (true)
            {
                var read = await context.Request.Body.ReadAsync(chunk, context.RequestAborted);
                if (read == 0)
                {
                    break;
                }

                if (buffer.Length + read > MaxJsonRequestBodyBytes)
                {
                    return null;
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted);
            }

            var doc = JsonDocument.Parse(
                buffer.ToArray(),
                new JsonDocumentOptions { AllowTrailingCommas = true });
            context.Request.Body.Position = 0;
            return doc;
        }
        catch
        {
            context.Request.Body.Position = 0;
            return null;
        }
        finally
        {
            context.Request.Body.Position = 0;
        }
    }

    public static string? GetStringParam(HttpContext context, JsonDocument? body, params string[] keys)
    {
        foreach (var key in keys)
        {
            var q = context.Request.Query[key].FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(q))
            {
                return q;
            }
        }

        if (body is null)
        {
            return null;
        }

        foreach (var key in keys)
        {
            if (!body.RootElement.TryGetProperty(key, out var value))
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.String)
            {
                var s = value.GetString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return s;
                }
            }
            else if (value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                var s = value.ToString();
                if (!string.IsNullOrWhiteSpace(s))
                {
                    return s;
                }
            }
        }

        return null;
    }

    public static bool GetBoolParam(HttpContext context, JsonDocument? body, string key, bool defaultValue)
    {
        var q = context.Request.Query[key].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(q))
        {
            return ParseBool(q, defaultValue);
        }

        if (body is null)
        {
            return defaultValue;
        }

        if (!body.RootElement.TryGetProperty(key, out var value))
        {
            return defaultValue;
        }

        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt32(out var i))
            {
                return i != 0;
            }

            return defaultValue;
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return ParseBool(value.GetString(), defaultValue);
        }

        return defaultValue;
    }

    public static bool ParseBool(string? value, bool defaultValue)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return defaultValue;
        }

        if (bool.TryParse(value, out var b))
        {
            return b;
        }

        if (int.TryParse(value, out var i))
        {
            return i != 0;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "y" or "yes" or "on" => true,
            "n" or "no" or "off" => false,
            _ => defaultValue
        };
    }

    public static IReadOnlyList<string> ParseCommaSeparatedIds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Array.Empty<string>();
        }

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<bool> RejectGetMutationAsync(HttpContext context, bool mutationRequested)
    {
        if (!mutationRequested || !HttpMethods.IsGet(context.Request.Method))
        {
            return false;
        }

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        context.Response.Headers["Cache-Control"] = "no-store";
        await context.Response.WriteAsJsonAsync(new
        {
            ok = false,
            error = "post_required_for_mutation"
        }, DumpJsonOptions);
        return true;
    }

    public static object? TryFilterRawQuestDb(object? raw, string questId)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is System.Collections.IDictionary dict)
        {
            return dict.Contains(questId) ? dict[questId] : null;
        }

        if (raw is System.Collections.IEnumerable enumerable && raw is not string)
        {
            foreach (var item in enumerable)
            {
                if (item is null)
                {
                    continue;
                }

                var id = TryGetIdString(item);
                if (id is not null && id.Equals(questId, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }
        }

        return null;
    }

    public static IndexBuildStateSnapshotDto ToIndexBuildStateSnapshot(QuestIndexProvider.IndexBuildStateSnapshot snapshot)
        => new(
            State: snapshot.State,
            StartedUtc: snapshot.StartedUtc,
            CompletedUtc: snapshot.CompletedUtc,
            LastError: snapshot.LastError);

    private static string? TryGetIdString(object item)
    {
        var type = item.GetType();
        foreach (var name in new[] { "Id", "_id", "id" })
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property is not null && property.GetIndexParameters().Length == 0)
            {
                var value = property.GetValue(item);
                if (value is not null)
                {
                    return value.ToString();
                }
            }
        }

        return null;
    }
}

internal sealed record IndexBuildStateSnapshotDto(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("startedUtc")] string? StartedUtc,
    [property: JsonPropertyName("completedUtc")] string? CompletedUtc,
    [property: JsonPropertyName("lastError")] string? LastError);
