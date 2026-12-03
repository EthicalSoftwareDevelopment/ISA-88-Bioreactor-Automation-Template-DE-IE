FUNCTION_BLOCK InterlockManager_FB_ST
VAR_INPUT
    Tank_Empty       : BOOL;   // TRUE if tank is empty
    OutletValve_Open : BOOL;   // TRUE if outlet valve is open
    Cycle_Active     : BOOL;   // TRUE if production cycle is active
    CIP_Active       : BOOL;   // TRUE if CIP cycle is active
    Utility_OK       : BOOL;   // TRUE if utilities (steam, water, air) are available
END_VAR

VAR_OUTPUT
    Pump_OK      : BOOL := FALSE;
    Heater_OK    : BOOL := FALSE;
    Mixer_OK     : BOOL := FALSE;
    CIP_OK       : BOOL := FALSE;
    Interlock_OK : BOOL := FALSE; // consolidated flag
END_VAR

// --- Interlock logic ---
Pump_OK := (NOT Tank_Empty) AND OutletValve_Open AND Utility_OK;
Heater_OK := (NOT Tank_Empty) AND (NOT CIP_Active) AND Utility_OK;
Mixer_OK := (NOT CIP_Active) AND Cycle_Active AND Utility_OK;
CIP_OK := (NOT Cycle_Active) AND Utility_OK;

// Consolidated flag: all subsystems safe
Interlock_OK := Pump_OK AND Heater_OK AND Mixer_OK AND CIP_OK;

END_FUNCTION_BLOCK
