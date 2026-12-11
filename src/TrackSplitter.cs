using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvMuxer
{
    internal sealed class SplitResult
    {
        public bool Success;
        public string Error = string.Empty;
        public List<string> Outputs = new List<string>();
    }

    /// <summary>
    /// 把完整视频里的视频轨/音频轨导出为独立文件（无损流复制）。
    /// 拆分后的文件仍然可以继续拖回程序，与其他视频/音频合并。
    /// </summary>
    internal sealed class TrackSplitter
    {
        private sealed class SplitTask
        {
            public TrackCandidate Track;
            public bool Video;
            public string OutputPath;
            public string Extension;
        }

        private readonly string _ffmpegExe;
        private readonly LogHandler _log;
        private readonly Action<double> _progress;

        public TrackSplitter(string ffmpegExe, LogHandler log, Action<double> progress)
        {
            _ffmpegExe = ffmpegExe;
            _log = log;
            _progress = progress;
        }

        public SplitResult Run(TrackCandidate video, TrackCandidate audio, string outputDirectory, Func<bool> isCancelled)
        {
            if (string.IsNullOrEmpty(_ffmpegExe) || !File.Exists(_ffmpegExe))
            {
                return new SplitResult { Success = false, Error = "未找到 ffmpeg，无法拆分。" };
            }

            if (video == null && audio == null)
            {
                return new SplitResult { Success = false, Error = "没有选择要拆分的轨道。" };
            }

            if (string.IsNullOrEmpty(outputDirectory))
            {
                outputDirectory = ".";
            }

            try
            {
                Directory.CreateDirectory(outputDirectory);
            }
            catch (Exception ex)
            {
                return new SplitResult { Success = false, Error = "无法创建输出目录：" + ex.Message };
            }

            var tasks = new List<SplitTask>();
            if (video != null)
            {
                tasks.Add(CreateTask(video, true, outputDirectory));
            }

            if (audio != null)
            {
                tasks.Add(CreateTask(audio, false, outputDirectory));
            }

            var result = new SplitResult { Success = true };
            string ffprobeExe = FfmpegLocator.ProbeFor(_ffmpegExe);

            for (int index = 0; index < tasks.Count; index++)
            {
                if (isCancelled != null && isCancelled())
                {
                    return new SplitResult { Success = false, Error = "已取消拆分。" };
                }

                SplitTask task = tasks[index];
                if (_progress != null)
                {
                    _progress((double)index / tasks.Count);
                }

                _log(LogLevel.Info, string.Format(
                    "正在拆分{0}：{1}（轨道 #{2}）",
                    task.Video ? "视频" : "音频",
                    task.Track.FileName,
                    task.Track.Stream.Index));

                var args = new StringBuilder();
                args.Append("-hide_banner -loglevel warning -nostats -y ");
                args.Append("-i ").Append(Util.Quote(task.Track.File.Path)).Append(' ');
                args.Append("-map 0:").Append(task.Track.Stream.Index).Append(' ');
                args.Append("-c copy ");
                args.Append(task.Video ? "-an " : "-vn ");

                if (string.Equals(task.Extension, ".mp4", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(task.Extension, ".m4a", StringComparison.OrdinalIgnoreCase))
                {
                    args.Append("-movflags +faststart ");
                }

                args.Append("-map_metadata 0 ");
                args.Append(Util.Quote(task.OutputPath));

                _log(LogLevel.Detail, "ffmpeg " + args);

                bool timedOut;
                bool cancelled;
                int exitCode = Proc.Run(
                    _ffmpegExe,
                    args.ToString(),
                    30 * 60 * 1000,
                    null,
                    delegate(string line)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            _log(LogLevel.Detail, line);
                        }
                    },
                    isCancelled,
                    out timedOut,
                    out cancelled);

                if (cancelled)
                {
                    TryDelete(task.OutputPath);
                    return new SplitResult { Success = false, Error = "已取消拆分。" };
                }

                if (timedOut)
                {
                    TryDelete(task.OutputPath);
                    return new SplitResult { Success = false, Error = "拆分超时，已中止。" };
                }

                if (exitCode != 0 || !File.Exists(task.OutputPath))
                {
                    TryDelete(task.OutputPath);
                    return new SplitResult
                    {
                        Success = false,
                        Error = "拆分失败（ffmpeg 退出码 " + exitCode + "）：" + task.Track.FileName
                    };
                }

                MediaInfo check = MediaProbe.Probe(task.OutputPath, ffprobeExe);
                bool ok = task.Video ? check.HasVideo : check.HasAudio;
                if (!check.ProbeOk || !ok)
                {
                    TryDelete(task.OutputPath);
                    return new SplitResult
                    {
                        Success = false,
                        Error = "拆分结果校验失败：" + Path.GetFileName(task.OutputPath)
                    };
                }

                long size = 0;
                try
                {
                    size = new FileInfo(task.OutputPath).Length;
                }
                catch
                {
                }

                _log(LogLevel.Success, string.Format(
                    "已拆分：{0}（{1}，{2}）",
                    Path.GetFileName(task.OutputPath),
                    Util.FormatSize(size),
                    task.Track.Stream.IsVideo ? task.Track.Stream.VideoQualityText : task.Track.Stream.AudioQualityText));

                result.Outputs.Add(task.OutputPath);
            }

            if (_progress != null)
            {
                _progress(1);
            }

            return result;
        }

        private static SplitTask CreateTask(TrackCandidate track, bool video, string outputDirectory)
        {
            string extension;
            if (video)
            {
                extension = FormatCompat.CanCopyVideoToMp4(track.Stream.Codec) ? ".mp4" : ".mkv";
            }
            else
            {
                extension = FormatCompat.CanCopyAudioToMp4(track.Stream.Codec) ? ".m4a" : ".mka";
            }

            string stem = Util.SanitizeFileName(track.File.Stem);
            string baseName = stem + (video ? "-视频" : "-音频");

            return new SplitTask
            {
                Track = track,
                Video = video,
                Extension = extension,
                OutputPath = Util.UniquePath(outputDirectory, baseName, extension)
            };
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
