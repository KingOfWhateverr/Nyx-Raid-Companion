using System;
using System.Globalization;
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
        => Read(path, int.MaxValue, root =>
        {
            var dto = root.Deserialize<T>(ReadOptions);
            return sanitize is null ? dto : sanitize(dto);
        }, reportFailure).Value ?? @default;

    public static JsonStoreLoadResult<T> Load<T>(
        string path, int supportedSchemaVersion, Func<T?, T?> sanitize, Action<string>? reportFailure)
        where T : class
        => Read(path, supportedSchemaVersion, root => sanitize(root.Deserialize<T>(ReadOptions)), reportFailure);

    public static JsonStoreLoadResult<T> Read<T>(
        string path, int supportedSchemaVersion, Func<JsonElement, T?> parse, Action<string>? reportFailure)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new JsonException("Expected a JSON object.");
            }

            foreach (var property in root.EnumerateObject())
            {
                if (property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)
                    && double.TryParse(property.Value.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var version)
                    && version > supportedSchemaVersion)
                {
                    reportFailure?.Invoke($"Unsupported schema version {version} in '{path}'.");
                    return new(JsonStoreLoadStatus.UnsupportedSchema, null);
                }
            }

            return new(JsonStoreLoadStatus.Loaded, parse(root));
        }
        catch (FileNotFoundException)
        {
            return new(JsonStoreLoadStatus.Missing, null);
        }
        catch (DirectoryNotFoundException)
        {
            return new(JsonStoreLoadStatus.Missing, null);
        }
        catch (JsonException ex)
        {
            reportFailure?.Invoke($"Could not parse '{path}': {ex.Message}");
            return new(JsonStoreLoadStatus.CorruptJson, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            reportFailure?.Invoke($"Could not read '{path}': {ex.Message}");
            return new(JsonStoreLoadStatus.TransientError, null, ex);
        }
    }

    // Refuse to overwrite a newer schemaVersion to preserve fields this version cannot read.
    // Before replacing corrupt JSON, keep a recovery copy in a .corrupt.<timestamp>.bak file.
    public static void PrepareWrite<T>(string path, JsonStoreLoadResult<T> result) where T : class
    {
        switch (result.Status)
        {
            case JsonStoreLoadStatus.TransientError:
                throw new IOException($"Cannot write '{path}' while it is unreadable.", result.Error);
            case JsonStoreLoadStatus.UnsupportedSchema:
                throw new IOException($"Cannot overwrite '{path}' because its schema version is newer than supported.");
            case JsonStoreLoadStatus.CorruptJson:
                BackupCorruptFile(path);
                break;
        }
    }

    private static void BackupCorruptFile(string path)
    {
        var timestamp = DateTimeOffset.UtcNow;
        string backupPath;
        do
        {
            backupPath = $"{path}.corrupt.{timestamp.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}.bak";
            timestamp = timestamp.AddSeconds(1);
        }
        while (File.Exists(backupPath));

        File.Copy(path, backupPath, overwrite: false);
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

internal enum JsonStoreLoadStatus
{
    Missing,
    Loaded,
    TransientError,
    CorruptJson,
    UnsupportedSchema
}

internal readonly record struct JsonStoreLoadResult<T>(
    JsonStoreLoadStatus Status, T? Value, Exception? Error = null)
    where T : class
{
    public bool CanCache => Status is JsonStoreLoadStatus.Missing or JsonStoreLoadStatus.Loaded;
}
