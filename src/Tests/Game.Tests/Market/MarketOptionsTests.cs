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

    [Theory]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(60, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void TheHold_IsBetweenTenAndThreeHundredSeconds(int seconds, bool valid) =>
        Assert.Equal(valid, Bind(("HoldSeconds", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture))).HoldSecondsIsValid);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void TheYangUnitWait_IsBetweenOneAndThreeHundredSeconds(int seconds, bool valid)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("Game:YangUnitWaitSeconds", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture))]).Build();
        var options = new GameOptions();
        configuration.GetSection("Game").BindOptions(options);
        Assert.Equal(valid, options.YangUnitWaitIsValid);
    }

    [Fact]
    public void TheDefaults_AreValid_AndWhatSwitchesAGuardOffIsNot()
    {
        Assert.True(Bind().GuardsAreValid);
        Assert.False(Bind(("PurchaseWaitSeconds", "-1")).GuardsAreValid);
        Assert.False(Bind(("UsualPriceFactor", "0")).GuardsAreValid);
        Assert.False(Bind(("RepeatedSalesWarning", "0")).GuardsAreValid);
        Assert.False(Bind(("SanctionWaitSeconds", "0")).GuardsAreValid);
        Assert.False(Bind(("MinPrice", "5"), ("MaxPrice", "4")).GuardsAreValid);
        Assert.True(Bind(("AttemptWaitMilliseconds", "0")).GuardsAreValid);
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
