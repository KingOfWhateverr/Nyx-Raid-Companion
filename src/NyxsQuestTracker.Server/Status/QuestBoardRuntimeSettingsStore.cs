using System.IO;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestBoardRuntimeSettingsStore
{
    private readonly object _gate = new();
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private const string FileName = "settings.json";

    private readonly string? _customFilePath;
    private bool _loaded;
    private RuntimeSettingsDto _settings = RuntimeSettingsDto.Default;

    public QuestBoardRuntimeSettingsStore(ISptLogger<NyxsQuestTrackerMod> logger)
        : this(logger, filePath: null)
    {
    }

    internal QuestBoardRuntimeSettingsStore(ISptLogger<NyxsQuestTrackerMod> logger, string? filePath)
    {
        _logger = logger;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public RuntimeSettingsDto Get()
    {
        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        _settings = JsonFileBackedStore.LoadOrDefault(ResolvePath(), RuntimeSettingsDto.Default, Sanitize, LogLoadFailure);
        _loaded = true;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"[Nyx''s Quest Tracker] Runtime settings: {message}");

    private static RuntimeSettingsDto? Sanitize(RuntimeSettingsDto? dto)
        => dto is null
            ? null
            : new RuntimeSettingsDto(
                EnableDebugEndpoints: dto.EnableDebugEndpoints,
                EnablePerformanceLogging: dto.EnablePerformanceLogging,
                SchemaVersion: QuestBoardVersions.Schemas.RuntimeSettings);

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record RuntimeSettingsDto(
        [property: JsonPropertyName("enableDebugEndpoints")] bool EnableDebugEndpoints,
        [property: JsonPropertyName("enablePerformanceLogging")] bool EnablePerformanceLogging,
        [property: JsonPropertyName("schemaVersion")] int SchemaVersion = QuestBoardVersions.Schemas.RuntimeSettings)
    {
        public static RuntimeSettingsDto Default => new(
            EnableDebugEndpoints: false,
            EnablePerformanceLogging: false);
    }
}
