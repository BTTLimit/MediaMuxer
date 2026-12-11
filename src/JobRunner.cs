using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace AvMuxer
{
    internal sealed class JobResult
    {
        public bool Success;
        public bool Skipped;
        public bool NoMatch;
        public bool Canceled;
        public bool Split;
        public string OutputPath = string.Empty;
        public string Message = string.Empty;
        public List<string> Outputs = new List<string>();

        public static JobResult Done(string outputPath, bool skipped)
        {
            return new JobResult { Success = true, Skipped = skipped, OutputPath = outputPath };
        }

        public static JobResult DoneSplit(List<string> outputs)
        {
            string first = outputs != null && outputs.Count > 0 ? outputs[0] : string.Empty;
            return new JobResult
            {
                Success = true,
                Split = true,
                OutputPath = first,
                Outputs = outputs ?? new List<string>()
            };
        }

        public static JobResult Fail(string message, bool noMatch)
        {
            return new JobResult { Success = false, NoMatch = noMatch, Message = message };
        }

        public static JobResult Cancelled(string message)
        {
            return new JobResult { Success = false, Canceled = true, Message = message };
        }
    }

    /// <summary>
    /// 处理单个文件：识别 → 找候选轨道 → 选轨/拆分 → 封装 → 校验。
    /// </summary>
    internal sealed class JobRunner
    {
        private readonly AppConfig _config;
        private readonly LogHandler _log;
        private readonly Action<string> _stage;
        private readonly Action<double> _progress;
        private readonly Func<TrackSelectionContext, TrackSelection> _chooseTracks;

        public JobRunner(
            AppConfig config,
            LogHandler log,
            Action<string> stage,
            Action<double> progress,
            Func<TrackSelectionContext, TrackSelection> chooseTracks)
        {
            _config = config;
            _log = log;
            _stage = stage;
            _progress = progress;
            _chooseTracks = chooseTracks;
        }

        public JobResult Run(string path, Func<bool> isCancelled)
        {
            var watch = Stopwatch.StartNew();

            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return JobResult.Fail("文件不存在：" + path, false);
            }

            string ffmpegExe = FfmpegLocator.Find(_config);
            if (string.IsNullOrEmpty(ffmpegExe))
            {
                return JobResult.Fail("未找到 ffmpeg / ffprobe，请先安装或在提示中选择 ffmpeg.exe。", false);
            }

            string ffprobeExe = FfmpegLocator.ProbeFor(ffmpegExe);

            _stage("正在读取媒体信息…");
            _progress(0.02);
            _log(LogLevel.Detail, "ffprobe：" + ffprobeExe);

            SniffResult sniff = MediaSniffer.Sniff(path);
            string extensionHint = MediaSniffer.HintFor(path, sniff);
            if (!string.IsNullOrEmpty(extensionHint))
            {
                _log(LogLevel.Info, extensionHint);
            }

            MediaInfo source = MediaProbe.Probe(path, ffprobeExe);
            source.ExtensionHint = extensionHint;
            if (!source.ProbeOk)
            {
                _log(LogLevel.Error, "读取失败：" + source.ProbeError);
                return JobResult.Fail("无法读取这个文件，可能不是有效的音视频文件。", false);
            }

            _log(LogLevel.Info, "识别结果：" + source.Describe());
            if (source.IsComplete && source.Streams.Count > 2)
            {
                _log(LogLevel.Detail, string.Format(
                    "该文件包含 {0} 条视频/音频轨道，可在选轨窗口里拆分或改配。",
                    source.Streams.Count));
            }

            if (isCancelled != null && isCancelled())
            {
                return JobResult.Cancelled("已取消。");
            }

            _stage("正在查找可合并的轨道…");
            _progress(0.06);

            MatchOutcome match = Matcher.Find(source, _config, ffprobeExe, _log);
            if (!match.Success)
            {
                _log(LogLevel.Error, match.Message);
                return JobResult.Fail(match.Message, true);
            }

            string outputDirectory = string.IsNullOrEmpty(_config.OutputDirectory)
                ? (Path.GetDirectoryName(path) ?? string.Empty)
                : _config.OutputDirectory;

            try
            {
                Directory.CreateDirectory(outputDirectory);
            }
            catch (Exception ex)
            {
                return JobResult.Fail("无法创建输出目录：" + ex.Message, false);
            }

            TrackSelection selection = null;

            if (match.SelectionRequired)
            {
                if (_chooseTracks != null)
                {
                    _stage("请选择要合并的轨道…");
                    _progress(0.1);

                    TrackSelectionContext context = new TrackSelectionContext
                    {
                        Source = source,
                        Directory = outputDirectory,
                        VideoTracks = match.VideoTracks,
                        AudioTracks = match.AudioTracks,
                        DefaultVideo = match.DefaultSelection.Video,
                        DefaultAudio = match.DefaultSelection.Audio,
                        ToleranceSeconds = Matcher.ToleranceFor(source.Duration, _config)
                    };

                    context.SuggestedBaseName = Matcher.BuildOutputBaseName(
                        context.DefaultVideo != null ? context.DefaultVideo.File : source,
                        context.DefaultAudio != null ? context.DefaultAudio.File : source,
                        source);

                    try
                    {
                        selection = _chooseTracks(context);
                    }
                    catch (Exception ex)
                    {
                        _log(LogLevel.Error, "轨道选择失败：" + ex.Message);
                        return JobResult.Fail("轨道选择失败：" + ex.Message, false);
                    }

                    if (selection == null)
                    {
                        _log(LogLevel.Warn, "已取消轨道选择。");
                        return JobResult.Cancelled("已取消。");
                    }
                }
                else
                {
                    selection = match.DefaultSelection;
                    _log(LogLevel.Info, "批量模式：自动选择最佳视频/音频轨道。");
                }
            }
            else
            {
                selection = match.DefaultSelection;
            }

            if (selection == null || selection.Video == null || selection.Audio == null)
            {
                return JobResult.Fail("没有选择可合并的视频/音频轨道。", true);
            }

            if (isCancelled != null && isCancelled())
            {
                return JobResult.Cancelled("已取消。");
            }

            if (selection.SplitOnly)
            {
                _stage("正在拆分轨道…");
                _progress(0.1);

                var splitter = new TrackSplitter(ffmpegExe, _log, _progress);
                SplitResult split = splitter.Run(selection.Video, selection.Audio, outputDirectory, isCancelled);
                if (!split.Success)
                {
                    _log(LogLevel.Error, split.Error);
                    return JobResult.Fail(split.Error, false);
                }

                _log(LogLevel.Success, "拆分完成。可以把拆分出的文件继续拖入程序，与其他轨道合并。");
                return JobResult.DoneSplit(split.Outputs);
            }

            _log(LogLevel.Info, string.Format(
                "已选择：视频 {0}（{1}）；音频 {2}（{3}）",
                selection.Video.TitleText,
                selection.Video.DetailText,
                selection.Audio.TitleText,
                Quality.ExplainAudio(selection.Audio.Stream)));

            ContainerChoice container = FormatCompat.ChooseContainer(
                selection.Video.Stream.Codec,
                selection.Audio.Stream.Codec);
            if (!container.IsMp4)
            {
                _log(LogLevel.Info, container.Reason);
            }

            double videoDuration = selection.Video.Duration;
            double audioDuration = selection.Audio.Duration;
            if (videoDuration > 0 && audioDuration > 0)
            {
                double tolerance = Matcher.ToleranceFor(source.Duration, _config);
                if (Math.Abs(videoDuration - audioDuration) > tolerance)
                {
                    _log(LogLevel.Warn, string.Format(
                        "所选音频与视频时长相差 {0:0.0} 秒，输出可能音画不同步。",
                        Math.Abs(videoDuration - audioDuration)));
                }
            }

            if (IsSourceAlreadyExact(source, selection.Video, selection.Audio, path, container))
            {
                _log(LogLevel.Success, "这个文件已经同时包含所选的视频和音频，无需重新封装。");
                _progress(1);
                return JobResult.Done(path, true);
            }

            string baseName = Matcher.BuildOutputBaseName(
                selection.Video.File,
                selection.Audio.File,
                source);
            string desired = Path.Combine(outputDirectory, baseName + container.Extension);

            double referenceDuration = Math.Max(videoDuration, audioDuration);
            if (referenceDuration <= 0)
            {
                referenceDuration = source.Duration;
            }

            bool reuse;
            string outputPath = ResolveOutputPath(
                desired,
                outputDirectory,
                baseName,
                container.Extension,
                selection.Video,
                selection.Audio,
                referenceDuration,
                ffprobeExe,
                source.Path,
                out reuse);
            if (reuse)
            {
                _log(LogLevel.Success, "已存在合成好的文件，直接使用：" + outputPath);
                _progress(1);
                return JobResult.Done(outputPath, true);
            }

            _stage("正在合成视频…");
            _log(LogLevel.Info, "输出文件：" + outputPath);

            var muxer = new Muxer(ffmpegExe, _log, _progress);
            MuxResult mux = muxer.Run(selection.Video, selection.Audio, outputPath, isCancelled);
            if (!mux.Success)
            {
                _log(LogLevel.Error, mux.Error);
                return JobResult.Fail(mux.Error, false);
            }

            _stage("正在校验结果…");
            MediaInfo check = MediaProbe.Probe(mux.OutputPath, ffprobeExe);
            if (!check.ProbeOk || !check.HasVideo || !check.HasAudio)
            {
                TryDelete(mux.OutputPath);
                _log(LogLevel.Error, "合成结果的音视频流不完整，已删除该文件。");
                return JobResult.Fail("合成失败：输出文件缺少音频或视频流。", false);
            }

            if (referenceDuration > 0 && check.Duration > 0 &&
                Math.Abs(check.Duration - referenceDuration) > Math.Max(2.0, referenceDuration * 0.02))
            {
                _log(LogLevel.Warn, string.Format(
                    "输出时长 {0} 与源文件 {1} 相差较大，请检查播放是否正常。",
                    Util.FormatDuration(check.Duration),
                    Util.FormatDuration(referenceDuration)));
            }

            if (check.PixelCount > 0 && selection.Video.Stream.PixelCount > 0 &&
                check.PixelCount != selection.Video.Stream.PixelCount)
            {
                _log(LogLevel.Warn, string.Format(
                    "输出画面尺寸 {0}×{1} 与所选视频轨道 {2}×{3} 不一致，请检查。",
                    check.Width,
                    check.Height,
                    selection.Video.Stream.Width,
                    selection.Video.Stream.Height));
            }

            if (check.AudioChannels > 0 && selection.Audio.Stream.Channels > 0 &&
                check.AudioChannels < selection.Audio.Stream.Channels)
            {
                _log(LogLevel.Warn, string.Format(
                    "输出音频为 {0}，少于所选轨道的 {1}，请检查。",
                    Util.FormatChannels(check.AudioChannels),
                    Util.FormatChannels(selection.Audio.Stream.Channels)));
            }

            _progress(1);
            _log(LogLevel.Success, string.Format(
                "合成完成：{0}（{1}，用时 {2:0.0} 秒）",
                Path.GetFileName(mux.OutputPath),
                check.Describe(),
                watch.Elapsed.TotalSeconds));

            return JobResult.Done(mux.OutputPath, false);
        }

        /// <summary>
        /// 源文件本身就是“恰好一条视频 + 一条音频”，且容器与将要输出的容器一致时，
        /// 直接复用源文件，不再重新封装。轨道选择窗口也用它判断是否提示“直接复用”。
        /// </summary>
        internal static bool IsSourceAlreadyExact(
            MediaInfo source,
            TrackCandidate video,
            TrackCandidate audio,
            string path,
            ContainerChoice container)
        {
            if (source == null || !source.IsComplete || video == null || audio == null || container == null)
            {
                return false;
            }

            if (!Util.SamePath(video.File.Path, source.Path) ||
                !Util.SamePath(audio.File.Path, source.Path))
            {
                return false;
            }

            if (CountVideoStreams(source) != 1 || CountAudioStreams(source) != 1)
            {
                return false;
            }

            if (!string.Equals(Path.GetExtension(path), container.Extension, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return container.IsMp4
                ? FormatCompat.IsMp4Container(source.FormatName)
                : FormatCompat.IsMatroskaContainer(source.FormatName);
        }

        private static int CountVideoStreams(MediaInfo info)
        {
            int count = 0;
            foreach (MediaStreamInfo stream in info.Streams)
            {
                if (stream.IsVideo && !stream.IsAttachedPicture)
                {
                    count++;
                }
            }

            return count;
        }

        private static int CountAudioStreams(MediaInfo info)
        {
            int count = 0;
            foreach (MediaStreamInfo stream in info.Streams)
            {
                if (stream.IsAudio)
                {
                    count++;
                }
            }

            return count;
        }

        private string ResolveOutputPath(
            string desired,
            string directory,
            string baseName,
            string extension,
            TrackCandidate video,
            TrackCandidate audio,
            double referenceDuration,
            string ffprobeExe,
            string sourcePath,
            out bool reuse)
        {
            reuse = false;

            for (int index = 1; index <= 99; index++)
            {
                string candidate = index == 1
                    ? desired
                    : Path.Combine(directory, string.Format(
                        CultureInfo.InvariantCulture, "{0}-{1}{2}", baseName, index, extension));

                if (!File.Exists(candidate))
                {
                    return candidate;
                }

                if (Util.SamePath(candidate, sourcePath))
                {
                    continue;
                }

                MediaInfo existing = MediaProbe.Probe(candidate, ffprobeExe);
                if (existing.ProbeOk && existing.HasVideo && existing.HasAudio &&
                    (referenceDuration <= 0 ||
                     Math.Abs(existing.Duration - referenceDuration) <= Math.Max(1.0, _config.ToleranceSeconds)))
                {
                    if (IsAtLeastAsGood(existing, video, audio))
                    {
                        reuse = true;
                        return candidate;
                    }

                    _log(LogLevel.Info, string.Format(
                        "已存在的 {0} 画质/音质低于当前选择，将生成新文件，不覆盖旧文件。",
                        Path.GetFileName(candidate)));
                }
            }

            return Path.Combine(
                directory,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}-{1}{2}",
                    baseName,
                    Guid.NewGuid().ToString("N").Substring(0, 6),
                    extension));
        }

        /// <summary>
        /// 判断已有输出是否至少和当前选择的轨道一样好，避免加入更高画质版本后仍然
        /// 复用旧的低画质成品。
        /// </summary>
        private static bool IsAtLeastAsGood(MediaInfo existing, TrackCandidate video, TrackCandidate audio)
        {
            MediaStreamInfo existingVideo = existing.BestVideoStream;
            MediaStreamInfo existingAudio = existing.BestAudioStream;

            long existingPixels = existingVideo != null ? existingVideo.PixelCount : existing.PixelCount;
            long selectedPixels = video.Stream.PixelCount;
            if (selectedPixels > 0 && existingPixels > 0 && existingPixels < selectedPixels)
            {
                return false;
            }

            double existingFps = existingVideo != null ? existingVideo.FrameRate : existing.FrameRate;
            double selectedFps = video.Stream.FrameRate;
            if (selectedFps > 0 && existingFps > 0 && existingFps + 0.5 < selectedFps)
            {
                return false;
            }

            long existingVideoBitRate = existingVideo != null ? existingVideo.BitRate : existing.EffectiveVideoBitRate;
            long selectedVideoBitRate = video.Stream.BitRate;
            string existingVideoCodec = existingVideo != null ? existingVideo.Codec : existing.VideoCodec;
            if (SameCodec(existingVideoCodec, video.Stream.Codec) &&
                existingPixels == selectedPixels &&
                existingVideoBitRate > 0 &&
                selectedVideoBitRate > 0 &&
                existingVideoBitRate < selectedVideoBitRate * 0.9)
            {
                return false;
            }

            long existingAudioBitRate = existingAudio != null ? existingAudio.BitRate : existing.EffectiveAudioBitRate;
            long selectedAudioBitRate = audio.Stream.BitRate;
            string existingAudioCodec = existingAudio != null ? existingAudio.Codec : existing.AudioCodec;
            if (SameCodec(existingAudioCodec, audio.Stream.Codec) &&
                existingAudioBitRate > 0 &&
                selectedAudioBitRate > 0 &&
                existingAudioBitRate < selectedAudioBitRate * 0.9)
            {
                return false;
            }

            int existingChannels = existingAudio != null ? existingAudio.Channels : existing.AudioChannels;
            if (audio.Stream.Channels > 0 && existingChannels > 0 && existingChannels < audio.Stream.Channels)
            {
                return false;
            }

            return true;
        }

        private static bool SameCodec(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }

            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }
    }
}
