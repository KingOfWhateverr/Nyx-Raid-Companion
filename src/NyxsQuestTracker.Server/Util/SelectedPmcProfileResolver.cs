using NyxsQuestTracker.Server.Status;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Util;

[Injectable(InjectionType.Scoped)]
public sealed class SelectedPmcProfileResolver
{
    private readonly ProfileSelectionService _profileSelection;

    public SelectedPmcProfileResolver(ProfileSelectionService profileSelection)
    {
        _profileSelection = profileSelection;
    }

    public (string ProfileId, object? PmcData) Resolve(string? requestedProfileId = null)
        => string.IsNullOrWhiteSpace(requestedProfileId)
            ? ResolveSelected()
            : ResolveRequested(requestedProfileId);

    public (string ProfileId, object? PmcData) ResolveSelected()
        => _profileSelection.ResolveSelected();

    public (string ProfileId, object? PmcData) ResolveRequested(string? requestedProfileId)
        => _profileSelection.ResolveRequested(requestedProfileId);

    public bool SetSelectedProfileId(string? profileId, out (string ProfileId, object? PmcData) resolved)
        => _profileSelection.TrySelectManually(profileId, out resolved);
}
