using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace NyxsQuestTracker.Server.Util;

[Injectable(InjectionType.Scoped)]
public sealed class SelectedPmcProfileResolver
{
    private readonly ProfileHelper _profileHelper;
    private readonly ActiveProfileTracker _activeProfile;
    private readonly SelectedProfileStore _selection;

    public SelectedPmcProfileResolver(ProfileHelper profileHelper, ActiveProfileTracker activeProfile, SelectedProfileStore selection)
    {
        _profileHelper = profileHelper;
        _activeProfile = activeProfile;
        _selection = selection;
    }

    public (string ProfileId, object? PmcData) Resolve(string? requestedProfileId = null)
        => string.IsNullOrWhiteSpace(requestedProfileId)
            ? ResolveSelected()
            : ResolveRequested(requestedProfileId);

    public (string ProfileId, object? PmcData) ResolveSelected()
        => ResolveCore(requestedProfileId: null, includeRequested: false);

    public (string ProfileId, object? PmcData) ResolveRequested(string? requestedProfileId)
        => ResolveCore(requestedProfileId, includeRequested: true);

    public bool SetSelectedProfileId(string? profileId, out (string ProfileId, object? PmcData) resolved)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0 || !TryResolveProfile(profiles, profileId, out resolved))
        {
            resolved = (string.Empty, null);
            return false;
        }

        _selection.SaveSelectedProfileId(resolved.ProfileId);
        return true;
    }

    private (string ProfileId, object? PmcData) ResolveCore(string? requestedProfileId, bool includeRequested)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        if (includeRequested && TryResolveProfile(profiles, requestedProfileId, out var requested))
        {
            return requested;
        }

        var storedProfileId = _selection.TryGetSelectedProfileId();
        if (TryResolveProfile(profiles, _activeProfile.TryGetActiveProfileId(storedProfileId), out var active))
        {
            return active;
        }

        if (TryResolveProfile(profiles, storedProfileId, out var stored))
        {
            return stored;
        }

        if (profiles.Count == 1)
        {
            var only = profiles.First();
            return (only.Key!.ToString(), only.Value!.CharacterData?.PmcData);
        }

        var selected = profiles.OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase).First();
        return (selected.Key!.ToString(), selected.Value!.CharacterData?.PmcData);
    }

    private static bool TryResolveProfile(
        IEnumerable<KeyValuePair<MongoId, SptProfile>> profiles,
        string? profileId,
        out (string ProfileId, object? PmcData) resolved)
    {
        resolved = (string.Empty, null);

        if (string.IsNullOrWhiteSpace(profileId))
        {
            return false;
        }

        var match = profiles.FirstOrDefault(p => string.Equals(p.Key.ToString(), profileId, StringComparison.OrdinalIgnoreCase));
        if (match.Value is null)
        {
            return false;
        }

        resolved = (match.Key.ToString(), match.Value.CharacterData?.PmcData);
        return true;
    }
}
