using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace AvMuxer
{
    /// <summary>
    /// 极简配置：跟随 exe 的 config.ini（不可写时退回 %APPDATA%\AvMuxer\config.ini）。
    /// </summary>
    internal sealed class AppConfig
    {
        public string FfmpegPath = string.Empty;
        public double ToleranceSeconds = 1.0;
        public string OutputDirectory = string.Empty;

        private static readonly string ExeConfigPath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini");

        private static readonly string RoamingConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "AvMuxer",
            "config.ini");

        public static AppConfig Load()
        {
            var config = new AppConfig();
            string path = File.Exists(ExeConfigPath) ? ExeConfigPath : (File.Exists(RoamingConfigPath) ? RoamingConfigPath : null);
            if (path == null)
            {
                return config;
            }

            try
            {
                foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal) || line.StartsWith(";", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                    {
                        continue;
                    }

                    string key = line.Substring(0, eq).Trim().ToLowerInvariant();
                    string value = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "ffmpeg":
                            config.FfmpegPath = value;
                            break;
                        case "tolerance":
                            {
                                double d;
                                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d > 0.05 && d <= 10)
                                {
                                    config.ToleranceSeconds = d;
                                }
                            }
                            break;
                        case "output_dir":
                            config.OutputDirectory = value;
                            break;
                    }
                }
            }
            catch
            {
                // 配置损坏时使用默认值，不影响主流程。
            }

            return config;
        }

        public void Save()
        {
            string body = string.Format(
                CultureInfo.InvariantCulture,
                "# 音视频合成器配置{0}ffmpeg={1}{0}tolerance={2}{0}output_dir={3}{0}",
                Environment.NewLine,
                FfmpegPath ?? string.Empty,
                ToleranceSeconds,
                OutputDirectory ?? string.Empty);

            try
            {
                File.WriteAllText(ExeConfigPath, body, new UTF8Encoding(false));
                return;
            }
            catch
            {
                // exe 可能在只读目录，退回漫游目录。
            }

            try
            {
                string dir = Path.GetDirectoryName(RoamingConfigPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.WriteAllText(RoamingConfigPath, body, new UTF8Encoding(false));
            }
            catch
            {
                // 忽略保存失败。
            }
        }
    }
}
