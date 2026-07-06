using System.IO;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class QuestBoardRuntimeSettingsStore
{
    private static readonly object Gate = new();
    private const string FileName = "settings.json";

    private bool _loaded;
    private RuntimeSettingsDto _settings = RuntimeSettingsDto.Default;

    public RuntimeSettingsDto Get()
    {
        lock (Gate)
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

        _settings = JsonFileBackedStore.LoadOrDefault(GetPath(), RuntimeSettingsDto.Default, Sanitize);
        _loaded = true;
    }

    private static RuntimeSettingsDto? Sanitize(RuntimeSettingsDto? dto)
        => dto is null
            ? null
            : new RuntimeSettingsDto(
                EnableDebugEndpoints: dto.EnableDebugEndpoints,
                EnablePerformanceLogging: dto.EnablePerformanceLogging);

    private static string GetPath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record RuntimeSettingsDto(
        [property: JsonPropertyName("enableDebugEndpoints")] bool EnableDebugEndpoints,
        [property: JsonPropertyName("enablePerformanceLogging")] bool EnablePerformanceLogging)
    {
        public static RuntimeSettingsDto Default => new(
            EnableDebugEndpoints: false,
            EnablePerformanceLogging: false);
    }
}
