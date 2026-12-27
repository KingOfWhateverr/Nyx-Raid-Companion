using System.Security.Cryptography;
using System.Text.Json;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Story;

// SPT 4.1 has no EFT 1.0 storyline tables; return an empty 0-chapter index so DI and /api/story/index stay healthy.
[Injectable(InjectionType.Singleton)]
public sealed class StoryIndexProvider
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<StorySideTaskImpactDto>> EmptyImpacts =
        new Dictionary<string, IReadOnlyList<StorySideTaskImpactDto>>(StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> EmptyVariableGroups =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    private static readonly StoryEvidenceCatalogDto EmptyEvidenceCatalog = new(
        MajorGroupId: string.Empty,
        MajorRequiredCount: 0,
        MinorGroupId: string.Empty,
        MajorItems: [],
        MinorItems: []);

    private readonly StoryLocalizationResolver _locale;
    private readonly Lock _sync = new();
    private StoryIndexResponseDto? _index;

    public StoryIndexProvider(TemplateTable templates, JsonUtil json, StoryLocalizationResolver locale, StoryIndexBuilder builder)
    {
        _ = templates;
        _ = json;
        _ = builder;
        _locale = locale;
    }

    public StoryIndexResponseDto Get()
    {
        lock (_sync)
        {
            var localeCode = _locale.Locale;
            if (_index != null && string.Equals(_index.Locale, localeCode, StringComparison.OrdinalIgnoreCase))
            {
                return _index;
            }

            _index = new StoryIndexResponseDto(
                ApiVersion: RaidBoardVersions.ApiVersion,
                StoryIndexVersion: string.Empty,
                Locale: localeCode,
                GeneratedAtUtc: DateTimeOffset.UtcNow,
                Chapters: [],
                Endings: [],
                EvidenceCatalog: EmptyEvidenceCatalog,
                Tapes: [],
                DecisionForks: [],
                SideTaskImpacts: [],
                TraderUnlocks: [],
                LocationUnlocks: [],
                Advisories: []);
            return _index;
        }
    }

    public void Invalidate()
    {
        lock (_sync)
        {
            _index = null;
        }
    }

    public IReadOnlyDictionary<string, IReadOnlyList<StorySideTaskImpactDto>> GetSideTaskImpactsByTaskId()
        => EmptyImpacts;

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetVariableGroupMembers()
        => EmptyVariableGroups;

    internal static string Version<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

internal sealed record StoryData(Dictionary<string, JsonElement> Tasks, JsonElement Main, JsonElement Dialogue, JsonElement[] Groups,
    JsonElement Variables, JsonElement[] Tapes, JsonElement Endings, JsonElement[] Notes);
