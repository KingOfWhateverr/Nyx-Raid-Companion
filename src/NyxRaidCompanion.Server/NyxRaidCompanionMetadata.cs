using System.Collections.Generic;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Web;

namespace NyxRaidCompanion;

public sealed record NyxRaidCompanionMetadata : IModMetadata, IModBlazorMetadata
{
    public string ModGuid { get; init; } = "com.kingofwhateverr.nyxraidcompanion";

    public string Name { get; init; } = "Nyx Raid Companion";

    public string Author { get; init; } = "KingOfWhateverr";

    public List<string>? Contributors { get; init; }

    public SemanticVersioning.Version Version { get; init; } = new(NyxRaidCompanionBuildInfo.ModVersion);

    public SemanticVersioning.Range SptVersion { get; init; } = new(NyxRaidCompanionBuildInfo.SptVersionRange);

    public bool HasPrepatcher { get; init; }

    public List<string>? Incompatibilities { get; init; }

    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }

    public string? Url { get; init; } = "https://github.com/KingOfWhateverr/Nyx-Raid-Companion";

    public string License { get; init; } = "MIT";

    public string? WWWRootUrl { get; init; }

    public string? HomePage { get; init; } = "/raidboard";

    public string? HomePageDescription { get; init; } = "Raid prep, in-raid view, task, stash, hideout, crafting, and progression tracking.";
}
