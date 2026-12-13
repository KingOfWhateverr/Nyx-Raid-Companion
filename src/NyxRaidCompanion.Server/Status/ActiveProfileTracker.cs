using System;
using System.Collections.Generic;
using System.Linq;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Services.Profile;

namespace NyxRaidCompanion.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class ActiveProfileTracker
{
    internal const int ActivityWindowMinutes = 1;

    private readonly ProfileActivityService _profileActivityService;
    private readonly object _gate = new();
    private string? _lastResolvedProfileId;

    public ActiveProfileTracker(ProfileActivityService profileActivityService)
    {
        _profileActivityService = profileActivityService;
    }

    public string? TryGetActiveProfileId(string? preferredProfileId = null)
    {
        var activeProfileIds = NormalizeActiveProfileIds(
            _profileActivityService.GetActiveProfileIdsWithinMinutes(ActivityWindowMinutes));

        lock (_gate)
        {
            _lastResolvedProfileId = SelectActiveProfileId(
                activeProfileIds,
                preferredProfileId,
                _lastResolvedProfileId);

            return _lastResolvedProfileId;
        }
    }

    internal static IReadOnlyList<string> NormalizeActiveProfileIds(IEnumerable<string>? profileIds)
    {
        if (profileIds is null)
        {
            return Array.Empty<string>();
        }

        return profileIds
            .Select(profileId => profileId?.Trim())
            .Where(profileId => !string.IsNullOrWhiteSpace(profileId))
            .Select(profileId => profileId!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static string? SelectActiveProfileId(
        IReadOnlyList<string> activeProfileIds,
        string? preferredProfileId,
        string? previousProfileId)
    {
        if (activeProfileIds.Count == 0)
        {
            return null;
        }

        // SPT exposes the recently active IDs, but not their timestamps. Preserve an explicit
        // user preference during that short overlap, then move once it is no longer active.
        return FindMatch(activeProfileIds, preferredProfileId)
               ?? FindMatch(activeProfileIds, previousProfileId)
               ?? activeProfileIds.OrderBy(profileId => profileId, StringComparer.OrdinalIgnoreCase).First();
    }

    private static string? FindMatch(IEnumerable<string> profileIds, string? candidate)
    {
        var normalized = candidate?.Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return profileIds.FirstOrDefault(
            profileId => string.Equals(profileId, normalized, StringComparison.OrdinalIgnoreCase));
    }
}
