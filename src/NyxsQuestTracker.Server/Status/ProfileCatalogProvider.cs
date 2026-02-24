using System;
using System.Collections.Generic;
using System.Linq;
using NyxsQuestTracker.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxsQuestTracker.Server.Status;


/// <summary>
/// Builds profile catalog payloads for quest board profile selection.
/// </summary>
[Injectable]
public sealed class ProfileCatalogProvider
{
    private readonly ProfileHelper _profileHelper;
    private readonly SelectedProfileStore _selection;

    /// <summary>
    /// Creates a profile catalog provider.
    /// </summary>
    /// <param name="profileHelper">SPT profile helper.</param>
    /// <param name="selection">Persisted selected profile store.</param>
    public ProfileCatalogProvider(ProfileHelper profileHelper, SelectedProfileStore selection)
    {
        _profileHelper = profileHelper;
        _selection = selection;
    }

    /// <summary>
    /// Builds a deterministic list of profiles and selected profile id.
    /// </summary>
    public QuestBoardProfilesResponseDto Build()
    {
        var profiles = _profileHelper.GetProfiles();
        if (profiles is null || profiles.Count == 0)
        {
            return new QuestBoardProfilesResponseDto(
                SelectedProfileId: string.Empty,
                Profiles: Array.Empty<QuestBoardProfileSummaryDto>());
        }

        var summaries = new List<QuestBoardProfileSummaryDto>(profiles.Count);

        foreach (var kvp in profiles)
        {
            var profileId = kvp.Key!.ToString();
            var pmc = kvp.Value?.CharacterData?.PmcData;
            var info = pmc?.Info;

            var nickname = info?.Nickname ?? "";
            var side = Convert.ToString(info?.Side) ?? string.Empty;
            var level = info?.Level ?? 0;

            summaries.Add(new QuestBoardProfileSummaryDto(
                ProfileId: profileId,
                Nickname: nickname,
                Side: side,
                Level: level));
        }

        var ordered = summaries
            .OrderBy(p => p.Nickname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.ProfileId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selected = SelectProfileId(ordered);

        return new QuestBoardProfilesResponseDto(
            SelectedProfileId: selected,
            Profiles: ordered);
    }

    private string SelectProfileId(IReadOnlyList<QuestBoardProfileSummaryDto> summaries)
    {
        var stored = _selection.TryGetSelectedProfileId();
        if (!string.IsNullOrWhiteSpace(stored) && summaries.Any(p => string.Equals(p.ProfileId, stored, StringComparison.OrdinalIgnoreCase)))
        {
            return stored;
        }

        if (summaries.Count == 1)
        {
            return summaries[0].ProfileId;
        }

        return summaries
            .Select(p => p.ProfileId)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault() ?? "";
    }
}

