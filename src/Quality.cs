using System;

namespace AvMuxer
{
    /// <summary>
    /// 画质 / 音质排序。数值越大越好；排序依据从“直观可见”到“细微差异”逐级比较。
    /// </summary>
    internal static class Quality
    {
        /// <summary>
        /// 视频轨道：分辨率 → 码率 → 帧率 → 编码效率。
        /// </summary>
        public static int CompareVideoStreams(MediaStreamInfo a, MediaStreamInfo b)
        {
            if (ReferenceEquals(a, b))
            {
                return 0;
            }

            int result = a.PixelCount.CompareTo(b.PixelCount);
            if (result != 0)
            {
                return result;
            }

            result = a.BitRate.CompareTo(b.BitRate);
            if (result != 0)
            {
                return result;
            }

            result = CompareFrameRate(a.FrameRate, b.FrameRate);
            if (result != 0)
            {
                return result;
            }

            return FormatCompat.VideoCodecRank(a.Codec).CompareTo(FormatCompat.VideoCodecRank(b.Codec));
        }

        /// <summary>
        /// 音频轨道：有效码率（含编码效率、是否无损）→ 声道 → 采样率 → 位深。
        /// 所有音频都直接复制（不进 MP4 就换 MKV），所以不需要为转码损失打折。
        /// </summary>
        public static int CompareAudioStreams(MediaStreamInfo a, MediaStreamInfo b)
        {
            if (ReferenceEquals(a, b))
            {
                return 0;
            }

            int result = EffectiveAudioQuality(a).CompareTo(EffectiveAudioQuality(b));
            if (result != 0)
            {
                return result;
            }

            result = a.Channels.CompareTo(b.Channels);
            if (result != 0)
            {
                return result;
            }

            result = a.SampleRate.CompareTo(b.SampleRate);
            if (result != 0)
            {
                return result;
            }

            return a.BitDepth.CompareTo(b.BitDepth);
        }

        /// <summary>
        /// 文件级视频排序（用于已有成品的复用判断）。
        /// </summary>
        public static int CompareVideo(MediaInfo a, MediaInfo b)
        {
            if (ReferenceEquals(a, b))
            {
                return 0;
            }

            if (a.BestVideoStream != null && b.BestVideoStream != null)
            {
                int streamResult = CompareVideoStreams(a.BestVideoStream, b.BestVideoStream);
                if (streamResult != 0)
                {
                    return streamResult;
                }
            }
            else
            {
                int result = a.PixelCount.CompareTo(b.PixelCount);
                if (result != 0)
                {
                    return result;
                }

                result = a.EffectiveVideoBitRate.CompareTo(b.EffectiveVideoBitRate);
                if (result != 0)
                {
                    return result;
                }

                result = CompareFrameRate(a.FrameRate, b.FrameRate);
                if (result != 0)
                {
                    return result;
                }

                result = FormatCompat.VideoCodecRank(a.VideoCodec).CompareTo(FormatCompat.VideoCodecRank(b.VideoCodec));
                if (result != 0)
                {
                    return result;
                }
            }

            return a.Size.CompareTo(b.Size);
        }

        /// <summary>
        /// 文件级音频排序（用于已有成品的复用判断）。
        /// </summary>
        public static int CompareAudio(MediaInfo a, MediaInfo b)
        {
            if (ReferenceEquals(a, b))
            {
                return 0;
            }

            if (a.BestAudioStream != null && b.BestAudioStream != null)
            {
                int streamResult = CompareAudioStreams(a.BestAudioStream, b.BestAudioStream);
                if (streamResult != 0)
                {
                    return streamResult;
                }
            }
            else
            {
                double left = EffectiveAudioQuality(a);
                double right = EffectiveAudioQuality(b);
                int result = left.CompareTo(right);
                if (result != 0)
                {
                    return result;
                }
            }

            return a.Size.CompareTo(b.Size);
        }

        public static double EffectiveAudioQuality(MediaStreamInfo info)
        {
            if (info == null)
            {
                return 0;
            }

            double bits = info.BitRate;
            if (bits <= 0)
            {
                bits = 1;
            }

            double weight = FormatCompat.AudioQualityWeight(info.Codec);
            if (FormatCompat.IsLosslessAudio(info.Codec))
            {
                weight *= 1.25;
            }

            return bits * weight;
        }

        /// <summary>
        /// 把“码率 × 编码效率”折算成一个可比较的音质值。
        /// 音频一律直接复制（MP4 放不下就换 MKV），没有转码损失，所以不额外打折。
        /// </summary>
        public static double EffectiveAudioQuality(MediaInfo info)
        {
            if (info == null)
            {
                return 0;
            }

            if (info.BestAudioStream != null)
            {
                return EffectiveAudioQuality(info.BestAudioStream);
            }

            double bits = info.EffectiveAudioBitRate;
            if (bits <= 0)
            {
                bits = 1;
            }

            double weight = FormatCompat.AudioQualityWeight(info.AudioCodec);
            if (FormatCompat.IsLosslessAudio(info.AudioCodec))
            {
                weight *= 1.25;
            }

            return bits * weight;
        }

        public static string ExplainAudio(MediaInfo info)
        {
            var text = info.AudioQualityText;
            if (info.HasAudio && !FormatCompat.CanCopyAudioToMp4(info.AudioCodec))
            {
                text += "（合并时用 MKV 容器直接复制，不转码）";
            }

            return text;
        }

        public static string ExplainAudio(MediaStreamInfo info)
        {
            var text = info.AudioQualityText;
            if (!FormatCompat.CanCopyAudioToMp4(info.Codec))
            {
                text += "（合并时用 MKV 容器直接复制，不转码）";
            }

            return text;
        }

        private static int CompareFrameRate(double a, double b)
        {
            if (Math.Abs(a - b) < 1.0)
            {
                return 0;
            }

            return a.CompareTo(b);
        }
    }
}
