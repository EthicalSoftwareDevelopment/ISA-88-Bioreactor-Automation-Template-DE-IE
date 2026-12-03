Application/
│
├── PLC_PRG/                     # Main entry program
│   ├── PLC_PRG.prg.st           # Root orchestration code
│   └── PLC_PRG.md               # Documentation for PLC_PRG
│
├── Managers/                    # Supervisory FBs
│   ├── CycleManager_FB_ST.st
│   ├── CycleManager.md
│   ├── BatchCounter_FB_ST.st
│   ├── BatchCounter.md
│   ├── UtilityMonitor_FB_ST.st
│   ├── UtilityMonitor.md
│   ├── InterlockManager_FB_ST.st
│   ├── InterlockManager.md
│   └── CIPManager_FB_ST.st
│       CIPManager.md
│
├── Stages/                      # CIP stage FBs
│   ├── PreFlushStage_FB_ST.st
│   ├── PreFlushStage.md
│   ├── WashStage_FB_ST.st
│   ├── WashStage.md
│   ├── RinseStage_FB_ST.st
│   ├── RinseStage.md
│   ├── SterilizeStage_FB_ST.st
│   └── SterilizeStage.md
│
├── Controllers/                 # Equipment controllers
│   ├── TankCycler_FB_ST.st
│   ├── TankCycler.md
│   ├── PumpController_FB_ST.st
│   ├── PumpController.md
│   ├── ThermalManager_FB_ST.st
│   ├── ThermalManager.md
│   ├── MixerController_FB_ST.st
│   └── MixerController.md
│
└── Support/                     # Support logic
    ├── AlarmHandler_FB_ST.st
    ├── AlarmHandler.md
    └── GlobalVariables.st
