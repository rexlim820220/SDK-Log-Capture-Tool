using System;
using System.Windows.Forms;
using SDK_Log_Capture_Tool.ATEQ;
using SDK_Log_Capture_Tool.Utils;

namespace SDK_Log_Capture_Tool
{
    static class Program
    {
        ///<summary>
        ///應用程式的主要進入點。
        ///</summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            StationType station = SelectStation();
            IAteqModbusTransport transport = CreateTransportIfNeeded(station);

            Application.Run(new SDK_Log_Capturer(transport, station));
        }

        /// <summary>
        /// Resolves which station this executable instance is configured for.
        /// Current behavior is hardcoded to F620 to preserve legacy deployment;
        /// future work: read from App.config (key "StationType") or CLI arg.
        /// </summary>
        private static StationType SelectStation()
        {
            return StationType.F620;
        }

        /// <summary>
        /// Creates the ATEQ F620 transport only when the active station needs it.
        /// Non-F620 stations (WaterBath, N2Filler) do not require the PL2303
        /// serial port and skip the transport creation entirely.
        /// </summary>
        private static IAteqModbusTransport CreateTransportIfNeeded(StationType station)
        {
            if (station != StationType.F620)
                return null;

            string targetPortName = SerialPortDetector.FindProlificUsbPort();
            if (string.IsNullOrEmpty(targetPortName))
            {
#if DEBUG
                return new MockModbusTransport();
#else
                MessageBox.Show("Not found Prolific PL2303GT USB Serial Port!", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return null;
#endif
            }
            return new ModbusTransport(targetPortName);
        }
    }
}
