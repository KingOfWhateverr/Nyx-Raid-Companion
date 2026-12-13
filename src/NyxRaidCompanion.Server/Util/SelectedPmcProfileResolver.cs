using NyxRaidCompanion.Server.Status;
using SPTarkov.DI.Annotations;

namespace NyxRaidCompanion.Server.Util;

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

    internal SelectedPmcProfileResult Resolve(string? requestedProfileId, out SelectedPmcProfileResult selected)
    {
        var requested = _profileSelection.ResolveForPoll(requestedProfileId, out var selection);
        selected = new SelectedPmcProfileResult(selection);
        return requested.ProfileId == selection.ProfileId ? selected : new SelectedPmcProfileResult(requested);
    }

    public (string ProfileId, object? PmcData) ResolveSelected()
        => _profileSelection.ResolveSelected();

    public (string ProfileId, object? PmcData) ResolveRequested(string? requestedProfileId)
        => _profileSelection.ResolveRequested(requestedProfileId);

    public bool SetSelectedProfileId(string? profileId, out (string ProfileId, object? PmcData) resolved)
        => _profileSelection.TrySelectManually(profileId, out resolved);
}
