using System;
using System.Threading;
using System.Windows.Forms;
using System.Threading.Tasks;
using SDK_Log_Capture_Tool.ATEQ;
using SDK_Log_Capture_Tool.SFIS;
using SDK_Log_Capture_Tool.ModbusTcp;
using System.Text;

namespace SDK_Log_Capture_Tool
{
    /// <summary>
    /// Which station this executable instance is configured for. Drives the
    /// constructor-time selection of the SFIS service, the per-station log
    /// path, the active TabPage, and station-specific resource initialization
    /// (AteqStatusMonitor for F620, PressureReader for N2Filler).
    /// </summary>
    public enum StationType
    {
        F620,
        WaterBath,
        N2Filler,
    }

    /// <summary>
    /// Centralizes per-station defaults (display label, log-file prefix,
    /// default SFIS service factory) so the Form does not hardcode
    /// station-specific strings or service construction.
    /// </summary>
    public static class StationProfiles
    {
        public static string TabTitle(StationType station)
        {
            switch (station)
            {
                case StationType.F620:      return "ATEQ F620";
                case StationType.WaterBath: return "Water Bath";
                case StationType.N2Filler:  return "N\u2082 Filler";
                default:                    return station.ToString();
            }
        }

        public static string LogFilePrefix(StationType station)
        {
            switch (station)
            {
                case StationType.F620:      return "F620";
                case StationType.WaterBath: return "WaterBath";
                case StationType.N2Filler:  return "N2Filler";
                default:                    return "SDK";
            }
        }

        public static ISfisService CreateDefaultSfisService(StationType station)
        {
            switch (station)
            {
                case StationType.F620:      return new WebServiceFunc(new F620_Sfis_Upload_Para());
                case StationType.WaterBath: return new WebServiceFunc(new Water_Sfis_Upload_Para());
                case StationType.N2Filler:  return new WebServiceFunc(new N2_Sfis_Upload_Para());
                default:
                    throw new ArgumentOutOfRangeException(nameof(station), station, "Unknown station type");
            }
        }
    }

    public partial class SDK_Log_Capturer : Form
    {
        private int rosta_target_count = 2; // 未來可改為 N 次
        private int current_rosta_step = 0; // 目前第幾次

        // Active station drives which service / tab / log path is used.
        private readonly StationType _station;
        private readonly ISfisService _sfisService;
        private readonly string logFilePath;

        // Station-conditional resources. Null when the active station does not need them.
        private IAteqModbusTransport _transport;        // F620 only
        private AteqStatusMonitor _monitor;             // F620 only
        private PressureReader _pressureReader;         // N2Filler only

        public SDK_Log_Capturer(IAteqModbusTransport transport,
            StationType station,
            ISfisService sfisService = null)
        {
            InitializeComponent();

            _station = station;
            _sfisService = sfisService ?? StationProfiles.CreateDefaultSfisService(station);
            _transport = transport;
            logFilePath = $"D:\\{StationProfiles.LogFilePrefix(station)}_Log_{DateTime.Now:yyyy_MM_dd}.txt";

            // Re-pin the initial tab to the active station. Designer selected
            // N2_Filler_tabPage (TabIndex=2) by default; override here.
            switch (station)
            {
                case StationType.F620:      tabControl.SelectedTab = ATEQ_F620_TabPage; break;
                case StationType.WaterBath: tabControl.SelectedTab = Water_Bath_tabPage; break;
                case StationType.N2Filler:  tabControl.SelectedTab = N2_Filler_tabPage; break;
                default:                    tabControl.SelectedTab = ATEQ_F620_TabPage; break;
            }

            this.Load += SDK_Log_Capturer_Load;
        }

        private async void SDK_Log_Capturer_Load(object sender, EventArgs e)
        {
            this.Load -= SDK_Log_Capturer_Load;

            await InitializeAsync(_transport);
        }

