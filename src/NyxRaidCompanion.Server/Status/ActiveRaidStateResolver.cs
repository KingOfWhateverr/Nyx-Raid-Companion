using System;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Profile;

namespace NyxRaidCompanion.Server.Status;

// Resolves live in-raid state across all SPT 5.0 & Project Fika 3.0 runtimes:
// 1. Project Fika MatchService (authoritative for host, joiners, scavs, transit, and headless hosts)
// 2. Vanilla SPT 5.0 ProfileActivityService (strictly read-only via ContainsActiveProfile + IsInRaid)
// 3. Legacy SptProfile.InraidData fallback
[Injectable(InjectionType.Singleton)]
public sealed class ActiveRaidStateResolver
{
    private readonly SaveServer? _saveServer;
    private readonly ProfileActivityService? _profileActivityService;
    private readonly FikaMatchBridge? _fikaMatchBridge;

    public ActiveRaidStateResolver(
        SaveServer? saveServer = null,
        ProfileActivityService? profileActivityService = null,
        FikaMatchBridge? fikaMatchBridge = null)
    {
        _saveServer = saveServer;
        _profileActivityService = profileActivityService;
        _fikaMatchBridge = fikaMatchBridge;
    }

    internal ActiveRaidState Resolve(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId) || !MongoId.IsValidMongoId(profileId.Trim()))
        {
            return new ActiveRaidState(false, null, null);
        }

        var normalizedId = profileId.Trim();
        var mongoId = new MongoId(normalizedId.ToLowerInvariant());
        var allProfiles = _saveServer?.GetProfiles();

        // 1. Project Fika MatchService (host, guest, scav, headless, transit).
        if (_fikaMatchBridge is not null
            && _fikaMatchBridge.TryGetActiveRaid(normalizedId, allProfiles, out var fikaState))
        {
            return NormalizeState(fikaState);
        }

        // 2. Vanilla SPT 5.0 ProfileActivityService (must guard with ContainsActiveProfile so we never mutate it).
        if (_profileActivityService is not null && _profileActivityService.ContainsActiveProfile(mongoId))
        {
            if (!_profileActivityService.IsInRaid(mongoId))
            {
                // ProfileActivityService is authoritative when tracking this session: avoid falling back
                // to a stale on-disk InraidData.Location left behind by an earlier Alt+F4 crash.
                return new ActiveRaidState(false, null, null);
            }

            try
            {
                var raidData = _profileActivityService.GetProfileActivityRaidData(mongoId);
                var raidConfig = raidData?.RaidConfiguration;
                var location = raidConfig?.Location;
                if (string.IsNullOrWhiteSpace(location)
                    || string.Equals(location, "none", StringComparison.OrdinalIgnoreCase))
                {
                    location = Util.ProfileValueReader.GetString(
                        raidData?.LocationTransit,
                        "Location",
                        "Destination",
                        "Target");
                }

                if (!string.IsNullOrWhiteSpace(location)
                    && !string.Equals(location, "none", StringComparison.OrdinalIgnoreCase))
                {
                    var side = raidConfig?.Side?.ToString()?.Trim().ToLowerInvariant() switch
                    {
                        "scav" or "savage" => "scav",
                        "pmc" => "pmc",
                        _ => null,
                    };
                    return NormalizeState(new ActiveRaidState(true, location, side));
                }
            }
            catch
            {
                // Fall through to legacy InraidData if SPT raid config shape differs.
            }
        }

        // 3. Legacy SptProfile.InraidData fallback.
        if (allProfiles is not null && allProfiles.TryGetValue(mongoId, out var profile))
        {
            var inraid = profile?.InraidData;
            var location = inraid?.Location;
            var inRaid = !string.IsNullOrWhiteSpace(location)
                && !string.Equals(location, "none", StringComparison.OrdinalIgnoreCase);
            if (inRaid)
            {
                var character = inraid?.Character?.Trim().ToLowerInvariant() switch
                {
                    "scav" or "savage" => "scav",
                    "pmc" => "pmc",
                    _ => null,
                };
                return NormalizeState(new ActiveRaidState(true, location, character));
            }
        }

        return new ActiveRaidState(false, null, null);
    }

    private static ActiveRaidState NormalizeState(ActiveRaidState raw)
    {
        if (!raw.InRaid || string.IsNullOrWhiteSpace(raw.Location))
        {
            return new ActiveRaidState(false, null, null, raw.FikaRaid);
        }

        var location = raw.Location.Trim();
        if (MapIdentityRegistry.TryResolveCanonicalId(location) is { } resolvedMapId)
        {
            location = RaidBoardUiMetadataHelper.NormalizeMapBucketId(resolvedMapId) ?? resolvedMapId;
        }

        return raw with { Location = location };
    }
}
