using System;
using System.Collections.Generic;
using System.Linq;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers;

namespace NyxRaidCompanion.Server.Status;


[Injectable(InjectionType.Scoped)]
public sealed class ProfileCatalogProvider
{
    private readonly ProfileHelper _profileHelper;
    private readonly ProfileSelectionService _profileSelection;

    public ProfileCatalogProvider(ProfileHelper profileHelper, ProfileSelectionService profileSelection)
    {
        _profileHelper = profileHelper;
        _profileSelection = profileSelection;
    }

    public RaidBoardProfilesResponseDto Build()
    {
        var profiles = _profileHelper.GetProfiles();
        if (profiles is null || profiles.Count == 0)
        {
            return new RaidBoardProfilesResponseDto(
                SelectedProfileId: string.Empty,
                Profiles: Array.Empty<RaidBoardProfileSummaryDto>());
        }

        var summaries = new List<RaidBoardProfileSummaryDto>(profiles.Count);

        foreach (var kvp in profiles)
        {
            var profileId = kvp.Key!.ToString();
            var pmc = kvp.Value?.CharacterData?.PmcData;
            var info = pmc?.Info;

            var nickname = info?.Nickname ?? "";
            var side = info?.Side?.ToString() ?? string.Empty;
            var level = info?.Level ?? 0;

            summaries.Add(new RaidBoardProfileSummaryDto(
                ProfileId: profileId,
                Nickname: nickname,
                Side: side,
                Level: level));
        }

        var ordered = summaries
            .OrderBy(p => p.Nickname, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.ProfileId, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var selected = _profileSelection.ResolveSelected().ProfileId;

        return new RaidBoardProfilesResponseDto(
            SelectedProfileId: selected,
            Profiles: ordered);
    }

}
