using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvMuxer
{
    internal static class Util
    {
        /// <summary>
        /// 程序版本号（取自 AssemblyVersion，形如 1.3.0），界面、命令行帮助与打包文件名共用。
        /// </summary>
        public static string AppVersion
        {
            get
            {
                Version version = typeof(Util).Assembly.GetName().Version;
                if (version == null)
                {
                    return "1.0";
                }

                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.{1}.{2}",
                    version.Major,
                    version.Minor,
                    version.Build);
            }
        }

        public static string FormatDuration(double seconds)
        {
            if (seconds <= 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                return "未知时长";
            }

            TimeSpan t = TimeSpan.FromSeconds(seconds);
            if (t.TotalHours >= 1)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}.{3:000}",
                    (int)t.TotalHours, t.Minutes, t.Seconds, t.Milliseconds);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:000}",
                t.Minutes, t.Seconds, t.Milliseconds);
        }

        public static string FormatBitRate(long bitsPerSecond)
        {
            if (bitsPerSecond <= 0)
            {
                return "码率未知";
            }

            if (bitsPerSecond >= 1000000)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} Mbps", bitsPerSecond / 1000000.0);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0} kbps", bitsPerSecond / 1000.0);
        }

        public static string FormatFps(double frameRate)
        {
            if (frameRate <= 0 || double.IsNaN(frameRate) || double.IsInfinity(frameRate))
            {
                return "帧率未知";
            }

            double rounded = Math.Round(frameRate);
            if (Math.Abs(frameRate - rounded) < 0.01)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0} fps", rounded);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0.00} fps", frameRate);
        }

        public static string FormatSampleRate(int sampleRate)
        {
            if (sampleRate <= 0)
            {
                return "采样率未知";
            }

            if (sampleRate % 1000 == 0)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} kHz", sampleRate / 1000);
            }

            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} kHz", sampleRate / 1000.0);
        }

        public static string FormatChannels(int channels)
        {
            if (channels <= 0)
            {
                return "声道未知";
            }

            if (channels == 1)
            {
                return "单声道";
            }

            if (channels == 2)
            {
                return "立体声";
            }

            return string.Format(CultureInfo.InvariantCulture, "{0} 声道", channels);
        }

        public static string LanguageName(string code)
        {
            if (string.IsNullOrEmpty(code))
            {
                return string.Empty;
            }

            switch (code.Trim().ToLowerInvariant())
            {
                case "chi":
                case "zho":
                case "zh":
                case "cmn":
                    return "中文";
                case "eng":
                case "en":
                    return "英语";
                case "jpn":
                case "ja":
                    return "日语";
                case "kor":
                case "ko":
                    return "韩语";
                case "fra":
                case "fre":
                case "fr":
                    return "法语";
                case "deu":
                case "ger":
                case "de":
                    return "德语";
                case "spa":
                case "es":
                    return "西班牙语";
                case "rus":
                case "ru":
                    return "俄语";
                case "por":
                case "pt":
                    return "葡萄牙语";
                case "ita":
                case "it":
                    return "意大利语";
                case "und":
                    return "未标注";
                default:
                    return code.ToUpperInvariant();
            }
        }

        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "合并视频";
            }

            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            name = name.Trim().TrimEnd('.', ' ');
            if (name.Length == 0)
            {
                return "合并视频";
            }

            if (name.Length > 100)
            {
                name = name.Substring(0, 100).TrimEnd('.', ' ');
            }

            return name;
        }

        public static string UniquePath(string directory, string baseName, string extension)
        {
            if (string.IsNullOrEmpty(directory))
            {
                directory = ".";
            }

            if (string.IsNullOrEmpty(baseName))
            {
                baseName = "合并视频";
            }

            if (string.IsNullOrEmpty(extension))
            {
                extension = ".mp4";
            }

            if (!extension.StartsWith(".", StringComparison.Ordinal))
            {
                extension = "." + extension;
            }

            string candidate = Path.Combine(directory, baseName + extension);
            for (int index = 2; index <= 9999; index++)
            {
                if (!File.Exists(candidate))
                {
                    return candidate;
                }

                candidate = Path.Combine(
                    directory,
                    string.Format(CultureInfo.InvariantCulture, "{0}-{1}{2}", baseName, index, extension));
            }

            return Path.Combine(
                directory,
                string.Format(CultureInfo.InvariantCulture, "{0}-{1}{2}", baseName, Guid.NewGuid().ToString("N").Substring(0, 6), extension));
        }

        public static string FormatSize(long bytes)
        {            if (bytes <= 0)
            {
                return "0 B";
            }

            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double value = bytes;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return unit == 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0} {1}", value, units[unit])
                : string.Format(CultureInfo.InvariantCulture, "{0:0.0} {1}", value, units[unit]);
        }

        public static string Quote(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }

            var sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            foreach (char c in value)
            {
                if (c == '"')
                {
                    sb.Append("\\\"");
                }
                else
                {
                    sb.Append(c);
                }
            }

            sb.Append('"');
            return sb.ToString();
        }

        public static string TrimForLog(string text, int maxLength)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            text = text.Trim();
            if (text.Length <= maxLength)
            {
                return text;
            }

            return text.Substring(0, maxLength) + "…";
        }

        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }

            try
            {
                return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