        private async Task InitializeAsync(IAteqModbusTransport transport, CancellationToken token = default)
        {
            string stationLabel = StationProfiles.TabTitle(_station);
            try
            {
                if (_station == StationType.F620)
                {
                    if (transport == null)
                        throw new InvalidOperationException("ATEQ F620 transport is required for the F620 station.");
                    _monitor = new AteqStatusMonitor(transport);
                    int[] test = transport.ReadHoldingRegisters(0, 1);
                }
                Console.WriteLine($"{stationLabel} connection success.");

                if (_station == StationType.N2Filler)
                {
                    _pressureReader = new PressureReader("192.168.1.2");
                }

                Console.WriteLine($"Default logFilePath is '{logFilePath}'");
                // ===============================
                //    Keep trying LoginAsync(1)
                // ===============================
                SfisResult loginResult;
                var logoutResult = await _sfisService.LoginAsync(2); // Logout
                Console.WriteLine($"Force logout previous session: {(logoutResult.IsSuccess ? "OK" : "No session or failed")}");

                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    loginResult = await _sfisService.LoginAsync(1); // Login
                    if (loginResult.IsSuccess)
                        break;

                    await Task.Delay(1500, token);
                }

                ShowResult(true, "SFIS Login",
                           $"Login successful: {loginResult.Response} as device {_sfisService.GetDevice()}.");
            }
            catch (OperationCanceledException)
            {
                ShowResult(false, "Operation Canceled", "Login process was canceled.");
                _monitor = null;
            }
            catch (Exception ex)
            {
                ShowResult(false, $"{stationLabel} Connection Failed",
                          $"Unable to connect to {stationLabel} tester! " +
                          "Please confirm that the COM Port is correct.\n\n" +
                          ex.Message);

                _monitor = null;
            }
        }

        private void ShowResult(bool isSuccess, string title, string message, string errorDetail = null)
        {
            string fullMessage = errorDetail == null
                ? message
                : $"{message}\nError: {errorDetail}";

            Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {(isSuccess ? "OK" : "NG")} {title}: {fullMessage}");

            if (this.IsHandleCreated && !this.IsDisposed)
            {
                this.BeginInvoke((Action)(() =>
                {
                    MessageBox.Show(this, fullMessage, title,
                        MessageBoxButtons.OK,
                        isSuccess ? MessageBoxIcon.Information : MessageBoxIcon.Error);
                }));
            }
        }

        private void is_manual_CheckedChanged(object sender, EventArgs e)
        {
            if (is_manual.Checked)
            {
                txtProgramNumber.ReadOnly = false;
                txtLeakATEQ.ReadOnly = false;
                txtStatusATEQ.ReadOnly = false;
            }
        }

        private void is_auto_CheckedChanged(object sender, EventArgs e)
        {
            if (is_auto.Checked)
            {
                txtProgramNumber.ReadOnly = true;
                txtLeakATEQ.ReadOnly = true;
                txtStatusATEQ.ReadOnly = true;
                txtProgramNumber.Clear();
                txtLeakATEQ.Clear();
                txtStatusATEQ.Clear();
            }
        }

        private void IsRosta_Checked(object sender, EventArgs e)
        {
            if (check_isRosta.Checked && string.IsNullOrEmpty(txtISNATEQ.Text))
            {
                MessageBox.Show("請先掃描或輸入 ISN 碼！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                check_isRosta.CheckedChanged -= IsRosta_Checked;
                check_isRosta.Checked = false;
                check_isRosta.CheckedChanged += IsRosta_Checked;

                txtISNATEQ.Focus();
                return;
            }

            if (!check_isRosta.Checked)
            {
                current_rosta_step = 0;
            }

            RefreshControlState();
        }

        private void RefreshControlState()
        {
            bool hasISN = !string.IsNullOrEmpty(txtISNATEQ.Text);
            
            check_isRosta.Enabled = hasISN;

            if (!check_isRosta.Checked)
            {
                btn_Rosta_Fetch.Visible = false;
                btn_upload_SFIS.Visible = true;
                btn_upload_SFIS.Enabled = hasISN;
                return;
            }

            bool isDataValid = CheckInputDataValid(); // 封裝您的 txtXXXX.Text 檢查

            if (current_rosta_step < rosta_target_count)
            {
                btn_Rosta_Fetch.Visible = true;
                btn_Rosta_Fetch.Enabled = isDataValid; // 只有資料齊全才能按 Fetch
                btn_upload_SFIS.Visible = false;
            }
            else
            {
                btn_Rosta_Fetch.Visible = false;
                btn_upload_SFIS.Visible = true;
                btn_upload_SFIS.Enabled = true;
            }
        }

        private bool CheckInputDataValid()
        {
            return !string.IsNullOrEmpty(txtISNATEQ.Text) &&
                   !string.IsNullOrEmpty(txtProgramNumber.Text) &&
                   !string.IsNullOrEmpty(txtLeakATEQ.Text) &&
                   !string.IsNullOrEmpty(txtStatusATEQ.Text);
        }

        private void btn_Rosta_Fetch_Click(object sender, EventArgs e)
        {
            AteqResult result = null;
            if (!_monitor.TryGetResult(out result))
            {
                ShowResult(false, "Error", "無法取得 ATEQ 測量數值。");
                return;
            }

            result.UpdateParameters();

            try
            {
                txtProgramNumber.Text = result.ProgramID;
                txtLeakATEQ.Text = result.Parameters["LeakRate"].ToString("F3");
                txtStatusATEQ.Text = result.Status;

                current_rosta_step++;

                // 3. 執行您的資料暫存邏輯 (例如存入 List)
                // StoreResultToTemp(result); 

                if (current_rosta_step < rosta_target_count)
                {
                    ShowResult(true, "Progress", $"第 {current_rosta_step} 次數值已暫存，請進行下一次測量。");
                }
                else
                {
                    ShowResult(true, "Finished", "所有測量已完成，請點擊上傳。");
                }

                RefreshControlState();
            }
            catch (Exception ex)
            {
                txtLeakATEQ.Text = "0";
                Console.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex.ToString()}");
            }
        }

