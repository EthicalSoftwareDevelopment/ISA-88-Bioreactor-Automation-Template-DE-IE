using Xunit;

namespace BioreactorOpcUaClient.Tests;

/// <summary>
/// Behavioural tests for the demo control model (PlcSimulator), which mirrors the
/// CODESYS control surface (PLC_PRG / TankCycle / CIPManager / AlarmCtrl / BatchCounter).
/// </summary>
public sealed class PlcSimulatorTests
{
    [Fact]
    public void Plant_starts_when_global_start_and_utilities_ok()
    {
        var sim = new PlcSimulator();
        sim.Step();
        Assert.True((bool)sim.GetValue("Plant_Active"));
        Assert.False((bool)sim.GetValue("Plant_Stopped"));
    }

    [Fact]
    public void Full_production_cycle_completes_and_counts_one_batch()
    {
        var sim = new PlcSimulator();
        var complete = false;
        for (var i = 0; i < 500 && !complete; i++)
        {
            sim.Step();
            complete = (bool)sim.GetValue("Cycle_Complete");
        }
        Assert.True(complete, "Cycle should complete within 500 scans.");
        Assert.Equal(1, (int)sim.GetValue("Batch_Count"));
    }

    [Fact]
    public void Over_temperature_raises_and_latches_alarm_code_2()
    {
        var sim = new PlcSimulator();
        sim.SetInput("T1_Temp_Setpoint", 120.0);   // above TempMax (80) so the heater drives over-temperature

        var active = false;
        for (var i = 0; i < 500 && !active; i++)
        {
            sim.Step();
            active = (bool)sim.GetValue("Alarm_Active");
        }

        Assert.True(active);
        Assert.Equal(2, (int)sim.GetValue("Alarm_Code"));
        Assert.True((bool)sim.GetValue("Alarm_Latched"));
    }

    [Fact]
    public void Ack_alarm_clears_active_and_latched_state()
    {
        var sim = new PlcSimulator();
        sim.SetInput("T1_Temp_Setpoint", 120.0);
        for (var i = 0; i < 500 && !(bool)sim.GetValue("Alarm_Active"); i++) sim.Step();

        sim.SetInput("Ack_Alarm", true);
        sim.Step();

        Assert.False((bool)sim.GetValue("Alarm_Active"));
        Assert.False((bool)sim.GetValue("Alarm_Latched"));
        Assert.Equal(0, (int)sim.GetValue("Alarm_Code"));
    }

    [Fact]
    public void Unknown_tag_reads_false_and_unknown_write_is_ignored()
    {
        var sim = new PlcSimulator();
        sim.SetInput("Nope_Tag", 42);   // ignored
        Assert.False((bool)sim.GetValue("Nope_Tag"));
    }
}
