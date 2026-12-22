namespace NyxRaidCompanion;

// SPT reads NyxRaidCompanionMetadata and wires [Injectable] services through DI.
// TaskIndexProvider.OnLoadAsync starts index warmup. Web/Controllers maps HTTP routes
// onto Web/Endpoints handlers, and Web/Ui serves the embedded Raid Board.
public sealed class NyxRaidCompanionMod
{
    internal const string LogPrefix = "[Nyx Raid Companion]";
}
