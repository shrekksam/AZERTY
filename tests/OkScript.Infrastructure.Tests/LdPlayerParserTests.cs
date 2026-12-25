using OkScript.Infrastructure.LdPlayer;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class LdPlayerParserTests
{
    [Fact]
    public void ParseList2_MapsIndexTitleWindowAndProcessIds()
    {
        var manager = new LdPlayerManager();
        var result = manager.ParseList2("0,LDPlayer-0,0x00123456,0x00123457,1,1234,5678\r\n1,LDPlayer-1,0,0,0,0,0");
        Assert.Equal(2, result.Count);
        Assert.Equal(0, result[0].Index);
        Assert.Equal("LDPlayer-0", result[0].Title);
        Assert.Equal(0x00123456L, result[0].WindowHandle);
        Assert.True(result[0].AndroidStarted);
        Assert.Equal(1234, result[0].ProcessId);
        Assert.False(result[1].AndroidStarted);
    }

    [Fact]
    public void ParseList2_IgnoresMalformedLines()
    {
        var result = new LdPlayerManager().ParseList2("not a row\n0,broken");
        Assert.Empty(result);
    }
}
