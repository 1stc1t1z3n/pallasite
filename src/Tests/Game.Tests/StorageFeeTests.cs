using AwesomeAssertions;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

public class StorageFeeTests
{
    [Theory]
    [InlineData(0u, true)]
    [InlineData(500u, true)]
    [InlineData(1_999_999_999u, true)]
    [InlineData(2_000_000_000u, false)]
    [InlineData(uint.MaxValue, false)]
    public void TheFee_IsBelowTheYangALimitHolds(uint fee, bool valid)
    {
        new StorageOptions { OpenFee = fee }.IsValid.Should().Be(valid);
        new StorageOptions().OpenFee.Should().Be(500u);
    }
}
