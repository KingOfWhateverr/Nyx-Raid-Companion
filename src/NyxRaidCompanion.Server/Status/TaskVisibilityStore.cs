using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class TaskVisibilityStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly string? _customFilePath;
    private const string FileName = "task-visibility.json";

    private bool _loaded;
    private long _retryAfter;
    private TaskVisibilitySettingsDto _settings = TaskVisibilitySettingsDto.Default;

    public TaskVisibilityStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal TaskVisibilityStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public TaskVisibilitySettingsDto Get()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public string GetRevision()
    {
        var s = Get();
        return $"{s.ChristmasMode}:{s.HalloweenMode}:{s.MortarStrikesMode}:{s.OtherEventsMode}:{(s.ShowArenaTasks ? '1' : '0')}";
    }

    public void Save(TaskVisibilitySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);
            var normalized = Normalize(settings);
            var path = ResolvePath();
            JsonFileBackedStore.Save(path, normalized);
            _settings = normalized;
            _loaded = true;
        }
    }

    public TaskVisibilitySettingsDto Update(Func<TaskVisibilitySettingsDto, TaskVisibilitySettingsDto> updater)
    {
        ArgumentNullException.ThrowIfNull(updater);

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);
            var next = Normalize(updater(_settings) ?? throw new InvalidOperationException("Updated visibility settings cannot be null."));
            var path = ResolvePath();
            JsonFileBackedStore.Save(path, next);
            _settings = next;
            _loaded = true;
            return _settings;
        }
    }

    private void EnsureLoaded(bool forWrite = false)
    {
        if (!forWrite && (_loaded || Environment.TickCount64 < _retryAfter))
        {
            return;
        }

        var path = ResolvePath();
        var result = LoadFromPath(path);
        _retryAfter = result.CanCache ? 0 : Environment.TickCount64 + 5000;
        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _settings = result.Value ?? TaskVisibilitySettingsDto.Default;
        }
    }

    private JsonStoreLoadResult<TaskVisibilitySettingsDto> LoadFromPath(string path)
        => JsonFileBackedStore.Read<TaskVisibilitySettingsDto>(
            path, RaidBoardVersions.Schemas.TaskVisibility, ParseOrMigrate, LogLoadFailure);

    internal static TaskVisibilitySettingsDto? ParseOrMigrate(string json)
    {
        using var document = JsonDocument.Parse(json);
        return ParseOrMigrate(document.RootElement);
    }

    private static TaskVisibilitySettingsDto? ParseOrMigrate(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new TaskVisibilitySettingsDto(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: ReadMode(root, "christmasMode", EventVisibilityModes.Auto),
            halloweenMode: ReadMode(root, "halloweenMode", EventVisibilityModes.Auto),
            mortarStrikesMode: ReadMode(root, "mortarStrikesMode", EventVisibilityModes.Auto),
            otherEventsMode: ReadMode(root, "otherEventsMode", EventVisibilityModes.Auto),
            showArenaTasks: ReadBool(root, "showArenaTasks", defaultValue: true));
    }

    private static TaskVisibilitySettingsDto Normalize(TaskVisibilitySettingsDto settings)
        => new(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: EventVisibilityModes.Normalize(settings.ChristmasMode),
            halloweenMode: EventVisibilityModes.Normalize(settings.HalloweenMode),
            mortarStrikesMode: EventVisibilityModes.Normalize(settings.MortarStrikesMode),
            otherEventsMode: EventVisibilityModes.Normalize(settings.OtherEventsMode),
            showArenaTasks: settings.ShowArenaTasks);

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var property in obj.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string ReadMode(JsonElement obj, string name, string defaultValue)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return defaultValue;
        }

        return EventVisibilityModes.Normalize(prop.GetString(), defaultValue);
    }

    private static bool ReadBool(JsonElement obj, string name, bool defaultValue)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
        {
            return defaultValue;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(prop.GetString(), out var parsed) => parsed,
            _ => defaultValue,
        };
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Task visibility settings: {message}");

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record TaskVisibilitySettingsDto
    {
        [JsonPropertyName("schemaVersion")]
        public int SchemaVersion { get; init; }

        [JsonPropertyName("christmasMode")]
        public string ChristmasMode { get; init; }

        [JsonPropertyName("halloweenMode")]
        public string HalloweenMode { get; init; }

        [JsonPropertyName("mortarStrikesMode")]
        public string MortarStrikesMode { get; init; }

        [JsonPropertyName("otherEventsMode")]
        public string OtherEventsMode { get; init; }

        [JsonPropertyName("showArenaTasks")]
        public bool ShowArenaTasks { get; init; }

        [JsonConstructor]
        public TaskVisibilitySettingsDto(
            int schemaVersion,
            string christmasMode,
            string halloweenMode,
            string mortarStrikesMode,
            string otherEventsMode,
            bool showArenaTasks)
        {
            SchemaVersion = schemaVersion >= RaidBoardVersions.Schemas.TaskVisibility
                ? schemaVersion
                : RaidBoardVersions.Schemas.TaskVisibility;
            ChristmasMode = EventVisibilityModes.Normalize(christmasMode);
            HalloweenMode = EventVisibilityModes.Normalize(halloweenMode);
            MortarStrikesMode = EventVisibilityModes.Normalize(mortarStrikesMode);
            OtherEventsMode = EventVisibilityModes.Normalize(otherEventsMode);
            ShowArenaTasks = showArenaTasks;
        }

        public static TaskVisibilitySettingsDto Default => new(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: EventVisibilityModes.Auto,
            halloweenMode: EventVisibilityModes.Auto,
            mortarStrikesMode: EventVisibilityModes.Auto,
            otherEventsMode: EventVisibilityModes.Auto,
            showArenaTasks: true);
    }
}
