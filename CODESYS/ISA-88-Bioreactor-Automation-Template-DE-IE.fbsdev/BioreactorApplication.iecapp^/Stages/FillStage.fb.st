FUNCTION_BLOCK FillStage_FB_ST

VAR_INPUT
    Start_Fill    : BOOL;       // trigger to start filling
    T1_Level_High : BOOL;       // tank full sensor
END_VAR

VAR_OUTPUT
    T1_Valve_Inlet : BOOL := FALSE;
    Fill_Complete  : BOOL := FALSE;
END_VAR

// Fill logic
IF Start_Fill THEN
    T1_Valve_Inlet := NOT T1_Level_High;
    IF T1_Level_High THEN
        Fill_Complete := TRUE;
        T1_Valve_Inlet := FALSE;
    END_IF;
ELSE
    T1_Valve_Inlet := FALSE;
    Fill_Complete := FALSE;
END_IF;

END_FUNCTION_BLOCK
