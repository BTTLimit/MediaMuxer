using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AvMuxer
{
    internal sealed class CliOptions
    {
        public bool Batch;
        public bool Help;
        public readonly List<string> Files = new List<string>();
        public string LogPath;
        public string OutDir;
        public double? Tolerance;

        public static CliOptions Parse(string[] args)
        {
            var options = new CliOptions();
            if (args == null)
            {
                return options;
            }

            for (int i = 0; i < args.Length; i++)
            {
                string arg = args[i] ?? string.Empty;
                switch (arg.ToLowerInvariant())
                {
                    case "--batch":
                        options.Batch = true;
                        break;
                    case "--help":
                    case "-h":
                    case "/?":
                        options.Help = true;
                        break;
                    case "--log":
                        if (i + 1 < args.Length)
                        {
                            options.LogPath = args[++i];
                        }
                        break;
                    case "--out":
                        if (i + 1 < args.Length)
                        {
                            options.OutDir = args[++i];
                        }
                        break;
                    case "--tolerance":
                        if (i + 1 < args.Length)
                        {
                            double value;
                            if (double.TryParse(args[++i], System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out value))
                            {
                                options.Tolerance = value;
                            }
                        }
                        break;
                    case "--":
                        for (int j = i + 1; j < args.Length; j++)
                        {
                            options.Files.Add(args[j]);
                        }

                        i = args.Length;
                        break;
                    default:
                        if (arg.StartsWith("--", StringComparison.Ordinal))
                        {
                            break;
                        }

                        options.Files.Add(arg);
                        break;
                }
            }

            return options;
        }

        public static string Usage()
        {
            var sb = new StringBuilder();
            sb.AppendLine("音视频合成器 " + Util.AppVersion);
            sb.AppendLine();
            sb.AppendLine("用法：");
            sb.AppendLine("  音视频合成器.exe <文件>            启动界面并自动处理");
            sb.AppendLine("  音视频合成器.exe --batch <文件> --log <日志> [--out <目录>] [--tolerance <秒>]");
            sb.AppendLine();
            sb.AppendLine("说明：");
            sb.AppendLine("  把任意一个音视频文件（如 m4s）拖到程序图标上，程序会按文件内容");
            sb.AppendLine("  （不依赖扩展名）扫描同一目录，找到可合并的其他音视频轨道。");
            sb.AppendLine("  界面模式下，完整视频会打开轨道选择框，可拆分或改配其他轨道；");
            sb.AppendLine("  批量模式不能弹窗，会自动选择最佳画质视频轨道 + 最佳音质音频轨道。");
            sb.AppendLine("  输出优先为 MP4；编码放不进 MP4 时改用 MKV。合成/拆分均为流复制，不重新编码。");
            return sb.ToString();
        }
    }

    internal static class BatchRunner
    {
        public static int Run(CliOptions options)
        {
            string logPath = string.IsNullOrEmpty(options.LogPath)
                ? Path.Combine(Path.GetTempPath(), "avmuxer-batch.log")
                : options.LogPath;

            StreamWriter writer = null;
            try
            {
                string directory = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                writer = new StreamWriter(logPath, false, new UTF8Encoding(true));
                writer.AutoFlush = true;
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show(
                    "无法写入日志文件：" + logPath + "\r\n" + ex.Message,
                    "音视频合成器",
                    System.Windows.Forms.MessageBoxButtons.OK,
                    System.Windows.Forms.MessageBoxIcon.Error);
                return 1;
            }

            int exitCode = 0;
            try
            {
                LogHandler log = delegate(LogLevel level, string message)
                {
                    writer.WriteLine(string.Format(
                        "{0} [{1}] {2}",
                        DateTime.Now.ToString("HH:mm:ss"),
                        level.ToString().ToUpperInvariant(),
                        message));
                };

                log(LogLevel.Info, "命令行参数：" + string.Join(" ", options.Files.ToArray()));
                log(LogLevel.Detail, "日志文件：" + logPath);

                AppConfig config = AppConfig.Load();
                if (!string.IsNullOrEmpty(options.OutDir))
                {
                    config.OutputDirectory = options.OutDir;
                }

                if (options.Tolerance.HasValue && options.Tolerance.Value > 0.05)
                {
                    config.ToleranceSeconds = options.Tolerance.Value;
                }

                if (FfmpegLocator.Find(config) == null)
                {
                    log(LogLevel.Error, "未找到 ffmpeg / ffprobe，请安装后重试。");
                    writer.WriteLine("EXIT=3");
                    return 3;
                }

                if (options.Files.Count == 0)
                {
                    log(LogLevel.Error, "没有指定要处理的文件。");
                    writer.WriteLine(CliOptions.Usage());
                    writer.WriteLine("EXIT=4");
                    return 4;
                }

                int failures = 0;
                int noMatches = 0;
                int completed = 0;

                foreach (string file in options.Files)
                {
                    log(LogLevel.Info, "========== " + file + " ==========");

                    var runner = new JobRunner(
                        config,
                        log,
                        delegate(string stage) { log(LogLevel.Detail, stage); },
                        delegate(double value) { log(LogLevel.Detail, string.Format("进度 {0:0}%", value * 100)); },
                        null);

                    JobResult result;
                    try
                    {
                        result = runner.Run(file, null);
                    }
                    catch (Exception ex)
                    {
                        result = JobResult.Fail("处理异常：" + ex.Message, false);
                    }

                    if (result.Success)
                    {
                        completed++;
                        log(LogLevel.Success, string.Format("RESULT=OK OUTPUT={0}", result.OutputPath));
                    }
                    else
                    {
                        if (result.NoMatch)
                        {
                            noMatches++;
                        }
                        else
                        {
                            failures++;
                        }

                        log(LogLevel.Error, "RESULT=FAIL " + result.Message);
                    }
                }

                log(LogLevel.Info, string.Format(
                    "汇总：成功 {0}，未匹配 {1}，失败 {2}。",
                    completed,
                    noMatches,
                    failures));

                exitCode = failures > 0 ? 1 : (noMatches > 0 ? 2 : 0);
                writer.WriteLine("EXIT=" + exitCode);
                return exitCode;
            }
            catch (Exception ex)
            {
                try
                {
                    writer.WriteLine("EXIT=1");
                    writer.WriteLine("异常：" + ex);
                }
                catch
                {
                }

                return 1;
            }
            finally
            {
                try
                {
                    writer.Dispose();
                }
                catch
                {
                }
            }
        }
    }
}
