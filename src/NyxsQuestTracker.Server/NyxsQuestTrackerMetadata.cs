using System.Collections.Generic;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace NyxsQuestTracker;

public sealed record NyxsQuestTrackerMetadata : AbstractModMetadata
{
    public override string ModGuid { get; init; } = "com.KingofWhateverr.nyxsquesttracker";

    public override string Name { get; init; } = "NyxsQuestTracker";

    public override string Author { get; init; } = "KingofWhateverr";

    public override List<string>? Contributors { get; init; }

    public override SemanticVersioning.Version Version { get; init; } = new("0.0.2");

    public override SemanticVersioning.Range SptVersion { get; init; } = new("4.0.13");

    public override List<string>? Incompatibilities { get; init; }

    public override Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }

    public override string? Url { get; init; }

    public override bool? IsBundleMod { get; init; } = false;

    public override string License { get; init; } = "SEE LICENSE";
}
