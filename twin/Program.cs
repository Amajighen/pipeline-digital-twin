// =====================================================================================
//  PipelineDigitalTwin  --  Phases 1-5
//    Phase 1: suction/discharge pressure, differential pressure, flow meters, totalizer
//    Phase 2: motorised valve (travel time, torque, limit switches, obstruction)
//    Phase 3: ISA-18.2 style alarms (4 priorities, ack, deadband, rate-of-change) + SOE log
//    Phase 4: mass-balance leak detection (inflow - outflow - line-pack change)
//    Phase 5: safety instrumented system (SIS): High-High trip + master ESD, vent, lockout, reset
//
//  PRESSURE LEVELS USED BY THE TWIN (teaching values, not an engineering design basis)
//    150 psi  high alarm  |  180 psi  SIS High-High trip  |  200 psi  declared maximum operating
//    pressure  |  220 psi  110 % surge ceiling  |  250 psi  pump shutoff pressure
//
//  MODBUS MAP  (0-based protocol addresses; NModbus4 stores address N at index N+1,
//  so every access below goes through Ix()).
//
//  COILS (read/write)
//     0  Pump START  (momentary pulse; the twin latches the pump ON and clears the coil)
//     1  Alarm acknowledge (pulse, auto-clears)
//     2  Totalizer reset   (pulse, auto-clears)
//     3  Pump STOP   (momentary pulse; latches the pump OFF, stop wins over start)
//   SIM FAULTS: each pulse TOGGLES the fault on/off (state shown on discrete inputs 21-24)
//    10  strainer blocked
//    11  valve obstruction at 85 %
//    12  line rupture
//    13  small leak
//   SAFETY (pulses; the twin latches the state, the HMI cannot override a trip)
//     4  Master ESD pushbutton   (pump off, valve forced closed, vent open)
//     5  SIS reset               (accepted only when pressure < 140 psi)
//
//  HOLDING REGISTERS (read/write)
//     0  Valve position command, 0-100 %       (unchanged)
//
//  INPUT REGISTERS (read only, whole engineering units unless noted)
//     0  Discharge pressure (psi)              (unchanged)
//     1  Suction pressure (psi)
//     2  Differential pressure (psi)           discharge - suction
//     3  Flow IN  (bbl/min)                    pump-side meter
//     4  Flow OUT (bbl/min)                    delivery-side meter
//     5  Mass flow (kg/s)                      Coriolis on the pump discharge
//     6  Totalizer low word  (bbl delivered)
//     7  Totalizer high word (32-bit value = reg7 * 65536 + reg6)
//     8  Valve actual position (%)
//     9  Valve actuator torque (% of rated)
//    10  Pressure rate of change (psi/s x10)   SIGNED int16, 3 s window
//    11  Highest active alarm priority         0 none, 1 Diag, 2 Low, 3 High, 4 Critical
//    12  Active alarm count
//    13  Unacknowledged alarm count
//    14  Active-alarm bitmask (bit n set = alarm on discrete input n is active)
//    15  Estimated unaccounted loss (bbl/min, filtered mass-balance imbalance, never negative)
//    16  SIS pressure transmitter (psi) - the safety loop's own reading
//
//  DISCRETE INPUTS (read only)
//     0  HighPressure            (High)        >=150 psi, clears <145 psi   (unchanged)
//     1  LowSuctionPressure      (High)        pump running, <10 psi, clears >13 psi
//     2  PumpDeadHead            (Low)
//     3  ValveObstruction        (High)        stalled with high torque
//     4  ValveTravelTimeout      (Diagnostic)  not at commanded position for >15 s
//     5  RapidPressureDrop       (Critical)    -10 psi in 3 s, latched until acknowledged
//     6  RapidPressureRise       (High)        +10 psi in 3 s
//     7  LeakSuspected          (High)        mass balance >25 bbl/min, clears <15 bbl/min
//     8  SisHighHighTrip         (Critical)    latched until acknowledged
//     9  EsdActive               (Critical)    latched until acknowledged
//    10-15  reserved
//    16  Pump running feedback
//    17  Valve fully open limit switch
//    18  Valve fully closed limit switch
//    19  Valve in transit
//    20  Pump cavitating
//    21  Fault active: strainer   22  valve obstruction   23  rupture   24  small leak
//    25  SIS High-High tripped   26  ESD latched   27  vent open   28  start permissive (nothing tripped)
//
//  SOE log: every alarm transition and operator action is written to soe_log.csv
//  with millisecond timestamps.
//
//  SELF-TEST: run the executable with  --selftest  to execute the built-in scenarios
//  (see SelfTest.cs). No Modbus server is started and no log file is written.
// =====================================================================================
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Modbus.Data;
using Modbus.Device;

