using System;
using System.Collections.Generic;
using System.IO;

namespace AvMuxer
{
    internal static class FfmpegLocator
    {
        public static string Find(AppConfig config)
        {
            foreach (string candidate in Candidates(config))
            {
                try
                {
                    if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate) && File.Exists(ProbeFor(candidate)))
                    {
                        return candidate;
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        public static string ProbeFor(string ffmpegExe)
        {
            string dir = Path.GetDirectoryName(ffmpegExe);
            return string.IsNullOrEmpty(dir) ? "ffprobe.exe" : Path.Combine(dir, "ffprobe.exe");
        }

        private static IEnumerable<string> Candidates(AppConfig config)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;

            var explicitPaths = new List<string>();
            if (config != null && !string.IsNullOrEmpty(config.FfmpegPath))
            {
                explicitPaths.Add(config.FfmpegPath);
            }

            explicitPaths.Add(Path.Combine(baseDir, "ffmpeg.exe"));
            explicitPaths.Add(Path.Combine(baseDir, "ffmpeg", "bin", "ffmpeg.exe"));
            explicitPaths.Add(Path.Combine(baseDir, "bin", "ffmpeg.exe"));
            explicitPaths.Add(Path.Combine(baseDir, "ffmpeg", "ffmpeg.exe"));

            foreach (string path in explicitPaths)
            {
                string full = SafeFullPath(path);
                if (seen.Add(full))
                {
                    yield return full;
                }
            }

            string pathVariable = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string raw in pathVariable.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string entry = raw.Trim().Trim('"');
                if (entry.Length == 0)
                {
                    continue;
                }

                string full = SafeFullPath(Path.Combine(entry, "ffmpeg.exe"));
                if (seen.Add(full))
                {
                    yield return full;
                }
            }

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var known = new List<string>
            {
                @"C:\ffmpeg\bin\ffmpeg.exe",
                Path.Combine(programFiles ?? string.Empty, "ffmpeg", "bin", "ffmpeg.exe"),
                Path.Combine(localAppData ?? string.Empty, "Microsoft", "WinGet", "Links", "ffmpeg.exe"),
                Path.Combine(userProfile ?? string.Empty, "scoop", "shims", "ffmpeg.exe"),
                @"C:\ProgramData\chocolatey\bin\ffmpeg.exe"
            };

            foreach (string path in known)
            {
                string full = SafeFullPath(path);
                if (full.Length > 0 && seen.Add(full))
                {
                    yield return full;
                }
            }
        }

        private static string SafeFullPath(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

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

    internal static class FfmpegSetup
    {
        /// <summary>
        /// 确保 ffmpeg 可用；找不到时引导用户选择或打开下载页。
        /// </summary>
        public static bool Ensure(AppConfig config, System.Windows.Forms.IWin32Window owner)
        {
            if (FfmpegLocator.Find(config) != null)
            {
                return true;
            }

            while (true)
            {
                string message =
                    "没有找到 ffmpeg。\r\n\r\n" +
                    "本程序依赖 ffmpeg / ffprobe 读取时长并合成视频。\r\n\r\n" +
                    "· 点“是”：手动选择 ffmpeg.exe\r\n" +
                    "· 点“否”：打开下载页面（下载后解压，再回来选一次）\r\n" +
                    "· 点“取消”：暂不使用";

                System.Windows.Forms.DialogResult result = System.Windows.Forms.MessageBox.Show(
                    owner,
                    message,
                    "缺少 ffmpeg",
                    System.Windows.Forms.MessageBoxButtons.YesNoCancel,
                    System.Windows.Forms.MessageBoxIcon.Warning);

                if (result == System.Windows.Forms.DialogResult.Yes)
                {
                    using (var dialog = new System.Windows.Forms.OpenFileDialog())
                    {
                        dialog.Title = "选择 ffmpeg.exe";
                        dialog.Filter = "ffmpeg.exe|ffmpeg.exe|可执行文件 (*.exe)|*.exe";
                        dialog.CheckFileExists = true;
                        if (dialog.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                        {
                            string probe = FfmpegLocator.ProbeFor(dialog.FileName);
                            if (!File.Exists(probe))
                            {
                                System.Windows.Forms.MessageBox.Show(
                                    owner,
                                    "所选目录里缺少 ffprobe.exe。\r\n请选择完整的 ffmpeg 发行包中的 bin\\ffmpeg.exe。",
                                    "ffprobe 缺失",
                                    System.Windows.Forms.MessageBoxButtons.OK,
                                    System.Windows.Forms.MessageBoxIcon.Warning);
                                continue;
                            }

                            config.FfmpegPath = dialog.FileName;
                            config.Save();
                            return true;
                        }
                    }

                    continue;
                }

                if (result == System.Windows.Forms.DialogResult.No)
                {
                    try
                    {
                        System.Diagnostics.Process.Start("https://www.gyan.dev/ffmpeg/builds/");
                    }
                    catch
                    {
                    }

                    return false;
                }

                return false;
            }
        }
    }
}
