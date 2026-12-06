namespace Bioreactor.Hmi.Services;

/// <summary>Presentation helpers for live tags (grouping, badges, staleness). Cosmetic only.</summary>
public static class TagView
{
    /// <summary>Display order of tag groups on the Live page.</summary>
    public static readonly string[] GroupOrder =
    [
        "Commands", "Sensors", "Plant", "Stages", "CIP", "Utilities", "Alarms", "Batch", "Other"
    ];

    public static string Group(string name) => name switch
    {
        "Global_Start" or "Global_Stop" or "Ack_Alarm" or "Reset_Counter" or "T1_Temp_Setpoint" => "Commands",
        "T1_Temp_Sensor" or "T1_Level_High" or "T1_Level_Low" => "Sensors",
        "Plant_Active" or "Plant_Stopped" or "Tank1_StartCycle" or "Tank1_StartCIP" => "Plant",
        "Cycle_Active" or "Cycle_Complete" or "Fill_Complete" or "Mix_Complete" or "Heat_Complete"
            or "Discharge_Complete" or "Valve_Inlet" or "Valve_Outlet" or "Mixer_Motor" or "Heater" => "Stages",
        "CIP_Active" or "CIP_Complete" or "CIP_Alarm" => "CIP",
        "Utilities_OK" or "Steam_OK" or "ChilledWater_OK" or "Air_OK" => "Utilities",
        "Alarm_Active" or "Alarm_Code" or "Alarm_Message" or "Alarm_Latched" => "Alarms",
        "Batch_Count" or "Batch_Logged" => "Batch",
        _ => "Other"
    };

    public static bool IsBool(string value) => value is "true" or "false";

    public static bool BoolValue(string value) => value == "true";

    public static bool IsNumeric(string value) => double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);

    /// <summary>True when the sample is older than <paramref name="seconds"/> (per-tag staleness cue).</summary>
    public static bool IsStale(DateTime timestampUtc, int seconds = 5)
        => timestampUtc != DateTime.MinValue && (DateTime.UtcNow - timestampUtc).TotalSeconds > seconds;

    public static string QualityCss(string quality)
        => string.Equals(quality, "Good", StringComparison.OrdinalIgnoreCase) ? "text-success" : "text-warning";

    /// <summary>Badge class for a boolean tag value.</summary>
    public static string BoolBadgeCss(bool value) => value ? "bg-success" : "bg-secondary";
}
