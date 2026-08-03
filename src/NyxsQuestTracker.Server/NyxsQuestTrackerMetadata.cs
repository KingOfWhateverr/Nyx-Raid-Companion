using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace NyxsQuestTracker;

public sealed record NyxsQuestTrackerMetadata : AbstractModMetadata
{
    public override string ModGuid { get; init; } = "com.KingofWhateverr.nyxsquesttracker";

    public override string Name { get; init; } = "NyxsQuestTracker";

    public override string Author { get; init; } = "KingofWhateverr";

    public override List<string>? Contributors { get; init; }

    public override SemanticVersioning.Version Version { get; init; } = new(NyxsQuestTrackerBuildInfo.ModVersion);

    public override SemanticVersioning.Range SptVersion { get; init; } = new(NyxsQuestTrackerBuildInfo.SptVersion);

    public override List<string>? Incompatibilities { get; init; }

    public override Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }

    public override string? Url { get; init; }

    public override bool? IsBundleMod { get; init; } = false;

    public override string License { get; init; } = "SEE LICENSE";
}

internal static class NyxsQuestTrackerBuildInfo
{
    private static readonly Assembly Assembly = typeof(NyxsQuestTrackerMetadata).Assembly;

    internal static string ModVersion { get; } =
        Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? throw new InvalidOperationException("The mod assembly is missing its informational version.");

    internal static string SptVersion { get; } =
        Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NyxSptVersion")
            .Value
        ?? throw new InvalidOperationException("The mod assembly is missing its SPT target version.");
}
