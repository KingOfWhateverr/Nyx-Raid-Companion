using System.Collections.Generic;
using SemanticVersioning;
using SPTarkov.Server.Core.Models.Spt.Mod;

namespace NyxsQuestTracker;

/// <summary>
/// Metadata used by SPT to identify and validate the mod.
/// </summary>
public sealed record NyxsQuestTrackerMetadata : AbstractModMetadata
{
    /// <inheritdoc />
    public override string ModGuid { get; init; } = "com.KingofWhateverr.nyxsquesttracker";

    /// <inheritdoc />
    public override string Name { get; init; } = "NyxsQuestTracker";

    /// <inheritdoc />
    public override string Author { get; init; } = "KingofWhateverr";

    /// <inheritdoc />
    public override List<string>? Contributors { get; init; }
    public override List<string> Contributors { init => throw new System.NotImplementedException(); }

    /// <inheritdoc />
    public override SemanticVersioning.Version Version { get; init; } = new("0.0.2");

    /// <inheritdoc />
    public override SemanticVersioning.Range SptVersion { get; init; } = new("~4.0.0");

    /// <inheritdoc />
    public override List<string>? Incompatibilities { get; init; }
    public override List<string> Incompatibilities { init => throw new System.NotImplementedException(); }

    /// <inheritdoc />
    public override Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public override Dictionary<string, Range> ModDependencies { init => throw new System.NotImplementedException(); }

    /// <inheritdoc />
    public override string? Url { get; init; }

    /// <inheritdoc />
    public override bool? IsBundleMod { get; init; } = false;

    /// <inheritdoc />
    public override string License { get; init; } = "SEE LICENSE";
}
