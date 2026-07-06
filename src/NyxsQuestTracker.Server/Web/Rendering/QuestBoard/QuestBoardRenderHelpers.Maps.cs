using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    internal static string MapDisplayName(string key)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "Unresolved";
        }

        var canonical = MapIdentityRegistry.TryResolveCanonicalId(key) ?? key;
        var display = MapDisplayNameResolver.TryGetDisplayName(canonical);

        return display ?? canonical;
    }

    internal static bool IsFactoryNightMapId(string? mapId)
        => string.Equals(NormalizeMapId(mapId), FactoryNightMapId, StringComparison.OrdinalIgnoreCase);

    internal static string? NormalizeMapId(string? mapId)
    {
        if (string.IsNullOrWhiteSpace(mapId))
        {
            return null;
        }

        return MapIdentityRegistry.TryResolveCanonicalId(mapId) ?? mapId;
    }

    internal static string? NormalizeMapBucketId(string? mapId)
    {
        var canonical = NormalizeMapId(mapId);
        if (canonical is null)
        {
            return null;
        }

        if (string.Equals(canonical, FactoryNightMapId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(canonical, FactoryDayMapId, StringComparison.OrdinalIgnoreCase))
        {
            return FactoryDayMapId;
        }

        return canonical;
    }

    internal static string GetMapBucketLabel(string mapBucketId, Func<string, string> mapDisplayName)
    {
        if (string.Equals(mapBucketId, FactoryDayMapId, StringComparison.OrdinalIgnoreCase))
        {
            return "Factory";
        }

        return mapDisplayName(mapBucketId);
    }

    internal static string GetObjectiveMapLabel(string? mapId, Func<string, string> mapDisplayName)
    {
        if (IsFactoryNightMapId(mapId))
        {
            return "Factory(Night)";
        }

        var normalized = NormalizeMapBucketId(mapId);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return "Unresolved";
        }

        return GetMapBucketLabel(normalized, mapDisplayName);
    }

    internal static string GetObjectiveMapLabel(MapRefDto? map, Func<string, string> mapDisplayName)
    {
        if (map is null)
        {
            return "Unresolved";
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return GetObjectiveMapLabel(map.Id, mapDisplayName);
        }

        if (map.Ids is not null && map.Ids.Count > 0)
        {
            var labels = map.Ids
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => GetMapBucketLabel(NormalizeMapBucketId(id) ?? id, mapDisplayName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (labels.Count > 0)
            {
                return string.Join(" / ", labels);
            }
        }

        return "Unresolved";
    }

    internal static IReadOnlyList<string> GetObjectiveMapLabels(MapRefDto? map, Func<string, string> mapDisplayName)
    {
        if (map is null)
        {
            return new[] { "Unresolved" };
        }

        if (!string.IsNullOrWhiteSpace(map.Id))
        {
            return new[] { GetObjectiveMapLabel(map.Id, mapDisplayName) };
        }

        if (map.Ids is null || map.Ids.Count == 0)
        {
            return new[] { "Unresolved" };
        }

        var labels = map.Ids
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => GetMapBucketLabel(NormalizeMapBucketId(id) ?? id, mapDisplayName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return labels.Count > 0 ? labels : new[] { "Unresolved" };
    }

    internal static void AppendObjectiveMapBadge(
        StringBuilder sb,
        Func<string?, string> html,
        MapRefDto? map,
        Func<string, string> mapDisplayName,
        string? additionalBadgeClasses = null)
    {
        var labels = GetObjectiveMapLabels(map, mapDisplayName);
        var badgeClasses = "qbQuestConditionMap";
        if (!string.IsNullOrWhiteSpace(additionalBadgeClasses))
        {
            badgeClasses += " " + additionalBadgeClasses;
        }

        if (labels.Count <= 1)
        {
            sb.Append("<span class='").Append(badgeClasses).Append("'>").Append(html(labels[0])).Append("</span>");
            return;
        }

        sb.Append("<span class='qbQuestConditionMapGroup'>");
        sb.Append("<span class='").Append(badgeClasses).Append(" qbQuestConditionMapMulti' tabindex='0' aria-haspopup='true' aria-label='Multiple maps'>Multiple Maps</span>");
        sb.Append("<span class='qbQuestConditionMapDropdown' role='list'>");
        foreach (var label in labels)
        {
            sb.Append("<span class='qbQuestConditionMapDropdownItem' role='listitem'>").Append(html(label)).Append("</span>");
        }

        sb.Append("</span>");
        sb.Append("</span>");
    }

    internal static string GetQuestMapSummaryLabel(IEnumerable<QuestConditionNodeDto> objectives, Func<string, string> mapDisplayName)
    {
        var concreteMapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasAnyLocation = false;

        foreach (var objective in objectives)
        {
            var map = objective.Map;
            if (map is null)
            {
                continue;
            }

            if (map.Source == MapSource.Unresolved ||
                map.Source == MapSource.CatalogUnavailable ||
                map.Source == MapSource.Unknown)
            {
                continue;
            }

            var rawIds = new List<string>();
            if (!string.IsNullOrWhiteSpace(map.Id))
            {
                rawIds.Add(map.Id);
            }

            if (map.Ids is not null)
            {
                foreach (var id in map.Ids)
                {
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        rawIds.Add(id);
                    }
                }
            }

            if (rawIds.Count == 0)
            {
                continue;
            }

            var normalizedIds = rawIds
                .Select(id => NormalizeMapBucketId(id) ?? id)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (normalizedIds.Count == 0)
            {
                continue;
            }

            if (normalizedIds.Any(id => string.Equals(id, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)))
            {
                hasAnyLocation = true;
                continue;
            }

            if (map.Source == MapSource.MultipleMaps && normalizedIds.Count >= 3)
            {
                hasAnyLocation = true;
                continue;
            }

            foreach (var normalizedId in normalizedIds)
            {
                if (string.Equals(normalizedId, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (string.Equals(normalizedId, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase))
                {
                    concreteMapIds.Add(normalizedId);
                    continue;
                }

                concreteMapIds.Add(normalizedId);
            }
        }

        if (concreteMapIds.Count > 1)
        {
            return "Multiple Locations";
        }

        if (concreteMapIds.Count == 1)
        {
            return GetMapBucketLabel(concreteMapIds.First(), mapDisplayName);
        }

        if (hasAnyLocation)
        {
            return MapConstants.AnyLocationName;
        }

        return MapConstants.NoMapName;
    }

    internal static string MapSortKey(string key)
    {
        if (string.Equals(key, "__unresolved__", StringComparison.OrdinalIgnoreCase))
        {
            return "99___unresolved__";
        }

        var order = MapIdentityRegistry.GetUiOrderIndex(key);
        var canonical = MapIdentityRegistry.TryResolveCanonicalId(key) ?? key;

        if (order != int.MaxValue)
        {
            return $"{order:D2}_{canonical}";
        }

        return $"50_{canonical}";
    }
}
