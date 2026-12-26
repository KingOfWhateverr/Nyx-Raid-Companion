using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Maps;

// Merge map variants into one list per Raid Board map. Keep the highest chance per boss
// because alternative spawn rows do not represent cumulative odds.
[Injectable(InjectionType.Singleton)]
public sealed class SptMapBossCatalog(LocationTable locationTable)
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bossBully"] = "Reshala",
        ["bossKilla"] = "Killa",
        ["bossGluhar"] = "Glukhar",
        ["bossSanitar"] = "Sanitar",
        ["bossKojaniy"] = "Shturman",
        ["bossTagilla"] = "Tagilla",
        ["bossKnight"] = "The Goons",
        ["bossBoar"] = "Kaban",
        ["bossKolontay"] = "Kollontay",
        ["bossPartisan"] = "Partisan",
        ["sectantPriest"] = "Cultists",
        ["bossZryachiy"] = "Zryachiy",
        ["pmcBot"] = "Raiders",
        ["exUsecFree"] = "Rogues",
        ["bossTagillaAgro"] = "Shadow of Tagilla",
        ["bossKillaAgro"] = "Vengeful Killa",
        ["blackDivision"] = "Black Division",
        ["bossBullyBlackDiv"] = "Black Division",
        ["pmcBotBlackDiv"] = "Black Division",
        ["bossWedge"] = "Wedge",
        ["bossWedgeLab"] = "Wedge",
        ["vsRF"] = "RUAF",
        ["vsRFSniper"] = "RUAF",
        ["exUsec"] = "Rogues",
    };

    public IReadOnlyDictionary<string, IReadOnlyList<MapBossSpawnDto>> GetBossSpawnsByMap()
    {
        var maps = new Dictionary<string, Dictionary<string, MapBossSpawnDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, location) in locationTable.GetDictionary())
        {
            if (SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(key)
                || SptLocationMapSignalCatalog.SideTaskExcludedLocationIds.Contains(key)
                || key.Equals("sandbox_start", StringComparison.OrdinalIgnoreCase)
                || location?.Base?.BossLocationSpawn is not { Count: > 0 } spawns
                || SptLocationMapSignalCatalog.NonPlayableLocationIds.Contains(location.Base.Id ?? "")
                || SptLocationMapSignalCatalog.SideTaskExcludedLocationIds.Contains(location.Base.Id ?? "")
                || string.Equals(location.Base.Id, "sandbox_start", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var id = MapIdentityRegistry.TryResolveCanonicalId(location.Base.Id)
                ?? MapIdentityRegistry.TryResolveCanonicalId(key) ?? key.ToLowerInvariant();
            if (SptLocationMapSignalCatalog.SideTaskExcludedLocationIds.Contains(id))
            {
                continue;
            }
            var night = id is "factory4_night" or "factory4night";
            var map = id switch
            {
                "factory4night" or "factory4_night" or "factory4day" => "factory4_day",
                "sandboxhigh" or "sandbox_high" => "sandbox",
                _ => id,
            };

            foreach (var spawn in spawns)
            {
                if (spawn?.BossName?.Trim() is not { } boss || !Names.TryGetValue(boss, out var name)
                    || spawn.BossChance is not > 0)
                {
                    continue;
                }

                if (!maps.TryGetValue(map, out var bosses))
                {
                    bosses = new(StringComparer.OrdinalIgnoreCase);
                    maps.Add(map, bosses);
                }

                var chance = (int)Math.Round(Math.Min(100, spawn.BossChance.Value), MidpointRounding.AwayFromZero);
                var nightOnly = night || boss.Equals("sectantPriest", StringComparison.OrdinalIgnoreCase);
                var zone = string.IsNullOrWhiteSpace(spawn.BossZone) ? null : spawn.BossZone.Trim();
                if (bosses.TryGetValue(name, out var previous))
                {
                    // Any daytime spawn rules out night-only status, even if its chance is lower.
                    nightOnly &= previous.IsNightOnly;
                    if (previous.SpawnChance >= chance)
                    {
                        bosses[name] = previous with { IsNightOnly = nightOnly };
                        continue;
                    }
                }

                bosses[name] = new MapBossSpawnDto(boss, name, chance, nightOnly, zone);
            }
        }

        return maps.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<MapBossSpawnDto>)pair.Value.Values.OrderByDescending(b => b.SpawnChance).ToArray(),
            StringComparer.OrdinalIgnoreCase);
    }
}
