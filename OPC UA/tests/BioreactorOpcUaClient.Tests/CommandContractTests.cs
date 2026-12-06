using System.Text.Json;
using Bioreactor.Core;
using Xunit;

namespace BioreactorOpcUaClient.Tests;

/// <summary>Wire-contract tests for the HMI → collector operator command protocol (Redis/JSON).</summary>
public sealed class CommandContractTests
{
    [Fact]
    public void CommandRequest_round_trips_through_json()
    {
        var request = new CommandRequest(
            "abc123",
            new[] { new TagWrite("Global_Stop", "false"), new TagWrite("Global_Start", "true") },
            "operator",
            new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            Momentary: false);

        var json = JsonSerializer.Serialize(request);
        var back = JsonSerializer.Deserialize<CommandRequest>(json)!;

        Assert.Equal("abc123", back.Id);
        Assert.Equal("operator", back.User);
        Assert.False(back.Momentary);
        Assert.Equal(2, back.Writes.Count);
        Assert.Equal("Global_Stop", back.Writes[0].Tag);
        Assert.Equal("false", back.Writes[0].Value);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), back.RequestedUtc);
    }

    [Fact]
    public void Momentary_flag_round_trips()
    {
        var request = new CommandRequest("id", new[] { new TagWrite("Ack_Alarm", "true") }, "operator", DateTime.UtcNow, true);
        var back = JsonSerializer.Deserialize<CommandRequest>(JsonSerializer.Serialize(request))!;
        Assert.True(back.Momentary);
    }

    [Fact]
    public void CommandResult_round_trips_through_json()
    {
        var result = new CommandResult("abc123", false, "Global_Start: BadNotWritable", "operator", DateTime.UtcNow);
        var back = JsonSerializer.Deserialize<CommandResult>(JsonSerializer.Serialize(result))!;

        Assert.Equal("abc123", back.Id);
        Assert.False(back.Ok);
        Assert.Equal("Global_Start: BadNotWritable", back.Status);
        Assert.Equal("operator", back.User);
    }

    [Fact]
    public void Command_keys_are_stable()
    {
        Assert.Equal("bioreactor:commands", RedisKeys.CommandQueue);
        Assert.Equal("bioreactor:cmd:result:", RedisKeys.CommandResultPrefix);
    }
}
