using NyxRaidCompanion.Server.Util;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class ProfileValueReaderTests
{
    [Fact]
    public void DictionaryEntriesRetainValuesAndCounterReaderClampsInvalidNumbers()
    {
        var counters = new System.Collections.Hashtable { ["nan"] = double.NaN, ["positive"] = double.PositiveInfinity, ["negative"] = double.NegativeInfinity, ["debt"] = -1d, ["valid"] = 2.5d };
        var entries = ProfileValueReader.EnumerateKeyValuePairs(counters).ToDictionary(e => e.Key, e => e.Value);
        Assert.Equal(5, entries.Count);
        Assert.Equal(2.5d, entries["valid"]);
        var result = PmcProfileReader.ExtractTaskConditionCounters(new { TaskConditionCounters = counters }, filterIds: null);
        Assert.Equal(5, result.Count);
        Assert.Equal(2.5, result["valid"]);
        Assert.All(result.Where(pair => pair.Key != "valid"), pair => Assert.Equal(0d, pair.Value));
    }
}