namespace PipelineDigitalTwin
{
    enum Priority { Diagnostic = 1, Low = 2, High = 3, Critical = 4 }

    // ---------------------------------------------------------------------------------
    //  Sequence-of-events recorder (console + CSV, millisecond resolution)
    // ---------------------------------------------------------------------------------
    static class Soe
    {
        static readonly object Sync = new object();
        static StreamWriter file;
        public static bool Quiet;   // set by the self-test so it doesn't flood the console or the log

        public static void Init(string path)
        {
            file = new StreamWriter(path, true);
            file.AutoFlush = true;
        }

        public static void Log(string category, string message)
        {
            if (Quiet) return;
            DateTime now = DateTime.Now;
            lock (Sync)
            {
                if (file != null)
                    file.WriteLine(now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "," + category + ",\"" + message + "\"");
                Console.WriteLine("[SOE " + now.ToString("HH:mm:ss.fff") + "] " + category + ": " + message);
            }
        }
    }

    // ---------------------------------------------------------------------------------
    //  One alarm point. Update(set, reset) gives you the deadband: the alarm raises on
    //  'set' and only clears on 'reset', so a value hovering at the threshold can't chatter.
    // ---------------------------------------------------------------------------------
    class Alarm
    {
        public readonly string Tag;
        public readonly Priority Priority;
        public readonly int DiAddress;
        public readonly bool Latching;   // cannot clear until acknowledged
        public bool Active;
        public bool Acked = true;

        public Alarm(string tag, Priority priority, int diAddress, bool latching)
        {
            Tag = tag;
            Priority = priority;
            DiAddress = diAddress;
            Latching = latching;
        }

        public void Update(bool set, bool reset, string detail)
        {
            if (!Active && set)
            {
                Active = true;
                Acked = false;
                Soe.Log("ALARM", Tag + " ACTIVE [" + Priority + "] " + detail);
            }
            else if (Active && reset && (!Latching || Acked))
            {
                Active = false;
                Soe.Log("ALARM", Tag + " RETURN-TO-NORMAL " + detail);
            }
        }
    }

    // ---------------------------------------------------------------------------------
    //  Safety instrumented system (phase 5). It keeps its own trip state and its own pressure
    //  transmitter value. The HMI can press ESD or ask for a reset, but it cannot write the trip
    //  state, cancel a trip, or bypass the pump and valve overrides below.
    //  (In a real plant this would run on separate, certified hardware, not a thread.)
    // ---------------------------------------------------------------------------------
    static class Sis
    {
        public const double TripPressure = 180.0;        // High-High trip, psi
        public const double ResetPressure = 140.0;       // reset only accepted below this, psi
        public const double MaxOperatingPressure = 200.0; // declared limit for this twin (documentation)

        public static double PressureTx;                 // SIS pressure transmitter, psi
        public static bool HhTripped;
        public static bool EsdLatched;

        public static bool PumpForcedOff { get { return HhTripped || EsdLatched; } }
        public static bool VentOpen { get { return HhTripped || EsdLatched; } }
        public static bool ValveForcedClosed { get { return EsdLatched; } }

