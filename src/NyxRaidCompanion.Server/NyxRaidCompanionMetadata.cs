using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Web;

namespace NyxRaidCompanion;

public sealed record NyxRaidCompanionMetadata : IModMetadata, IModBlazorMetadata
{
    public string ModGuid { get; init; } = "com.KingofWhateverr.nyxraidcompanion";

    public string Name { get; init; } = "Nyx Raid Companion";

    public string Author { get; init; } = "KingofWhateverr";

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

    public string? HomePageDescription { get; init; } = "EFT 1.0 storyline, raid prep, task, stash, hideout, and progression tracking.";
}

internal static class NyxRaidCompanionBuildInfo
{
    private static readonly Assembly Assembly = typeof(NyxRaidCompanionMetadata).Assembly;

    internal static string ModVersion { get; } =
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? throw new InvalidOperationException("The mod assembly is missing its informational version.");

    internal static string SptVersion { get; } =
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NyxSptVersion")
            .Value
        ?? throw new InvalidOperationException("The mod assembly is missing its SPT target version.");

    internal static string SptVersionRange { get; } =
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "NyxSptVersionRange")
            ?.Value
        ?? SptVersion;
}
