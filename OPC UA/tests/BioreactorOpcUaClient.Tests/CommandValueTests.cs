using Bioreactor.Core;
using Xunit;

namespace BioreactorOpcUaClient.Tests;

/// <summary>Value-parsing tests for operator commands (string → bool / double / string).</summary>
public sealed class CommandValueTests
{
    [Theory]
    [InlineData("true", typeof(bool))]
    [InlineData("False", typeof(bool))]
    [InlineData("30.5", typeof(double))]
    [InlineData("-2", typeof(double))]
    [InlineData("Good", typeof(string))]
    public void Parse_infers_the_type(string input, Type expected)
        => Assert.IsType(expected, CommandValue.Parse(input));

    [Fact]
    public void Parse_returns_the_expected_values()
    {
        Assert.Equal(true, CommandValue.Parse("true"));
        Assert.Equal(30.5, (double)CommandValue.Parse("30.5"), 3);
        Assert.Equal("abc", CommandValue.Parse("abc"));
    }
}
