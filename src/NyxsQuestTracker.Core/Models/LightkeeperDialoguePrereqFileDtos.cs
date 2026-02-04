using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Disk-cached Lightkeeper dialogue-derived prerequisite edges.
/// <para>
/// This is intentionally separate from quest DB prerequisites. These edges are "soft" and reflect
/// dialogue visibility gates (QuestStatus / VariableValue / QuestConditionStatus) rather than
/// <c>conditions.AvailableForStart</c> in the quest database.
/// </para>
/// </summary>
public sealed record LightkeeperDialoguePrereqCatalogFileDto
{
    [JsonPropertyName("version")]
    public int Version { get; init; } = 1;

    /// <summary>
    /// Map of target quest id -> links that gate that quest via dialogue.
    /// <para>
    /// Each link is represented as a <see cref="QuestLinkDto"/> with <see cref="QuestLinkKinds.DialoguePrerequisite"/>.
    /// The link's <c>TargetQuestId</c> is the source quest that must be satisfied for the target quest to appear in dialogue.
    /// </para>
    /// </summary>
    [JsonPropertyName("linksByQuestId")]
    public Dictionary<string, List<QuestLinkDto>> LinksByQuestId { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
