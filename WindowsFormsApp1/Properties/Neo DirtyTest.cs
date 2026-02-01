using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Linq;

using WinColor = System.Drawing.Color;
using ScottColor = ScottPlot.Color;
using WinFont = System.Drawing.Font;
using WinFontStyle = System.Drawing.FontStyle;

namespace WindowsFormsApp1
{
    public partial class Form1 : Form
    {
        private ScottPlot.Plottables.Scatter scatter;
        private List<double> xData = new List<double>();
        private List<double> yData = new List<double>();
        private bool isStopping = false;
        private bool isRunning = false;
        private Timer ledTimer = new Timer();
        private int colorPhase = 0;

        [DllImport("Kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        static extern bool DeviceIoControl(SafeFileHandle hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize, IntPtr lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);
        const uint FSCTL_SET_SPARSE = 0x000900C4;

        public Form1()
        {
            InitializeComponent();

            this.MinimumSize = new Size(950, 600);

            // [레이아웃 안전장치] 그래프 높이 자동 계산
            int bottomPanelTop = groupBox1.Top;
            if (checkBoxRandom.Top < bottomPanelTop) bottomPanelTop = checkBoxRandom.Top;

            formsPlot1.Location = new Point(12, 12);
            formsPlot1.Width = this.ClientSize.Width - 24;
            formsPlot1.Height = bottomPanelTop - 20; // 버튼들 위 20px에서 멈춤
            formsPlot1.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

            // 하단 컨트롤 앵커 고정
            Control[] bottomControls = {
                groupBox1, groupBox2, checkBoxRandom,
                label1, label2, label3, label4,
                button1, button2, buttonSaveGraph,
                comboBox1, comboBoxBlockSize, numericUpDown1, comboBoxUnit,
                radioManual, radioall, radioButtonRead, radioButtonWrite
            };

            foreach (Control ctrl in bottomControls)
            {
                if (ctrl != null) ctrl.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            }

            ConnectStopButton();
            SetupLEDLabel();
        }

        private void ConnectStopButton()
        {
            Control[] stopButtons = this.Controls.Find("buttonStop", true);
            if (stopButtons.Length > 0) ((Button)stopButtons[0]).Click += ButtonStop_Click;
            Control[] btn2 = this.Controls.Find("button2", true);
            if (btn2.Length > 0) ((Button)btn2[0]).Click += ButtonStop_Click;
        }

        private void ButtonStop_Click(object sender, EventArgs e)
        {
            if (isRunning) { isStopping = true; if (label1 != null) label1.Text = "⛔ 중지 요청됨..."; }
        }

        private void SetupLEDLabel()
        {
            // [위치 수정] 로고를 '그래프 저장' 버튼 바로 아래로 이동
            if (label4 != null && buttonSaveGraph != null)
            {
                label4.Text = "Developed by\r\n무기를ㅡ접자 & Gemini";
                label4.TextAlign = System.Drawing.ContentAlignment.MiddleLeft; // 왼쪽 정렬
                label4.Font = new WinFont("Segoe UI", 9, WinFontStyle.Bold);
                label4.AutoSize = true;

                // [핵심] 버튼의 왼쪽(Left) 라인에 맞추고, 버튼 바닥(Bottom)에서 5px 아래로
                label4.Location = new Point(buttonSaveGraph.Left, buttonSaveGraph.Bottom + 5);

                // 버튼과 운명을 함께 하도록 앵커 설정
                label4.Anchor = AnchorStyles.Bottom | AnchorStyles.Left;
            }

            ledTimer.Interval = 100; ledTimer.Tick += (s, e) => {
                if (label4 == null) return;
                colorPhase = (colorPhase + 1) % 4;
                label4.ForeColor = (colorPhase == 0) ? WinColor.DeepSkyBlue : (colorPhase == 2) ? WinColor.Blue : WinColor.DodgerBlue;
            };
            ledTimer.Start();
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            this.Text = "Serira (세리라) - Professional Storage Benchmark v1.0";

            comboBox1.Items.Clear();
            foreach (DriveInfo drive in DriveInfo.GetDrives()) { if (drive.IsReady) comboBox1.Items.Add($"{drive.VolumeLabel} ({drive.Name})"); }

            if (comboBoxUnit.Items.Count == 0) { comboBoxUnit.Items.Add("GB"); comboBoxUnit.Items.Add("MB"); }
            comboBoxUnit.SelectedIndex = 0;

            if (comboBoxBlockSize != null)
            {
                comboBoxBlockSize.Items.Clear();
                comboBoxBlockSize.DropDownStyle = ComboBoxStyle.DropDown;
                comboBoxBlockSize.Items.AddRange(new object[] {
                    "Auto (기본)", "4KB (IOPS)", "1MB", "2MB", "4MB", "8MB", "16MB", "32MB", "64MB"
                });
                comboBoxBlockSize.SelectedIndex = 0;
            }

            radioall_CheckedChanged(null, null);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            if (isRunning) return;
            if (comboBox1.SelectedItem == null) { MessageBox.Show("드라이브를 선택해주세요!"); return; }

            bool isReadMode = (radioButtonRead != null && radioButtonRead.Checked);
            bool isRandomMode = checkBoxRandom != null && checkBoxRandom.Checked;
            bool isAllMode = (radioall != null && radioall.Checked);

            isRunning = true; isStopping = false;

            button1.Enabled = false; groupBox1.Enabled = false; groupBox2.Enabled = false;
            if (comboBoxBlockSize != null) comboBoxBlockSize.Enabled = false;

            xData.Clear(); yData.Clear(); formsPlot1.Plot.Clear();
            formsPlot1.Plot.Axes.SetLimits(left: 0, bottom: 0);

            string selectedDrive = comboBox1.SelectedItem.ToString();
            string driveLetter = selectedDrive.Substring(selectedDrive.LastIndexOf('(') + 1, 1);
            long totalBytes = 0;
            try
            {
                DriveInfo dInfo = new DriveInfo($@"{driveLetter}:\");
                totalBytes = isAllMode ? (isReadMode ? dInfo.TotalSize : dInfo.AvailableFreeSpace - (300 * 1024 * 1024)) : (long)numericUpDown1.Value * (comboBoxUnit.Text == "GB" ? 1024L * 1024 * 1024 : 1024L * 1024);
            }
            catch { isRunning = false; return; }

            int totalMB = (int)(totalBytes / 1024 / 1024);
            string path = isReadMode ? $@"\\.\{driveLetter}:" : Path.Combine($@"{driveLetter}:\", "SeriraTest.bin");

            // 블록 사이즈 파싱
            int bufferSize = 0;
            string selectedBlock = (comboBoxBlockSize != null) ? comboBoxBlockSize.Text.Trim() : "Auto";

            if (selectedBlock.StartsWith("Auto"))
            {
                bufferSize = (totalMB <= 32768) ? 4 * 1024 * 1024 : 32 * 1024 * 1024;
            }
            else if (selectedBlock.Contains("4KB")) bufferSize = 4 * 1024;
            else if (selectedBlock.Contains("1MB")) bufferSize = 1024 * 1024;
            else if (selectedBlock.Contains("2MB")) bufferSize = 2 * 1024 * 1024;
            else if (selectedBlock.Contains("4MB")) bufferSize = 4 * 1024 * 1024;
            else if (selectedBlock.Contains("8MB")) bufferSize = 8 * 1024 * 1024;
            else if (selectedBlock.Contains("16MB")) bufferSize = 16 * 1024 * 1024;
            else if (selectedBlock.Contains("32MB")) bufferSize = 32 * 1024 * 1024;
            else if (selectedBlock.Contains("64MB")) bufferSize = 64 * 1024 * 1024;
            else
            {
                string cleanStr = new String(selectedBlock.Where(Char.IsDigit).ToArray());
                if (int.TryParse(cleanStr, out int customMB))
                {
                    if (customMB < 1) customMB = 1;
                    if (customMB > 256) customMB = 256;
                    bufferSize = customMB * 1024 * 1024;
                }
                else
                {
                    bufferSize = 4 * 1024 * 1024;
                    MessageBox.Show($"입력값을 이해할 수 없어 4MB로 설정합니다.");
                }
            }

            byte[] buffer = new byte[bufferSize];
            Stopwatch sw = new Stopwatch(); Random rnd = new Random();

            byte r = (byte)rnd.Next(60, 190);
            byte g = (byte)rnd.Next(60, 190);
            byte b = (byte)rnd.Next(60, 190);

            string modeStr = isReadMode ? "Raw Read" : "Write";
            string typeStr = isRandomMode ? "Random" : "Sequential";
            string blockSizeLabel = (bufferSize < 1024 * 1024) ? $"{bufferSize / 1024}KB" : $"{bufferSize / 1024 / 1024}MB";

            formsPlot1.Plot.Title($"Serira: {typeStr} {modeStr} (Block: {blockSizeLabel})");
            formsPlot1.Plot.XLabel("Capacity (MB)");
            formsPlot1.Plot.YLabel("Speed (MB/s)");

            scatter = formsPlot1.Plot.Add.Scatter(xData, yData);
            scatter.MarkerColor = new ScottColor(r, g, b, 180);
            scatter.LineColor = new ScottColor(r, g, b, 40);
            scatter.MarkerSize = (bufferSize <= 4096) ? 2 : 5;
            scatter.LineWidth = 1;

            try
            {
                FileStream fs = isReadMode ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, bufferSize, FileOptions.WriteThrough)
                                           : new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, FileOptions.WriteThrough);
                if (!isReadMode && isRandomMode)
                {
                    uint outB; DeviceIoControl(fs.SafeFileHandle, FSCTL_SET_SPARSE, IntPtr.Zero, 0, IntPtr.Zero, 0, out outB, IntPtr.Zero);
                    fs.SetLength(totalBytes); rnd.NextBytes(buffer);
                }
                else if (!isReadMode) Array.Clear(buffer, 0, buffer.Length);

                using (fs)
                {
                    int loops = (int)(totalBytes / bufferSize);
                    for (int i = 0; i < loops; i++)
                    {
                        if (isStopping) break;

                        if (isRandomMode) fs.Seek((long)(rnd.NextDouble() * (totalBytes / bufferSize)) * bufferSize, SeekOrigin.Begin);

                        sw.Restart();
                        if (isReadMode) fs.Read(buffer, 0, buffer.Length); else fs.Write(buffer, 0, buffer.Length);
                        sw.Stop();

                        double mb = (i + 1) * (bufferSize / 1024.0 / 1024.0);
                        double spd = (bufferSize / 1024.0 / 1024.0) / sw.Elapsed.TotalSeconds;

                        xData.Add(mb);
                        yData.Add(spd);

                        label1.Text = $"진행: {mb:F0}/{totalMB} MB | {spd:F0} MB/s";

                        int refreshRate = 10;
                        if (bufferSize <= 4 * 1024 * 1024) refreshRate = 50;
                        if (bufferSize <= 4096) refreshRate = 500;

                        if (i % refreshRate == 0 || i == loops - 1)
                        {
                            formsPlot1.Plot.Axes.AutoScale();
                            formsPlot1.Plot.Axes.SetLimits(left: 0, bottom: 0);
                            formsPlot1.Refresh();
                        }
                        Application.DoEvents();
                    }
                }
                if (!isReadMode && File.Exists(path)) File.Delete(path);

                double avgSpeed = (yData.Count > 0) ? yData.Average() : 0;
                string endMsg = isStopping ? "테스트 중지됨" : "테스트 완료!";

                MessageBox.Show($"{endMsg}\n\n[Serira Result]\n평균 속도: {avgSpeed:F2} MB/s\n블록 크기: {blockSizeLabel}", "Serira Benchmark");
            }
            catch (Exception ex) { MessageBox.Show("에러: " + ex.Message); }
            finally
            {
                isRunning = false;
                button1.Enabled = true; groupBox1.Enabled = true; groupBox2.Enabled = true;
                if (comboBoxBlockSize != null) comboBoxBlockSize.Enabled = true;
                radioall_CheckedChanged(null, null); label1.Text = "대기 중...";
            }
        }

        private void radioall_CheckedChanged(object sender, EventArgs e)
        {
            bool isAll = radioall != null && radioall.Checked;
            if (numericUpDown1 != null) numericUpDown1.Enabled = !isAll;
            if (comboBoxUnit != null) comboBoxUnit.Enabled = !isAll;
        }

        private void buttonSaveGraph_Click(object sender, EventArgs e)
        {
            SaveFileDialog s = new SaveFileDialog { Filter = "PNG|*.png", FileName = $"Serira_Result_{DateTime.Now:HHmmss}.png" };
            if (s.ShowDialog() == DialogResult.OK) { formsPlot1.Plot.SavePng(s.FileName, 1920, 1080); MessageBox.Show("고화질로 저장 완료!"); }
        }

        private void radioButtonRead_CheckedChanged(object sender, EventArgs e)
        {
            if (checkBoxRandom != null) checkBoxRandom.Text = radioButtonRead.Checked ? "랜덤 읽기" : "랜덤 쓰기";
        }

        // 껍데기 함수들
        private void button2_Click(object sender, EventArgs e) => ButtonStop_Click(sender, e);
        private void formsPlot1_Load(object sender, EventArgs e) { }
        private void label4_Click(object sender, EventArgs e) { }
        private void numericUpDown1_ValueChanged(object sender, EventArgs e) { }
        private void radioButtonWrite_CheckedChanged(object sender, EventArgs e) { }
        private void comboBoxUnit_SelectedIndexChanged(object sender, EventArgs e) { }
        private void groupBox2_Enter(object sender, EventArgs e) { }
        private void label3_Click(object sender, EventArgs e) { }
    }
}