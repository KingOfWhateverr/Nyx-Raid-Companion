using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Localization;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;

namespace NyxsQuestTracker.Server.Web;

/// <summary>
/// Server-rendered HTML/CSS for the QuestBoard UI.
/// <para>
/// IMPORTANT: SPT's mod validator rejects any mod folder that contains *.js or *.ts.
/// This renderer emits plain HTML and CSS only.
/// </para>
/// </summary>
internal sealed class QuestBoardPageRenderer
{
    private const string UnresolvedMapBucketKey = "__unresolved__";
    /// <summary>
    /// Renders the main QuestBoard page.
    /// </summary>
    internal static string Render(
        string url,
        QuestTreeIndexResponseDto snapshot,
        MapLocaleResolver mapLocale,
        TraderLocaleResolver traderLocale,
        TraderAvatarResolver traderAvatars,
        SptDisplayNameResolver displayNameResolver,
        QuestIndexProvider.IndexBuildStateSnapshot? indexState = null,
        IReadOnlySet<string>? visibleQuestIds = null)
    {
        var (trader, map, progress, view, hideCompleted, hideLocked) = QuestBoardPageFilters.Parse(url);
        var viewSelection = QuestBoardViewSelection.Parse(view, progress);
        var mapDisplayName = CreateCachedLookup(mapLocale.GetDisplayName);
        var globalLocaleValue = CreateCachedNullableLookup(key => displayNameResolver.TryGetGlobalLocaleValue(key, out var value) ? value : null);

        map = QuestBoardRenderHelpers.NormalizeMapBucketId(map);

        // Ensure that all UI views render from the same filtered quest set.
        // The QuestIndexProvider applies visibility filtering (event categories, profile-side constraints, etc.)
        // when building the v1 index; the UI renders from the tree snapshot. To keep map/trader/items/graph
        // views consistent with the quest list/tree, optionally constrain the tree snapshot by the set of
        // visible quest ids computed by the index builder.
        snapshot = QuestBoardSnapshotFilter.ApplyVisibleQuestFilter(snapshot, visibleQuestIds);

        var allRows = QuestBoardRowBuilder.BuildRows(snapshot);

        // Filtered working set
        var rows = allRows;

        // Apply filters only to the corresponding views.
        if (viewSelection.ViewKey == QuestBoardViewKey.Trader && !string.IsNullOrWhiteSpace(trader))
        {
            rows = rows.Where(r => string.Equals(r.Trader.TraderId, trader, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // Group by resolved map id (or unresolved bucket).
        // Some objectives expose multiple map candidates via Map.Ids and leave Map.Id unset;
        // map filtering must treat those as resolved rather than unresolved.
        IReadOnlyList<string> KeysFor(Row r)
        {
            var ids = r.Objective.Map?.Ids;
            if (ids is not null && ids.Count > 0)
            {
                var keys = ids
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .Select(id => QuestBoardRenderHelpers.NormalizeMapBucketId(id!) ?? id!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();

                if (keys.Count > 0)
                {
                    return keys;
                }
            }

            var id = r.Objective.Map?.Id;
            if (!string.IsNullOrWhiteSpace(id))
            {
                // Collapse known aliases (e.g. sandbox_high) into a single logical key.
                return new[] { QuestBoardRenderHelpers.NormalizeMapBucketId(id!) ?? id! };
            }

            return new[] { UnresolvedMapBucketKey };
        }

        if (viewSelection.ViewKey == QuestBoardViewKey.Map && !string.IsNullOrWhiteSpace(map))
        {
            rows = rows.Where(r => KeysFor(r).Any(k => string.Equals(k, map, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        // Build filter lists from snapshot
        var traderNameById = BuildTraderNameMap(snapshot, traderLocale);

        var traderAvatarById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in traderNameById.Keys)
        {
            if (traderAvatars.TryGetAvatarDataUri(id, out var dataUri) && !string.IsNullOrWhiteSpace(dataUri))
            {
                traderAvatarById[id] = dataUri;
            }
        }

        var traderIds = traderNameById.Keys
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .OrderBy(id => QuestBoardRenderHelpers.TraderUiOrderIndex(id))
            .ThenBy(id => traderNameById.TryGetValue(id, out var n) ? n : "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // IMPORTANT: map options should be stable and not collapse when filtering by (Unresolved).
        static int MapTabOrderIndex(string mapId)
        {
            var normalized = QuestBoardRenderHelpers.NormalizeMapBucketId(mapId) ?? mapId;

            if (string.Equals(normalized, MapConstants.AnyLocationId, StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(normalized, MapConstants.SkillId, StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(normalized, MapConstants.QuestId, StringComparison.OrdinalIgnoreCase)) return 2;
            if (string.Equals(normalized, MapConstants.LoyaltyId, StringComparison.OrdinalIgnoreCase)) return 3;
            if (string.Equals(normalized, MapConstants.GunsmithId, StringComparison.OrdinalIgnoreCase)) return 4;
            if (string.Equals(normalized, MapConstants.NoMapId, StringComparison.OrdinalIgnoreCase)) return 5;
            if (string.Equals(normalized, MapConstants.HideoutId, StringComparison.OrdinalIgnoreCase)) return 6;
            if (string.Equals(normalized, MapConstants.HandInId, StringComparison.OrdinalIgnoreCase)) return 7;
            if (string.Equals(normalized, "sandbox", StringComparison.OrdinalIgnoreCase)) return 8;
            if (string.Equals(normalized, "bigmap", StringComparison.OrdinalIgnoreCase)) return 9;
            if (string.Equals(normalized, "factory4_day", StringComparison.OrdinalIgnoreCase)) return 10;
            if (string.Equals(normalized, "factory4_night", StringComparison.OrdinalIgnoreCase)) return 10;
            if (string.Equals(normalized, "woods", StringComparison.OrdinalIgnoreCase)) return 11;
            if (string.Equals(normalized, "shoreline", StringComparison.OrdinalIgnoreCase)) return 12;
            if (string.Equals(normalized, "interchange", StringComparison.OrdinalIgnoreCase)) return 13;
            if (string.Equals(normalized, "tarkovstreets", StringComparison.OrdinalIgnoreCase)) return 14;
            if (string.Equals(normalized, "rezervbase", StringComparison.OrdinalIgnoreCase)) return 15;
            if (string.Equals(normalized, "lighthouse", StringComparison.OrdinalIgnoreCase)) return 16;
            if (string.Equals(normalized, "laboratory", StringComparison.OrdinalIgnoreCase)) return 17;
            if (string.Equals(normalized, "labyrinth", StringComparison.OrdinalIgnoreCase)) return 18;
            if (string.Equals(normalized, MapConstants.ArenaId, StringComparison.OrdinalIgnoreCase)) return 19;
            return 100 + MapIdentityRegistry.GetUiOrderIndex(normalized);
        }

        var mapMetadata = BuildMapFilterMetadata(allRows, KeysFor);
        var mapIds = mapMetadata.MapIds
            .OrderBy(MapTabOrderIndex)
            .ThenBy(mapDisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(id => id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var hasUnresolvedMapBucket = mapMetadata.HasUnresolvedMapBucket;

        var bodyClass = $"view-{QuestBoardPageViewSlugger.CssSlug(viewSelection.CanonicalViewValue)}";

        var ctx = RenderContext.ForQuestBoardPage(
            url: url,
            css: QuestBoardPageCss.Css,
            bodyClass: bodyClass,
            hideCompleted: hideCompleted,
            hideLocked: hideLocked,
            snapshot: snapshot,
            allRows: allRows,
            rows: rows,
            viewSelection: viewSelection,
            trader: trader,
            map: map,
            traderIds: traderIds,
            traderNameById: traderNameById,
            mapIds: mapIds,
            hasUnresolvedMapBucket: hasUnresolvedMapBucket,
            mapDisplayName: mapDisplayName,
            globalLocaleValue: globalLocaleValue,
            isSpecialItemTpl: tpl => displayNameResolver.IsSpecialItemTpl(tpl),
            traderAvatarById: traderAvatarById,
            indexState: indexState);

        return RenderCore(ctx);
    }

    private static string RenderCore(RenderContext ctx)
    {
        var w = new HtmlWriter(64 * 1024);
        var sb = w.Builder;

        QuestBoardLayoutRenderer.RenderDocumentStart(w, ctx);
        QuestBoardHeaderRenderer.Render(w, ctx);

        sb.Append("<main>");

        QuestBoardMainRenderer.RenderContent(sb, ctx);

        sb.Append("</main>");

        QuestBoardScriptsRenderer.Render(w, ctx);
        QuestBoardFooterRenderer.RenderDocumentEnd(w, ctx);

        return w.ToString();
    }



    private static MapFilterMetadata BuildMapFilterMetadata(
        IReadOnlyList<Row> rows,
        Func<Row, IReadOnlyList<string>> keySelector)
    {
        var mapIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var hasUnresolvedMapBucket = false;

        foreach (var row in rows)
        {
            foreach (var key in keySelector(row))
            {
                if (string.Equals(key, UnresolvedMapBucketKey, StringComparison.OrdinalIgnoreCase))
                {
                    hasUnresolvedMapBucket = true;
                    continue;
                }

                mapIds.Add(key);
            }
        }

        return new MapFilterMetadata(mapIds.ToList(), hasUnresolvedMapBucket);
    }

    private static Dictionary<string, string> BuildTraderNameMap(
        QuestTreeIndexResponseDto snapshot,
        TraderLocaleResolver traderLocale)
    {
        var traderNameById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var trader in snapshot.Traders)
        {
            var traderId = trader.TraderId;
            if (string.IsNullOrWhiteSpace(traderId) || traderNameById.TryGetValue(traderId, out _))
            {
                continue;
            }

            traderNameById[traderId] = traderLocale.GetNickname(traderId);
        }

        return traderNameById;
    }

    private static Func<string, string> CreateCachedLookup(Func<string, string> resolver)
    {
        var cache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return key =>
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return resolver(key);
            }

            if (cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var resolved = resolver(key);
            cache[key] = resolved;
            return resolved;
        };
    }

    private static Func<string, string?> CreateCachedNullableLookup(Func<string, string?> resolver)
    {
        var cache = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        return key =>
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return resolver(key);
            }

            if (cache.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var resolved = resolver(key);
            cache[key] = resolved;
            return resolved;
        };
    }

    private sealed record MapFilterMetadata(IReadOnlyList<string> MapIds, bool HasUnresolvedMapBucket);
}
