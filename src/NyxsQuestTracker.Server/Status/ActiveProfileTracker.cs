using System;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class ActiveProfileTracker
{
    private static readonly object Gate = new();
    private static string? s_activeProfileId;

    public string? TryGetActiveProfileId()
    {
        lock (Gate)
        {
            return s_activeProfileId;
        }
    }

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
