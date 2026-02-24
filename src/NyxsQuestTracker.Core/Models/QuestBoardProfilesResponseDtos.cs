using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Response payload for profile selection data used by the quest board UI.
/// </summary>
/// <param name="SelectedProfileId">The currently selected profile id.</param>
/// <param name="Profiles">Available profiles for selection.</param>
public sealed record QuestBoardProfilesResponseDto(
    [property: JsonPropertyName("selectedProfileId")] string SelectedProfileId,
    [property: JsonPropertyName("profiles")] IReadOnlyList<QuestBoardProfileSummaryDto> Profiles
);

/// <summary>
/// Minimal profile summary used by profile selection and status APIs.
/// </summary>
/// <param name="ProfileId">Unique profile identifier.</param>
/// <param name="Nickname">Player nickname for the profile.</param>
/// <param name="Side">Player side string (e.g. Bear/Usec).</param>
/// <param name="Level">Current player level.</param>
public sealed record QuestBoardProfileSummaryDto(
    [property: JsonPropertyName("profileId")] string ProfileId,
    [property: JsonPropertyName("nickname")] string Nickname,
    [property: JsonPropertyName("side")] string Side,
    [property: JsonPropertyName("level")] int Level
);
