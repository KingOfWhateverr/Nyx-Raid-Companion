using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryAdvisoriesCatalog
{
    public IReadOnlyList<StoryFieldAdvisoryDto> Entries { get; } = Load();
    private static StoryFieldAdvisoryDto[] Load()
    {
        var path = Path.Combine(Path.GetDirectoryName(typeof(StoryAdvisoriesCatalog).Assembly.Location)!, "Assets", "storyline-advisories.json");
        return JsonSerializer.Deserialize<StoryFieldAdvisoryDto[]>(File.ReadAllBytes(path)) ?? [];
    }
}
