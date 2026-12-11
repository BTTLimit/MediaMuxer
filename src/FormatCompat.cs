using System;
using System.Collections.Generic;

namespace AvMuxer
{
    /// <summary>
    /// 输出容器的选择结果。本程序只做流复制（-c copy）：编码能放进 MP4 就用 MP4，
    /// 放不进去就改用 MKV，绝不为了换容器而重新编码。
    /// </summary>
    internal sealed class ContainerChoice
    {
        public string Extension = ".mp4";
        public bool IsMp4 = true;
        public string Reason = string.Empty;
    }

    /// <summary>
    /// 编解码器与 MP4 / MKV 容器的兼容性、以及画质/音质排序时用到的编码效率权重。
    /// </summary>
    internal static class FormatCompat
    {
        private static readonly HashSet<string> Mp4VideoCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "h264", "hevc", "h265", "mpeg4", "mpeg2video", "mpeg1video", "av1", "vp9", "mjpeg"
        };

        private static readonly HashSet<string> Mp4AudioCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "aac", "mp3", "ac3", "eac3", "alac", "flac"
        };

        private static readonly HashSet<string> LosslessAudioCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "flac", "alac", "truehd", "mlp", "wavpack", "ape",
            "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "pcm_f64le",
            "pcm_s16be", "pcm_s24be", "pcm_s32be", "pcm_u8"
        };

        public static bool CanCopyVideoToMp4(string codec)
        {
            return !string.IsNullOrEmpty(codec) && Mp4VideoCodecs.Contains(codec);
        }

        public static bool CanCopyAudioToMp4(string codec)
        {
            return !string.IsNullOrEmpty(codec) && Mp4AudioCodecs.Contains(codec);
        }

        /// <summary>
        /// 选定输出容器：视频和音频编码都能直接放进 MP4 时用 MP4，否则用 MKV。
        /// 两者都只做流复制，不重新编码，所以画质/音质不会有任何损失。
        /// </summary>
        public static ContainerChoice ChooseContainer(string videoCodec, string audioCodec)
        {
            bool videoOk = CanCopyVideoToMp4(videoCodec);
            bool audioOk = CanCopyAudioToMp4(audioCodec);
            if (videoOk && audioOk)
            {
                return new ContainerChoice { Extension = ".mp4", IsMp4 = true };
            }

            var reasons = new List<string>();
            if (!videoOk)
            {
                reasons.Add("视频编码 " + DescribeCodec(videoCodec));
            }

            if (!audioOk)
            {
                reasons.Add("音频编码 " + DescribeCodec(audioCodec));
            }

            return new ContainerChoice
            {
                Extension = ".mkv",
                IsMp4 = false,
                Reason = string.Join("、", reasons.ToArray()) +
                         " 无法放进 MP4，改用 MKV 容器（直接复制，不重新编码）。"
            };
        }

        /// <summary>
        /// 输出文件后缀是否属于 MP4 系（需要加 +faststart）。
        /// </summary>
        public static bool IsMp4FamilyExtension(string extension)
        {
            return string.Equals(extension, ".mp4", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(extension, ".mov", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(extension, ".m4v", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// ffprobe 对 MKV / WebM 返回 "matroska,webm"。
        /// </summary>
        public static bool IsMatroskaContainer(string formatName)
        {
            if (string.IsNullOrEmpty(formatName))
            {
                return false;
            }

            return formatName.IndexOf("matroska", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   formatName.IndexOf("webm", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string DescribeCodec(string codec)
        {
            return string.IsNullOrEmpty(codec) ? "未知" : codec.ToUpperInvariant();
        }

        public static bool IsLosslessAudio(string codec)
        {
            return !string.IsNullOrEmpty(codec) && LosslessAudioCodecs.Contains(codec);
        }

        public static bool IsMp4Container(string formatName)
        {
            if (string.IsNullOrEmpty(formatName))
            {
                return false;
            }

            // ffprobe 对 mp4 / m4a / m4s / mov 返回 "mov,mp4,m4a,3gp,3g2,mj2"。
            return formatName.IndexOf("mp4", StringComparison.OrdinalIgnoreCase) >= 0 &&
                   formatName.IndexOf("mpegts", StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>
        /// 同等码率下的画质倾向：新编码效率更高，排在同码率 H.264 前面。
        /// </summary>
        public static int VideoCodecRank(string codec)
        {
            switch ((codec ?? string.Empty).ToLowerInvariant())
            {
                case "av1":
                    return 4;
                case "hevc":
                case "h265":
                    return 3;
                case "h264":
                case "vp9":
                    return 2;
                case "mpeg4":
                case "mpeg2video":
                    return 1;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// 音频编码效率权重（大致按“同码率下的主观音质”估算）。
        /// </summary>
        public static double AudioQualityWeight(string codec)
        {
            switch ((codec ?? string.Empty).ToLowerInvariant())
            {
                case "opus":
                    return 1.15;
                case "vorbis":
                    return 1.0;
                case "aac":
                    return 1.0;
                case "mp3":
                    return 0.92;
                case "ac3":
                case "eac3":
                    return 0.95;
                default:
                    return 1.0;
            }
        }
    }
}
