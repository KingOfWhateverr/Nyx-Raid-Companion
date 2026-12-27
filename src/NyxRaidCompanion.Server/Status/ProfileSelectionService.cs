using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class ProfileSelectionService
{
    private readonly Func<IReadOnlyDictionary<MongoId, SptProfile>> _getProfiles;
    private readonly ActiveProfileTracker _activeProfile;
    private readonly SelectedProfileStore _selection;
    private readonly object _gate = new();
    private long _retrySaveAfter;

    public ProfileSelectionService(
        ProfileHelper profileHelper,
        ActiveProfileTracker activeProfile,
        SelectedProfileStore selection)
        : this(() => profileHelper.GetProfiles()!, activeProfile, selection)
    {
    }

    internal ProfileSelectionService(
        Func<IReadOnlyDictionary<MongoId, SptProfile>> getProfiles,
        ActiveProfileTracker activeProfile,
        SelectedProfileStore selection)
    {
        _getProfiles = getProfiles;
        _activeProfile = activeProfile;
        _selection = selection;
    }

    internal (string ProfileId, object? PmcData) ResolveForPoll(
        string? requestedProfileId, out (string ProfileId, object? PmcData) selected)
    {
        lock (_gate)
        {
            // Task visibility follows the global selection even when polling another PMC.
            var snapshot = SnapshotProfiles();
            selected = ResolveSelectedCore(snapshot);
            return !string.Equals(selected.ProfileId, requestedProfileId?.Trim(), StringComparison.OrdinalIgnoreCase)
                && TryResolveProfile(snapshot, requestedProfileId, out var requested)
                    ? requested
                    : selected;
        }
    }

    public (string ProfileId, object? PmcData) ResolveSelected()
    {
        lock (_gate)
        {
            return ResolveSelectedCore(SnapshotProfiles());
        }
    }

    public (string ProfileId, object? PmcData) ResolveRequested(string? requestedProfileId)
    {
        lock (_gate)
        {
            var snapshot = SnapshotProfiles();
            return TryResolveProfile(snapshot, requestedProfileId, out var requested)
                ? requested
                : ResolveSelectedCore(snapshot);
        }
    }

    public bool TrySelectManually(string? profileId, out (string ProfileId, object? PmcData) resolved)
    {
        lock (_gate)
        {
            var snapshot = SnapshotProfiles();
            if (!TryResolveProfile(snapshot, profileId, out resolved))
            {
                resolved = (string.Empty, null);
                return false;
            }

            _selection.SaveSelectedProfileId(resolved.ProfileId);
            return true;
        }
    }

    private KeyValuePair<MongoId, SptProfile>[] SnapshotProfiles()
        => LiveProfileSnapshotRetry.Run(() => _getProfiles().ToArray());

    internal static string? SelectProfileId(
        IReadOnlyList<string> availableProfileIds,
        string? storedProfileId,
        string? activeProfileId)
    {
        return FindMatch(availableProfileIds, storedProfileId)
               ?? FindMatch(availableProfileIds, activeProfileId)
               ?? availableProfileIds.OrderBy(profileId => profileId, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    private (string ProfileId, object? PmcData) ResolveSelectedCore(
        IReadOnlyList<KeyValuePair<MongoId, SptProfile>> profiles)
    {
        if (profiles.Count == 0)
        {
            return (string.Empty, null);
        }

        var storedProfileId = _selection.TryGetSelectedProfileId();
        if (TryResolveProfile(profiles, storedProfileId, out var stored))
        {
            return stored;
        }

        // Activity is used only to establish the first selection. Once persisted, only the
        // settings dropdown can replace it. Exclude Fika headless host profiles (MemberCategory.UnitTest).
        var humanProfileIds = profiles
            .Where(static kvp => !LiveProfileSnapshotRetry.IsHeadlessProfile(kvp.Value))
            .Select(static kvp => kvp.Key.ToString())
            .ToList();
        if (humanProfileIds.Count == 0)
        {
            return (string.Empty, null);
        }

        var activeProfileId = _activeProfile.TryGetActiveProfileId();
        var selectedProfileId = SelectProfileId(
            humanProfileIds,
            storedProfileId,
            activeProfileId);

        if (!TryResolveProfile(profiles, selectedProfileId, out var selected))
        {
            return (string.Empty, null);
        }

        if (Environment.TickCount64 >= _retrySaveAfter)
        {
            try
            {
                _selection.SaveSelectedProfileId(selected.ProfileId);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                _retrySaveAfter = Environment.TickCount64 + 5000;
                _selection.WarnSaveFailure(ex);
            }
        }
        return selected;
    }

    private static string? FindMatch(IEnumerable<string> profileIds, string? candidate)
    {
        var normalized = candidate?.Trim();
        return string.IsNullOrWhiteSpace(normalized)
            ? null
            : profileIds.FirstOrDefault(profileId => string.Equals(profileId, normalized, StringComparison.OrdinalIgnoreCase));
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

        var match = profiles.FirstOrDefault(
            profile => string.Equals(profile.Key.ToString(), profileId.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match.Value is null || LiveProfileSnapshotRetry.IsHeadlessProfile(match.Value))
        {
            return false;
        }

        resolved = (match.Key.ToString(), match.Value.CharacterData?.PmcData);
        return true;
    }
}
