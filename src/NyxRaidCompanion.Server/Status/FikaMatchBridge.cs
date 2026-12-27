using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace NyxRaidCompanion.Server.Status;

internal sealed record FikaPlayerPresenceSnapshot(
    string Activity,
    string? RaidLocation,
    string? RaidSide);

internal sealed record ActiveRaidState(
    bool InRaid,
    string? Location,
    string? Character,
    FikaRaidSquadDto? FikaRaid = null);

// Zero-dependency soft-reflection bridge to Project Fika Server 3.0+ (MatchService & PresenceService).
// Reads live co-op match state (host, joiner, scav, transit, headless) and online player presence
// without taking any compile-time reference on FikaServer.dll or FikaShared.dll.
[Injectable(InjectionType.Singleton)]
public sealed class FikaMatchBridge
{
    private const string MatchServiceTypeName = "FikaServer.Services.MatchService";
    private const string PresenceServiceTypeName = "FikaServer.Services.PresenceService";

    private readonly IServiceProvider? _serviceProvider;
    private readonly Func<string, IReadOnlyDictionary<MongoId, SptProfile>?, ActiveRaidState?>? _raidOverride;
    private readonly Func<IReadOnlyDictionary<string, FikaPlayerPresenceSnapshot>>? _presenceOverride;
    private readonly object _gate = new();

    private bool _resolved;
    private object? _matchService;
    private MethodInfo? _getMatchIdByProfile;
    private MethodInfo? _getMatchIdByPlayer;
    private MethodInfo? _getMatch;
    private object? _presenceService;
    private PropertyInfo? _allPlayersPresenceProp;
    private FieldInfo? _onlinePlayersField;

    public FikaMatchBridge(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    internal FikaMatchBridge(
        Func<string, IReadOnlyDictionary<MongoId, SptProfile>?, ActiveRaidState?>? raidOverride = null,
        Func<IReadOnlyDictionary<string, FikaPlayerPresenceSnapshot>>? presenceOverride = null,
        bool isFikaLoaded = true)
    {
        _raidOverride = raidOverride;
        _presenceOverride = presenceOverride;
        _resolved = true;
        _matchService = isFikaLoaded ? new object() : null;
    }

    public bool IsFikaLoaded
    {
        get
        {
            EnsureResolved();
            return _matchService is not null || _presenceService is not null;
        }
    }

    internal bool TryGetActiveRaid(
        string? profileId,
        IReadOnlyDictionary<MongoId, SptProfile>? allProfiles,
        out ActiveRaidState state)
    {
        state = new ActiveRaidState(false, null, null);
        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        var trimmed = profileId.Trim();
        if (_raidOverride is not null)
        {
            var custom = _raidOverride(trimmed, allProfiles);
            if (custom is not null)
            {
                state = custom;
                return true;
            }

            return false;
        }

        if (!MongoId.IsValidMongoId(trimmed))
        {
            return false;
        }

        EnsureResolved();
        if (_matchService is null || _getMatchIdByProfile is null || _getMatch is null)
        {
            return false;
        }

        try
        {
            var sessionId = new MongoId(trimmed.ToLowerInvariant());
            var matchIdObj = _getMatchIdByProfile?.Invoke(_matchService, [sessionId]);
            if (matchIdObj is null
                && _getMatchIdByPlayer is not null
                && allProfiles is not null
                && allProfiles.TryGetValue(sessionId, out var selfProfile))
            {
                var scavId = selfProfile?.CharacterData?.ScavData?.Id;
                if (scavId.HasValue && !scavId.Value.IsEmpty)
                {
                    matchIdObj = _getMatchIdByPlayer.Invoke(_matchService, [scavId.Value]);
                }
            }

            if (matchIdObj is null)
            {
                return false;
            }

            var match = _getMatch.Invoke(_matchService, [matchIdObj]);
            if (match is null)
            {
                return false;
            }

            return TryProjectMatch(match, trimmed, allProfiles, out state);
        }
        catch
        {
            return false;
        }
    }

    internal IReadOnlyDictionary<string, FikaPlayerPresenceSnapshot> GetAllPresences()
    {
        if (_presenceOverride is not null)
        {
            return _presenceOverride();
        }

        EnsureResolved();
        if (_presenceService is null)
        {
            return EmptyPresences;
        }

        try
        {
            var result = new Dictionary<string, FikaPlayerPresenceSnapshot>(StringComparer.OrdinalIgnoreCase);

            // Prefer reading _onlinePlayers directly so we get exact profileId -> presence mapping.
            if (_onlinePlayersField?.GetValue(_presenceService) is IDictionary dict)
            {
                foreach (DictionaryEntry entry in dict)
                {
                    var key = entry.Key?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(key) || entry.Value is null)
                    {
                        continue;
                    }

                    if (TryReadPresence(entry.Value, out var snapshot))
                    {
                        result[key] = snapshot;
                    }
                }

                return result;
            }

            // Fallback: public AllPlayersPresence list keyed by nickname if private field ever renames.
            if (_allPlayersPresenceProp?.GetValue(_presenceService) is IEnumerable list)
            {
                foreach (var item in list)
                {
                    if (item is null)
                    {
                        continue;
                    }

                    var nickname = ProfileValueReader.GetString(item, "Nickname");
                    if (!string.IsNullOrWhiteSpace(nickname) && TryReadPresence(item, out var snapshot))
                    {
                        result[nickname] = snapshot;
                    }
                }
            }

            return result;
        }
        catch
        {
            return EmptyPresences;
        }
    }

