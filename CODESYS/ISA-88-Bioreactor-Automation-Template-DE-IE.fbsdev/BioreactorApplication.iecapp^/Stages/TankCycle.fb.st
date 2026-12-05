FUNCTION_BLOCK TankCycle_FB_ST
VAR_INPUT
    Start_Cycle       : BOOL;   // trigger to start cycle
    Stop_Cycle        : BOOL;   // trigger to abort/reset cycle
    T1_Level_High     : BOOL;   // tank full sensor
    T1_Level_Low      : BOOL;   // tank empty sensor
    T1_Temp_Value     : REAL;   // current temperature
    T1_Temp_Setpoint  : REAL;   // desired temperature
END_VAR

VAR_OUTPUT
    Valve_Inlet        : BOOL := FALSE;
    Mixer_Motor        : BOOL := FALSE;
    Heater             : BOOL := FALSE;
    Valve_Outlet       : BOOL := FALSE;
    Cycle_Active       : BOOL := FALSE;
    Fill_Complete      : BOOL := FALSE;
    Mix_Complete       : BOOL := FALSE;
    Heat_Complete      : BOOL := FALSE;
    Discharge_Complete : BOOL := FALSE;
    Cycle_Complete     : BOOL := FALSE;
END_VAR

// Operator stop aborts the run and resets all stage flags
IF Stop_Cycle THEN
    Cycle_Active       := FALSE;
    Fill_Complete      := FALSE;
    Mix_Complete       := FALSE;
    Heat_Complete      := FALSE;
    Discharge_Complete := FALSE;
    Cycle_Complete     := FALSE;
    Valve_Inlet        := FALSE;
    Mixer_Motor        := FALSE;
    Heater             := FALSE;
    Valve_Outlet       := FALSE;
END_IF

// Latch the cycle active when started
IF Start_Cycle AND NOT Stop_Cycle THEN
    Cycle_Active := TRUE;
END_IF

// Sequence logic (runs only while the cycle is active)
IF Cycle_Active THEN

    // --- Fill ---
    IF NOT Fill_Complete THEN
        Valve_Inlet := NOT T1_Level_High;
        IF T1_Level_High THEN
            Fill_Complete := TRUE;
            Valve_Inlet := FALSE;
        END_IF
    END_IF

    // --- Mix ---
    IF Fill_Complete AND NOT Mix_Complete THEN
        Mixer_Motor := TRUE;
        // Example: mixing runs for 10s
        // (replace with TON timer instance in real project)
        Mix_Complete := TRUE; // stub: set after timer
        Mixer_Motor := FALSE;
    END_IF

    // --- Heat ---
    IF Mix_Complete AND NOT Heat_Complete THEN
        Heater := (T1_Temp_Value < T1_Temp_Setpoint);
        IF T1_Temp_Value >= T1_Temp_Setpoint THEN
            Heat_Complete := TRUE;
            Heater := FALSE;
        END_IF
    END_IF

    // --- Discharge ---
    IF Heat_Complete AND NOT Discharge_Complete THEN
        Valve_Outlet := NOT T1_Level_Low;
        IF T1_Level_Low THEN
            Discharge_Complete := TRUE;
            Valve_Outlet := FALSE;
        END_IF
    END_IF

END_IF

// Cycle complete once discharged
IF Discharge_Complete THEN
    Cycle_Complete := TRUE;
END_IF

END_FUNCTION_BLOCK
