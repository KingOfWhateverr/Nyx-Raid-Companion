using System;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Status;

[Injectable(InjectionType.Singleton)]
public sealed class ActiveProfileTracker
{
    private readonly object _gate = new();
    private string? _activeProfileId;

    public string? TryGetActiveProfileId()
    {
        lock (_gate)
        {
            return _activeProfileId;
        }
    }

    public bool ObserveProfileId(string? profileId)
    {
        var normalized = Normalize(profileId);
        if (normalized is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (string.Equals(_activeProfileId, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            _activeProfileId = normalized;
            return true;
        }
    }

    private static string? Normalize(string? profileId)
    {
        var value = profileId?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
