using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace AvMuxer
{
    /// <summary>
    /// 轨道选择窗口：完整视频的音轨/视频轨、同目录的独立音视频都可以在这里组合。
    /// 主按钮“合并所选轨道”，次按钮“拆分所选轨道”。
    /// </summary>
    internal sealed class TrackPickerForm : Form
    {
        private readonly TrackSelectionContext _context;

        private float _scale = 1f;
        private bool _initialized;

        private Label _titleLabel;
        private Label _subtitleLabel;
        private Label _videoLabel;
        private Label _audioLabel;
        private Panel _videoBox;
        private Panel _audioBox;
        private TrackListBox _videoList;
        private TrackListBox _audioList;
        private Label _outputLabel;
        private Label _hintLabel;
        private Button _mergeButton;
        private Button _splitButton;
        private Button _cancelButton;

        public TrackSelection Choice { get; private set; }

        public TrackPickerForm(TrackSelectionContext context)
        {
            _context = context;

            Text = "选择轨道 · 音视频合成器";
            ClientSize = new Size(880, 560);
            MinimumSize = new Size(760, 480);
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.Sizable;
            BackColor = Theme.Background;
            ForeColor = Theme.Text;
            Font = Theme.CreateFont(9f);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;

            BuildInterface();
            FillTracks();
        }

        private void BuildInterface()
        {
            _titleLabel = new Label
            {
                Text = "选择要合并的轨道",
                Font = Theme.CreateFont(17f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Theme.Background,
                AutoSize = true
            };

            _subtitleLabel = new Label
            {
                Text = _context.SourceIsComplete
                    ? "源文件包含音视频轨：可直接选轨合并，也可以拆分后与其他文件组合。"
                    : "检测到多个候选，请选择一条视频轨道和一条音频轨道。",
                Font = Theme.CreateFont(9f),
                ForeColor = Theme.Muted,
                BackColor = Theme.Background,
                AutoSize = true
            };

            _videoLabel = new Label
            {
                Text = "视频轨道（单选）",
                Font = Theme.CreateFont(9.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Theme.Background,
                AutoSize = true
            };

            _audioLabel = new Label
            {
                Text = "音频轨道（单选）",
                Font = Theme.CreateFont(9.5f, FontStyle.Bold),
                ForeColor = Theme.Text,
                BackColor = Theme.Background,
                AutoSize = true
            };

            _videoList = new TrackListBox();
            _audioList = new TrackListBox();

            _videoBox = new Panel
            {
                BackColor = Theme.Border,
                Padding = new Padding(1)
            };
            _videoBox.Controls.Add(_videoList);

            _audioBox = new Panel
            {
                BackColor = Theme.Border,
                Padding = new Padding(1)
            };
            _audioBox.Controls.Add(_audioList);

            _outputLabel = new Label
            {
                Text = string.Empty,
                Font = Theme.CreateFont(9.5f),
                ForeColor = Theme.Success,
                BackColor = Theme.Background,
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _hintLabel = new Label
            {
                Text = "内嵌轨道可直接合并，无需先拆分；拆分按钮会把所选视频/音频导出为独立文件（无损流复制）。",
                Font = Theme.CreateFont(8.5f),
                ForeColor = Theme.Muted,
                BackColor = Theme.Background,
                AutoSize = false,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _mergeButton = Theme.CreateButton("合并所选轨道", true);
            _mergeButton.Click += delegate { Merge(); };

            _splitButton = Theme.CreateButton("拆分所选轨道", false);
            _splitButton.Click += delegate { Split(); };

            _cancelButton = Theme.CreateButton("取消", false);
            _cancelButton.Click += delegate
            {
                Choice = null;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            AcceptButton = _mergeButton;
            CancelButton = _cancelButton;

            _videoBox.TabIndex = 0;
            _audioBox.TabIndex = 1;
            _splitButton.TabIndex = 2;
            _cancelButton.TabIndex = 3;
            _mergeButton.TabIndex = 4;

            Controls.Add(_titleLabel);
            Controls.Add(_subtitleLabel);
            Controls.Add(_videoLabel);
            Controls.Add(_audioLabel);
            Controls.Add(_videoBox);
            Controls.Add(_audioBox);
            Controls.Add(_outputLabel);
            Controls.Add(_hintLabel);
            Controls.Add(_mergeButton);
            Controls.Add(_splitButton);
            Controls.Add(_cancelButton);
        }

        private void FillTracks()
        {
            foreach (TrackCandidate track in _context.VideoTracks)
            {
                _videoList.Items.Add(track);
            }

            foreach (TrackCandidate track in _context.AudioTracks)
            {
                _audioList.Items.Add(track);
            }

            _videoList.SelectedIndex = IndexOfTrack(_videoList, _context.DefaultVideo);
            _audioList.SelectedIndex = IndexOfTrack(_audioList, _context.DefaultAudio);

            _videoList.SelectedIndexChanged += delegate { UpdatePreview(); };
            _audioList.SelectedIndexChanged += delegate { UpdatePreview(); };

            UpdatePreview();
        }

        private static int IndexOfTrack(ListBox list, TrackCandidate track)
        {
            if (track != null)
            {
                int index = list.Items.IndexOf(track);
                if (index >= 0)
                {
                    return index;
                }
            }

            return list.Items.Count > 0 ? 0 : -1;
        }

        private void UpdatePreview()
        {
            TrackCandidate video = _videoList.SelectedItem as TrackCandidate;
            TrackCandidate audio = _audioList.SelectedItem as TrackCandidate;
            bool ready = video != null && audio != null;

            _mergeButton.Enabled = ready;
            _splitButton.Enabled = ready;

            if (!ready)
            {
                _outputLabel.Text = "请选择视频轨道和音频轨道";
                return;
            }

            ContainerChoice container = FormatCompat.ChooseContainer(
                video.Stream.Codec,
                audio.Stream.Codec);

            if (JobRunner.IsSourceAlreadyExact(_context.Source, video, audio, _context.Source.Path, container))
            {
                _outputLabel.Text = "源文件已包含所选轨道：点“合并”会直接复用，点“拆分”可导出独立文件。";
                return;
            }

            string baseName = Matcher.BuildOutputBaseName(video.File, audio.File, _context.Source);
            _outputLabel.Text = "合并输出：" + baseName + container.Extension +
                (container.IsMp4
                    ? "（重名自动加 -2，不覆盖）"
                    : "（MKV 容器，直接复制不重编码；重名自动加 -2，不覆盖）");
        }

        private void Merge()
        {
            TrackCandidate video = _videoList.SelectedItem as TrackCandidate;
            TrackCandidate audio = _audioList.SelectedItem as TrackCandidate;
            if (video == null || audio == null)
            {
                MessageBox.Show(this, "请先选择视频轨道和音频轨道。", "选择轨道",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Choice = new TrackSelection { Video = video, Audio = audio, SplitOnly = false };
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Split()
        {
            TrackCandidate video = _videoList.SelectedItem as TrackCandidate;
            TrackCandidate audio = _audioList.SelectedItem as TrackCandidate;
            if (video == null || audio == null)
            {
                MessageBox.Show(this, "请先选择视频轨道和音频轨道。", "选择轨道",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Choice = new TrackSelection { Video = video, Audio = audio, SplitOnly = true };
            DialogResult = DialogResult.OK;
            Close();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Enter &&
                (ActiveControl == _videoList || ActiveControl == _audioList))
            {
                Merge();
                return true;
            }

            if (keyData == Keys.Escape)
            {
                Choice = null;
                DialogResult = DialogResult.Cancel;
                Close();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Theme.EnableDarkTitleBar(Handle);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!_initialized)
            {
                _initialized = true;
                ApplyScale();
                ApplyInitialSize();
            }

            LayoutControls();
            _videoList.Focus();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_initialized)
            {
                LayoutControls();
            }
        }

        private void ApplyScale()
        {
            try
            {
                using (Graphics graphics = CreateGraphics())
                {
                    _scale = graphics.DpiX / 96f;
                }
            }
            catch
            {
                _scale = 1f;
            }

            if (_scale < 0.9f)
            {
                _scale = 1f;
            }

            _videoList.ItemHeight = S(58);
            _audioList.ItemHeight = S(58);

            ScaleButton(_mergeButton);
            ScaleButton(_splitButton);
            ScaleButton(_cancelButton);
        }

        private void ApplyInitialSize()
        {
            Rectangle area = Screen.FromPoint(Cursor.Position).WorkingArea;
            int width = Math.Min(S(880), Math.Max(S(700), area.Width - S(40)));
            int height = Math.Min(S(560), Math.Max(S(440), area.Height - S(40)));

            MinimumSize = new Size(S(760), S(480));
            ClientSize = new Size(width, height);

            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }

        private void ScaleButton(Button button)
        {
            button.Height = S(36);
            Size text = TextRenderer.MeasureText(button.Text, button.Font);
            button.Width = text.Width + S(38);
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        private void LayoutControls()
        {
            if (_titleLabel == null)
            {
                return;
            }

            int pad = S(24);
            int gap = S(18);

            _titleLabel.Location = new Point(pad, S(18));
            _subtitleLabel.Location = new Point(pad + S(2), S(50));

            int contentTop = S(86);
            int footerBlock = S(128);
            int contentBottom = ClientSize.Height - footerBlock;
            int listWidth = Math.Max(S(240), (ClientSize.Width - pad * 2 - gap) / 2);
            int labelHeight = S(26);

            _videoLabel.Location = new Point(pad, contentTop);
            _audioLabel.Location = new Point(pad + listWidth + gap, contentTop);

            int listTop = contentTop + labelHeight;
            int listHeight = Math.Max(S(160), contentBottom - listTop);
            _videoBox.Bounds = new Rectangle(pad, listTop, listWidth, listHeight);
            _audioBox.Bounds = new Rectangle(pad + listWidth + gap, listTop, listWidth, listHeight);

            int buttonTop = ClientSize.Height - pad - _mergeButton.Height;
            _mergeButton.Location = new Point(ClientSize.Width - pad - _mergeButton.Width, buttonTop);
            _cancelButton.Location = new Point(_mergeButton.Left - gap - _cancelButton.Width, buttonTop);
            _splitButton.Location = new Point(_cancelButton.Left - gap - _splitButton.Width, buttonTop);

            int footerTop = buttonTop - S(72);
            _outputLabel.Bounds = new Rectangle(pad, footerTop, ClientSize.Width - pad * 2, S(24));
            _hintLabel.Bounds = new Rectangle(pad, footerTop + S(26), ClientSize.Width - pad * 2, S(22));

            _videoList.Dock = DockStyle.Fill;
            _audioList.Dock = DockStyle.Fill;
        }
    }

    /// <summary>
    /// 深色、两行显示的轨道列表。
    /// </summary>
    internal sealed class TrackListBox : ListBox
    {
        private readonly Font _titleFont = Theme.CreateFont(9.5f);
        private readonly Font _detailFont = Theme.CreateFont(8.5f);

        public TrackListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            IntegralHeight = false;
            ItemHeight = 58;
            TabStop = true;
            Font = Theme.CreateFont(9f);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count)
            {
                return;
            }

            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            using (var brush = new SolidBrush(selected ? Theme.Accent : Theme.Surface))
            {
                e.Graphics.FillRectangle(brush, e.Bounds);
            }

            TrackCandidate track = Items[e.Index] as TrackCandidate;
            if (track == null)
            {
                return;
            }

            int pad = 10;
            int titleHeight = _titleFont.Height + 2;
            Rectangle titleRect = new Rectangle(
                e.Bounds.Left + pad,
                e.Bounds.Top + 6,
                Math.Max(10, e.Bounds.Width - pad * 2),
                titleHeight);

            Color titleColor = selected ? Color.White : Theme.Text;
            Color detailColor = selected ? Color.FromArgb(234, 242, 255) : Theme.Muted;

            TextRenderer.DrawText(
                e.Graphics,
                track.TitleText,
                _titleFont,
                titleRect,
                titleColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

            Rectangle detailRect = new Rectangle(
                titleRect.Left,
                titleRect.Bottom + 1,
                titleRect.Width,
                Math.Max(10, e.Bounds.Height - titleHeight - 10));

            TextRenderer.DrawText(
                e.Graphics,
                track.DetailText,
                _detailFont,
                detailRect,
                detailColor,
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);

            using (var pen = new Pen(selected ? Theme.Accent : Theme.Border))
            {
                e.Graphics.DrawLine(pen, e.Bounds.Left + 8, e.Bounds.Bottom - 1, e.Bounds.Right - 8, e.Bounds.Bottom - 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _titleFont.Dispose();
                _detailFont.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
