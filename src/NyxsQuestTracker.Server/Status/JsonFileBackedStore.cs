using System;
using System.IO;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Status;

#pragma warning disable CS1591

/// <summary>
/// Small helper for persisted JSON state stored under the mod data directory.
/// Intentionally minimal; locking and path selection remain the responsibility of callers.
/// </summary>
internal static class JsonFileBackedStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static T LoadOrDefault<T>(string path, T @default, Func<T?, T?>? sanitize = null)
        where T : class
    {
        if (!File.Exists(path))
        {
            return @default;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<T>(json);
            var sanitized = sanitize is null ? dto : sanitize(dto);
            return sanitized ?? @default;
        }
        catch
        {
            // If the file is missing/unreadable/corrupted, fall back to defaults.
            return @default;
        }
    }

    public static T? TryLoad<T>(string path, Func<T?, T?>? sanitize = null)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<T>(json);
            return sanitize is null ? dto : sanitize(dto);
        }
        catch
        {
            return null;
        }
    }

    public static void Save<T>(string path, T value, Func<T?, T?>? sanitize = null)
        where T : class
    {
        var dto = sanitize is null ? value : sanitize(value);
        if (dto is null)
        {
            return;
        }

        var json = JsonSerializer.Serialize(dto, Options);
        File.WriteAllText(path, json);
    }
}

#pragma warning restore CS1591