    internal static bool TryProjectMatch(
        object match,
        string selfProfileId,
        IReadOnlyDictionary<MongoId, SptProfile>? allProfiles,
        out ActiveRaidState state)
    {
        state = new ActiveRaidState(false, null, null);

        // Prefer LocationData.Id over RaidConfig.Location because map transits update LocationData
        // while RaidConfig.Location stays on the initial map.
        var locationData = ProfileValueReader.GetObject(match, "LocationData");
        var location = ProfileValueReader.GetString(locationData, "Id", "_Id");
        if (string.IsNullOrWhiteSpace(location))
        {
            var raidConfig = ProfileValueReader.GetObject(match, "RaidConfig");
            location = ProfileValueReader.GetString(raidConfig, "Location");
        }

        var rawSide = ProfileValueReader.GetObject(match, "Side")?.ToString()?.Trim().ToLowerInvariant();
        var character = rawSide switch
        {
            "savage" or "scav" or "1" => "scav",
            "pmc" or "0" => "pmc",
            _ => null,
        };

        var rawStatus = ProfileValueReader.GetObject(match, "Status")?.ToString()?.Trim();
        var matchStatus = NormalizeMatchStatus(rawStatus);
        var isHeadless = ProfileValueReader.TryGetBool(match, "IsHeadless") == true;

        var selfDead = false;
        var selfSpectator = false;
        var squadmates = new List<FikaSquadmateDto>();

        var playersObj = ProfileValueReader.GetObject(match, "Players");
        var snapshotEntries = SnapshotPlayersDictionary(playersObj);
        foreach (var (playerId, playerObj) in snapshotEntries)
        {
            if (string.IsNullOrWhiteSpace(playerId))
            {
                continue;
            }

            var isDead = ProfileValueReader.TryGetBool(playerObj, "IsDead") == true;
            var isTransiting = ProfileValueReader.TryGetBool(playerObj, "IsTransiting") == true;
            var isSpectator = ProfileValueReader.TryGetBool(playerObj, "IsSpectator") == true;

            var hasResolvedProfile = TryResolveProfile(allProfiles, playerId, out var matchedProfile);
            var canonicalProfileId = hasResolvedProfile
                ? (matchedProfile.ProfileInfo?.ProfileId is { IsEmpty: false } pid
                    ? pid.ToString()
                    : matchedProfile.CharacterData?.PmcData?.Id is { IsEmpty: false } pmcId
                        ? pmcId.ToString()
                        : playerId)
                : playerId;

            if (string.Equals(canonicalProfileId, selfProfileId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(playerId, selfProfileId, StringComparison.OrdinalIgnoreCase))
            {
                selfDead = isDead;
                selfSpectator = isSpectator;
                continue;
            }

            if (hasResolvedProfile)
            {
                if (LiveProfileSnapshotRetry.IsHeadlessProfile(matchedProfile))
                {
                    continue;
                }

                var nickname = matchedProfile.CharacterData?.PmcData?.Info?.Nickname;
                if (string.IsNullOrWhiteSpace(nickname))
                {
                    nickname = canonicalProfileId;
                }

                squadmates.Add(new FikaSquadmateDto(
                    ProfileId: canonicalProfileId,
                    Nickname: nickname,
                    IsDead: isDead,
                    IsTransiting: isTransiting,
                    IsSpectator: isSpectator));
            }
            else
            {
                // Still include if matched by Scav ID or unknown profile, unless it looks like a headless ID.
                if (playerId.StartsWith("headless_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                squadmates.Add(new FikaSquadmateDto(
                    ProfileId: canonicalProfileId,
                    Nickname: playerId,
                    IsDead: isDead,
                    IsTransiting: isTransiting,
                    IsSpectator: isSpectator));
            }
        }

        squadmates.Sort(static (a, b) => string.Compare(a.Nickname, b.Nickname, StringComparison.OrdinalIgnoreCase));

        // Dead or spectating players are no longer actively playing the raid, though still tracked in Match.Players.
        var activelyInRaid = !selfDead
            && !selfSpectator
            && !string.IsNullOrWhiteSpace(location)
            && !string.Equals(location, "none", StringComparison.OrdinalIgnoreCase);

        var fikaRaid = activelyInRaid && (squadmates.Count > 0 || isHeadless)
            ? new FikaRaidSquadDto(
                IsHeadless: isHeadless,
                MatchStatus: matchStatus,
                Squadmates: squadmates)
            : null;

        state = new ActiveRaidState(
            InRaid: activelyInRaid,
            Location: activelyInRaid ? location : null,
            Character: activelyInRaid ? character : null,
            FikaRaid: fikaRaid);
        return true;
    }

    private static List<(string PlayerId, object? PlayerObj)> SnapshotPlayersDictionary(object? playersObj)
    {
        var entries = new List<(string, object?)>();
        if (playersObj is not IDictionary dict)
        {
            return entries;
        }

        // FikaMatch.Players is an unlocked Dictionary<MongoId, FikaPlayer>; retry once on concurrent modification.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            entries.Clear();
            try
            {
                foreach (DictionaryEntry entry in dict)
                {
                    var key = entry.Key?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        entries.Add((key, entry.Value));
                    }
                }

                return entries;
            }
            catch (InvalidOperationException) when (attempt == 0)
            {
            }
            catch
            {
                return entries;
            }
        }

