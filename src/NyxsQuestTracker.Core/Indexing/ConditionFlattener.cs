using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Core.Indexing;

/// <summary>
/// Flattens quest condition trees into leaf rows.
/// <para>
/// The quest DB is treated as authoritative. If required invariants are violated (e.g., missing
/// condition id / conditionType), this flattener throws a <see cref="QuestDataBoundsException"/>.
/// </para>
/// </summary>
public static partial class ConditionFlattener
{
    private readonly record struct LocationHints(string? ZoneId, string? LocationId, string? Target, string? ExitName)
    {
        public static readonly LocationHints Empty = new(null, null, null, null);

        public static LocationHints FromTuple((string? ZoneId, string? LocationId, string? Target, string? ExitName) t) => new(t.ZoneId, t.LocationId, t.Target, t.ExitName);

        public LocationHints Merge(LocationHints overrideHints)
        {
            // Prefer non-empty overrides; otherwise keep existing.
            static string? Pick(string? current, string? ov)
            {
                return string.IsNullOrWhiteSpace(ov) ? current : ov;
            }

            return new LocationHints(
                ZoneId: Pick(ZoneId, overrideHints.ZoneId),
                LocationId: Pick(LocationId, overrideHints.LocationId),
                Target: Pick(Target, overrideHints.Target),
                ExitName: Pick(ExitName, overrideHints.ExitName)
            );
        }

        public LocationHints MergeFillOnly(LocationHints fillHints)
        {
            // Prefer existing non-empty values; only fill missing fields.
            static string? Pick(string? current, string? fill)
            {
                return string.IsNullOrWhiteSpace(current) ? fill : current;
            }

            return new LocationHints(
                ZoneId: Pick(ZoneId, fillHints.ZoneId),
                LocationId: Pick(LocationId, fillHints.LocationId),
                Target: Pick(Target, fillHints.Target),
                ExitName: Pick(ExitName, fillHints.ExitName)
            );
        }
    }

    /// <summary>
    /// Converts the quest's <c>AvailableForFinish</c> conditions into objective roots and leaf rows.
    /// </summary>
    /// <param name="availableForFinishRoots">Serialized root conditions (each element is one objective root).</param>
    /// <param name="unknownConditionTypesOut">A dictionary that will be incremented for unknown condition types.</param>
    /// <param name="diagnosticsSink">
    /// Optional sink that will observe every condition node the flattener visits.
    /// Used by debug endpoints to report condition type "shapes".
    /// </param>
    public static IReadOnlyList<QuestIndexObjectiveDto> BuildObjectives(
        IReadOnlyList<JsonElement> availableForFinishRoots,
        IDictionary<string, int> unknownConditionTypesOut,
        IConditionDiagnosticsSink? diagnosticsSink = null)
    {
        if (availableForFinishRoots.Count == 0)
        {
            return Array.Empty<QuestIndexObjectiveDto>();
        }

        var objectives = new List<QuestIndexObjectiveDto>(availableForFinishRoots.Count);

        for (var i = 0; i < availableForFinishRoots.Count; i++)
        {
            var root = availableForFinishRoots[i];
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new QuestDataBoundsException(
                    message: "Quest objective root is not a JSON object.",
                    conditionType: null,
                    path: i.ToString(CultureInfo.InvariantCulture),
                    rawJsonExcerpt: root.GetRawText());
            }

            var rootType = TryGetString(root, "conditionType");
            if (string.IsNullOrWhiteSpace(rootType))
            {
                throw new QuestDataBoundsException(
                    message: "Quest objective root is missing required 'conditionType'.",
                    conditionType: null,
                    path: i.ToString(CultureInfo.InvariantCulture),
                    rawJsonExcerpt: root.GetRawText());
            }

            // Root condition id must exist (no placeholders/synthesis).
            var rootResolved = ConditionIdResolver.Resolve(root, rootType);
            var rootId = rootResolved.ConditionId;

            // Track unknown at the root level too (useful for wrapper nodes like CounterCreator).
            TrackUnknown(rootType, unknownConditionTypesOut);

            diagnosticsSink?.Observe(root, rootType);

            var leaves = new List<QuestIndexObjectiveLeafDto>();
            Walk(root, rootId, path: i.ToString(CultureInfo.InvariantCulture), depth: 0, inheritedHints: LocationHints.Empty, leaves, unknownConditionTypesOut, diagnosticsSink);

            if (leaves.Count == 0)
            {
                // Some modded/root-only condition shapes can legitimately produce no completion leaves.
                // We still emit an empty objective so downstream indexing and UI remain stable.
                // The index builder is responsible for warning about these empty roots.
                objectives.Add(new QuestIndexObjectiveDto(
                    RootConditionId: rootId,
                    RootConditionType: rootType,
                    Leaves: Array.Empty<QuestIndexObjectiveLeafDto>()
                ));

                continue;
            }

            objectives.Add(new QuestIndexObjectiveDto(
                RootConditionId: rootId,
                RootConditionType: rootType,
                Leaves: leaves
            ));
        }

        return objectives;
    }
}
