using System;
using System.Collections;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Enums.Hideout;

namespace NyxRaidCompanion.Server.Hideout;

// Zero-dependency integration helper for NorvinskGreenhouse (Norvinsk.Harvest).
// Norvinsk piggybacks on vanilla HideoutAreas.Gym (23) for synthetic bed/propagation/construction
// recipes and stores Greenhouse construction state in Gym.ExtensionData (gh10Level / gh10Finish).
internal static class NorvinskGreenhouseBridge
{
    private const int GymAreaType = (int)HideoutAreas.Gym;
    private const string BedLegacyPrefix = "67670000000000000000008";
    private const string BedStandardPrefix = "67670000000000000008";
    private const string BedBoostedPrefix = "67670000000000000009";
    private const string WorkOrderPrefix = "67690000000000000000060";

    private static readonly FrozenSet<string> PropagationRecipeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "676900000000000000000403",
        "676900000000000000000404",
        "676900000000000000000405",
        "676900000000000000000406",
        "676900000000000000000407",
        "676900000000000000000408",
        "676900000000000000000409",
        "676900000000000000000411",
        "676900000000000000000412",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    internal static bool IsSyntheticGymRecipe(int? areaType, string? recipeId)
    {
        if (areaType != GymAreaType || string.IsNullOrWhiteSpace(recipeId))
        {
            return false;
        }

        var id = recipeId.Trim();
        return IsWorkOrderRecipeId(id)
            || PropagationRecipeIds.Contains(id)
            || TryParseBedSlot(id, out _);
    }

    internal static bool TryFormatActiveStationLabel(int? areaType, string? recipeId, out string stationLabel)
    {
        stationLabel = string.Empty;
        if (areaType != GymAreaType || string.IsNullOrWhiteSpace(recipeId))
        {
            return false;
        }

        var id = recipeId.Trim();
        if (TryParseBedSlot(id, out var slotIndex))
        {
            stationLabel = string.Create(CultureInfo.InvariantCulture, $"Greenhouse — Bed {slotIndex + 1}");
            return true;
        }

        if (PropagationRecipeIds.Contains(id))
        {
            stationLabel = "Greenhouse (Propagation)";
            return true;
        }

        if (IsWorkOrderRecipeId(id))
        {
            stationLabel = "Greenhouse";
            return true;
        }

        return false;
    }

    internal static bool TryExtractActiveConstructionTimer(
        object? hideout,
        long nowUnix,
        out HideoutActiveCraftDto? timer)
    {
        timer = null;
        if (hideout is null)
        {
            return false;
        }

        var areasObj = ProfileValueReader.GetObject(hideout, "Areas", "areas");
        if (areasObj is not IEnumerable areas || areasObj is string)
        {
            return false;
        }

        foreach (var area in areas)
        {
            if (area is null)
            {
                continue;
            }

            var type = ProfileValueReader.GetInt(area, "Type", "type");
            if (type != GymAreaType)
            {
                continue;
            }

            var ext = ProfileValueReader.GetObject(area, "ExtensionData", "extensionData") ?? area;
            var finishUnix = TryReadExtensionLong(ext, "gh10Finish");
            if (finishUnix is not > 0)
            {
                return false;
            }

            var currentLevel = TryReadExtensionLong(ext, "gh10Level") ?? 0;
            if (currentLevel < 0 || currentLevel >= 3)
            {
                return false;
            }

            var nextLevel = (int)currentLevel + 1;
            var durationSeconds = nextLevel switch
            {
                1 => 3_600,
                2 => 14_400,
                3 => 43_200,
                _ => 0,
            };

            long? startTimestamp = durationSeconds > 0 && finishUnix.Value > durationSeconds
                ? finishUnix.Value - durationSeconds
                : null;

            timer = new HideoutActiveCraftDto(
                RecipeId: string.Create(CultureInfo.InvariantCulture, $"norvinsk-greenhouse-lv{nextLevel}"),
                AreaType: null,
                AreaName: "Greenhouse",
                EndProductTpl: null,
                ProductLabel: string.Create(CultureInfo.InvariantCulture, $"Greenhouse Lv.{nextLevel}"),
                Count: 1,
                StartTimestampUnix: startTimestamp,
                ProductionTimeSeconds: durationSeconds,
                CompleteTimeUnix: finishUnix.Value,
                IsReadyToCollect: nowUnix >= finishUnix.Value,
                IsContinuous: false,
                IsScavCase: false,
                IsCultistCircle: false,
                IsPaused: false,
                RemainingSeconds: null);
            return true;
        }

        return false;
    }

    private static long? TryReadExtensionLong(object? source, string key)
    {
        if (source is null)
        {
            return null;
        }

        if (source is IDictionary dict)
        {
            foreach (DictionaryEntry entry in dict)
            {
                if (!string.Equals(entry.Key?.ToString(), key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                return TryConvertLong(entry.Value);
            }

            return null;
        }

        return ProfileValueReader.TryGetLong(source, key);
    }

    private static long? TryConvertLong(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is JsonElement je)
        {
            if (je.ValueKind == JsonValueKind.Number && je.TryGetInt64(out var jl))
            {
                return jl;
            }

            if (je.ValueKind == JsonValueKind.Number && je.TryGetDouble(out var jd) && double.IsFinite(jd))
            {
                return (long)jd;
            }

            if (je.ValueKind == JsonValueKind.String
                && long.TryParse(je.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var js))
            {
                return js;
            }

            return null;
        }

        return raw switch
        {
            long l => l,
            int i => i,
            short s => s,
            byte b => b,
            double d when double.IsFinite(d) => (long)d,
            float f when float.IsFinite(f) => (long)f,
            decimal m => (long)m,
            _ => long.TryParse(raw.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null,
        };
    }

    private static bool IsWorkOrderRecipeId(string id)
        => id.Length == 24
            && id.StartsWith(WorkOrderPrefix, StringComparison.OrdinalIgnoreCase)
            && id[23] is '1' or '2' or '3';

    private static bool TryParseBedSlot(string id, out int slotIndex)
    {
        slotIndex = -1;
        if (id.Length != 24)
        {
            return false;
        }

        if (id.StartsWith(BedLegacyPrefix, StringComparison.OrdinalIgnoreCase) && char.IsAsciiDigit(id[23]))
        {
            slotIndex = 0;
            return true;
        }

        if ((id.StartsWith(BedStandardPrefix, StringComparison.OrdinalIgnoreCase)
             || id.StartsWith(BedBoostedPrefix, StringComparison.OrdinalIgnoreCase))
            && id[20] is >= '0' and <= '5'
            && char.IsAsciiDigit(id[21])
            && char.IsAsciiDigit(id[22])
            && char.IsAsciiDigit(id[23]))
        {
            slotIndex = id[20] - '0';
            return true;
        }

        return false;
    }
}
