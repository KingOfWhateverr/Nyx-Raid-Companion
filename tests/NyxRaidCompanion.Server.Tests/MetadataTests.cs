using System.Buffers.Binary;
using SPTarkov.Server.Web;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class MetadataTests
{
    [Fact]
    public void RuntimeMetadataUsesGeneratedBuildVersions()
    {
        var metadata = new global::NyxRaidCompanion.NyxRaidCompanionMetadata();
        var expectedRange = new SemanticVersioning.Range(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.SptVersionRange);

        Assert.Equal(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.ModVersion, metadata.Version.ToString());
        Assert.Equal(expectedRange.ToString(), metadata.SptVersion.ToString());
        // The SDK package may be a pre-release build targeting a stable runtime range.
        var targetRelease = global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.SptVersion.Split('-')[0];
        Assert.True(metadata.SptVersion.IsSatisfied(new SemanticVersioning.Version(targetRelease)));
        Assert.Equal("MIT", metadata.License);
        Assert.Equal("com.kingofwhateverr.nyxraidcompanion", metadata.ModGuid);
        Assert.Equal("Nyx Raid Companion", metadata.Name);
        Assert.Equal("KingOfWhateverr", metadata.Author);
        Assert.Equal("https://github.com/KingOfWhateverr/Nyx-Raid-Companion", metadata.Url);
        Assert.False(metadata.HasPrepatcher);
        Assert.IsAssignableFrom<IModBlazorMetadata>(metadata);
        Assert.Equal("/raidboard", metadata.HomePage);
    }

    [Fact]
    public void MetadataConstructorInlinesVersionLiteralsForStaticAnalyzers()
    {
        var ctor = typeof(global::NyxRaidCompanion.NyxRaidCompanionMetadata).GetConstructor(Type.EmptyTypes);
        Assert.NotNull(ctor);
        var il = ctor.GetMethodBody()?.GetILAsByteArray();
        Assert.NotNull(il);

        // Extract every ldstr (0x72) literal operand from the parameterless constructor IL.
        var literals = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= il.Length - 5; i++)
        {
            if (il[i] == 0x72)
            {
                var token = BinaryPrimitives.ReadInt32LittleEndian(il.AsSpan(i + 1, 4));
                if ((token & 0xFF000000) == 0x70000000)
                {
                    literals.Add(ctor.Module.ResolveString(token));
                }
            }
        }

        Assert.Contains("com.kingofwhateverr.nyxraidcompanion", literals);
        Assert.Contains(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.ModVersion, literals);
        Assert.Contains(global::NyxRaidCompanion.NyxRaidCompanionBuildInfo.SptVersionRange, literals);
    }
}
