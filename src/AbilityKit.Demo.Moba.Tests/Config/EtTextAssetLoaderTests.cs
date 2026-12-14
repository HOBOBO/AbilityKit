using System;
using System.IO;
using ET.Logic;
using Xunit;

namespace AbilityKit.Demo.Moba.Tests.Config;

public sealed class EtTextAssetLoaderTests
{
    [Fact]
    public void Default_root_reads_packaged_configs_beside_the_application()
    {
        const string relativePath = "luban/moba/characters.json";
        var expected = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Configs", relativePath));
        var loader = new ETTextAssetLoader();

        Assert.True(loader.TryLoadText(relativePath, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Explicit_root_reads_relative_text_and_bytes_from_that_root()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Configs", "luban");
        var loader = new ETTextAssetLoader(root);

        Assert.True(loader.TryLoadText("moba/characters.json", out var text));
        Assert.Equal(File.ReadAllText(Path.Combine(root, "moba", "characters.json")), text);
        Assert.True(loader.TryLoadBytes("moba_bytes/skills.bytes", out var bytes));
        Assert.Equal(File.ReadAllBytes(Path.Combine(root, "moba_bytes", "skills.bytes")), bytes);
    }
}
