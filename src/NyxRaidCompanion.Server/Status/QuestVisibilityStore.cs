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
public sealed class QuestVisibilityStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly string? _customFilePath;
    private const string FileName = "quest-visibility.json";

    private bool _loaded;
    private QuestVisibilitySettingsDto _settings = QuestVisibilitySettingsDto.Default;

    public QuestVisibilityStore(ISptLogger<NyxRaidCompanionMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal QuestVisibilityStore(ISptLogger<NyxRaidCompanionMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public QuestVisibilitySettingsDto Get()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(QuestVisibilitySettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            EnsureLoaded();
            var normalized = Normalize(settings);
            var path = ResolvePath();
            JsonFileBackedStore.Save(path, normalized);
            _settings = normalized;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var path = ResolvePath();
        _settings = LoadFromPathOrDefault(path);
        _loaded = true;
    }

    private QuestVisibilitySettingsDto LoadFromPathOrDefault(string path)
    {
        if (!File.Exists(path))
        {
            return QuestVisibilitySettingsDto.Default;
        }

        try
        {
            var json = File.ReadAllText(path);
            return ParseOrMigrate(json) ?? QuestVisibilitySettingsDto.Default;
        }
        catch (JsonException ex)
        {
            LogLoadFailure($"Could not parse '{path}': {ex.Message}");
            return QuestVisibilitySettingsDto.Default;
        }
        catch (UnauthorizedAccessException ex)
        {
            LogLoadFailure($"Could not access '{path}': {ex.Message}");
            return QuestVisibilitySettingsDto.Default;
        }
        catch (IOException ex)
        {
            LogLoadFailure($"Could not read '{path}': {ex.Message}");
            return QuestVisibilitySettingsDto.Default;
        }
    }

    internal static QuestVisibilitySettingsDto? ParseOrMigrate(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var schemaVersion = ReadInt(root, "schemaVersion") ?? 0;
        var hasV2ModeProperty = HasProperty(root, "christmasMode")
            || HasProperty(root, "halloweenMode")
            || HasProperty(root, "mortarStrikesMode")
            || HasProperty(root, "otherEventsMode");

        if (schemaVersion >= RaidBoardVersions.Schemas.QuestVisibility || hasV2ModeProperty)
        {
            return new QuestVisibilitySettingsDto(
                schemaVersion: RaidBoardVersions.Schemas.QuestVisibility,
                christmasMode: ReadMode(root, "christmasMode", EventVisibilityModes.Auto),
                halloweenMode: ReadMode(root, "halloweenMode", EventVisibilityModes.Auto),
                mortarStrikesMode: ReadMode(root, "mortarStrikesMode", EventVisibilityModes.Auto),
                otherEventsMode: ReadMode(root, "otherEventsMode", EventVisibilityModes.Auto),
                showArenaQuests: ReadBool(root, "showArenaQuests", defaultValue: true));
        }

        // Legacy v1 payload migration.
        var showAll = ReadBool(root, "showAllEventQuests", defaultValue: true);
        var showChristmas = ReadBool(root, "showChristmasEventQuests", defaultValue: true);
        var showHalloween = ReadBool(root, "showHalloweenEventQuests", defaultValue: true);
        var showMortar = ReadBool(root, "showMortarStrikesEventQuests", defaultValue: false);
        var showArena = ReadBool(root, "showArenaQuests", defaultValue: true);

        if (showAll && showChristmas && showHalloween && !showMortar && showArena)
        {
            return QuestVisibilitySettingsDto.Default;
        }

        return new QuestVisibilitySettingsDto(
            schemaVersion: RaidBoardVersions.Schemas.QuestVisibility,
            christmasMode: EventVisibilityModes.FromLegacyBool(showChristmas),
            halloweenMode: EventVisibilityModes.FromLegacyBool(showHalloween),
            mortarStrikesMode: EventVisibilityModes.FromLegacyBool(showMortar),
            otherEventsMode: EventVisibilityModes.FromLegacyBool(showAll),
            showArenaQuests: showArena);
    }

    private static QuestVisibilitySettingsDto Normalize(QuestVisibilitySettingsDto settings)
        => new(
            schemaVersion: RaidBoardVersions.Schemas.QuestVisibility,
            christmasMode: EventVisibilityModes.Normalize(settings.ChristmasMode),
            halloweenMode: EventVisibilityModes.Normalize(settings.HalloweenMode),
            mortarStrikesMode: EventVisibilityModes.Normalize(settings.MortarStrikesMode),
            otherEventsMode: EventVisibilityModes.Normalize(settings.OtherEventsMode),
            showArenaQuests: settings.ShowArenaQuests);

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
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Quest visibility settings: {message}");

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record QuestVisibilitySettingsDto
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

        [JsonPropertyName("showArenaQuests")]
        public bool ShowArenaQuests { get; init; }

        [JsonConstructor]
        public QuestVisibilitySettingsDto(
            int schemaVersion,
            string christmasMode,
            string halloweenMode,
            string mortarStrikesMode,
            string otherEventsMode,
            bool showArenaQuests)
        {
            SchemaVersion = schemaVersion >= RaidBoardVersions.Schemas.QuestVisibility
                ? schemaVersion
                : RaidBoardVersions.Schemas.QuestVisibility;
            ChristmasMode = EventVisibilityModes.Normalize(christmasMode);
            HalloweenMode = EventVisibilityModes.Normalize(halloweenMode);
            MortarStrikesMode = EventVisibilityModes.Normalize(mortarStrikesMode);
            OtherEventsMode = EventVisibilityModes.Normalize(otherEventsMode);
            ShowArenaQuests = showArenaQuests;
        }

        public QuestVisibilitySettingsDto(
            bool ShowAllEventQuests,
            bool ShowChristmasEventQuests,
            bool ShowHalloweenEventQuests,
            bool ShowMortarStrikesEventQuests,
            bool ShowArenaQuests)
            : this(
                schemaVersion: RaidBoardVersions.Schemas.QuestVisibility,
                christmasMode: EventVisibilityModes.FromLegacyBool(ShowChristmasEventQuests),
                halloweenMode: EventVisibilityModes.FromLegacyBool(ShowHalloweenEventQuests),
                mortarStrikesMode: EventVisibilityModes.FromLegacyBool(ShowMortarStrikesEventQuests),
                otherEventsMode: EventVisibilityModes.FromLegacyBool(ShowAllEventQuests),
                showArenaQuests: ShowArenaQuests)
        {
        }

        public static QuestVisibilitySettingsDto Default => new(
            schemaVersion: RaidBoardVersions.Schemas.QuestVisibility,
            christmasMode: EventVisibilityModes.Auto,
            halloweenMode: EventVisibilityModes.Auto,
            mortarStrikesMode: EventVisibilityModes.Auto,
            otherEventsMode: EventVisibilityModes.Auto,
            showArenaQuests: true);
    }
}
