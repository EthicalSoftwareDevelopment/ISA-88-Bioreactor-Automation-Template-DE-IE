PROGRAM PLC_PRG
VAR
    // Supervisory
    CycleMgr      : CycleManager_FB_ST;

    // Submodules
    TankCycle     : TankCycle_FB_ST;
    PumpCtrl      : PumpController_FB_ST;
    ThermalCtrl   : ThermalManager_FB_ST;
    MixerCtrl     : MixerController_FB_ST;
    CIPCtrl       : CIPManager_FB_ST;
    AlarmCtrl     : AlarmCtrl_FB_ST;
    InterlockCtrl : InterlockManager_FB_ST;
    UtilityCtrl   : UtilityMonitor_FB_ST;
    BatchCtrl     : BatchCounter_FB_ST;

    // Operator inputs
    Global_Start  : BOOL;
    Global_Stop   : BOOL;

    // Supervisory outputs
    Plant_Active     : BOOL;
    Plant_Stopped    : BOOL;
    Tank1_StartCycle : BOOL;
    Tank1_StartCIP   : BOOL;

    T1_Level_High    : BOOL;   // map to digital input
    T1_Level_Low     : BOOL;   // map to digital input
    T1_Temp_Sensor   : REAL;   // map to analog input
    T1_Temp_Setpoint : REAL;   // operator setpoint

    Start_Cycle      : BOOL;
    Tn_Level_High    : BOOL;
    Tn_Level_Low     : BOOL;
    Tn_Temp_Value    : REAL;
    Tn_Temp_Setpoint : REAL;

    Ack_Alarm : BOOL;
END_VAR

// --- Supervisory orchestration ---
CycleMgr(
    Global_Start := Global_Start,
    Global_Stop := Global_Stop,
    Tank1_CycleComplete := TankCycle.Cycle_Complete,
    Tank2_CycleComplete := FALSE, // add if you have Tank2
    CIP_Complete_T1 := CIPManager.CIP_Complete,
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
    T1_Temp_Sensor := T1_Temp_Sensor,
    T1_Temp_Setpoint := T1_Temp_Setpoint
);

PumpCtrl(
    Cycle_Active := TankCycle.Cycle_Active,
    Discharge_Complete := TankCycle.Discharge_Complete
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

CIPManager(
    Start_CIP := Tank1_StartCIP,
    Cycle_Complete := TankCycle.Cycle_Complete
);

AlarmCtrl(
    Pump_Alarm := PumpCtrl.Pump_Alarm,
    Thermal_Alarm := ThermalCtrl.Thermal_Alarm,
    Mixer_Alarm := MixStage_FB.Mix_Alarm,
    CIP_Alarm := CIPManager.CIP_Alarm,
    Ack_Alarm := Ack_Alarm
);

InterlockManager(
    Tank_Empty       := Tank_Empty_Sig,
    OutletValve_Open := OutletValve_Open_Sig,
    Cycle_Active     := Cycle_Active_Sig,
    CIP_Active       := CIP_Active_Sig,
    Utility_OK       := Utility_OK_Sig
);

UtilityCtrl(); // monitors steam, water, air

BatchCtrl(
    Cycle_Complete := TankCycle.Cycle_Complete,
    Reset_Counter := Reset_Counter
);