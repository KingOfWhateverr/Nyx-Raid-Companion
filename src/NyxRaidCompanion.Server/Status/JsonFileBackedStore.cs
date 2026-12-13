using System;
using System.IO;
using System.Text.Json;
using NyxRaidCompanion.Server.IO;

namespace NyxRaidCompanion.Server.Status;


internal static class JsonFileBackedStore
{
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static T LoadOrDefault<T>(
        string path,
        T @default,
        Func<T?, T?>? sanitize = null,
        Action<string>? reportFailure = null)
        where T : class
    {
        if (!File.Exists(path))
        {
            return @default;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<T>(json, ReadOptions);
            var sanitized = sanitize is null ? dto : sanitize(dto);
            return sanitized ?? @default;
        }
        catch (JsonException ex)
        {
            reportFailure?.Invoke($"Could not parse '{path}': {ex.Message}");
            return @default;
        }
        catch (UnauthorizedAccessException ex)
        {
            reportFailure?.Invoke($"Could not access '{path}': {ex.Message}");
            return @default;
        }
        catch (IOException ex)
        {
            reportFailure?.Invoke($"Could not read '{path}': {ex.Message}");
            return @default;
        }
    }

    public static T? TryLoad<T>(
        string path,
        Func<T?, T?>? sanitize = null,
        Action<string>? reportFailure = null)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path);
            var dto = JsonSerializer.Deserialize<T>(json, ReadOptions);
            return sanitize is null ? dto : sanitize(dto);
        }
        catch (JsonException ex)
        {
            reportFailure?.Invoke($"Could not parse '{path}': {ex.Message}");
            return null;
        }
        catch (UnauthorizedAccessException ex)
        {
            reportFailure?.Invoke($"Could not access '{path}': {ex.Message}");
            return null;
        }
        catch (IOException ex)
        {
            reportFailure?.Invoke($"Could not read '{path}': {ex.Message}");
            return null;
        }
    }

    public static void Save<T>(string path, T value, Func<T?, T?>? sanitize = null, bool overwrite = true)
        where T : class
    {
        var dto = sanitize is null ? value : sanitize(value);
        if (dto is null)
        {
            return;
        }

        var json = JsonSerializer.Serialize(dto, WriteOptions);
        AtomicFileWriter.WriteAllText(path, json, overwrite);
    }
}
