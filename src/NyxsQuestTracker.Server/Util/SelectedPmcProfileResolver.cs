using System;
using System.Linq;
using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Util;

[Injectable]
public sealed class SelectedPmcProfileResolver
{
    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;

    public SelectedPmcProfileResolver(ProfileHelper profileHelper, SelectedProfileStore selection)
    {
        _profileHelper = profileHelper;
        _selection = selection;
    }

    public (string ProfileId, object? PmcData) Resolve(string? requestedProfileId = null)
    {
        var profiles = _profileHelper.GetProfiles()!;
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        var preferredId = !string.IsNullOrWhiteSpace(requestedProfileId)
            ? requestedProfileId
            : _selection.TryGetSelectedProfileId();

        if (!string.IsNullOrWhiteSpace(preferredId))
        {
            var match = profiles.FirstOrDefault(p => string.Equals(p.Key!.ToString(), preferredId, StringComparison.OrdinalIgnoreCase));
            if (match.Value is not null)
            {
                if (!string.IsNullOrWhiteSpace(requestedProfileId))
                {
                    _selection.SaveSelectedProfileId(match.Key!.ToString());
                }

                return (match.Key!.ToString(), match.Value!.CharacterData?.PmcData);
            }
        }

        var selected = profiles.OrderBy(p => p.Key!.ToString(), StringComparer.OrdinalIgnoreCase).First();
        return (selected.Key!.ToString(), selected.Value!.CharacterData?.PmcData);
    }
}
