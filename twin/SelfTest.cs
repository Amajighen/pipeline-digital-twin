// =====================================================================================
//  SelfTest  --  run with:  PipelineDigitalTwin.exe --selftest
//
//  Drives the twin exactly the way the HMI does (pulses on coils, values in the holding
//  register) and checks the results by reading the Modbus data store, the same registers
//  the HMI reads. It exercises the real simulation code, not a copy of it.
//
//  Every check prints PASS or FAIL. The process exit code is 0 only if everything passed.
//  Time is simulated, so the whole run takes a second or two, not the minutes it would
//  take in real time.
// =====================================================================================
using System;
using Modbus.Data;

namespace PipelineDigitalTwin
{
    static class SelfTest
    {
        // Modbus addresses used by the tests (see the register map in Program.cs)
        const int CoilPumpStart = 0, CoilAck = 1, CoilTotalReset = 2, CoilPumpStop = 3;
        const int CoilEsd = 4, CoilSisReset = 5;
        const int CoilStrainer = 10, CoilObstruction = 11, CoilRupture = 12, CoilLeak = 13;

        static DataStore ds;
        static long tick;
        static int passed, failed;
        static bool leakAlarmSeen;   // set if LeakSuspected is ever active while a scenario runs
        static double peakPressure;

        // ---- helpers --------------------------------------------------------------------
        static void Begin(string title)
        {
            ds = DataStoreFactory.CreateDefaultDataStore();
            Program.ResetForTest(ds);
            tick = 0;
            leakAlarmSeen = false;
            peakPressure = 0.0;
            Console.WriteLine();
            Console.WriteLine(title);
        }

        // Advance simulated time. Each step does what the three real threads do:
        // command scan, safety scan, process step.
        static void Run(double seconds)
        {
            int steps = (int)Math.Round(seconds / 0.25);
            for (int i = 0; i < steps; i++)
            {
                Program.ProcessCommands();
                Program.RunSafety();
                Program.Step(tick);
                tick++;
                if (Di(7)) leakAlarmSeen = true;
                if (Ir(0) > peakPressure) peakPressure = Ir(0);
            }
        }

        static void Pulse(int coil) { ds.CoilDiscretes[coil + 1] = true; }
        static void SetValve(int percent) { ds.HoldingRegisters[1] = (ushort)percent; }
        static int Ir(int address) { return ds.InputRegisters[address + 1]; }
        static bool Di(int address) { return ds.InputDiscretes[address + 1]; }
        static bool Coil(int address) { return ds.CoilDiscretes[address + 1]; }

        static void StartPump(double settleSeconds)
        {
            Pulse(CoilPumpStart);
            Run(settleSeconds);
        }

        static void Check(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            Console.WriteLine("  " + (ok ? "PASS  " : "FAIL  ") + name + "   [" + detail + "]");
        }