        private void TabControl_Selecting(object sender, TabControlCancelEventArgs e)
        {
            TabPage activeTab = ATEQ_F620_TabPage;
            switch (_station)
            {
                case StationType.F620:      activeTab = ATEQ_F620_TabPage; break;
                case StationType.WaterBath: activeTab = Water_Bath_tabPage; break;
                case StationType.N2Filler:  activeTab = N2_Filler_tabPage; break;
            }
            if (e.TabPage != activeTab)
            {
                e.Cancel = true;
            }
        }

        #region ATEQ F620 SFIS Upload
        private void F620_UploadSFIS_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = txtISNATEQ.Text.Trim();
                if (string.IsNullOrEmpty(isn))
                    return;

                string startTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                string programID = txtProgramNumber.Text.Trim();
                string leak = txtLeakATEQ.Text.Trim();
                string status = txtStatusATEQ.Text.Trim();
                string sfisStatus = status.Equals("PASS", StringComparison.OrdinalIgnoreCase)
                                    ? "1"
                                    : "0";

                // Step 1: Check Route
                var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                if (!chkResult.IsSuccess)
                {
                    ShowResult(false, "Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                    dgvFIFOATEQ.Rows.Insert(0, isn, startTime, programID, leak, status, "Check Route Failed");
                    dgvFIFOATEQ.ClearSelection();
                    dgvFIFOATEQ.Rows[0].Selected = true;
                    dgvFIFOATEQ.CurrentCell = dgvFIFOATEQ.Rows[0].Cells[0];
                    dgvFIFOATEQ.FirstDisplayedScrollingRowIndex = 0;
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, {programID}, {leak}, {status}, Check Route Failed" + Environment.NewLine
                    );
                    return;
                }
                ShowResult(true, "Check Route Success", chkResult.Response);

                // Step 2: Upload Result
                StringBuilder pDataBuilder = new StringBuilder();
                pDataBuilder.Append("\"TEST\", \"STATUS\", \"VALUE\", \"UCL\", \"LCL\"\r\n");
                pDataBuilder.AppendFormat(
                    "\"{0}\", \"{1}\", \"{2}\", \"\", \"\"\r\n",
                    programID,
                    sfisStatus,
                    leak
                );
                string pData = pDataBuilder.ToString();
                SfisResult uploadResult = _sfisService.UploadResult(isn, pData);
                ShowResult(uploadResult.IsSuccess,
                           uploadResult.IsSuccess ? "Upload Successful" : "Upload Failed",
                           uploadResult.Response,
                           uploadResult.ErrorMessage);

