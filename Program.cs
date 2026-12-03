using System;
using System.Configuration;
using System.Windows.Forms;
using SDK_Log_Capture_Tool.ATEQ;
using SDK_Log_Capture_Tool.Utils;

namespace SDK_Log_Capture_Tool
{
    static class Program
    {
        /// <summary>
        /// Signals that startup cannot proceed (e.g. PL2303 missing in Release).
        /// The user-facing MessageBox has already been shown by the thrower;
        /// Main catches this and exits without showing a second dialog.
        /// </summary>
        private sealed class StationStartupFailedException : Exception
        {
            public StationStartupFailedException(string message) : base(message) { }
        }

        ///<summary>
        ///應用程式的主要進入點。
        ///</summary>
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                StationType station = SelectStation();
                IAteqModbusTransport transport = CreateTransportIfNeeded(station);
                Application.Run(new SDK_Log_Capturer(transport, station));
            }
            catch (StationStartupFailedException)
            {
                // MessageBox already shown by CreateTransportIfNeeded; exit silently.
            }
        }

        /// <summary>
        /// Resolves which station this executable instance is configured for.
        /// Reads from App.config appSettings key "StationType" (case-insensitive).
        /// Falls back to StationType.F620 when the key is missing, empty, or
        /// unparseable, to preserve legacy deployment behavior.
        /// </summary>
        private static StationType SelectStation()
        {
            const string ConfigKey = "StationType";
            const StationType Fallback = StationType.F620;

            try
            {
                string raw = ConfigurationManager.AppSettings[ConfigKey];
                if (string.IsNullOrWhiteSpace(raw))
                    return Fallback;

                if (Enum.TryParse(raw.Trim(), ignoreCase: true, out StationType parsed)
                    && Enum.IsDefined(typeof(StationType), parsed))
                {
                    return parsed;
                }

                Console.Error.WriteLine(
                    $"[WARN] App.config '{ConfigKey}'='{raw}' is not a valid StationType; falling back to {Fallback}.");
                return Fallback;
            }
            catch (ConfigurationErrorsException ex)
            {
                Console.Error.WriteLine(
                    $"[WARN] Failed to read App.config '{ConfigKey}': {ex.Message}; falling back to {Fallback}.");
                return Fallback;
            }
        }

        /// <summary>
        /// Creates the ATEQ F620 transport only when the active station needs it.
        /// Non-F620 stations (WaterBath, N2Filler) do not require the PL2303
        /// serial port and skip the transport creation entirely.
        ///
        /// In Release mode, when the F620 station is configured but the PL2303
        /// USB serial port is absent, shows the legacy "Not found" MessageBox and
        /// throws StationStartupFailedException so Main can exit cleanly
        /// instead of constructing a half-initialized form.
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
                throw new StationStartupFailedException(
                    "PL2303 USB Serial Port not found; cannot start F620 station in Release mode.");
#endif
            }
            return new ModbusTransport(targetPortName);
        }
    }
}
