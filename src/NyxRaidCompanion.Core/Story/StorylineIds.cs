namespace NyxRaidCompanion.Core.Story;

/// <summary>EFT 1.0 story IDs shared by the index, live evaluation and database audit.</summary>
public static class StorylineIds
{
    // Endings
    public const string Savior = "68a6e8f1a7455e5e23099ad8";
    public const string Survivor = "68a6e8c834a37e244710d516";
    public const string Debtor = "68a6028ef4c23ebbbc49da4b";
    public const string Fallen = "68a6e8e4a8d0bee0b5324d96";

    // Chapters
    public const string TourChapter = "68cbd33676fe74b1e80bfd91";
    public const string TicketChapter = "68da33fe00868edcb6025ac4";
    public const string BatyaChapter = "68da36cf7cff54fc6109874a";
    public const string BlueFireChapter = "68e784b7fa3f1fa3770094ba";
    public const string LabyrinthChapter = "68e3a35002661eb2d30ce387";
    public const string BoreasChapter = "69d38381cea4b428690ea1d9";

    // Story location-unlock milestones without explicit LocationUnlock reward rows
    public const string LabyrinthKeycardsWait = "68e4cf5136a9240a3704e777";
    public const string BoreasHovercraftBoarding = "69ba8cd91c440c14bb09a955";

    // World-spawn Rus Post lore tapes in Blue Fire
    public const string RusPostTape001Tpl = "68889451ad1e91bfa40db8fd";
    public const string RusPostTape002Tpl = "688894da0bc983c31509f32a";

    // Terminal finale steps (all four share BSG's Shoreline entrance title)
    public const string TerminalFinaleSavior = "67bdf8c066ca1d79a202463a";
    public const string TerminalFinaleFallen = "67c862bd9f9b7ef9090651d8";
    public const string TerminalFinaleDebtor = "67c9877aff0329206209cb67";
    public const string TerminalFinaleSurvivor = "67c08f0268e50a07b10d25a6";

    public static bool IsTerminalFinaleStep(string? stepId)
        => stepId is TerminalFinaleSavior or TerminalFinaleFallen or TerminalFinaleDebtor or TerminalFinaleSurvivor;

    // Armored Case fork and Kerman decisions
    public const string GiveCaseToPrapor = "679cdee4ce3a208fee0ad657";
    public const string KeptCaseVariable = "68d82af444abe9f4e6f8fbaf";
    public const string KeepCase = "68cd7d6d9510d63fdb05a76a";
    public const string KermanChoice = "68dc255a8d8c1b4d15d35d83";
    public const string FallenVariable = "690e6ae5b52cfb6764b616eb";
    public const string DebtorChoice = "68e7e8eb34adb6ab4b111312";
    public const string DebtorVariable = "69202c395daf7b6fe481c559";

    // Kerman evidence groups
    public const string MajorEvidence = "68e7f5b31005ee5e080a9809";
    public const string MinorEvidence = "68f0179b10c4d133d6e4b439";

    // Loose minor evidence templates and nearby visits
    public const string LabFolderTpl = "689b5072665c386d9c007a41";
    public const string LabVisit = "67ced0157844ea90d80fd6a5";
    public const string GnezdoTapeTpl = "6888958794cca0a80b070ae9";
    public const string GnezdoVisit = "6915bb41efc107ce960110d9";

    // BTR, Fence and Skier lockout
    public const string SkierTask = "67460662d0fbbc74ca0f7229";
    public const string DriverReputation = "68e9156369a053d132045c56";
    public const string FenceReputation = "67bdf2cecf0cc29475092199";

    // Lightkeeper trust
    public const string MakeAmends = "6391d90f4ed9512be67647df";
    public const string MakeAmendsAlternate = "6391d912f8e5dd32bf4e3ab2";
    // Hidden internal Lightkeeper-trust state quests referenced by Ticket & Batya Fail conditions (not in quests.json)
    public const string LightkeeperTrustStateA = "68f4d9c3415a8b15f004128a";
    public const string LightkeeperTrustStateB = "68f2cc8314d336a214013a58";
    public const string BatyaTrustStateA = "68fc08f4c976e4105e0587b8";
    public const string BatyaTrustStateB = "68fc08f955f505875901b8c4";

    public static bool IsLightkeeperTrustStateTarget(string? targetId)
        => targetId is LightkeeperTrustStateA or LightkeeperTrustStateB or BatyaTrustStateA or BatyaTrustStateB;

    // Batya
    public const string BatyaReport = "68caba4119f13a8d1b0ad3ac";

    // Labyrinth
    public const string LabyrinthReport = "68e3a3e51edf1ca810009a99";

    // Boreas
    public const string BoreasTapeTpl = "69bb4673d6c67f6265004aca";
    public const string IcebreakerVisit = "69c14feae2c5125aa504e9d7";

    // Hangover, ARRS and RFID advisories
    public const string Hangover = "69c2a2d004de49c8f0055a3d";
    public const string ArrsFlashDrive = "6914d59b1bd36f988e0d95bc";
    public const string ArrsSpecifications = "68588ee109509e9fa1045b38";
    public const string RfidDevice = "67bc9d70adb794ecb40f5755";

    // Optional investigations omitted from some edge flags.
    public const string OptionalBogatyrResearch = "6915bb52dff93d50490eaf54";
    public const string OptionalTaranResearch = "68f9ef8a1dbc7a9f81001a87";
}
