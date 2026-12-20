using System.Text.Json.Serialization;

namespace NyxRaidCompanion.Core.Models;

public sealed record MapBossSpawnDto(
    [property: JsonPropertyName("bossId")] string BossId,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("spawnChance")] int SpawnChance,
    [property: JsonPropertyName("isNightOnly")] bool IsNightOnly = false,
    [property: JsonPropertyName("zone")] string? Zone = null);
