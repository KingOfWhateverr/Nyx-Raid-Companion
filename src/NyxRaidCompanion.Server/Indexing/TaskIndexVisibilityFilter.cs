using System;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Status;

namespace NyxRaidCompanion.Server.Indexing;

public static class TaskIndexVisibilityFilter
{
    public static bool ShouldInclude(
        string requiredSide,
        string profileSide,
        TaskEventMetadataDto? eventMetadata,
        ResolvedTaskVisibility visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);

        if (!IsVisibleForProfile(requiredSide, profileSide))
        {
            return false;
        }

        if (eventMetadata is null)
        {
            return true;
        }

        var categories = eventMetadata.Categories is { Count: > 0 }
            ? eventMetadata.Categories
            : [EventTaskCategoryTokens.General];

        // An overlapping event component is indivisible. Requiring every category
        // to be enabled prevents one enabled category from leaking tasks that also
        // belong to a category the player explicitly disabled.
        foreach (var category in categories)
        {
            if (!IsCategoryVisible(category, visibility))
            {
                return false;
            }
        }

        return true;
    }

    public static bool ShouldInclude(
        string requiredSide,
        string profileSide,
        TaskEventMetadataDto? eventMetadata,
        TaskVisibilityStore.TaskVisibilitySettingsDto visibility)
    {
        ArgumentNullException.ThrowIfNull(visibility);
        return ShouldInclude(
            requiredSide,
            profileSide,
            eventMetadata,
            SptSeasonalEventVisibilityResolver.ResolveWithoutSpt(visibility));
    }

    internal static bool IsVisibleForProfile(string? requiredSide, string? profileSide)
    {
        if (string.IsNullOrWhiteSpace(requiredSide)
            || string.Equals(requiredSide, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(profileSide)
            || string.Equals(profileSide, "any", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return string.Equals(requiredSide, profileSide, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsCategoryVisible(
        string? category,
        ResolvedTaskVisibility visibility)
    {
        return EventTaskChainClassifier.NormalizeCategory(category) switch
        {
            EventTaskCategoryTokens.Christmas => visibility.Christmas,
            EventTaskCategoryTokens.Halloween => visibility.Halloween,
            EventTaskCategoryTokens.MortarStrikes => visibility.MortarStrikes,
            _ => visibility.OtherEvents
        };
    }
}
