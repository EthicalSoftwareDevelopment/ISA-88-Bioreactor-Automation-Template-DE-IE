PROGRAM PLC_PRG
VAR
    // Supervisory
    CycleMgr      : CycleManager_FB_ST;

    // Submodules
    TankCycle     : TankCycle_FB_ST;
    PumpCtrl      : PumpController_FB_ST;
    ThermalCtrl   : ThermalControl_FB_ST;
    MixerCtrl     : MixStage_FB;
    CIPCtrl       : CIPManager;
    AlarmCtrl     : AlarmCtrl_FB_ST;
    InterlockCtrl : InterlockManager_FB_ST;
    UtilityCtrl   : UtilityMonitor;
    BatchCtrl     : BatchCounter_FB_ST;

    // Dedicated alarm sources
    PumpAlarmCtrl    : PumpAlarm_FB_ST;
    ThermalAlarmCtrl : ThermalAlarm_FB_ST;

    // Operator inputs
    Global_Start  : BOOL;
    Global_Stop   : BOOL;
    Ack_Alarm     : BOOL;
    Reset_Counter : BOOL;

    // Supervisory outputs
    Plant_Active     : BOOL;
    Plant_Stopped    : BOOL;
    Tank1_StartCycle : BOOL;
    Tank1_StartCIP   : BOOL;

    // Tank 1 process I/O (map to device I/O)
    T1_Level_High    : BOOL;   // map to digital input
    T1_Level_Low     : BOOL;   // map to digital input
    T1_Temp_Sensor   : REAL;   // map to analog input
    T1_Temp_Setpoint : REAL;   // operator setpoint
    T1_Temp_Max      : REAL := 80.0;   // over-temperature alarm limit

    // Utility inputs (map to device I/O)
    Steam_Available        : BOOL;
    ChilledWater_Available : BOOL;
    Air_Available          : BOOL;
END_VAR

// --- Supervisory orchestration ---
CycleMgr(
    Global_Start := Global_Start,
    Global_Stop := Global_Stop,
    Tank1_CycleComplete := TankCycle.Cycle_Complete,
    Tank2_CycleComplete := FALSE, // add if you have Tank2
    CIP_Complete_T1 := CIPCtrl.CIP_Complete,
    CIP_Complete_T2 := FALSE,
    Utilities_OK := UtilityCtrl.Utilities_OK,
    Interlock_OK := InterlockCtrl.Interlock_OK,
    Plant_Active => Plant_Active,
    Plant_Stopped => Plant_Stopped,
    Tank1_StartCycle => Tank1_StartCycle,
    Tank1_StartCIP => Tank1_StartCIP
);

// --- Submodules execution ---
TankCycle(
    Start_Cycle := Tank1_StartCycle,
    Stop_Cycle := Global_Stop,
    T1_Level_High := T1_Level_High,
    T1_Level_Low := T1_Level_Low,
    T1_Temp_Value := T1_Temp_Sensor,
    T1_Temp_Setpoint := T1_Temp_Setpoint
);

PumpCtrl(
    Cycle_Active := TankCycle.Cycle_Active,
    Stage_Ready := TankCycle.Heat_Complete,
    Tn_Level_Low := T1_Level_Low
);

ThermalCtrl(
    Cycle_Active := TankCycle.Cycle_Active,
    Mix_Complete := TankCycle.Mix_Complete,
    Tn_Temp_Value := T1_Temp_Sensor,
    Tn_Temp_Setpoint := T1_Temp_Setpoint
);

MixerCtrl(
    Cycle_Active := TankCycle.Cycle_Active,
    Fill_Complete := TankCycle.Fill_Complete
);

CIPCtrl(
    Start_CIP := Tank1_StartCIP,
    Stop_CIP := Global_Stop,
    Tank_Empty := T1_Level_Low,
    Steam_Available := Steam_Available,
    ChilledWater_Available := ChilledWater_Available,
    Air_Available := Air_Available
);

UtilityCtrl(
    Steam_Available := Steam_Available,
    ChilledWater_Available := ChilledWater_Available,
    Air_Available := Air_Available
);

// --- Alarm sources ---
PumpAlarmCtrl(
    Pump_Discharge := PumpCtrl.Pump_Discharge,
    Tn_Level_Low := T1_Level_Low
);

ThermalAlarmCtrl(
    Tn_Temp_Value := T1_Temp_Sensor,
    Tn_Temp_Max := T1_Temp_Max
);

AlarmCtrl(
    Pump_Alarm := PumpAlarmCtrl.Pump_Alarm,
    Thermal_Alarm := ThermalAlarmCtrl.Thermal_Alarm,
    Mixer_Alarm := FALSE, // no dedicated mixer-alarm FB in this template yet
    CIP_Alarm := CIPCtrl.CIP_Alarm,
    Ack_Alarm := Ack_Alarm
);

InterlockCtrl(
    Tank_Empty := T1_Level_Low,
    OutletValve_Open := TankCycle.Valve_Outlet,
    Cycle_Active := TankCycle.Cycle_Active,
    CIP_Active := CIPCtrl.CIP_Active,
    Utility_OK := UtilityCtrl.Utilities_OK
);

BatchCtrl(
    Cycle_Complete := TankCycle.Cycle_Complete,
    Reset_Counter := Reset_Counter
);
END_PROGRAM
