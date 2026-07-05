using System;
using System.Linq;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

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
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        if (TryResolveProfile(profiles, requestedProfileId, out var requested))
        {
            _selection.SaveSelectedProfileId(requested.ProfileId);
            return requested;
        }

        if (TryResolveProfile(profiles, _activeProfile.TryGetActiveProfileId(), out var active))
        {
            return active;
        }

        if (TryResolveProfile(profiles, _selection.TryGetSelectedProfileId(), out var stored))
        {
            return stored;
        }

        var selected = profiles.OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase).First();
        return (selected.Key!.ToString(), selected.Value!.CharacterData?.PmcData);
    }

    private static bool TryResolveProfile(
        System.Collections.Generic.IEnumerable<System.Collections.Generic.KeyValuePair<SPTarkov.Server.Core.Models.Common.MongoId, SPTarkov.Server.Core.Models.Eft.Profile.SptProfile>> profiles,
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
