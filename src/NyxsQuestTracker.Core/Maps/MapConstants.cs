namespace NyxsQuestTracker.Core.Maps;

/// <summary>
/// Well-known synthetic map identifiers and display names used by the QuestBoard UI.
/// </summary>
/// <remarks>
/// These identifiers are emitted by the server for objectives that do not resolve to a concrete EFT location.
/// The UI treats these as first-class filter values.
/// </remarks>
public static class MapConstants
{
    /// <summary>Objective can be completed on any location (map context is irrelevant).</summary>
    public const string AnyLocationId = "any_location";

    /// <summary>Objective is progressed via the player's skills rather than a concrete EFT location.</summary>
    public const string SkillId = "skill_progress";

    /// <summary>Objective is progressed via quest-state dependencies rather than a concrete EFT location.</summary>
    public const string QuestId = "quest_progress";

    /// <summary>Objective is progressed via trader loyalty requirements rather than a concrete EFT location.</summary>
    public const string LoyaltyId = "loyalty_progress";

    /// <summary>Objective is progressed via weapon-assembly requirements rather than a concrete EFT location.</summary>
    public const string GunsmithId = "gunsmith_progress";

    /// <summary>Objective is progressed via sell-to-trader requirements rather than a concrete EFT location.</summary>
    public const string SellId = "sell_progress";

    /// <summary>Objective is progressed via equipment requirements rather than a concrete EFT location.</summary>
    public const string EquipmentId = "equipment_progress";

    /// <summary>Objective has no meaningful map.</summary>
    public const string NoMapId = "no_map";

    /// <summary>Objective is tied to the player's hideout.</summary>
    public const string HideoutId = "hideout";

    /// <summary>Objective is tied to Escape from Tarkov: Arena content.</summary>
    public const string ArenaId = "arena";

    /// <summary>Objective is completed by turning items in to a trader.</summary>
    public const string HandInId = "hand_in";

    /// <summary>Display name for <see cref="AnyLocationId"/>.</summary>
    public const string AnyLocationName = "Any Location";

    /// <summary>Display name for <see cref="SkillId"/>.</summary>
    public const string SkillName = "Skills";

    /// <summary>Display name for <see cref="QuestId"/>.</summary>
    public const string QuestName = "Quest";

    /// <summary>Display name for <see cref="LoyaltyId"/>.</summary>
    public const string LoyaltyName = "Loyalty";

    /// <summary>Display name for <see cref="GunsmithId"/>.</summary>
    public const string GunsmithName = "Gunsmith";

    /// <summary>Display name for <see cref="SellId"/>.</summary>
    public const string SellName = "Sell";

    /// <summary>Display name for <see cref="EquipmentId"/>.</summary>
    public const string EquipmentName = "Equipment";

    /// <summary>Display name for <see cref="NoMapId"/>.</summary>
    public const string NoMapName = "No Location";

    /// <summary>Display name for <see cref="HideoutId"/>.</summary>
    public const string HideoutName = "Hideout";

    /// <summary>Display name for <see cref="ArenaId"/>.</summary>
    public const string ArenaName = "Arena";

    /// <summary>Display name for <see cref="HandInId"/>.</summary>
    public const string HandInName = "Hand In";
}
