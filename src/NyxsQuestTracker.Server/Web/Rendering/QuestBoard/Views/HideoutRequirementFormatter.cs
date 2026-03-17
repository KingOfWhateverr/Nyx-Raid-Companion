
namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views;

internal static class HideoutRequirementFormatter
{
    public static string Format(string name, int current, int required)
    {
        return $"{current}/{required} {name}";
    }

    public static string FormatTrader(string traderName, int loyaltyLevel, int current, int required)
    {
        return $"{current}/{required} {traderName} LL{loyaltyLevel}";
    }
}
