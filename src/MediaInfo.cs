using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace AvMuxer
{
    internal enum LogLevel
    {
        Info,
        Detail,
        Success,
        Warn,
        Error
    }

    internal delegate void LogHandler(LogLevel level, string message);

    /// <summary>
    /// 一条具体的视频/音频轨道。完整视频里可能有多条音轨（不同语言），
    /// 轨道选择与拆分都以此为最小单位。
    /// </summary>
    internal sealed class MediaStreamInfo
    {
        public int Index;
        public string Type = string.Empty;
        public string Codec = string.Empty;
        public int Width;
        public int Height;
        public double FrameRate;
        public long BitRate;
        public int SampleRate;
        public int Channels;
        public int BitDepth;
        public bool IsHdr;
        public bool IsAttachedPicture;
        public string Language = string.Empty;
        public string Title = string.Empty;
        public double Duration;

        public bool IsVideo
        {
            get { return string.Equals(Type, "video", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsAudio
        {
            get { return string.Equals(Type, "audio", StringComparison.OrdinalIgnoreCase); }
        }

        public long PixelCount
        {
            get { return Width > 0 && Height > 0 ? (long)Width * Height : 0; }
        }

        public string VideoQualityText
        {
            get
            {
                var parts = new List<string>();
                parts.Add(string.IsNullOrEmpty(Codec) ? "未知编码" : Codec.ToUpperInvariant());

                if (Width > 0 && Height > 0)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "{0}×{1}", Width, Height));
                }

                if (FrameRate > 0.01)
                {
                    parts.Add(Util.FormatFps(FrameRate));
                }

                if (BitRate > 0)
                {
                    parts.Add(Util.FormatBitRate(BitRate));
                }

                if (IsHdr)
                {
                    parts.Add("HDR");
                }

                return string.Join(" · ", parts.ToArray());
            }
        }

        public string AudioQualityText
        {
            get
            {
                var parts = new List<string>();
                parts.Add(string.IsNullOrEmpty(Codec) ? "未知编码" : Codec.ToUpperInvariant());

                if (BitRate > 0)
                {
                    parts.Add(Util.FormatBitRate(BitRate));
                }

                if (SampleRate > 0)
                {
                    parts.Add(Util.FormatSampleRate(SampleRate));
                }

                if (Channels > 0)
                {
                    parts.Add(Util.FormatChannels(Channels));
                }

                if (BitDepth > 0 && FormatCompat.IsLosslessAudio(Codec))
                {
                    parts.Add(BitDepth.ToString(CultureInfo.InvariantCulture) + " bit");
                }

                return string.Join(" · ", parts.ToArray());
            }
        }

        public string Describe()
        {
            var parts = new List<string>();
            parts.Add("轨道 #" + Index.ToString(CultureInfo.InvariantCulture));
            parts.Add(IsVideo ? VideoQualityText : AudioQualityText);

            if (!string.IsNullOrEmpty(Language))
            {
                parts.Add(Util.LanguageName(Language));
            }

            if (!string.IsNullOrEmpty(Title))
            {
                parts.Add(Title);
            }

            return string.Join(" · ", parts.ToArray());
        }
    }

    internal sealed class MediaInfo
    {
        public string Path;
        public double Duration;
        public bool DurationEstimated;
        public bool HasVideo;
        public bool HasAudio;
        public string VideoCodec = string.Empty;
        public string AudioCodec = string.Empty;
        public string FormatName = string.Empty;
        public int Width;
        public int Height;
        public double FrameRate;
        public long BitRate;
        public long VideoBitRate;
        public long AudioBitRate;
        public int AudioSampleRate;
        public int AudioChannels;
        public int AudioBitDepth;
        public bool IsHdr;
        public long Size;
        public bool ProbeOk;
        public string ProbeError = string.Empty;

        /// <summary>
        /// 无后缀 / 后缀与内容不符时的识别说明（由扫描阶段填写）。
        /// </summary>
        public string ExtensionHint = string.Empty;

        /// <summary>
        /// 文件内的全部视频/音频轨道（不含字幕、数据流）。
        /// </summary>
        public List<MediaStreamInfo> Streams = new List<MediaStreamInfo>();

        public MediaStreamInfo BestVideoStream;
        public MediaStreamInfo BestAudioStream;

        public string FileName
        {
            get { return System.IO.Path.GetFileName(Path); }
        }

        public string Stem
        {
            get { return System.IO.Path.GetFileNameWithoutExtension(Path); }
        }

        public bool IsComplete
        {
            get { return HasVideo && HasAudio; }
        }

        public long PixelCount
        {
            get { return Width > 0 && Height > 0 ? (long)Width * Height : 0; }
        }

        /// <summary>
        /// 视频流码率；缺失时退回容器总码率（对纯视频文件两者基本一致）。
        /// </summary>
        public long EffectiveVideoBitRate
        {
            get { return VideoBitRate > 0 ? VideoBitRate : BitRate; }
        }

        public long EffectiveAudioBitRate
        {
            get { return AudioBitRate > 0 ? AudioBitRate : BitRate; }
        }

        public string KindText
        {
            get
            {
                if (HasVideo && HasAudio)
                {
                    return "音视频";
                }

                return HasVideo ? "纯视频" : (HasAudio ? "纯音频" : "未知");
            }
        }

        public string VideoQualityText
        {
            get
            {
                if (BestVideoStream != null)
                {
                    return BestVideoStream.VideoQualityText;
                }

                if (!HasVideo)
                {
                    return string.Empty;
                }

                var parts = new List<string>();
                parts.Add(string.IsNullOrEmpty(VideoCodec) ? "未知编码" : VideoCodec.ToUpperInvariant());

                if (Width > 0 && Height > 0)
                {
                    parts.Add(string.Format(CultureInfo.InvariantCulture, "{0}×{1}", Width, Height));
                }

                if (FrameRate > 0.01)
                {
                    parts.Add(Util.FormatFps(FrameRate));
                }

                if (EffectiveVideoBitRate > 0)
                {
                    parts.Add(Util.FormatBitRate(EffectiveVideoBitRate));
                }

                if (IsHdr)
                {
                    parts.Add("HDR");
                }

                return string.Join(" · ", parts.ToArray());
            }
        }

        public string AudioQualityText
        {
            get
            {
                if (BestAudioStream != null)
                {
                    return BestAudioStream.AudioQualityText;
                }

                if (!HasAudio)
                {
                    return string.Empty;
                }

                var parts = new List<string>();
                parts.Add(string.IsNullOrEmpty(AudioCodec) ? "未知编码" : AudioCodec.ToUpperInvariant());

                if (EffectiveAudioBitRate > 0)
                {
                    parts.Add(Util.FormatBitRate(EffectiveAudioBitRate));
                }

                if (AudioSampleRate > 0)
                {
                    parts.Add(Util.FormatSampleRate(AudioSampleRate));
                }

                if (AudioChannels > 0)
                {
                    parts.Add(Util.FormatChannels(AudioChannels));
                }

                if (AudioBitDepth > 0 && FormatCompat.IsLosslessAudio(AudioCodec))
                {
                    parts.Add(AudioBitDepth.ToString(CultureInfo.InvariantCulture) + " bit");
                }

                return string.Join(" · ", parts.ToArray());
            }
        }

        public string Describe()
        {
            var parts = new List<string>();

            if (HasVideo)
            {
                parts.Add("视频 " + VideoQualityText);
            }

            if (HasAudio)
            {
                parts.Add("音频 " + AudioQualityText);
            }

            parts.Add("时长 " + Util.FormatDuration(Duration) + (DurationEstimated ? "（估算）" : string.Empty));
            parts.Add(Util.FormatSize(Size));
            return string.Join(" · ", parts.ToArray());
        }
    }
}
