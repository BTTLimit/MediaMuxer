using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace AvMuxer
{
    /// <summary>
    /// 一条可参与合并的轨道：具体文件 + 文件内的轨道索引。
    /// 完整视频的视频轨和音轨都可以成为候选。
    /// </summary>
    internal sealed class TrackCandidate
    {
        public readonly MediaInfo File;
        public readonly MediaStreamInfo Stream;

        public TrackCandidate(MediaInfo file, MediaStreamInfo stream)
        {
            File = file;
            Stream = stream;
        }

        public bool IsVideo
        {
            get { return Stream.IsVideo; }
        }

        public bool IsAudio
        {
            get { return Stream.IsAudio; }
        }

        public string FileName
        {
            get { return File.FileName; }
        }

        public double Duration
        {
            get { return Stream.Duration > 0 ? Stream.Duration : File.Duration; }
        }

        public string QualityText
        {
            get { return IsVideo ? Stream.VideoQualityText : Stream.AudioQualityText; }
        }

        public string RoleText
        {
            get
            {
                if (IsVideo)
                {
                    return File.IsComplete ? "内嵌视频" : "独立视频";
                }

                return File.IsComplete ? "内嵌音轨" : "独立音频";
            }
        }

        public string LanguageText
        {
            get
            {
                if (string.Equals(Stream.Language, "und", StringComparison.OrdinalIgnoreCase))
                {
                    return string.IsNullOrEmpty(Stream.Title) ? string.Empty : Stream.Title;
                }

                var parts = new List<string>();
                if (!string.IsNullOrEmpty(Stream.Language))
                {
                    parts.Add(Util.LanguageName(Stream.Language));
                }

                if (!string.IsNullOrEmpty(Stream.Title))
                {
                    parts.Add(Stream.Title);
                }

                return string.Join(" · ", parts.ToArray());
            }
        }

        public string TitleText
        {
            get
            {
                string text = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} · {1} #{2} · {3}",
                    File.FileName,
                    IsVideo ? "视频轨" : "音轨",
                    Stream.Index,
                    RoleText);

                string language = LanguageText;
                if (!string.IsNullOrEmpty(language))
                {
                    text += " · " + language;
                }

                return text;
            }
        }

        public string DetailText
        {
            get
            {
                string text = QualityText + " · " + Util.FormatDuration(Duration);
                if (IsAudio && !FormatCompat.CanCopyAudioToMp4(Stream.Codec))
                {
                    text += " · 合并时用 MKV 容器直接复制";
                }

                return text;
            }
        }

        public override string ToString()
        {
            return TitleText + "（" + QualityText + "）";
        }
    }

    /// <summary>
    /// 用户在轨道选择框里的最终选择。SplitOnly 表示只拆分，不合并。
    /// </summary>
    internal sealed class TrackSelection
    {
        public TrackCandidate Video;
        public TrackCandidate Audio;
        public bool SplitOnly;
    }

    /// <summary>
    /// 传给界面层做轨道选择的数据。
    /// </summary>
    internal sealed class TrackSelectionContext
    {
        public MediaInfo Source;
        public string Directory = string.Empty;
        public string SuggestedBaseName = string.Empty;
        public List<TrackCandidate> VideoTracks = new List<TrackCandidate>();
        public List<TrackCandidate> AudioTracks = new List<TrackCandidate>();
        public TrackCandidate DefaultVideo;
        public TrackCandidate DefaultAudio;
        public double ToleranceSeconds = 1.0;

        public bool SourceIsComplete
        {
            get { return Source != null && Source.IsComplete; }
        }
    }
}