        // ---- scenarios ------------------------------------------------------------------
        public static int Run()
        {
            Soe.Quiet = true;
            Console.WriteLine("Pipeline Digital Twin self-test");

            Begin("1. Power-on state");
            Run(5);
            Check("pressure is 0", Ir(0) == 0, "Pdis=" + Ir(0));
            Check("pump is off", !Di(16), "running=" + Di(16));
            Check("no alarms active", Ir(12) == 0, "active=" + Ir(12));
            Check("valve closed, limit switch set", Di(18) && !Di(17), "closed=" + Di(18));

            Begin("2. Start/stop pushbuttons (seal-in)");
            Pulse(CoilPumpStart);
            Run(0.25);
            Check("start pulse latches the pump on", Di(16), "running=" + Di(16));
            Check("start coil is cleared by the twin", !Coil(CoilPumpStart), "coil=" + Coil(CoilPumpStart));
            Run(5);
            Check("pump stays on after the button is released", Di(16), "running=" + Di(16));
            Pulse(CoilPumpStop);
            Run(0.5);
            Check("stop pulse latches the pump off", !Di(16), "running=" + Di(16));
            Pulse(CoilPumpStart);
            Pulse(CoilPumpStop);
            Run(0.5);
            Check("start and stop together: stop wins", !Di(16), "running=" + Di(16));

            Begin("3. Valve actuator (10 %/s travel)");
            SetValve(100);
            Run(5);
            Check("halfway after 5 s", Ir(8) >= 45 && Ir(8) <= 55, "position=" + Ir(8));
            Check("moving light on during travel", Di(19), "moving=" + Di(19));
            Run(7);
            Check("fully open after 12 s", Ir(8) == 100 && Di(17) && !Di(19), "position=" + Ir(8));
            SetValve(0);
            Run(12);
            Check("fully closed again", Ir(8) == 0 && Di(18), "position=" + Ir(8));

            Begin("4. Steady state at valve 50 %");
            SetValve(50);
            StartPump(150);
            Check("discharge settles near 104 psi", Ir(0) >= 98 && Ir(0) <= 110, "Pdis=" + Ir(0));
            Check("suction near 18 psi", Ir(1) >= 16 && Ir(1) <= 20, "Psuc=" + Ir(1));
            Check("flow in and out agree within 3 %", Math.Abs(Ir(3) - Ir(4)) <= 0.03 * Ir(3), "in=" + Ir(3) + " out=" + Ir(4));
            Check("no active alarms", Ir(12) == 0, "active=" + Ir(12));
            Check("no leak estimate", Ir(15) < 10, "leakEst=" + Ir(15));

            Begin("5. High-pressure alarm and its deadband");
            SetValve(30);
            StartPump(120);
            Check("alarm active above 150 psi", Di(0) && Ir(0) > 150, "Pdis=" + Ir(0) + " alarm=" + Di(0));
            Check("alarm unacknowledged", Ir(13) >= 1, "unacked=" + Ir(13));
            SetValve(34);
            Run(90);
            Check("pressure back between 145 and 150", Ir(0) >= 145 && Ir(0) <= 150, "Pdis=" + Ir(0));
            Check("alarm holds inside the deadband", Di(0), "alarm=" + Di(0));
            SetValve(60);
            Run(90);
            Check("alarm clears once below 145 psi", !Di(0) && Ir(0) < 145, "Pdis=" + Ir(0) + " alarm=" + Di(0));
            Pulse(CoilAck);
            Run(1);
            Check("acknowledge clears the unacknowledged count", Ir(13) == 0, "unacked=" + Ir(13));
            Check("acknowledge coil is cleared by the twin", !Coil(CoilAck), "coil=" + Coil(CoilAck));

            Begin("6. Safety system: High-Pressure-High trip");
            SetValve(0);
            StartPump(0.25);
            int guard = 0;
            while (!Di(25) && guard++ < 200) Run(1);
            Check("SIS trips", Di(25), "tripped=" + Di(25));
            Check("pressure never exceeds 190 psi", peakPressure <= 190, "peak=" + peakPressure + " psi");
            Run(1);
            Check("pump forced off", !Di(16) && Ir(3) == 0, "running=" + Di(16) + " flowIn=" + Ir(3));
            Check("vent open", Di(27), "vent=" + Di(27));
            Check("Critical alarm raised", Di(8) && Ir(11) == 4, "alarm=" + Di(8) + " priority=" + Ir(11));
            Check("SIS transmitter reads the same pressure", Math.Abs(Ir(16) - Ir(0)) <= 1, "tx=" + Ir(16) + " Pdis=" + Ir(0));
            Pulse(CoilPumpStart);
            Run(2);
            Check("pump start refused while tripped", !Di(16), "running=" + Di(16));
            Check("start permissive is off", !Di(28), "permissive=" + Di(28));
            Pulse(CoilSisReset);
            Run(0.5);
            Check("reset refused while pressure is above 140 psi", Di(25) && Ir(0) >= 140, "Pdis=" + Ir(0) + " tripped=" + Di(25));
            guard = 0;
            while (Ir(0) >= 140 && guard++ < 300) Run(1);
            Pulse(CoilSisReset);
            Run(0.5);
            Check("reset accepted below 140 psi", !Di(25) && !Di(27), "tripped=" + Di(25) + " vent=" + Di(27));
            Check("pump stays off after reset", !Di(16), "running=" + Di(16));
            Pulse(CoilPumpStart);
            Run(2);
            Check("pump can be started again", Di(16), "running=" + Di(16));

            Begin("7. Safety system: master ESD");
            SetValve(50);
            StartPump(150);
            Pulse(CoilEsd);
            Run(14);
            Check("pump off", !Di(16), "running=" + Di(16));
            Check("valve driven closed", Ir(8) == 0 && Di(18), "position=" + Ir(8));
            Check("ESD latched and vent open", Di(26) && Di(27), "esd=" + Di(26) + " vent=" + Di(27));
            SetValve(80);
            Run(1);
            Check("operator valve command is overridden", ds.HoldingRegisters[1] == 0 && Ir(8) == 0, "HR0=" + ds.HoldingRegisters[1]);
            Run(90);
            Check("line depressurised by the vent", Ir(0) <= 5, "Pdis=" + Ir(0));
            Check("no false rapid-drop alarm while venting", !Di(5), "rapidDrop=" + Di(5));
            Pulse(CoilSisReset);
            Run(1);
            Check("reset accepted", !Di(26) && !Di(27), "esd=" + Di(26));
            Run(15);
            Check("valve stays closed after reset", Ir(8) == 0, "position=" + Ir(8));

            Begin("8. Leak detection (mass balance)");
            SetValve(50);
            StartPump(150);
            Check("no leak alarm in normal operation", !Di(7), "leakAlarm=" + Di(7));
            Pulse(CoilLeak);
            Run(40);
            Check("small leak detected within 40 s", Di(7), "leakAlarm=" + Di(7));
            Check("loss estimate is in a plausible range", Ir(15) >= 40 && Ir(15) <= 75, "estimate=" + Ir(15) + " bbl/min");
            Check("rate-of-change alarm stays quiet (slow leak)", !Di(5), "rapidDrop=" + Di(5));
            Pulse(CoilLeak);
            Run(100);
            Check("leak alarm clears after repair", !Di(7), "leakAlarm=" + Di(7));

            Begin("9. No false leak alarms through normal operating changes");
            SetValve(50);
            StartPump(60);
            SetValve(30);
            Run(60);
            SetValve(100);
            Run(60);
            Pulse(CoilPumpStop);
            Run(60);
            StartPump(0.25);
            SetValve(50);
            Run(90);
            Check("LeakSuspected never raised", !leakAlarmSeen, "seen=" + leakAlarmSeen);

            Begin("10. Valve obstruction fault");
            SetValve(50);
            StartPump(120);
            Pulse(CoilObstruction);
            SetValve(100);
            Run(30);
            Check("valve jams at 85 %", Ir(8) == 85, "position=" + Ir(8));
            Check("torque reads 100 %", Ir(9) == 100, "torque=" + Ir(9));
            Check("obstruction alarm raised", Di(3), "alarm=" + Di(3));
            Check("travel-timeout diagnostic raised", Di(4), "alarm=" + Di(4));
            Pulse(CoilObstruction);
            Run(15);
            Check("valve completes its travel once cleared", Ir(8) == 100, "position=" + Ir(8));

            Begin("11. Blocked strainer and cavitation");
            SetValve(50);
            StartPump(60);
            Pulse(CoilStrainer);
            Run(30);
            Check("suction pressure collapses", Ir(1) < 10, "Psuc=" + Ir(1));
            Check("cavitation flagged", Di(20), "cavitation=" + Di(20));
            Check("low-suction alarm raised", Di(1), "alarm=" + Di(1));
            Pulse(CoilStrainer);
            Run(40);
            Check("recovers when the strainer is cleared", !Di(20) && Ir(1) > 13, "Psuc=" + Ir(1));

            Begin("12. Rupture: rapid pressure drop (Critical, latched)");
            SetValve(50);
            StartPump(150);
            Pulse(CoilRupture);
            Run(15);
            Check("rapid-drop alarm raised", Di(5), "alarm=" + Di(5));
            Check("highest priority is Critical", Ir(11) == 4, "priority=" + Ir(11));
            Pulse(CoilRupture);
            Run(60);
            Check("alarm stays latched after the rupture is repaired", Di(5), "alarm=" + Di(5));
            Pulse(CoilAck);
            Run(2);
            Check("alarm clears once acknowledged", !Di(5), "alarm=" + Di(5));

            Begin("13. Totalizer");
            SetValve(50);
            StartPump(60);
            int total = Ir(6) + (Ir(7) << 16);
            Check("counts barrels delivered", total > 300, "total=" + total + " bbl");
            Pulse(CoilTotalReset);
            Run(1);
            total = Ir(6) + (Ir(7) << 16);
            Check("reset coil zeroes it", total < 15, "total=" + total + " bbl");

            Console.WriteLine();
            Console.WriteLine("Result: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }
    }
}
