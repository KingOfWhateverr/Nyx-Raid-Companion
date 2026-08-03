using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardEndpointUtilities
{
    internal const int MaxJsonRequestBodyBytes = 1024 * 1024;
    private const long FailureLogIntervalMilliseconds = 30_000;
    private static readonly object FailureLogGate = new();
    private static readonly Dictionary<string, FailureLogState> FailureLogs = new(StringComparer.OrdinalIgnoreCase);

    public static readonly JsonSerializerOptions DumpJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static async Task<JsonBodyReadResult> ReadJsonBodyAsync(HttpContext context)
    {
        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return JsonBodyReadResult.NotApplicable();
        }

        if (context.Request.ContentLength == 0)
        {
            return JsonBodyReadResult.Missing();
        }

        if (context.Request.ContentLength > MaxJsonRequestBodyBytes)
        {
            return JsonBodyReadResult.TooLarge();
        }

        if (!IsJsonContentType(context.Request.ContentType))
        {
            return JsonBodyReadResult.UnsupportedMediaType();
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
                    return JsonBodyReadResult.TooLarge();
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted);
            }

            if (buffer.Length == 0)
            {
                return JsonBodyReadResult.Missing();
            }

            return JsonBodyReadResult.Success(JsonDocument.Parse(
                buffer.ToArray(),
                new JsonDocumentOptions { AllowTrailingCommas = true }));
        }
        catch (JsonException)
        {
            return JsonBodyReadResult.InvalidJson();
        }
        catch (IOException)
        {
            return JsonBodyReadResult.InvalidJson();
        }
        finally
        {
            if (context.Request.Body.CanSeek)
            {
                context.Request.Body.Position = 0;
            }
        }
    }

    public static async Task<bool> WriteJsonBodyErrorIfAnyAsync(
        HttpContext context,
        JsonBodyReadResult result,
        bool bodyRequired = false)
    {
        var error = result.Status switch
        {
            JsonBodyReadStatus.Missing when bodyRequired => (StatusCodes.Status400BadRequest, "missing_body"),
            JsonBodyReadStatus.UnsupportedMediaType => (StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type"),
            JsonBodyReadStatus.TooLarge => (StatusCodes.Status413PayloadTooLarge, "request_body_too_large"),
            JsonBodyReadStatus.InvalidJson => (StatusCodes.Status400BadRequest, "invalid_json"),
            _ => default,
        };

        if (error == default)
        {
            return false;
        }

        context.Response.StatusCode = error.Item1;
        context.Response.Headers["Cache-Control"] = "no-store";
        await context.Response.WriteAsJsonAsync(new { ok = false, error = error.Item2 });
        return true;
    }

    private static bool IsJsonContentType(string? contentType)
    {
        if (!MediaTypeHeaderValue.TryParse(contentType, out var parsed) || !parsed.MediaType.HasValue)
        {
            return false;
        }

        var mediaType = parsed.MediaType.Value;
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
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

    public static void LogFailureRateLimited(
        ISptLogger<NyxsQuestTrackerMod> logger,
        string operation,
        Exception exception)
    {
        var key = string.IsNullOrWhiteSpace(operation) ? "endpoint" : operation.Trim();
        var now = Environment.TickCount64;
        var suppressed = 0;

        lock (FailureLogGate)
        {
            if (FailureLogs.TryGetValue(key, out var previous)
                && now - previous.LastLoggedMilliseconds < FailureLogIntervalMilliseconds)
            {
                previous.SuppressedCount++;
                return;
            }

            if (previous is not null)
            {
                suppressed = previous.SuppressedCount;
            }

            FailureLogs[key] = new FailureLogState(now);
        }

        var suppressedSuffix = suppressed == 0
            ? string.Empty
            : $" (suppressed {suppressed} repeated failure(s))";

        try
        {
            logger.Error($"[Nyx''s Quest Tracker] {key} failed{suppressedSuffix}: {exception}");
        }
        catch
        {
            // Diagnostics must never turn a contained endpoint failure into a host-level exception.
        }
    }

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

    private sealed class FailureLogState
    {
        public FailureLogState(long lastLoggedMilliseconds)
        {
            LastLoggedMilliseconds = lastLoggedMilliseconds;
        }

        public long LastLoggedMilliseconds { get; }

        public int SuppressedCount { get; set; }
    }
}

internal sealed record IndexBuildStateSnapshotDto(
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("startedUtc")] string? StartedUtc,
    [property: JsonPropertyName("completedUtc")] string? CompletedUtc,
    [property: JsonPropertyName("lastError")] string? LastError);

internal enum JsonBodyReadStatus
{
    Success,
    NotApplicable,
    Missing,
    UnsupportedMediaType,
    TooLarge,
    InvalidJson,
}

internal sealed class JsonBodyReadResult : IDisposable
{
    private JsonBodyReadResult(JsonBodyReadStatus status, JsonDocument? document = null)
    {
        Status = status;
        Document = document;
    }

    public JsonBodyReadStatus Status { get; }

    public JsonDocument? Document { get; }

    public static JsonBodyReadResult Success(JsonDocument document) => new(JsonBodyReadStatus.Success, document);

    public static JsonBodyReadResult NotApplicable() => new(JsonBodyReadStatus.NotApplicable);

    public static JsonBodyReadResult Missing() => new(JsonBodyReadStatus.Missing);

    public static JsonBodyReadResult UnsupportedMediaType() => new(JsonBodyReadStatus.UnsupportedMediaType);

    public static JsonBodyReadResult TooLarge() => new(JsonBodyReadStatus.TooLarge);

    public static JsonBodyReadResult InvalidJson() => new(JsonBodyReadStatus.InvalidJson);

    public void Dispose() => Document?.Dispose();
}