        return entries;
    }

    private static bool TryResolveProfile(
        IReadOnlyDictionary<MongoId, SptProfile>? allProfiles,
        string playerId,
        out SptProfile profile)
    {
        profile = null!;
        if (allProfiles is null || allProfiles.Count == 0)
        {
            return false;
        }

        if (MongoId.IsValidMongoId(playerId)
            && allProfiles.TryGetValue(new MongoId(playerId.ToLowerInvariant()), out var direct)
            && direct is not null)
        {
            profile = direct;
            return true;
        }

        // Handle Scav character IDs matching a profile's ScavData.Id.
        foreach (var candidate in allProfiles.Values)
        {
            if (candidate is null)
            {
                continue;
            }

            if (string.Equals(candidate.CharacterData?.ScavData?.Id.ToString(), playerId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(candidate.CharacterData?.PmcData?.Id.ToString(), playerId, StringComparison.OrdinalIgnoreCase))
            {
                profile = candidate;
                return true;
            }
        }

        return false;
    }

    private static string? NormalizeMatchStatus(string? rawStatus)
        => rawStatus?.Trim().ToUpperInvariant() switch
        {
            "LOADING" or "0" => "loading",
            "IN_GAME" or "1" => "in_game",
            "COMPLETE" or "2" => "lobby",
            _ => null,
        };

    private static bool TryReadPresence(object presenceObj, out FikaPlayerPresenceSnapshot snapshot)
    {
        snapshot = default!;
        var rawActivity = ProfileValueReader.GetObject(presenceObj, "Activity")?.ToString()?.Trim().ToUpperInvariant();
        var activity = rawActivity switch
        {
            "IN_RAID" or "1" => "in_raid",
            "IN_STASH" or "2" => "in_stash",
            "IN_HIDEOUT" or "3" => "in_hideout",
            "IN_FLEA" or "4" => "in_flea",
            "IN_MENU" or "0" => "in_menu",
            _ => "in_menu",
        };

        var raidInfo = ProfileValueReader.GetObject(presenceObj, "RaidInformation");
        var location = ProfileValueReader.GetString(raidInfo, "Location");
        var rawSide = ProfileValueReader.GetObject(raidInfo, "Side")?.ToString()?.Trim().ToLowerInvariant();
        var side = rawSide switch
        {
            "savage" or "scav" or "1" => "scav",
            "pmc" or "0" => "pmc",
            _ => null,
        };

        snapshot = new FikaPlayerPresenceSnapshot(activity, location, side);
        return true;
    }

    private void EnsureResolved()
    {
        if (_resolved)
        {
            return;
        }

        lock (_gate)
        {
            if (_resolved)
            {
                return;
            }

            try
            {
                if (_serviceProvider is not null)
                {
                    Type? matchType = null;
                    Type? presenceType = null;
                    foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        matchType ??= assembly.GetType(MatchServiceTypeName, throwOnError: false);
                        presenceType ??= assembly.GetType(PresenceServiceTypeName, throwOnError: false);
                        if (matchType is not null && presenceType is not null)
                        {
                            break;
                        }
                    }

                    if (matchType is not null)
                    {
                        var svc = _serviceProvider.GetService(matchType);
                        if (svc is not null)
                        {
                            _matchService = svc;
                            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                            _getMatchIdByPlayer = matchType.GetMethod("GetMatchIdByPlayer", flags, [typeof(MongoId)]);
                            _getMatchIdByProfile = matchType.GetMethod("GetMatchIdByProfile", flags, [typeof(MongoId)])
                                ?? _getMatchIdByPlayer;
                            _getMatch = matchType.GetMethod("GetMatch", flags, [typeof(MongoId?)])
                                ?? matchType.GetMethod("GetMatch", flags, [typeof(MongoId)]);
                        }
                    }

                    if (presenceType is not null)
                    {
                        var svc = _serviceProvider.GetService(presenceType);
                        if (svc is not null)
                        {
                            _presenceService = svc;
                            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                            _allPlayersPresenceProp = presenceType.GetProperty("AllPlayersPresence", flags);
                            _onlinePlayersField = presenceType.GetField("_onlinePlayers", flags);
                        }
                    }
                }
            }
            catch
            {
                // Optional integration — never block vanilla SPT startup if Fika internals change.
            }
            finally
            {
                _resolved = true;
            }
        }
    }

    private static readonly IReadOnlyDictionary<string, FikaPlayerPresenceSnapshot> EmptyPresences =
        new Dictionary<string, FikaPlayerPresenceSnapshot>(StringComparer.OrdinalIgnoreCase);
}
