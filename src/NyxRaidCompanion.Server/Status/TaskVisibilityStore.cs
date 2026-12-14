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
    private const string LegacyFileName = "quest-visibility.json";

    private bool _loaded;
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
        if (_loaded && !forWrite)
        {
            return;
        }

        var path = ResolvePath();
        var sourcePath = path;
        var result = LoadFromPath(path);
        if (result.Status == JsonStoreLoadStatus.Missing)
        {
            var legacyPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, LegacyFileName);
            result = LoadFromPath(legacyPath);
            sourcePath = legacyPath;
            if (result.Value is { } settings)
            {
                try
                {
                    JsonFileBackedStore.Save(path, settings, overwrite: false);
                }
                catch (IOException) when (File.Exists(path))
                {
                    result = LoadFromPath(path);
                    sourcePath = path;
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
                {
                    LogLoadFailure($"Could not migrate '{legacyPath}' to '{path}': {ex.Message}");
                }
            }
        }

        _loaded = result.CanCache;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(sourcePath, result);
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

        var schemaVersion = ReadInt(root, "schemaVersion") ?? 0;
        var hasV2ModeProperty = HasProperty(root, "christmasMode")
            || HasProperty(root, "halloweenMode")
            || HasProperty(root, "mortarStrikesMode")
            || HasProperty(root, "otherEventsMode");
        var showArena = ReadBool(root, "showArenaTasks", ReadBool(root, "showArenaQuests", defaultValue: true));

        if (schemaVersion >= RaidBoardVersions.Schemas.TaskVisibility || hasV2ModeProperty)
        {
            return new TaskVisibilitySettingsDto(
                schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
                christmasMode: ReadMode(root, "christmasMode", EventVisibilityModes.Auto),
                halloweenMode: ReadMode(root, "halloweenMode", EventVisibilityModes.Auto),
                mortarStrikesMode: ReadMode(root, "mortarStrikesMode", EventVisibilityModes.Auto),
                otherEventsMode: ReadMode(root, "otherEventsMode", EventVisibilityModes.Auto),
                showArenaTasks: showArena);
        }

        // Legacy v1 payload migration.
        var showAll = ReadBool(root, "showAllEventQuests", defaultValue: true);
        var showChristmas = ReadBool(root, "showChristmasEventQuests", defaultValue: true);
        var showHalloween = ReadBool(root, "showHalloweenEventQuests", defaultValue: true);
        var showMortar = ReadBool(root, "showMortarStrikesEventQuests", defaultValue: false);

        if (showAll && showChristmas && showHalloween && !showMortar && showArena)
        {
            return TaskVisibilitySettingsDto.Default;
        }

        return new TaskVisibilitySettingsDto(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: EventVisibilityModes.FromLegacyBool(showChristmas),
            halloweenMode: EventVisibilityModes.FromLegacyBool(showHalloween),
            mortarStrikesMode: EventVisibilityModes.FromLegacyBool(showMortar),
            otherEventsMode: EventVisibilityModes.FromLegacyBool(showAll),
            showArenaTasks: showArena);
    }

    private static TaskVisibilitySettingsDto Normalize(TaskVisibilitySettingsDto settings)
        => new(
            schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
            christmasMode: EventVisibilityModes.Normalize(settings.ChristmasMode),
            halloweenMode: EventVisibilityModes.Normalize(settings.HalloweenMode),
            mortarStrikesMode: EventVisibilityModes.Normalize(settings.MortarStrikesMode),
            otherEventsMode: EventVisibilityModes.Normalize(settings.OtherEventsMode),
            showArenaTasks: settings.ShowArenaTasks);

    private static bool HasProperty(JsonElement obj, string name)
        => TryGetPropertyIgnoreCase(obj, name, out _);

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

    private static int? ReadInt(JsonElement obj, string name)
    {
        if (!TryGetPropertyIgnoreCase(obj, name, out var prop))
        {
            return null;
        }

        return prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var val) ? val : null;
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

        public TaskVisibilitySettingsDto(
            bool ShowAllEventTasks,
            bool ShowChristmasEventTasks,
            bool ShowHalloweenEventTasks,
            bool ShowMortarStrikesEventTasks,
            bool ShowArenaTasks)
            : this(
                schemaVersion: RaidBoardVersions.Schemas.TaskVisibility,
                christmasMode: EventVisibilityModes.FromLegacyBool(ShowChristmasEventTasks),
                halloweenMode: EventVisibilityModes.FromLegacyBool(ShowHalloweenEventTasks),
                mortarStrikesMode: EventVisibilityModes.FromLegacyBool(ShowMortarStrikesEventTasks),
                otherEventsMode: EventVisibilityModes.FromLegacyBool(ShowAllEventTasks),
                showArenaTasks: ShowArenaTasks)
        {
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