        public static void Scan(bool esdPressed, bool resetPressed)
        {
            if (esdPressed && !EsdLatched)
            {
                EsdLatched = true;
                Soe.Log("SIS", "MASTER ESD pressed at " + PressureTx.ToString("F1")
                    + " psi: pump tripped, valve forced closed, vent opened");
            }

            if (!HhTripped && PressureTx >= TripPressure)
            {
                HhTripped = true;
                Soe.Log("SIS", "HIGH-HIGH TRIP at " + PressureTx.ToString("F1") + " psi (limit "
                    + TripPressure.ToString("F0") + "): pump tripped, vent opened");
            }

            if (resetPressed)
            {
                if (!PumpForcedOff)
                {
                    Soe.Log("SIS", "Reset ignored: nothing is tripped");
                }
                else if (PressureTx < ResetPressure)
                {
                    HhTripped = false;
                    EsdLatched = false;
                    Soe.Log("SIS", "Reset accepted at " + PressureTx.ToString("F1")
                        + " psi. Pump stays off until restarted");
                }
                else
                {
                    Soe.Log("SIS", "Reset REFUSED: pressure " + PressureTx.ToString("F1")
                        + " psi, must be below " + ResetPressure.ToString("F0") + " psi");
                }
            }
        }
    }

    class Program
    {
        // ---- Modbus addresses ----------------------------------------------------------
        const int COIL_PUMP_START = 0;
        const int COIL_PUMP_STOP = 3;
        const int COIL_ALARM_ACK = 1;
        const int COIL_TOTAL_RESET = 2;
        const int COIL_FAULT_STRAINER = 10;
        const int COIL_FAULT_OBSTRUCTION = 11;
        const int COIL_FAULT_RUPTURE = 12;
        const int COIL_FAULT_LEAK = 13;
        const int COIL_ESD = 4;
        const int COIL_SIS_RESET = 5;
        const int HR_VALVE_CMD = 0;

        // ---- Physical constants (tune these) -------------------------------------------
        const double Dt = 0.25;                 // seconds per simulation step
        const double SupplyPressure = 20.0;     // psi at the pump inlet with no flow
        const double PumpRated = 500.0;         // bbl/min at zero discharge pressure
        const double ShutoffPressure = 250.0;   // psi, pump delivers nothing here
        const double LineCompliance = 0.01;     // psi/s per bbl/min of imbalance
        const double ValveCv = 80.0;            // bbl/min per sqrt(psi), valve 100 % open
        const double RuptureCv = 60.0;          // same units, for the rupture fault
        const double VentCv = 40.0;             // bbl/min per sqrt(psi), vent/relief path when open
        const double LeakCv = 6.0;              // same units, for the small-leak fault (~55 bbl/min at 90 psi)
        const double ImbalanceFilterSeconds = 15.0; // leak-detection averaging time
        const double LeakSetBblMin = 25.0;      // alarm on above this filtered imbalance
        const double LeakClearBblMin = 15.0;    // clear below this (deadband)
        const double ValveSpeed = 10.0;         // % per second (10 s full stroke)
        const double ObstructionAt = 85.0;      // % where the obstruction fault jams the valve
        const double BblToM3 = 0.158987;
        const double Density = 850.0;           // kg/m3 (crude stand-in)
        const double RocSuppressSeconds = 30.0; // RoC alarms inhibited after an operator action

        static DataStore dataStore;
        static readonly Random Rng = new Random();

        // ---- Process state -------------------------------------------------------------
        static double pressure = 0.0;
        static double suction = SupplyPressure;
        static double qIn = 0.0, qOut = 0.0;
        static double valvePos = 0.0, torque = 0.0;
        static double totalBbl = 0.0;
        static bool stalled = false, cavitating = false;

        // operator-action / fault edge detection
        static bool prevPumpCmd = false, prevStrainer = false, prevObstruction = false, prevRupture = false;
        static double prevValveCmd = 0.0;
        static double suppressUntil = 0.0;
        static double mismatchSeconds = 0.0;
        static bool pumpLatched = false;   // seal-in state of the pump run command

        // simulated faults, toggled by a pulse on their coil
        static bool faultStrainer = false, faultObstruction = false, faultRupture = false, faultLeak = false;
        static bool prevLeak = false;
        static bool prevSisState = false;
        static double imbalanceEma = 0.0;  // filtered mass-balance imbalance, bbl/min

        // 3-second pressure history (12 samples x 0.25 s) for rate-of-change
        static readonly double[] History = new double[12];
        static int histIdx = 0, histCount = 0;

