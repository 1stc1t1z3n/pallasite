using Microsoft.Extensions.Configuration;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

public class MarketOptionsTests
{
    private static MarketOptions Bind(params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(x => new KeyValuePair<string, string?>("Game:Market:" + x.Key, x.Value))).Build();
        var options = new GameOptions();
        configuration.GetSection("Game").BindOptions(options);
        return options.Market;
    }

    [Fact]
    public void NothingConfigured_AllowsOneAndThreeDays() => Assert.Equal([24, 72], Bind().AllowedHours);

    [Fact]
    public void WhatTheOperatorWrites_IsExactlyWhatIsAllowed() =>
        Assert.Equal([48], Bind(("AllowedHours:0", "48")).AllowedHours);

    [Fact]
    public void TheDefaultsWrittenOut_AreNotDoubled() =>
        Assert.Equal([24, 72], Bind(("AllowedHours:0", "24"), ("AllowedHours:1", "72")).AllowedHours);
}
