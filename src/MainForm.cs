using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AvMuxer
{
    internal sealed class MainForm : Form
    {
        public static MainForm Current;

        private readonly AppConfig _config;
        private readonly Queue<string> _queue = new Queue<string>();
        private readonly List<string> _startupFiles = new List<string>();
        private readonly JobRunner _runner;

        private TableLayoutPanel _root;
        private Panel _headerPanel;
        private TableLayoutPanel _statusPanel;
        private Panel _logPanel;
        private DropZone _dropZone;
        private Label _titleLabel;
        private Label _subtitleLabel;
        private Label _versionLabel;
        private Label _statusLabel;
        private Label _percentLabel;
        private FlatBar _bar;
        private RichTextBox _logBox;
        private Button _openButton;
        private Button _stopButton;
        private Button _pickButton;
        private Panel _footer;
        private FlowLayoutPanel _actions;

        private bool _busy;
        private bool _prompting;
        private bool _layoutScaled;
        private volatile bool _cancelRequested;
        private string _currentPath;
        private string _lastOutput;

        public MainForm(AppConfig config, string[] initialFiles)
        {
            _config = config;
            Current = this;

            Text = "音视频合成器";
            ClientSize = new Size(860, 620);
            MinimumSize = new Size(720, 560);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.Background;
            Font = Theme.CreateFont(9f);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            AllowDrop = true;

            try
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            BuildInterface();

            if (initialFiles != null)
            {
                _startupFiles.AddRange(initialFiles);
            }

            _runner = new JobRunner(config, AppendLog, SetStage, SetProgress, ChooseTracks);

            DragEnter += OnFormDragEnter;
            DragDrop += OnFormDragDrop;
            FormClosing += OnFormClosing;
        }

        private void BuildInterface()
        {
            _root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Background,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(26, 18, 26, 16)
            };
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 62f));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 164f));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56f));
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52f));
            Controls.Add(_root);

            // 标题区
            _headerPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background, Margin = new Padding(0) };
            _titleLabel = new Label
            {
                Text = "音视频合成器",
                Font = Theme.CreateFont(18f, FontStyle.Bold),
                ForeColor = Theme.Text,
                AutoSize = true,
                Location = new Point(0, 0),
                BackColor = Theme.Background
            };
            _subtitleLabel = new Label
            {
                Text = "拖入音视频文件；完整视频可拆分/选轨，再与其他音视频合并",
                Font = Theme.CreateFont(9f),
                ForeColor = Theme.Muted,
                AutoSize = true,
                Location = new Point(2, 38),
                BackColor = Theme.Background
            };
            _headerPanel.Controls.Add(_titleLabel);
            _headerPanel.Controls.Add(_subtitleLabel);
            _root.Controls.Add(_headerPanel, 0, 0);

            // 拖拽区
            _dropZone = new DropZone { Dock = DockStyle.Fill, Margin = new Padding(0, 10, 0, 0) };
            _dropZone.BrowseRequested += delegate { PickFiles(); };
            _dropZone.DropFiles += delegate(object sender, FilesEventArgs e) { EnqueueFiles(e.Files); };
            _root.Controls.Add(_dropZone, 0, 1);

            // 状态区
            _statusPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Background,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0, 10, 0, 0)
            };
            _statusPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _statusPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 64f));
            _statusPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34f));
            _statusPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 10f));

            _statusLabel = new Label
            {
                Text = "等待文件…",
                ForeColor = Theme.Muted,
                BackColor = Theme.Background,
                Font = Theme.CreateFont(10f),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0)
            };

            _percentLabel = new Label
            {
                Text = string.Empty,
                ForeColor = Theme.Muted,
                BackColor = Theme.Background,
                Font = Theme.CreateFont(9f),
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleRight,
                Margin = new Padding(0)
            };

            _bar = new FlatBar { Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 0) };

            _statusPanel.Controls.Add(_statusLabel, 0, 0);
            _statusPanel.Controls.Add(_percentLabel, 1, 0);
            _statusPanel.Controls.Add(_bar, 0, 1);
            _statusPanel.SetColumnSpan(_bar, 2);
            _root.Controls.Add(_statusPanel, 0, 2);

            // 日志区
            _logPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Surface,
                Padding = new Padding(14, 10, 10, 10),
                Margin = new Padding(0, 8, 0, 0)
            };

            _logBox = new RichTextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                BackColor = Theme.Surface,
                ForeColor = Theme.Text,
                Font = Theme.CreateFont(9.5f),
                ReadOnly = true,
                DetectUrls = false,
                ScrollBars = RichTextBoxScrollBars.ForcedVertical,
                WordWrap = true,
                TabStop = false
            };
            _logPanel.Controls.Add(_logBox);
            _root.Controls.Add(_logPanel, 0, 3);

            // 底部操作区
            _footer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Theme.Background,
                Margin = new Padding(0, 10, 0, 0)
            };

            _versionLabel = new Label
            {
                Text = "v" + Util.AppVersion + "  ·  依赖 ffmpeg / ffprobe",
                Font = Theme.CreateFont(8.5f),
                ForeColor = Color.FromArgb(108, 116, 132),
                AutoSize = true,
                Location = new Point(2, 22),
                BackColor = Theme.Background
            };

            _pickButton = Theme.CreateButton("选择文件…", true);
            _pickButton.Click += delegate { PickFiles(); };

            _stopButton = Theme.CreateButton("停止", false);
            _stopButton.Visible = false;
            _stopButton.Click += delegate { RequestStop(); };

            _openButton = Theme.CreateButton("打开输出文件夹", false);
            _openButton.Enabled = false;
            _openButton.Click += delegate { OpenOutputFolder(); };

            _actions = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = System.Windows.Forms.AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                BackColor = Theme.Background,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };
            _pickButton.Margin = new Padding(8, 0, 0, 0);
            _stopButton.Margin = new Padding(8, 0, 0, 0);
            _openButton.Margin = new Padding(8, 0, 0, 0);

            _actions.Controls.Add(_pickButton);
            _actions.Controls.Add(_stopButton);
            _actions.Controls.Add(_openButton);

            _footer.Controls.Add(_versionLabel);
            _footer.Controls.Add(_actions);
            _footer.Resize += delegate
            {
                _actions.Left = _footer.Width - _actions.Width;
                _actions.Top = (_footer.Height - _actions.Height) / 2;
            };

            _root.Controls.Add(_footer, 0, 4);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(Handle);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            ApplyDpiScale();
            FitToWorkingArea();

            AppendLog(LogLevel.Detail, "就绪。拖入文件，或直接把文件拖到程序图标上。");
            AppendLog(LogLevel.Detail, "无后缀、后缀不对的文件会按内容识别；完整视频会打开轨道选择框，可拆分或改配其他轨道。");
            string ffmpeg = FfmpegLocator.Find(_config);
            if (ffmpeg != null)
            {
                AppendLog(LogLevel.Detail, "ffmpeg：" + ffmpeg);
            }
            else
            {
                AppendLog(LogLevel.Warn, "没有找到 ffmpeg，第一次处理时会提示你选择。");
            }

            if (_startupFiles.Count > 0)
            {
                string[] files = _startupFiles.ToArray();
                _startupFiles.Clear();
                EnqueueFiles(files);
            }
        }

        /// <summary>
        /// 高 DPI 下手动缩放：AutoScaleMode.Dpi 不会缩放 TableLayout 的固定行高，
        /// 因此统一按 96 DPI 设计，再乘以实际 DPI 比例。
        /// </summary>
        private void ApplyDpiScale()
        {
            if (_layoutScaled)
            {
                return;
            }

            _layoutScaled = true;

            float scale = 1f;
            try
            {
                using (Graphics g = CreateGraphics())
                {
                    scale = g.DpiX / 96f;
                }
            }
            catch
            {
            }

            if (scale < 0.9f)
            {
                scale = 1f;
            }

            if (Math.Abs(scale - 1f) < 0.01f)
            {
                return;
            }

            SuspendLayout();

            MinimumSize = new Size((int)Math.Round(720 * scale), (int)Math.Round(560 * scale));
            ClientSize = new Size((int)Math.Round(860 * scale), (int)Math.Round(620 * scale));

            _root.Padding = new Padding(
                (int)Math.Round(26 * scale),
                (int)Math.Round(18 * scale),
                (int)Math.Round(26 * scale),
                (int)Math.Round(16 * scale));
            _root.RowStyles[0].Height = 62f * scale;
            _root.RowStyles[1].Height = 164f * scale;
            _root.RowStyles[2].Height = 56f * scale;
            _root.RowStyles[4].Height = 52f * scale;

            _dropZone.Margin = new Padding(0, (int)Math.Round(10 * scale), 0, 0);
            _subtitleLabel.Location = new Point((int)Math.Round(2 * scale), (int)Math.Round(38 * scale));
            _versionLabel.Location = new Point((int)Math.Round(2 * scale), (int)Math.Round(22 * scale));

            _statusPanel.Margin = new Padding(0, (int)Math.Round(10 * scale), 0, 0);
            _statusPanel.RowStyles[0].Height = 34f * scale;
            _statusPanel.RowStyles[1].Height = 10f * scale;
            _statusPanel.ColumnStyles[1].Width = 64f * scale;

            _logPanel.Margin = new Padding(0, (int)Math.Round(8 * scale), 0, 0);
            _logPanel.Padding = new Padding(
                (int)Math.Round(14 * scale),
                (int)Math.Round(10 * scale),
                (int)Math.Round(10 * scale),
                (int)Math.Round(10 * scale));

            _footer.Margin = new Padding(0, (int)Math.Round(10 * scale), 0, 0);

            ScaleButton(_pickButton, scale);
            ScaleButton(_stopButton, scale);
            ScaleButton(_openButton, scale);

            _root.ResumeLayout(true);
            _footer.ResumeLayout(true);
            ResumeLayout(true);

            if (_actions != null && _footer != null)
            {
                _actions.Left = _footer.Width - _actions.Width;
                _actions.Top = (_footer.Height - _actions.Height) / 2;
            }
        }

        private static void ScaleButton(Button button, float scale)
        {
            button.Height = (int)Math.Round(36 * scale);
            Size text = TextRenderer.MeasureText(button.Text, button.Font);
            button.Width = text.Width + (int)Math.Round(34 * scale);
        }

        /// <summary>
        /// 高 DPI 下 WinForms 先定位再缩放，窗口会偏出屏幕；这里按工作区重新居中并限高。
        /// </summary>
        private void FitToWorkingArea()
        {
            Rectangle area = Screen.FromControl(this).WorkingArea;
            int width = Math.Min(Width, Math.Max(640, area.Width - 40));
            int height = Math.Min(Height, Math.Max(480, area.Height - 40));

            if (width != Width || height != Height)
            {
                Size = new Size(width, height);
            }

            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }

        public void EnqueueFiles(IEnumerable<string> paths)
        {
            if (IsDisposed)
            {
                return;
            }

            if (!IsHandleCreated)
            {
                if (paths != null)
                {
                    _startupFiles.AddRange(paths);
                }

                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<IEnumerable<string>>(EnqueueFiles), paths);
                }
                catch
                {
                }

                return;
            }

            var added = new List<string>();
            var missing = new List<string>();

            if (paths != null)
            {
                foreach (string raw in paths)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        continue;
                    }

                    string full;
                    try
                    {
                        full = Path.GetFullPath(raw.Trim().Trim('"'));
                    }
                    catch
                    {
                        continue;
                    }

                    if (!File.Exists(full))
                    {
                        missing.Add(full);
                        continue;
                    }

                    if (IsAlreadyQueued(full))
                    {
                        continue;
                    }

                    _queue.Enqueue(full);
                    added.Add(full);
                }
            }

            foreach (string path in missing)
            {
                AppendLog(LogLevel.Error, "找不到文件：" + path);
            }

            if (added.Count == 0)
            {
                if (missing.Count == 0)
                {
                    RestoreToFront();
                }

                return;
            }

            foreach (string path in added)
            {
                AppendLog(LogLevel.Info, "加入队列：" + Path.GetFileName(path));
            }

            RestoreToFront();

            if (!_busy)
            {
                StartNext();
            }
        }

        private bool IsAlreadyQueued(string fullPath)
        {
            if (_currentPath != null && Util.SamePath(_currentPath, fullPath))
            {
                return true;
            }

            foreach (string path in _queue)
            {
                if (Util.SamePath(path, fullPath))
                {
                    return true;
                }
            }

            return false;
        }

        private void StartNext()
        {
            if (_queue.Count == 0)
            {
                _busy = false;
                UpdateBusyState();
                return;
            }

            if (!EnsureFfmpeg())
            {
                return;
            }

            string path = _queue.Dequeue();
            _currentPath = path;
            _busy = true;
            _cancelRequested = false;
            UpdateBusyState();

            _bar.Value = 0;
            _percentLabel.Text = string.Empty;
            SetStatus("正在准备…", Theme.Text);
            AppendLog(LogLevel.Info, "—— 处理 " + Path.GetFileName(path) + " ——");

            Task.Factory.StartNew(delegate
            {
                JobResult result;
                try
                {
                    result = _runner.Run(path, delegate { return _cancelRequested; });
                }
                catch (Exception ex)
                {
                    result = JobResult.Fail("处理异常：" + ex.Message, false);
                }

                try
                {
                    BeginInvoke(new Action<JobResult>(OnJobFinished), result);
                }
                catch
                {
                }
            });
        }

        private void OnJobFinished(JobResult result)
        {
            _busy = false;
            _currentPath = null;

            if (result.Canceled)
            {
                _bar.Value = 0;
                _percentLabel.Text = string.Empty;
                SetStatus("已取消", Theme.Warning);
                AppendLog(LogLevel.Warn, result.Message);
            }
            else if (result.Success)
            {
                _lastOutput = result.OutputPath;
                _openButton.Enabled = !string.IsNullOrEmpty(_lastOutput);
                _bar.Value = 1;
                _percentLabel.Text = "100%";

                if (result.Split)
                {
                    SetStatus("拆分完成：" + Path.GetFileName(result.OutputPath), Theme.Success);
                }
                else if (result.Skipped)
                {
                    SetStatus("已完成：文件已存在或被跳过", Theme.Success);
                }
                else
                {
                    SetStatus("合成完成：" + Path.GetFileName(result.OutputPath), Theme.Success);
                }
            }
            else
            {
                _bar.Value = 0;
                _percentLabel.Text = string.Empty;
                SetStatus("处理失败，详情见日志", Theme.Error);
                AppendLog(LogLevel.Error, result.Message);
            }

            UpdateBusyState();
            StartNext();
        }

        private bool EnsureFfmpeg()
        {
            if (FfmpegLocator.Find(_config) != null)
            {
                return true;
            }

            if (_prompting)
            {
                return false;
            }

            _prompting = true;
            bool ok;
            try
            {
                ok = FfmpegSetup.Ensure(_config, this);
            }
            finally
            {
                _prompting = false;
            }

            if (!ok)
            {
                AppendLog(LogLevel.Error, "缺少 ffmpeg，已暂停处理。安装后可重新拖入文件。");
                SetStatus("缺少 ffmpeg，已暂停", Theme.Error);
                _queue.Clear();
                UpdateBusyState();
                return false;
            }

            return true;
        }

        private void RequestStop()
        {
            if (!_busy)
            {
                return;
            }

            _cancelRequested = true;
            SetStatus("正在停止…", Theme.Warning);
            AppendLog(LogLevel.Warn, "已请求停止当前任务。");
        }

        private void UpdateBusyState()
        {
            _stopButton.Visible = _busy;
            _dropZone.Busy = _busy;
            _pickButton.Enabled = true;
            _openButton.Enabled = !_busy && !string.IsNullOrEmpty(_lastOutput);

            if (_actions != null && _footer != null)
            {
                _actions.Left = _footer.Width - _actions.Width;
                _actions.Top = (_footer.Height - _actions.Height) / 2;
            }
        }

        private void PickFiles()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "选择要合成的音视频文件（可多选）";
                dialog.Multiselect = true;
                dialog.Filter =
                    "媒体文件|*.m4s;*.mp4;*.m4a;*.mkv;*.flv;*.ts;*.mov;*.webm;*.mp3;*.aac;*.flac;*.wav;*.ogg;*.opus|所有文件|*.*";
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    EnqueueFiles(dialog.FileNames);
                }
            }
        }

        private void OpenOutputFolder()
        {
            try
            {
                if (!string.IsNullOrEmpty(_lastOutput) && File.Exists(_lastOutput))
                {
                    Process.Start("explorer.exe", "/select," + Util.Quote(_lastOutput));
                }
                else if (!string.IsNullOrEmpty(_lastOutput))
                {
                    Process.Start("explorer.exe", Util.Quote(Path.GetDirectoryName(_lastOutput) ?? string.Empty));
                }
            }
            catch (Exception ex)
            {
                AppendLog(LogLevel.Error, "无法打开文件夹：" + ex.Message);
            }
        }

        private void RestoreToFront()
        {
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }

            Activate();
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        private void OnFormDragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? e.Data.GetData(DataFormats.FileDrop) as string[]
                : null;

            if (files != null && files.Length > 0)
            {
                EnqueueFiles(files);
            }
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_busy)
            {
                return;
            }

            DialogResult result = MessageBox.Show(
                this,
                "正在合成视频，退出会中止当前任务。确定要退出吗？",
                "音视频合成器",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }

            _cancelRequested = true;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (Current == this)
            {
                Current = null;
            }

            base.OnFormClosed(e);
        }

        private TrackSelection ChooseTracks(TrackSelectionContext context)
        {
            if (IsDisposed || context == null)
            {
                return null;
            }

            if (InvokeRequired)
            {
                try
                {
                    return (TrackSelection)Invoke(
                        new Func<TrackSelectionContext, TrackSelection>(ChooseTracks),
                        context);
                }
                catch
                {
                    return null;
                }
            }

            using (var form = new TrackPickerForm(context))
            {
                return form.ShowDialog(this) == DialogResult.OK ? form.Choice : null;
            }
        }

        private void SetStage(string text)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<string>(SetStage), text);
                }
                catch
                {
                }

                return;
            }

            SetStatus(text, Theme.Text);
        }

        private void SetProgress(double value)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<double>(SetProgress), value);
                }
                catch
                {
                }

                return;
            }

            _bar.Value = value;
            _percentLabel.Text = (value * 100).ToString("0") + "%";
        }

        private void SetStatus(string text, Color color)
        {
            _statusLabel.Text = text;
            _statusLabel.ForeColor = color;
        }

        private void AppendLog(LogLevel level, string message)
        {
            if (IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action<LogLevel, string>(AppendLog), level, message);
                }
                catch
                {
                }

                return;
            }

            if (_logBox == null || _logBox.IsDisposed)
            {
                return;
            }

            Color color;
            switch (level)
            {
                case LogLevel.Success:
                    color = Theme.Success;
                    break;
                case LogLevel.Warn:
                    color = Theme.Warning;
                    break;
                case LogLevel.Error:
                    color = Theme.Error;
                    break;
                case LogLevel.Detail:
                    color = Theme.Muted;
                    break;
                default:
                    color = Theme.Text;
                    break;
            }

            if (_logBox.TextLength > 300000)
            {
                _logBox.Clear();
                _logBox.SelectionColor = Theme.Muted;
                _logBox.AppendText("—— 日志过长，已清空旧内容 ——" + Environment.NewLine);
            }

            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.SelectionLength = 0;
            _logBox.SelectionColor = color;
            _logBox.AppendText("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
            _logBox.SelectionColor = Theme.Text;
            _logBox.SelectionStart = _logBox.TextLength;
            _logBox.ScrollToCaret();
        }
    }
}