        // ---- Alarms --------------------------------------------------------------------
        static readonly Alarm HighPressure = new Alarm("HighPressure", Priority.High, 0, false);
        static readonly Alarm LowSuction = new Alarm("LowSuctionPressure", Priority.High, 1, false);
        static readonly Alarm DeadHead = new Alarm("PumpDeadHead", Priority.Low, 2, false);
        static readonly Alarm ValveObstruction = new Alarm("ValveObstruction", Priority.High, 3, false);
        static readonly Alarm ValveTimeout = new Alarm("ValveTravelTimeout", Priority.Diagnostic, 4, false);
        static readonly Alarm RapidDrop = new Alarm("RapidPressureDrop", Priority.Critical, 5, true);
        static readonly Alarm RapidRise = new Alarm("RapidPressureRise", Priority.High, 6, false);
        static readonly Alarm LeakSuspected = new Alarm("LeakSuspected", Priority.High, 7, false);
        static readonly Alarm SisTripAlarm = new Alarm("SisHighHighTrip", Priority.Critical, 8, true);
        static readonly Alarm EsdAlarm = new Alarm("EsdActive", Priority.Critical, 9, true);
        static readonly Alarm[] AllAlarms =
            { HighPressure, LowSuction, DeadHead, ValveObstruction, ValveTimeout, RapidDrop, RapidRise, LeakSuspected, SisTripAlarm, EsdAlarm };

        // ---- Data store helpers --------------------------------------------------------
        static int Ix(int address) { return address + 1; }
        static bool GetCoil(int a) { return dataStore.CoilDiscretes[Ix(a)]; }
        static void SetCoil(int a, bool v) { dataStore.CoilDiscretes[Ix(a)] = v; }
        static void SetDi(int a, bool v) { dataStore.InputDiscretes[Ix(a)] = v; }

        static void SetIr(int a, double value)
        {
            int v = (int)Math.Round(value);
            if (v < 0) v = 0;
            if (v > 65535) v = 65535;
            dataStore.InputRegisters[Ix(a)] = (ushort)v;
        }

        static void SetIrSigned(int a, double value)
        {
            int v = (int)Math.Round(value);
            if (v < -32768) v = -32768;
            if (v > 32767) v = 32767;
            dataStore.InputRegisters[Ix(a)] = unchecked((ushort)(short)v);
        }

        static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        static double Gauss()
        {
            double u1 = 1.0 - Rng.NextDouble();
            double u2 = Rng.NextDouble();
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
        }

        static void EdgeLog(bool now, ref bool prev, string category, string onMsg, string offMsg)
        {
            if (now != prev)
            {
                Soe.Log(category, now ? onMsg : offMsg);
                prev = now;
            }
        }

        // ---- Self-test support ---------------------------------------------------------
        // Puts every piece of simulation state back to power-on values and attaches a fresh data store.
        internal static void ResetForTest(DataStore ds)
        {
            dataStore = ds;
            pressure = 0.0; suction = SupplyPressure; qIn = 0.0; qOut = 0.0;
            valvePos = 0.0; torque = 0.0; totalBbl = 0.0;
            stalled = false; cavitating = false;
            prevPumpCmd = false; prevStrainer = false; prevObstruction = false; prevRupture = false;
            prevLeak = false; prevSisState = false;
            prevValveCmd = 0.0; suppressUntil = 0.0; mismatchSeconds = 0.0;
            pumpLatched = false;
            faultStrainer = false; faultObstruction = false; faultRupture = false; faultLeak = false;
            imbalanceEma = 0.0;
            Array.Clear(History, 0, History.Length); histIdx = 0; histCount = 0;
            foreach (Alarm a in AllAlarms) { a.Active = false; a.Acked = true; }
            Sis.HhTripped = false; Sis.EsdLatched = false; Sis.PressureTx = 0.0;
        }

        // ---- Entry point ---------------------------------------------------------------
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--selftest")
            {
                Environment.Exit(SelfTest.Run());   // runs the scenarios in-process, no Modbus server, no log file
                return;
            }

