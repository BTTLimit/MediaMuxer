using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvMuxer
{
    internal sealed class MuxResult
    {
        public bool Success;
        public string OutputPath = string.Empty;
        public string Error = string.Empty;
        public List<string> Warnings = new List<string>();

        public static MuxResult Ok(string path)
        {
            return new MuxResult { Success = true, OutputPath = path };
        }

        public static MuxResult Fail(string error)
        {
            return new MuxResult { Success = false, Error = error };
        }
    }

    /// <summary>
    /// 调用 ffmpeg 做无损封装：始终 -c copy，不重新编码。
    /// 容器由输出后缀决定（MP4 或 MKV），由调用方按编码兼容性选好。
    /// </summary>
    internal sealed class Muxer
    {
        private readonly string _ffmpegExe;
        private readonly LogHandler _log;
        private readonly Action<double> _onProgress;

        public Muxer(string ffmpegExe, LogHandler log, Action<double> onProgress)
        {
            _ffmpegExe = ffmpegExe;
            _log = log;
            _onProgress = onProgress;
        }

        public MuxResult Run(TrackCandidate video, TrackCandidate audio, string outputPath, Func<bool> isCancelled)
        {
            if (string.IsNullOrEmpty(_ffmpegExe) || !File.Exists(_ffmpegExe))
            {
                return MuxResult.Fail("未找到 ffmpeg，无法合成。");
            }

            if (video == null || !video.IsVideo)
            {
                return MuxResult.Fail("没有可用的视频轨道。");
            }

            if (audio == null || !audio.IsAudio)
            {
                return MuxResult.Fail("没有可用的音频轨道。");
            }

            bool sameFile = Util.SamePath(video.File.Path, audio.File.Path);
            double totalSeconds = Math.Max(video.Duration, audio.Duration);
            string extension = Path.GetExtension(outputPath);
            bool mp4Output = FormatCompat.IsMp4FamilyExtension(extension);

            if (mp4Output &&
                (!FormatCompat.CanCopyVideoToMp4(video.Stream.Codec) ||
                 !FormatCompat.CanCopyAudioToMp4(audio.Stream.Codec)))
            {
                return MuxResult.Fail(
                    "所选轨道编码无法直接放进 MP4。本程序不会自动重新编码，请改用 MKV 容器输出。");
            }

            _log(LogLevel.Detail, string.Format(
                "合成来源：视频 {0}（{1}）；音频 {2}（{3}）",
                video.TitleText,
                video.DetailText,
                audio.TitleText,
                Quality.ExplainAudio(audio.Stream)));

            _log(LogLevel.Info, string.Format(
                "输出容器：{0}（流复制，不重新编码）",
                mp4Output ? "MP4" : "MKV"));

            string tempPath = Path.Combine(
                Path.GetDirectoryName(outputPath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(outputPath) + ".part" + extension);

            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
            }

            var args = new StringBuilder();
            args.Append("-hide_banner -loglevel warning -nostats -progress pipe:1 -y ");
            args.Append("-i ").Append(Util.Quote(video.File.Path)).Append(' ');

            int audioInput = 0;
            if (!sameFile)
            {
                args.Append("-i ").Append(Util.Quote(audio.File.Path)).Append(' ');
                audioInput = 1;
            }

            args.Append("-map 0:").Append(video.Stream.Index).Append(' ');
            args.Append("-map ").Append(audioInput).Append(':').Append(audio.Stream.Index).Append(' ');

            args.Append("-c copy ");

            if (!string.IsNullOrEmpty(audio.Stream.Language) &&
                !string.Equals(audio.Stream.Language, "und", StringComparison.OrdinalIgnoreCase))
            {
                args.Append("-metadata:s:a:0 language=").Append(audio.Stream.Language).Append(' ');
            }

            args.Append("-map_metadata 0 ");
            if (mp4Output)
            {
                args.Append("-movflags +faststart ");
            }

            args.Append(Util.Quote(tempPath));

            _log(LogLevel.Detail, "ffmpeg " + args);

            var stderrTail = new Queue<string>();
            var stderrAll = new StringBuilder();
            double lastReported = -1;
            bool progressEnded = false;

            double totalForProgress = totalSeconds > 1 ? totalSeconds : 0;

            Action<string> onOutput = delegate(string line)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) || line.StartsWith("out_time_ms=", StringComparison.Ordinal))
                {
                    string raw = line.Substring(line.IndexOf('=') + 1).Trim();
                    long microseconds;
                    if (long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out microseconds) && microseconds > 0 && totalForProgress > 0)
                    {
                        double fraction = (microseconds / 1000000.0) / totalForProgress;
                        if (fraction > 1)
                        {
                            fraction = 1;
                        }

                        if (fraction - lastReported >= 0.005 && _onProgress != null)
                        {
                            lastReported = fraction;
                            _onProgress(fraction);
                        }
                    }
                }
                else if (line == "progress=end")
                {
                    progressEnded = true;
                }
            };

            Action<string> onError = delegate(string line)
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                if (stderrAll.Length < 20000)
                {
                    stderrAll.AppendLine(line);
                }

                lock (stderrTail)
                {
                    stderrTail.Enqueue(line);
                    while (stderrTail.Count > 30)
                    {
                        stderrTail.Dequeue();
                    }
                }
            };

            var watch = Stopwatch.StartNew();
            bool timedOut;
            bool cancelled;
            int exitCode = Proc.Run(
                _ffmpegExe,
                args.ToString(),
                2 * 60 * 60 * 1000,
                onOutput,
                onError,
                isCancelled,
                out timedOut,
                out cancelled);

            string tempSizeText = string.Empty;
            try
            {
                if (File.Exists(tempPath))
                {
                    tempSizeText = Util.FormatSize(new FileInfo(tempPath).Length);
                }
            }
            catch
            {
            }

            if (cancelled)
            {
                TryDelete(tempPath);
                return MuxResult.Fail("已取消合成。");
            }

            if (timedOut)
            {
                TryDelete(tempPath);
                return MuxResult.Fail("合成超时（超过 2 小时），已中止。");
            }

            if (exitCode != 0)
            {
                TryDelete(tempPath);
                string detail = ExtractError(stderrTail, stderrAll.ToString());
                return MuxResult.Fail("ffmpeg 合成失败（退出码 " + exitCode + "）。" + (detail.Length > 0 ? "\r\n" + detail : string.Empty));
            }

            if (!File.Exists(tempPath))
            {
                return MuxResult.Fail("ffmpeg 结束但没有生成输出文件。");
            }

            try
            {
                if (File.Exists(outputPath))
                {
                    File.Delete(outputPath);
                }

                File.Move(tempPath, outputPath);
            }
            catch (Exception ex)
            {
                TryDelete(tempPath);
                return MuxResult.Fail("无法写入输出文件：" + ex.Message);
            }

            if (!progressEnded && _onProgress != null)
            {
                _onProgress(1);
            }

            _log(LogLevel.Detail, string.Format(
                "ffmpeg 用时 {0:0.0} 秒，输出大小 {1}。",
                watch.Elapsed.TotalSeconds,
                tempSizeText));

            return MuxResult.Ok(outputPath);
        }

        private static string ExtractError(Queue<string> tail, string all)
        {
            var lines = new List<string>();
            lock (tail)
            {
                lines.AddRange(tail);
            }

            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (lines[i].IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lines[i].IndexOf("invalid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    lines[i].IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int start = Math.Max(0, i - 2);
                    int count = Math.Min(3, lines.Count - start);
                    return Util.TrimForLog(string.Join("\r\n", lines.GetRange(start, count).ToArray()), 700);
                }
            }

            if (all.Length > 0)
            {
                return Util.TrimForLog(all, 700);
            }

            return string.Empty;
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
