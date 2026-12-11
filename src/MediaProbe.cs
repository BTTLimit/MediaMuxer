using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvMuxer
{
    /// <summary>
    /// 进程调用封装：异步读取 stdout/stderr，支持超时与取消，避免管道死锁。
    /// </summary>
    internal static class Proc
    {
        private static readonly List<Process> Running = new List<Process>();

        public static void KillAll()
        {
            lock (Running)
            {
                foreach (Process process in Running)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            process.Kill();
                        }
                    }
                    catch
                    {
                    }
                }

                Running.Clear();
            }
        }

        public static int Run(
            string exe,
            string arguments,
            int timeoutMs,
            Action<string> onStdout,
            Action<string> onStderr,
            Func<bool> isCancelled,
            out bool timedOut,
            out bool cancelled)
        {
            timedOut = false;
            cancelled = false;

            var psi = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? Environment.CurrentDirectory
            };

            using (var process = new Process())
            {
                process.StartInfo = psi;

                if (onStdout != null)
                {
                    process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null && onStdout != null)
                        {
                            try { onStdout(e.Data); }
                            catch { }
                        }
                    };
                }

                if (onStderr != null)
                {
                    process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null && onStderr != null)
                        {
                            try { onStderr(e.Data); }
                            catch { }
                        }
                    };
                }

                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    if (onStderr != null)
                    {
                        onStderr("无法启动进程：" + ex.Message);
                    }

                    return -1;
                }

                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                lock (Running)
                {
                    Running.Add(process);
                }

                var watch = Stopwatch.StartNew();
                while (!process.WaitForExit(100))
                {
                    if (isCancelled != null && isCancelled())
                    {
                        cancelled = true;
                        Kill(process);
                        process.WaitForExit(4000);
                        break;
                    }

                    if (timeoutMs > 0 && watch.ElapsedMilliseconds > timeoutMs)
                    {
                        timedOut = true;
                        Kill(process);
                        process.WaitForExit(4000);
                        break;
                    }
                }

                // 确保异步输出回调全部结束。
                try { process.WaitForExit(); }
                catch { }

                lock (Running)
                {
                    Running.Remove(process);
                }

                try
                {
                    return process.HasExited ? process.ExitCode : -1;
                }
                catch
                {
                    return -1;
                }
            }
        }

        private static void Kill(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch
            {
            }
        }
    }

    internal static class MediaProbe
    {
        private static readonly System.Web.Script.Serialization.JavaScriptSerializer Serializer =
            new System.Web.Script.Serialization.JavaScriptSerializer();

        private sealed class CacheEntry
        {
            public long Length;
            public DateTime LastWriteUtc;
            public MediaInfo Info;
        }

        private static readonly object CacheLock = new object();
        private static readonly Dictionary<string, CacheEntry> Cache =
            new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);

        private const int CacheLimit = 4000;

        public static MediaInfo Probe(string path, string ffprobeExe)
        {
            string full = SafeFullPath(path);
            long length = 0;
            DateTime lastWrite = DateTime.MinValue;

            try
            {
                var fi = new FileInfo(full);
                if (fi.Exists)
                {
                    length = fi.Length;
                    lastWrite = fi.LastWriteTimeUtc;
                }
            }
            catch
            {
            }

            lock (CacheLock)
            {
                CacheEntry cached;
                if (Cache.TryGetValue(full, out cached) &&
                    cached.Length == length &&
                    cached.LastWriteUtc == lastWrite)
                {
                    return cached.Info;
                }
            }

            MediaInfo info = ProbeCore(full, ffprobeExe, length);

            lock (CacheLock)
            {
                if (Cache.Count >= CacheLimit)
                {
                    Cache.Clear();
                }

                Cache[full] = new CacheEntry { Length = length, LastWriteUtc = lastWrite, Info = info };
            }

            return info;
        }

        public static void ClearCache()
        {
            lock (CacheLock)
            {
                Cache.Clear();
            }
        }

        private static MediaInfo ProbeCore(string path, string ffprobeExe, long size)
        {
            var info = new MediaInfo { Path = path, Size = size };

            if (string.IsNullOrEmpty(ffprobeExe) || !File.Exists(ffprobeExe))
            {
                info.ProbeError = "未找到 ffprobe.exe";
                return info;
            }

            string args = "-v error -show_format -show_streams -print_format json " + Util.Quote(path);
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            bool timedOut;
            bool cancelled;
            int exitCode = Proc.Run(
                ffprobeExe,
                args,
                25000,
                delegate(string line) { stdout.AppendLine(line); },
                delegate(string line) { stderr.AppendLine(line); },
                null,
                out timedOut,
                out cancelled);

            if (timedOut)
            {
                info.ProbeError = "读取媒体信息超时";
                return info;
            }

            if (exitCode != 0)
            {
                info.ProbeError = Util.TrimForLog(stderr.ToString(), 300);
                if (string.IsNullOrEmpty(info.ProbeError))
                {
                    info.ProbeError = "ffprobe 返回错误码 " + exitCode;
                }

                return info;
            }

            try
            {
                object root = Serializer.DeserializeObject(stdout.ToString());
                var rootDict = root as Dictionary<string, object>;
                if (rootDict == null)
                {
                    info.ProbeError = "无法解析 ffprobe 输出";
                    return info;
                }

                double formatDuration = 0;
                object formatObj;
                Dictionary<string, object> format = null;
                if (rootDict.TryGetValue("format", out formatObj))
                {
                    format = formatObj as Dictionary<string, object>;
                    if (format != null)
                    {
                        formatDuration = ToDouble(format, "duration");
                        info.BitRate = (long)ToDouble(format, "bit_rate");
                        info.FormatName = ToStringValue(format, "format_name");
                    }
                }

                double bestDuration = formatDuration;
                object streamsObj;
                var streams = new List<Dictionary<string, object>>();
                if (rootDict.TryGetValue("streams", out streamsObj))
                {
                    object[] array = streamsObj as object[];
                    if (array != null)
                    {
                        foreach (object item in array)
                        {
                            var stream = item as Dictionary<string, object>;
                            if (stream != null)
                            {
                                streams.Add(stream);
                            }
                        }
                    }
                }

                if (streams.Count == 0)
                {
                    info.ProbeError = "文件中没有可识别的媒体流";
                    return info;
                }

                foreach (Dictionary<string, object> stream in streams)
                {
                    string type = ToStringValue(stream, "codec_type");
                    if (type != "video" && type != "audio")
                    {
                        continue;
                    }

                    var streamInfo = new MediaStreamInfo
                    {
                        Index = (int)ToDouble(stream, "index"),
                        Type = type,
                        Codec = ToStringValue(stream, "codec_name"),
                        BitRate = (long)ToDouble(stream, "bit_rate"),
                        Duration = ToDouble(stream, "duration"),
                        Language = GetTag(stream, "language"),
                        Title = GetTag(stream, "title"),
                        IsAttachedPicture = type == "video" && IsAttachedPicture(stream)
                    };

                    if (streamInfo.Duration > bestDuration)
                    {
                        bestDuration = streamInfo.Duration;
                    }

                    if (streamInfo.IsVideo)
                    {
                        streamInfo.Width = (int)ToDouble(stream, "width");
                        streamInfo.Height = (int)ToDouble(stream, "height");
                        streamInfo.FrameRate = FirstPositive(
                            ParseRate(ToStringValue(stream, "avg_frame_rate")),
                            ParseRate(ToStringValue(stream, "r_frame_rate")));
                        streamInfo.IsHdr = IsHdrTransfer(ToStringValue(stream, "color_transfer"));
                    }
                    else
                    {
                        streamInfo.SampleRate = (int)ToDouble(stream, "sample_rate");
                        streamInfo.Channels = (int)ToDouble(stream, "channels");
                        streamInfo.BitDepth = Math.Max(
                            (int)ToDouble(stream, "bits_per_raw_sample"),
                            (int)ToDouble(stream, "bits_per_sample"));
                    }

                    info.Streams.Add(streamInfo);
                }

                MediaStreamInfo bestVideo = null;
                MediaStreamInfo bestAudio = null;

                foreach (MediaStreamInfo stream in info.Streams)
                {
                    if (stream.IsVideo && !stream.IsAttachedPicture)
                    {
                        if (bestVideo == null || Quality.CompareVideoStreams(stream, bestVideo) > 0)
                        {
                            bestVideo = stream;
                        }
                    }
                    else if (stream.IsAudio)
                    {
                        if (bestAudio == null || Quality.CompareAudioStreams(stream, bestAudio) > 0)
                        {
                            bestAudio = stream;
                        }
                    }
                }

                info.BestVideoStream = bestVideo;
                info.BestAudioStream = bestAudio;

                if (bestVideo != null)
                {
                    info.HasVideo = true;
                    info.Width = bestVideo.Width;
                    info.Height = bestVideo.Height;
                    info.VideoCodec = bestVideo.Codec;
                    info.FrameRate = bestVideo.FrameRate;
                    info.VideoBitRate = bestVideo.BitRate;
                    info.IsHdr = bestVideo.IsHdr;
                }

                if (bestAudio != null)
                {
                    info.HasAudio = true;
                    info.AudioCodec = bestAudio.Codec;
                    info.AudioBitRate = bestAudio.BitRate;
                    info.AudioSampleRate = bestAudio.SampleRate;
                    info.AudioChannels = bestAudio.Channels;
                    info.AudioBitDepth = bestAudio.BitDepth;
                }

                if (info.BitRate <= 0)
                {
                    long maxStreamBitRate = 0;
                    foreach (MediaStreamInfo stream in info.Streams)
                    {
                        maxStreamBitRate = Math.Max(maxStreamBitRate, stream.BitRate);
                    }

                    info.BitRate = maxStreamBitRate;
                }

                if (info.VideoBitRate <= 0 && info.HasVideo && !info.HasAudio)
                {
                    info.VideoBitRate = info.BitRate;
                }

                if (info.AudioBitRate <= 0 && info.HasAudio && !info.HasVideo)
                {
                    info.AudioBitRate = info.BitRate;
                }

                info.Duration = bestDuration > 0 ? bestDuration : 0;

                // 少数分片 m4s 没有写入时长；用“体积 / 码率”估算，避免完全无法配对。
                if (info.Duration <= 0 && info.BitRate > 0 && info.Size > 0)
                {
                    double estimate = info.Size * 8.0 / info.BitRate;
                    if (estimate >= 1 && estimate <= 24 * 3600)
                    {
                        info.Duration = estimate;
                        info.DurationEstimated = true;
                    }
                }

                info.ProbeOk = true;
            }
            catch (Exception ex)
            {
                info.ProbeError = "解析媒体信息失败：" + ex.Message;
            }

            return info;
        }

        private static double FirstPositive(double first, double second)
        {
            if (first > 0.01 && first < 1000)
            {
                return first;
            }

            if (second > 0.01 && second < 1000)
            {
                return second;
            }

            return 0;
        }

        private static double ParseRate(string value)
        {
            if (string.IsNullOrEmpty(value) || value == "0/0")
            {
                return 0;
            }

            int slash = value.IndexOf('/');
            if (slash > 0)
            {
                double numerator;
                double denominator;
                if (double.TryParse(value.Substring(0, slash), NumberStyles.Float, CultureInfo.InvariantCulture, out numerator) &&
                    double.TryParse(value.Substring(slash + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out denominator) &&
                    denominator != 0)
                {
                    return numerator / denominator;
                }
            }

            double direct;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out direct))
            {
                return direct;
            }

            return 0;
        }

        private static bool IsHdrTransfer(string transfer)
        {
            return string.Equals(transfer, "smpte2084", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(transfer, "arib-std-b67", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetTag(Dictionary<string, object> stream, string key)
        {
            object tagsObj;
            if (!stream.TryGetValue("tags", out tagsObj))
            {
                return string.Empty;
            }

            var tags = tagsObj as Dictionary<string, object>;
            return tags == null ? string.Empty : ToStringValue(tags, key);
        }

        private static bool IsAttachedPicture(Dictionary<string, object> stream)
        {
            object dispositionObj;
            if (!stream.TryGetValue("disposition", out dispositionObj))
            {
                return false;
            }

            var disposition = dispositionObj as Dictionary<string, object>;
            return disposition != null && (int)ToDouble(disposition, "attached_pic") == 1;
        }

        private static string ToStringValue(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict != null && dict.TryGetValue(key, out value) && value != null)
            {
                return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }

            return string.Empty;
        }

        private static double ToDouble(Dictionary<string, object> dict, string key)
        {
            object value;
            if (dict == null || !dict.TryGetValue(key, out value) || value == null)
            {
                return 0;
            }

            string text = Convert.ToString(value, CultureInfo.InvariantCulture);
            double result;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
            {
                return result;
            }

            return 0;
        }

        private static string SafeFullPath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch
            {
                return path;
            }
        }
    }
}