            Soe.Init("soe_log.csv");
            dataStore = DataStoreFactory.CreateDefaultDataStore();

            Task.Run(() => PhysicsSimulationLoop());

            // Scans the start/stop coils every 10 ms so a short button press is never missed.
            Thread watcher = new Thread(CommandWatcherLoop);
            watcher.IsBackground = true;
            watcher.Start();

            // The safety loop runs on its own thread. Only the ESD and reset coils reach it from the HMI.
            Thread safety = new Thread(SafetyLoop);
            safety.IsBackground = true;
            safety.Start();

            int port = 502;
            TcpListener slaveTcpListener = new TcpListener(IPAddress.Any, port);
            slaveTcpListener.Start();

            ModbusSlave slave = ModbusTcpSlave.CreateTcp(1, slaveTcpListener);
            slave.DataStore = dataStore;

            Console.WriteLine("Pipeline Digital Twin is online (phases 1-5).");
            Console.WriteLine("Modbus TCP Server listening on port " + port + "...");
            Console.WriteLine("Register map is in the header comment of Program.cs. Press CTRL+C to shut down.");

            slave.Listen(); // blocking
            Console.ReadLine();
        }

        // Start/stop behave like momentary pushbuttons with seal-in logic: a pulse on the
        // start coil latches the pump on, a pulse on the stop coil latches it off.
        internal static void ProcessCommands()
        {
            bool start = GetCoil(COIL_PUMP_START);
            bool stop = GetCoil(COIL_PUMP_STOP);
            if (start) SetCoil(COIL_PUMP_START, false);
            if (stop) SetCoil(COIL_PUMP_STOP, false);
            if (start && Sis.PumpForcedOff)
            {
                Soe.Log("SIS", "Pump start refused: safety system is tripped");
                start = false;
            }
            if (stop) pumpLatched = false;
            else if (start) pumpLatched = true;

            // fault coils: each pulse flips the fault on/off
            if (GetCoil(COIL_FAULT_STRAINER)) { SetCoil(COIL_FAULT_STRAINER, false); faultStrainer = !faultStrainer; }
            if (GetCoil(COIL_FAULT_OBSTRUCTION)) { SetCoil(COIL_FAULT_OBSTRUCTION, false); faultObstruction = !faultObstruction; }
            if (GetCoil(COIL_FAULT_RUPTURE)) { SetCoil(COIL_FAULT_RUPTURE, false); faultRupture = !faultRupture; }
            if (GetCoil(COIL_FAULT_LEAK)) { SetCoil(COIL_FAULT_LEAK, false); faultLeak = !faultLeak; }
        }

        // Runs every 20 ms, independent of the process step. It reads only the SIS pressure
        // transmitter plus the ESD/reset pushbuttons, and it owns the trip state outright.
        internal static void RunSafety()
        {
            bool esd = GetCoil(COIL_ESD);
            bool reset = GetCoil(COIL_SIS_RESET);
            if (esd) SetCoil(COIL_ESD, false);
            if (reset) SetCoil(COIL_SIS_RESET, false);

            Sis.Scan(esd, reset);

            if (Sis.PumpForcedOff) pumpLatched = false;     // a trip drops the run command; operator must restart
            if (Sis.EsdLatched && dataStore.HoldingRegisters[Ix(HR_VALVE_CMD)] != 0)
            {
                dataStore.HoldingRegisters[Ix(HR_VALVE_CMD)] = 0;   // command register forced closed during ESD
                Soe.Log("SIS", "Valve command register forced to 0 (ESD active)");
            }
        }

