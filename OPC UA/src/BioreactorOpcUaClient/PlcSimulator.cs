namespace BioreactorOpcUaClient;

/// <summary>
/// Software model of the CODESYS bioreactor application (demo mode). Reproduces the
/// control surface of the FBs in CODESYS/ (PLC_PRG, CycleManager, TankCycle, CIPManager,
/// UtilityMonitor, AlarmCtrl, BatchCounter) plus a small sensor model, so the demo
/// behaves like the real plant. Written tags drive the model; reads return its outputs.
/// </summary>
public sealed class PlcSimulator
{
    // inputs (write whitelist)
    private bool _globalStart = true, _globalStop, _ackAlarm, _resetCounter;
    private double _tempSetpoint = 30.0;
    private const double TempMax = 80.0;

    // sensor model
    private double _level = 5.0, _temp = 20.0;
    private const double LevelIn = 8.0, LevelOut = 8.0, Heat = 2.0, Cool = 1.0, Ambient = 20.0;

    // CycleManager
    private bool _plantActive, _plantStopped = true, _startCycle, _startCip;

    // TankCycle
    private bool _cycleActive, _fill, _mix, _heat, _discharge, _complete;
    private bool _valveIn, _valveOut, _mixer, _heater;
    private int _mixTicks;
    private const int MixTicks = 6;

    // CIP
    private bool _cipActive, _cipComplete, _cipDone;
    private int _cipStep, _cipTicks;
    private const int CipTicks = 6;

    // alarms
    private bool _alarmActive, _alarmLatched;
    private int _alarmCode;
    private string _alarmMsg = string.Empty;

    // batch
    private int _batchCount, _batchLogged;
    private bool _prevComplete;

    // utilities
    private readonly bool _steam = true, _chilled = true, _air = true;

    public void SetInput(string name, object value)
    {
        switch (name)
        {
            case "Global_Start": _globalStart = B(value); break;
            case "Global_Stop": _globalStop = B(value); break;
            case "Ack_Alarm": _ackAlarm = B(value); break;
            case "Reset_Counter": _resetCounter = B(value); break;
            case "T1_Temp_Setpoint": _tempSetpoint = D(value); break;
        }
    }

    /// <summary>One PLC scan (mirrors PLC_PRG's orchestration).</summary>
    public void Step()
    {
        // --- sensor model ---
        if (_valveIn) _level = Math.Min(100, _level + LevelIn);
        if (_valveOut) _level = Math.Max(0, _level - LevelOut);
        _temp = Math.Clamp(_heater ? _temp + Heat : _temp - Cool, Ambient, 120);
        var levelHigh = _level >= 95;
        var levelLow = _level <= 5;
        var utilityOk = _steam && _chilled && _air;

        // --- CycleManager: plant start/stop ---
        if (_globalStart && utilityOk) { _plantActive = true; _plantStopped = false; }
        if (_globalStop)
        {
            _plantActive = false; _plantStopped = true;
            _startCycle = false; _startCip = false;
            ResetCycle(); _cipActive = false; _cipDone = false; _cipStep = 0; _cipTicks = 0;
        }

        // --- Sequence: fill -> mix -> heat -> discharge -> CIP -> repeat ---
        if (_plantActive)
        {
            if (!_complete)
            {
                _startCycle = true;
                _cycleActive = true;
                if (!_fill) { _valveIn = !levelHigh; if (levelHigh) { _fill = true; _valveIn = false; } }
                if (_fill && !_mix) { _mixer = true; if (++_mixTicks >= MixTicks) { _mix = true; _mixer = false; } }
                if (_mix && !_heat) { _heater = _temp < _tempSetpoint; if (_temp >= _tempSetpoint) { _heat = true; _heater = false; } }
                if (_heat && !_discharge) { _valveOut = !levelLow; if (levelLow) { _discharge = true; _valveOut = false; } }
                if (_discharge) { _complete = true; _cycleActive = false; _startCycle = false; }
            }
            else if (_cipActive)
            {
                _startCip = true;
                if (++_cipTicks >= CipTicks) { _cipTicks = 0; if (++_cipStep > 4) { _cipStep = 0; _cipActive = false; _cipComplete = true; _cipDone = true; } }
            }
            else if (_cipDone)
            {
                _cipComplete = false; _cipDone = false; _startCip = false;
                ResetCycle(); // tank clean -> start a new production cycle
            }
            else if (levelLow)
            {
                _cipActive = true; _cipComplete = false; _cipStep = 1; _cipTicks = 0;
            }
        }

        // --- AlarmCtrl ---
        if (_temp > TempMax && !_alarmActive) { _alarmActive = true; _alarmLatched = true; _alarmCode = 2; _alarmMsg = "Thermal over-temperature"; }
        if (_ackAlarm) { _alarmActive = false; _alarmLatched = false; _alarmCode = 0; _alarmMsg = string.Empty; }

        // --- BatchCounter ---
        if (_resetCounter) { _batchCount = 0; _batchLogged = 0; }
        if (_complete && !_prevComplete) { _batchCount++; _batchLogged = 1; }
        _prevComplete = _complete;
    }

    private void ResetCycle()
    {
        _cycleActive = false; _fill = _mix = _heat = _discharge = _complete = false;
        _valveIn = _valveOut = _mixer = _heater = false; _mixTicks = 0;
    }

    public object GetValue(string tag) => tag switch
    {
        "Global_Start" => _globalStart,
        "Global_Stop" => _globalStop,
        "Ack_Alarm" => _ackAlarm,
        "Reset_Counter" => _resetCounter,
        "T1_Temp_Setpoint" => R(_tempSetpoint),
        "T1_Temp_Sensor" => R(_temp),
        "T1_Level_High" => _level >= 95,
        "T1_Level_Low" => _level <= 5,
        "Plant_Active" => _plantActive,
        "Plant_Stopped" => _plantStopped,
        "Tank1_StartCycle" => _startCycle,
        "Tank1_StartCIP" => _startCip,
        "Cycle_Active" => _cycleActive,
        "Cycle_Complete" => _complete,
        "Fill_Complete" => _fill,
        "Mix_Complete" => _mix,
        "Heat_Complete" => _heat,
        "Discharge_Complete" => _discharge,
        "Valve_Inlet" => _valveIn,
        "Valve_Outlet" => _valveOut,
        "Mixer_Motor" => _mixer,
        "Heater" => _heater,
        "CIP_Active" => _cipActive,
        "CIP_Complete" => _cipComplete,
        "Alarm_Active" => _alarmActive,
        "Alarm_Code" => _alarmCode,
        "Alarm_Message" => _alarmMsg,
        "Alarm_Latched" => _alarmLatched,
        "Utilities_OK" => _steam && _chilled && _air,
        "Steam_OK" => _steam,
        "ChilledWater_OK" => _chilled,
        "Air_OK" => _air,
        "Batch_Count" => _batchCount,
        "Batch_Logged" => _batchLogged != 0,
        _ => false
    };

    private static double R(double v) => Math.Round(v, 2);
    private static bool B(object v) => v is bool b ? b : v is string s && (s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1");
    private static double D(object v) => v switch { double d => d, float f => f, int i => i, string s when double.TryParse(s, out var x) => x, _ => 0 };
}