                dgvFIFOATEQ.Rows.Add(isn, startTime, programID, leak, status, uploadResult.IsSuccess ? "Upload Success" : "Upload Failed");
                System.IO.File.AppendAllText(
                    logFilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, {startTime}, {programID}, {leak}, {status}, {uploadResult.IsSuccess}" + Environment.NewLine
                );
                btn_upload_SFIS.Enabled = false;
            }
            catch (Exception ex)
            {
                ShowResult(false, "Unexpected Error", ex.Message);
            }
            finally
            {
                ClearInputFields();
                txtISNATEQ.Focus();
            }
        }

        private void ClearInputFields()
        {
            txtISNATEQ.Clear();
            txtProgramNumber.Clear();
            txtLeakATEQ.Clear();
            txtStatusATEQ.Clear();
        }

        private void txtISNATEQ_KeyDown(object sender, KeyEventArgs e)
        {
            // The logic is only executed when Enter (the end-of-scan symbol) is pressed.
            if (e.KeyCode != Keys.Enter) return;
            CheckF620TextBoxes(sender, e);
            e.Handled = true;
        }

        private void txtISNATEQ_TextChanged(object sender, EventArgs e)
        {
            RefreshControlState();
        }

        private void CheckF620TextBoxes(object sender, EventArgs e)
        {
            AteqResult result = null;
            bool allFilled = !string.IsNullOrEmpty(txtISNATEQ.Text) &&
                     !string.IsNullOrEmpty(txtProgramNumber.Text) &&
                     //!string.IsNullOrEmpty(txtPressureATEQ.Text) &&
                     !string.IsNullOrEmpty(txtLeakATEQ.Text) &&
                     !string.IsNullOrEmpty(txtStatusATEQ.Text);
            btn_upload_SFIS.Enabled = allFilled;
            try
            {
                if (!is_auto.Checked || string.IsNullOrEmpty(txtISNATEQ.Text))
                {
                    return;
                }
#if DEBUG
                var r = new Random();
                result = new AteqResult
                {
                    ProgramID = "Pr 006",
                    Pressure = r.NextDouble() * 5.0,
                    LeakRate = r.NextDouble() * 0.1,
                    Status = "PASS",
                };
#else
                _monitor.TryGetResult(out result);
#endif
                result.UpdateParameters();
                txtProgramNumber.Text = result.ProgramID;
                //txtPressureATEQ.Text = result.Parameters["Pressure"].ToString("F3");
                txtLeakATEQ.Text = result.Parameters["LeakRate"].ToString("F3");
                txtStatusATEQ.Text = result.Status;
            }
            catch (AteqException ex)
            {
                MessageBox.Show($"ATEQ 讀取失敗：{ex.Message}",
                                "ATEQ F620 錯誤",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                txtProgramNumber.Clear();
                //txtPressureATEQ.Clear();
                txtLeakATEQ.Clear();
                txtStatusATEQ.Clear();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Read Failed: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                txtProgramNumber.Clear();
                txtISNATEQ.Clear();
                //txtPressureATEQ.Clear();
                txtLeakATEQ.Clear();
                txtStatusATEQ.Clear();
                return;
            }
        }
        #endregion


        #region Water SFIS Upload
        private void loop1ISNWater_TextChanged(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(txt_loop1ISNWater.Text))
            {
                loop1_STARTTime.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                btn_loop1UploadSFISWater.Enabled = true;
            }
            else
            {
                loop1_STARTTime.Clear();
                btn_loop1UploadSFISWater.Enabled = false;
            }
        }

        private void loop2ISNWater_TextChanged(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(txt_loop2ISNWater.Text))
            {
                loop2_STARTTime.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                btn_loop2UploadSFISWater.Enabled = true;
            }
            else
            {
                loop2_STARTTime.Clear();
                btn_loop2UploadSFISWater.Enabled = false;
            }
        }

        private void loop3ISNWater_TextChanged(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(txt_loop3ISNWater.Text))
            {
                loop3_STARTTime.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                btn_loop3UploadSFISWater.Enabled = true;
            }
            else
            {
                loop3_STARTTime.Clear();
                btn_loop3UploadSFISWater.Enabled = false;
            }
        }

        private void loop4ISNWater_TextChanged(object sender, EventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(txt_loop4ISNWater.Text))
            {
                loop4_STARTTime.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                btn_loop4UploadSFISWater.Enabled = true;
            }
            else
            {
                loop4_STARTTime.Clear();
                btn_loop4UploadSFISWater.Enabled = false;
            }
        }

        private void btn1UploadSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = txt_loop1ISNWater.Text.Trim();
                string startTime = loop1_STARTTime.Text.Trim();
                string endTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss").Trim();
                string tomData = $"startTime:{startTime}|endTime:{endTime}";

                if (!string.IsNullOrEmpty(isn))
                {
                    var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                    if (!chkResult.IsSuccess)
                    {
                        ShowResult(false, "Loop 1 Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                        dataGrid_Water.Rows.Add(isn, "Loop 1", startTime, endTime);
                        System.IO.File.AppendAllText(
                            logFilePath,
                            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 1, {endTime}, Check Route Failed" + Environment.NewLine
                        );
                        txt_loop1ISNWater.Clear();
                        loop1_STARTTime.Clear();
                        btn_loop1UploadSFISWater.Enabled = false;
                        return;
                    }

                    SfisResult uploadResult = _sfisService.UploadResult(isn, tomData);
                    ShowResult(
                        uploadResult.IsSuccess,
                        uploadResult.IsSuccess
                            ? $"Loop 1 Upload Successful: {uploadResult.Response}"
                            : $"Loop 1 Upload Failed: {uploadResult.Response}\nError: {uploadResult.ErrorMessage}",
                        uploadResult.IsSuccess ? "Success" : "Error"
                    );

                    dataGrid_Water.Rows.Add(isn, "Loop 1", startTime, endTime);
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 1, {endTime}, {uploadResult.IsSuccess}" + Environment.NewLine
                    );
                    txt_loop1ISNWater.Clear();
                    loop1_STARTTime.Clear();
                    btn_loop1UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Upexpected error: {ex.Message}", "Error");
            }
        }

        private void btn1ResetSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                //停止上傳SFIS動作
                string isn = txt_loop1ISNWater.Text.Trim();
                if (!string.IsNullOrEmpty(isn))
                {
                    txt_loop1ISNWater.Clear();
                    loop1_STARTTime.Clear();
                    btn_loop1UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception)
            {
            }
        }

        private void btn2UploadSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = txt_loop2ISNWater.Text.Trim();
                string startTime = loop2_STARTTime.Text.Trim();
                string endTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss").Trim();
                string tomData = $"startTime:{startTime}|endTime:{endTime}";

                if (!string.IsNullOrEmpty(isn))
                {
                    var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                    if (!chkResult.IsSuccess)
                    {
                        ShowResult(false, "Loop 2 Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                        dataGrid_Water.Rows.Add(isn, "Loop 2", startTime, endTime);
                        System.IO.File.AppendAllText(
                            logFilePath,
                            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 2, {endTime}, Check Route Failed" + Environment.NewLine
                        );
                        txt_loop1ISNWater.Clear();
                        loop1_STARTTime.Clear();
                        btn_loop1UploadSFISWater.Enabled = false;
                        return;
                    }

                    SfisResult uploadResult = _sfisService.UploadResult(isn, tomData);
                    ShowResult(
                        uploadResult.IsSuccess,
                        uploadResult.IsSuccess
                            ? $"Loop 2 Upload Successful: {uploadResult.Response}"
                            : $"Loop 2 Upload Failed: {uploadResult.Response}\nError: {uploadResult.ErrorMessage}",
                        uploadResult.IsSuccess ? "Success" : "Error"
                    );

                    dataGrid_Water.Rows.Add(isn, "Loop 2", startTime, endTime);
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 2, {endTime}, {uploadResult.IsSuccess}" + Environment.NewLine
                    );
                    txt_loop1ISNWater.Clear();
                    loop1_STARTTime.Clear();
                    btn_loop1UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Upexpected error: {ex.Message}", "Error");
            }
        }

        private void btn2ResetSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                //停止上傳SFIS動作
                string isn = txt_loop2ISNWater.Text.Trim();
                if (!string.IsNullOrEmpty(isn))
                {
                    txt_loop2ISNWater.Clear();
                    loop2_STARTTime.Clear();
                    btn_loop2UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception)
            {
            }
        }

        private void btn3UploadSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = txt_loop3ISNWater.Text.Trim();
                string startTime = loop3_STARTTime.Text.Trim();
                string endTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss").Trim();
                string tomData = $"startTime:{startTime}|endTime:{endTime}";

                if (!string.IsNullOrEmpty(isn))
                {
                    var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                    if (!chkResult.IsSuccess)
                    {
                        ShowResult(false, "Loop 3 Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                        dataGrid_Water.Rows.Add(isn, "Loop 3", startTime, endTime);
                        System.IO.File.AppendAllText(
                            logFilePath,
                            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 3, {endTime}, Check Route Failed" + Environment.NewLine
                        );
                        txt_loop1ISNWater.Clear();
                        loop1_STARTTime.Clear();
                        btn_loop1UploadSFISWater.Enabled = false;
                        return;
                    }

                    SfisResult uploadResult = _sfisService.UploadResult(isn, tomData);
                    ShowResult(
                        uploadResult.IsSuccess,
                        uploadResult.IsSuccess
                            ? $"Loop 3 Upload Successful: {uploadResult.Response}"
                            : $"Loop 3 Upload Failed: {uploadResult.Response}\nError: {uploadResult.ErrorMessage}",
                        uploadResult.IsSuccess ? "Success" : "Error"
                    );

                    dataGrid_Water.Rows.Add(isn, "Loop 3", startTime, endTime);
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 3, {endTime}, {uploadResult.IsSuccess}" + Environment.NewLine
                    );
                    txt_loop1ISNWater.Clear();
                    loop1_STARTTime.Clear();
                    btn_loop1UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Upexpected error: {ex.Message}", "Error");
            }
        }

        private void btn3ResetSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                //停止上傳SFIS動作
                string isn = txt_loop3ISNWater.Text.Trim();
                if (!string.IsNullOrEmpty(isn))
                {
                    txt_loop3ISNWater.Clear();
                    loop3_STARTTime.Clear();
                    btn_loop3UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception)
            {
            }
        }

        private void btn4UploadSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = txt_loop4ISNWater.Text.Trim();
                string startTime = loop4_STARTTime.Text.Trim();
                string endTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss").Trim();
                string tomData = $"startTime:{startTime}|endTime:{endTime}";

                if (!string.IsNullOrEmpty(isn))
                {
                    var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                    if (!chkResult.IsSuccess)
                    {
                        ShowResult(false, "Loop 4 Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                        dataGrid_Water.Rows.Add(isn, "Loop 4", startTime, endTime);
                        System.IO.File.AppendAllText(
                            logFilePath,
                            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 4, {endTime}, Check Route Failed" + Environment.NewLine
                        );
                        txt_loop1ISNWater.Clear();
                        loop1_STARTTime.Clear();
                        btn_loop1UploadSFISWater.Enabled = false;
                        return;
                    }

                    SfisResult uploadResult = _sfisService.UploadResult(isn, tomData);
                    ShowResult(
                        uploadResult.IsSuccess,
                        uploadResult.IsSuccess
                            ? $"Loop 4 Upload Successful: {uploadResult.Response}"
                            : $"Loop 4 Upload Failed: {uploadResult.Response}\nError: {uploadResult.ErrorMessage}",
                        uploadResult.IsSuccess ? "Success" : "Error"
                    );

                    dataGrid_Water.Rows.Add(isn, "Loop 4", startTime, endTime);
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, Loop 4, {endTime}, {uploadResult.IsSuccess}" + Environment.NewLine
                    );
                    txt_loop1ISNWater.Clear();
                    loop1_STARTTime.Clear();
                    btn_loop1UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception ex)
            {
                ShowResult(false, $"Upexpected error: {ex.Message}", "Error");
            }
        }

        private void btn4ResetSFISWater_Click(object sender, EventArgs e)
        {
            try
            {
                //停止上傳SFIS動作
                string isn = txt_loop4ISNWater.Text.Trim();
                if (!string.IsNullOrEmpty(isn))
                {
                    txt_loop4ISNWater.Clear();
                    loop4_STARTTime.Clear();
                    btn_loop4UploadSFISWater.Enabled = false;
                }
            }
            catch (Exception)
            {
            }
        }
        #endregion

        #region N2 Filler SFIS Upload
        private void Allow_N2_Start(object sender, EventArgs e)
        {
            btn_start_N2Filler.Enabled = !string.IsNullOrEmpty(ISN_N2Filler.Text);
        }

        private void Reset_N2_Start(object sender, EventArgs e)
        {
            ISN_N2Filler.Clear();
            N2_txtPressure.Clear();
            N2_testStatus.Clear();
        }

        public void N2_manual_upload_enabled(object sender, EventArgs e)
        {
            if (!btnN2_manual_radio.Checked)
            {
                return;
            }
            btn_N2_upload.Enabled = !string.IsNullOrEmpty(ISN_N2Filler.Text) &&
            !string.IsNullOrEmpty(N2_txtMedium.Text) &&
            !string.IsNullOrEmpty(N2_txtPressure.Text) &&
            !string.IsNullOrEmpty(N2_testStatus.Text);
        }

        private void N2_manual_CheckedChanged(object sender, EventArgs e)
        {
            if (btnN2_manual_radio.Checked)
            {
                N2_txtMedium.ReadOnly = false;
                N2_txtPressure.ReadOnly = false;
                N2_testStatus.ReadOnly = false;
                btn_start_N2Filler.Enabled = false;
            }
            else
            {
                if (!string.IsNullOrEmpty(ISN_N2Filler.Text))
                {
                    btn_start_N2Filler.Enabled = true;
                }
                N2_txtPressure.Clear();
                N2_testStatus.Clear();
                btn_N2_upload.Enabled = false;
            }
        }

        private void N2_fetch_Pressure(object sender, EventArgs e)
        {
            if (btnN2_manual_radio.Checked)
            {
                return;
            }
            var result = _pressureReader.ReadPressure();

            if (result.IsValid)
            {
                ShowResult(true, "Success", $"Product Pressure: {result.Pressure:F4} psi");
                N2_txtPressure.Text = $"{result.Pressure:F4} psi";
                btn_N2_upload.Enabled = true;
            }
            else
            {
                ShowResult(false, "Error", $"Failed to read pressure:{result.ErrorMessage}");
                N2_txtPressure.Text = $"0";
            }
            N2_testStatus.Text = result.IsValid ? "Pass" : "Failed";
        }

        private void N2_UploadSFIS_Click(object sender, EventArgs e)
        {
            try
            {
                string isn = ISN_N2Filler.Text.Trim();
                string startTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss").Trim();
                string medium = N2_txtMedium.Text.Trim();
                string pressure = N2_txtPressure.Text.Trim();
                string modbus = N2_testStatus.Text.Trim();
                string N2Data = $"startTime:{startTime}|Pressure:{pressure}";

                if (!string.IsNullOrEmpty(isn))
                {
                    var chkResult = _sfisService.CheckRouteAsync(isn).Result;
                    if (!chkResult.IsSuccess)
                    {
                        ShowResult(false, "N2 Check Route Failed", chkResult.Response, chkResult.ErrorMessage);
                        N2filler_GridView.Rows.Add(isn, startTime, pressure, modbus, chkResult.IsSuccess);
                        System.IO.File.AppendAllText(
                            logFilePath,
                            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, {pressure}, Check Route Failed" + Environment.NewLine
                        );
                        ISN_N2Filler.Clear();
                        N2_txtPressure.Clear();
                        N2_testStatus.Clear();
                        btn_N2_upload.Enabled = false;
                        return;
                    }

                    SfisResult uploadResult = _sfisService.UploadResult(isn, N2Data);
                    ShowResult(
                        uploadResult.IsSuccess,
                        uploadResult.IsSuccess
                            ? $"Upload Successful: {uploadResult.Response}"
                            : $"Upload Failed: {uploadResult.Response}\nError: {uploadResult.ErrorMessage}",
                        uploadResult.IsSuccess ? "Success" : "Error"
                    );

                    N2filler_GridView.Rows.Add(isn, startTime, pressure, modbus, uploadResult.IsSuccess);
                    System.IO.File.AppendAllText(
                        logFilePath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}, {isn}, {pressure}, {uploadResult.IsSuccess}" + Environment.NewLine
                    );
                    ISN_N2Filler.Clear();
                    N2_txtPressure.Clear();
                    N2_testStatus.Clear();
                    btn_N2_upload.Enabled = false;
                }
            }
            catch (Exception)
            {
            }
        }
        #endregion

        private async void Form1_FormClosing(object sender, FormClosingEventArgs e)
        {
            await _sfisService.LoginAsync(2);
        }
    }
}