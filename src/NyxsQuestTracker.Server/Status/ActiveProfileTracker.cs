using System;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

/// <summary>
/// Tracks the profile id most recently observed from SPT launcher/client traffic.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class ActiveProfileTracker
{
    private static readonly object Gate = new();
    private static string? s_activeProfileId;

    /// <summary>
    /// Gets the latest observed active profile id, when one has been captured.
    /// </summary>
    public string? TryGetActiveProfileId()
    {
        lock (Gate)
        {
            return s_activeProfileId;
        }
    }

    /// <summary>
    /// Records a profile id observed from launcher/client session traffic.
    /// </summary>
    /// <param name="profileId">SPT session/profile id.</param>
    /// <returns>True when the active profile changed.</returns>
    public bool ObserveProfileId(string? profileId)
    {
        var normalized = Normalize(profileId);
        if (normalized is null)
        {
            return false;
        }

        lock (Gate)
        {
            if (string.Equals(s_activeProfileId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            s_activeProfileId = normalized;
            return true;
        }
    }

    private static string? Normalize(string? profileId)
    {
        var value = profileId?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