        static void SafetyLoop()
        {
            while (true)
            {
                try
                {
                    lock (dataStore.SyncRoot)
                    {
                        RunSafety();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[Safety] " + ex);
                }
                Thread.Sleep(20);
            }
        }

        static void CommandWatcherLoop()
        {
            while (true)
            {
                try
                {
                    lock (dataStore.SyncRoot)
                    {
                        ProcessCommands();
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[Commands] " + ex);
                }
                Thread.Sleep(10);
            }
        }

        static void PhysicsSimulationLoop()
        {
            long tick = 0;
            while (true)
            {
                try
                {
                    // Modbus requests are served under the same lock, so we never see half-written values.
                    lock (dataStore.SyncRoot)
                    {
                        Step(tick);
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine("[Physics] " + ex);
                }
                tick++;
                Thread.Sleep((int)(Dt * 1000));
            }
        }

        // ---- One simulation step -------------------------------------------------------
        internal static void Step(long tick)
        {
            double simTime = tick * Dt;

            // 1. Operator inputs --------------------------------------------------------
            bool pumpCmd = pumpLatched && !Sis.PumpForcedOff;
            double valveCmd = Clamp(dataStore.HoldingRegisters[Ix(HR_VALVE_CMD)], 0.0, 100.0);
            if (Sis.ValveForcedClosed) { valveCmd = 0.0; prevValveCmd = 0.0; }   // ESD overrides the operator
            bool strainerBlocked = faultStrainer;
            bool obstruction = faultObstruction;
            bool rupture = faultRupture;
            bool leak = faultLeak;

            if (GetCoil(COIL_ALARM_ACK))
            {
                foreach (Alarm a in AllAlarms) a.Acked = true;
                SetCoil(COIL_ALARM_ACK, false);
                Soe.Log("OPERATOR", "Alarms acknowledged");
            }
            if (GetCoil(COIL_TOTAL_RESET))
            {
                totalBbl = 0.0;
                SetCoil(COIL_TOTAL_RESET, false);
                Soe.Log("OPERATOR", "Totalizer reset");
            }

            if (pumpCmd != prevPumpCmd)
            {
                if (!pumpCmd && Sis.PumpForcedOff)
                    Soe.Log("SIS", "Pump forced OFF by the safety system");
                else
                    Soe.Log("OPERATOR", pumpCmd ? "Pump START command" : "Pump STOP command");
                prevPumpCmd = pumpCmd;
                suppressUntil = simTime + RocSuppressSeconds;
            }
            if (Math.Abs(valveCmd - prevValveCmd) > 0.5)
            {
                Soe.Log("OPERATOR", "Valve command " + valveCmd.ToString("F0") + " %");
                prevValveCmd = valveCmd;
                suppressUntil = simTime + RocSuppressSeconds;
            }
            EdgeLog(strainerBlocked, ref prevStrainer, "FAULT", "Strainer blocked (simulated)", "Strainer cleared");
            EdgeLog(obstruction, ref prevObstruction, "FAULT", "Valve obstruction (simulated)", "Valve obstruction removed");
            EdgeLog(rupture, ref prevRupture, "FAULT", "Line rupture (simulated)", "Line rupture repaired");
            EdgeLog(leak, ref prevLeak, "FAULT", "Small leak (simulated)", "Small leak repaired");

            bool pumpRunning = pumpCmd;

            // 2. Valve actuator (phase 2) -----------------------------------------------
            double maxStep = ValveSpeed * Dt;
            double next = valvePos + Clamp(valveCmd - valvePos, -maxStep, maxStep);
            stalled = false;
            if (obstruction)
            {
                bool crossing = (valvePos < ObstructionAt && next > ObstructionAt)
                             || (valvePos > ObstructionAt && next < ObstructionAt);
                bool jammed = Math.Abs(valvePos - ObstructionAt) < 1e-9 && Math.Abs(valveCmd - ObstructionAt) > 0.5;
                if (crossing)
                {
                    next = ObstructionAt;   // valve hits the obstruction and stops here
                    stalled = true;
                }
                else if (jammed)
                {
                    next = valvePos;        // already stuck: motor pushes, nothing moves
                    stalled = true;
                }
            }
            bool moving = Math.Abs(next - valvePos) > 1e-6;
            valvePos = next;

            if (stalled) torque = 100.0;
            else if (moving) torque = 20.0 + 0.2 * pressure;
            else torque = 2.0;
            torque = Clamp(torque, 0.0, 100.0);

            bool fullyOpen = valvePos >= 99.99;
            bool fullyClosed = valvePos <= 0.01;

            if (Math.Abs(valvePos - valveCmd) > 2.0) mismatchSeconds += Dt; else mismatchSeconds = 0.0;

            // 3. Hydraulics (phase 1) ---------------------------------------------------
            // Suction: supply pressure minus strainer loss, with ~1 s lag so it doesn't jitter.
            double strainerLoss = strainerBlocked ? 0.05 : 0.005;
            double suctionTarget = SupplyPressure - strainerLoss * qIn;
            suction += (suctionTarget - suction) * Math.Min(1.0, Dt / 1.0);
            if (suction < 0.0) suction = 0.0;

            if (!cavitating && pumpRunning && suction < 8.0)
            {
                cavitating = true;
                Soe.Log("PROCESS", "Pump cavitation started, suction " + suction.ToString("F1") + " psi");
            }
            else if (cavitating && (!pumpRunning || suction > 11.0))
            {
                cavitating = false;
                Soe.Log("PROCESS", "Pump cavitation ended");
            }

            // Pump curve: full flow at zero back-pressure, nothing at shutoff pressure.
            double head = 1.0 - (pressure / ShutoffPressure) * (pressure / ShutoffPressure);
            if (head < 0.0) head = 0.0;
            qIn = pumpRunning ? PumpRated * (cavitating ? 0.6 : 1.0) * head : 0.0;

            // Valve flow follows sqrt(pressure) like a real orifice.
            qOut = ValveCv * (valvePos / 100.0) * Math.Sqrt(pressure);
            double qLeak = ((rupture ? RuptureCv : 0.0) + (leak ? LeakCv : 0.0)) * Math.Sqrt(pressure);
            double qVent = Sis.VentOpen ? VentCv * Math.Sqrt(pressure) : 0.0;   // SIS vent/relief path

            double pressureBefore = pressure;
            pressure += LineCompliance * (qIn - qOut - qLeak - qVent) * Dt;
            if (pressure < 0.0) pressure = 0.0;
            Sis.PressureTx = pressure;   // the safety loop's independent pressure transmitter

            double diffPressure = Math.Max(0.0, pressure - suction);

            // "Measured" flows get ~0.5 % meter noise
            double qInMeas = qIn * (1.0 + 0.005 * Gauss());
            double qOutMeas = qOut * (1.0 + 0.005 * Gauss());
            double massFlow = qInMeas * BblToM3 / 60.0 * Density;   // kg/s
            totalBbl += qOut * Dt / 60.0;                           // bbl delivered

            // 3b. Mass-balance leak detection (phase 4) ------------------------------------
            // What went in, minus what came out, minus what the line itself absorbed (pressure
            // change x compliance). Whatever is left is unaccounted loss. The meters are noisy,
            // so the result is averaged over ~15 s before it is allowed to raise an alarm.
            double linePackFlow = (pressure - pressureBefore) / Dt / LineCompliance;   // bbl/min
            double imbalance = qInMeas - qOutMeas - qVent - linePackFlow;   // vent flow is a known, metered outflow
            imbalanceEma += (imbalance - imbalanceEma) * Math.Min(1.0, Dt / ImbalanceFilterSeconds);

            // 4. Rate of change over 3 s ------------------------------------------------
            bool historyFull = histCount >= History.Length;
            double delta3s = historyFull ? pressure - History[histIdx] : 0.0;
            History[histIdx] = pressure;
            histIdx = (histIdx + 1) % History.Length;
            histCount++;
            bool sisState = Sis.PumpForcedOff;
            if (sisState != prevSisState) { prevSisState = sisState; suppressUntil = simTime + RocSuppressSeconds; }
            bool rocInhibited = !historyFull || simTime < suppressUntil || Sis.VentOpen;   // vent depressurisation is expected

            // 5. Alarms (phase 3) -------------------------------------------------------
            HighPressure.Update(pressure >= 150.0, pressure < 145.0, "P=" + pressure.ToString("F1") + " psi");
            LowSuction.Update(pumpRunning && suction < 10.0, !pumpRunning || suction > 13.0,
                              "suction=" + suction.ToString("F1") + " psi");
            DeadHead.Update(pumpRunning && qOut < 25.0 && pressure > 120.0,
                            !pumpRunning || qOut > 40.0 || pressure < 110.0,
                            "P=" + pressure.ToString("F1") + " psi, flow out=" + qOut.ToString("F0") + " bbl/min");
            ValveObstruction.Update(stalled && torque >= 95.0, !stalled,
                                    "valve at " + valvePos.ToString("F0") + " %, torque " + torque.ToString("F0") + " %");
            ValveTimeout.Update(mismatchSeconds > 15.0, mismatchSeconds == 0.0,
                                "valve " + valvePos.ToString("F0") + " % vs command " + valveCmd.ToString("F0") + " %");
            RapidDrop.Update(!rocInhibited && delta3s <= -10.0, delta3s > -5.0,
                             "dP=" + delta3s.ToString("F1") + " psi/3 s");
            RapidRise.Update(!rocInhibited && delta3s >= 10.0, delta3s < 5.0,
                             "dP=" + delta3s.ToString("F1") + " psi/3 s");

            LeakSuspected.Update(imbalanceEma > LeakSetBblMin, imbalanceEma < LeakClearBblMin,
                                 "unaccounted loss " + imbalanceEma.ToString("F0") + " bbl/min");

            SisTripAlarm.Update(Sis.HhTripped, !Sis.HhTripped, "SIS pressure " + Sis.PressureTx.ToString("F1") + " psi");
            EsdAlarm.Update(Sis.EsdLatched, !Sis.EsdLatched, "master ESD latched");

            int highest = 0, active = 0, unacked = 0, alarmMask = 0;
            foreach (Alarm a in AllAlarms)
            {
                SetDi(a.DiAddress, a.Active);
                if (a.Active)
                {
                    active++;
                    alarmMask |= (1 << a.DiAddress);
                    if ((int)a.Priority > highest) highest = (int)a.Priority;
                }
                if (!a.Acked) unacked++;
            }

            // 6. Publish to Modbus ------------------------------------------------------
            SetIr(0, pressure);
            SetIr(1, suction);
            SetIr(2, diffPressure);
            SetIr(3, qInMeas);
            SetIr(4, qOutMeas);
            SetIr(5, massFlow);
            uint total = (uint)Math.Min(totalBbl, (double)uint.MaxValue);
            dataStore.InputRegisters[Ix(6)] = (ushort)(total & 0xFFFF);
            dataStore.InputRegisters[Ix(7)] = (ushort)(total >> 16);
            SetIr(8, valvePos);
            SetIr(9, torque);
            SetIrSigned(10, delta3s / 3.0 * 10.0);
            SetIr(11, highest);
            SetIr(12, active);
            SetIr(13, unacked);
            SetIr(14, alarmMask);
            SetIr(15, Math.Max(0.0, imbalanceEma));
            SetIr(16, Sis.PressureTx);

            SetDi(16, pumpRunning);
            SetDi(17, fullyOpen);
            SetDi(18, fullyClosed);
            SetDi(19, moving);
            SetDi(20, cavitating);
            SetDi(21, strainerBlocked);
            SetDi(22, obstruction);
            SetDi(23, rupture);
            SetDi(24, leak);
            SetDi(25, Sis.HhTripped);
            SetDi(26, Sis.EsdLatched);
            SetDi(27, Sis.VentOpen);
            SetDi(28, !Sis.PumpForcedOff);

            // 7. Console telemetry once per second --------------------------------------
            if (tick % 4 == 0 && !Soe.Quiet)
            {
                Console.WriteLine("[Twin] Pump:" + (pumpRunning ? "ON " : "OFF")
                    + " | Valve " + valvePos.ToString("F0") + "% (cmd " + valveCmd.ToString("F0") + ")"
                    + " | Pdis " + pressure.ToString("F1") + " Psuc " + suction.ToString("F1") + " dP " + diffPressure.ToString("F1")
                    + " | Qin " + qInMeas.ToString("F0") + " Qout " + qOutMeas.ToString("F0") + " bbl/min"
                    + " | Alarms " + active + " (max P" + highest + ", unack " + unacked + ")");
            }
        }
    }
}
