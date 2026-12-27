using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Server.IO;
using NyxRaidCompanion.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Locales;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class LocaleSettingsStore
{
    private const string DefaultLocaleCode = "en";
    private const string FileName = "locale.json";
    private static readonly JsonSerializerOptions s_readOptions = new() { PropertyNameCaseInsensitive = true };

    private readonly object _gate = new();
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly SptGlobalLocaleDiscovery? _discovery;
    private readonly Func<string?>? _desiredLocaleProvider;
    private readonly string? _customFilePath;
    private readonly Func<long> _tickCountProvider;

    private volatile bool _loaded;
    private long _retryAfter;
    private volatile LocaleSettingsDto _settings = LocaleSettingsDto.Default;

    public LocaleSettingsStore(
        ISptLogger<NyxRaidCompanionMod> logger,
        LocaleService? localeService = null,
        SptGlobalLocaleDiscovery? discovery = null)
        : this(
            logger,
            discovery,
            localeService is null ? null : () => localeService.GetDesiredGameLocale(),
            filePath: null)
    {
    }

    internal LocaleSettingsStore(
        ISptLogger<NyxRaidCompanionMod> logger,
        SptGlobalLocaleDiscovery? discovery,
        Func<string?>? desiredLocaleProvider,
        string? filePath,
        Func<long>? tickCountProvider = null)
    {
        _logger = logger;
        _tickCountProvider = tickCountProvider ?? (static () => Environment.TickCount64);
        _discovery = discovery;
        _desiredLocaleProvider = desiredLocaleProvider;
        _customFilePath = string.IsNullOrWhiteSpace(filePath) ? null : filePath;
    }

    public LocaleSettingsDto Get()
    {
        if (_loaded)
        {
            return _settings;
        }

        lock (_gate)
        {
            EnsureLoaded();
            return _settings;
        }
    }

    public void Save(LocaleSettingsDto settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            EnsureLoaded(forWrite: true);
            var fallback = ResolveInitialLocaleSettings();
            var sanitized = Sanitize(settings) ?? fallback;
            var path = ResolvePath();
            JsonFileBackedStore.Save(path, sanitized, Sanitize);
            _settings = sanitized;
            _loaded = IsDiscoveryReady();
        }
    }

    private void EnsureLoaded(bool forWrite = false)
    {
        if (!forWrite && (_loaded || _tickCountProvider() < _retryAfter))
        {
            return;
        }

        var path = ResolvePath();
        var result = JsonFileBackedStore.Read<LocaleSettingsDto>(
            path,
            RaidBoardVersions.Schemas.Locale,
            root => Sanitize(root.Deserialize<LocaleSettingsDto>(s_readOptions)),
            LogLoadFailure);

        _retryAfter = result.CanCache ? 0 : _tickCountProvider() + 5000;
        _loaded = false;
        if (forWrite)
        {
            JsonFileBackedStore.PrepareWrite(path, result);
        }

        if (result.Status != JsonStoreLoadStatus.TransientError)
        {
            _settings = result.Value ?? ResolveInitialLocaleSettings();
        }
        _loaded = result.CanCache && IsDiscoveryReady();
    }

    private bool IsDiscoveryReady()
        => _discovery is null || _discovery.DiscoverLanguages().Count > 0;

    private LocaleSettingsDto ResolveInitialLocaleSettings()
    {
        if (_desiredLocaleProvider is not null)
        {
            try
            {
                var desired = _desiredLocaleProvider();
                if (_discovery is not null && _discovery.TryResolveSupportedLocaleCode(desired, out var localeCode))
                {
                    return new LocaleSettingsDto(localeCode);
                }
            }
            catch
            {
                // Desired game locale may be unavailable during isolated startup/tests.
            }
        }

        return LocaleSettingsDto.Default;
    }

    private void LogLoadFailure(string message)
        => _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Locale settings: {message}");

    private LocaleSettingsDto? Sanitize(LocaleSettingsDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        var code = (dto.LocaleCode ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        if (_discovery is not null)
        {
            return _discovery.TryResolveSupportedLocaleCode(code, out var localeCode)
                ? dto with { LocaleCode = localeCode, SchemaVersion = RaidBoardVersions.Schemas.Locale }
                : null;
        }

        return dto with { LocaleCode = code, SchemaVersion = RaidBoardVersions.Schemas.Locale };
    }

    private string ResolvePath()
    {
        if (_customFilePath is not null)
        {
            return _customFilePath;
        }

        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, FileName);
    }

    public sealed record LocaleSettingsDto(
        string LocaleCode,
        [property: JsonPropertyName("schemaVersion")] int SchemaVersion = RaidBoardVersions.Schemas.Locale)
    {
        public static LocaleSettingsDto Default => new(LocaleCode: DefaultLocaleCode);
    }
}
