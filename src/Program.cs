using System;
using System.Windows.Forms;

namespace AvMuxer
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            CliOptions options = CliOptions.Parse(args);

            if (options.Help)
            {
                MessageBox.Show(
                    CliOptions.Usage(),
                    "音视频合成器",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }

            if (options.Batch)
            {
                return BatchRunner.Run(options);
            }

            try
            {
                Native.SetProcessDPIAware();
            }
            catch
            {
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AppConfig config = AppConfig.Load();

            if (options.Tolerance.HasValue && options.Tolerance.Value > 0.05)
            {
                config.ToleranceSeconds = options.Tolerance.Value;
            }

            if (!string.IsNullOrEmpty(options.OutDir))
            {
                config.OutputDirectory = options.OutDir;
            }

            if (!SingleInstance.Acquire())
            {
                if (SingleInstance.Forward(options.Files.ToArray()))
                {
                    return 0;
                }

                MessageBox.Show(
                    "程序已经在运行，但无法把文件传给已打开的窗口。\r\n请关闭任务栏中的“音视频合成器”后重试。",
                    "音视频合成器",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return 0;
            }

            SingleInstance.StartServer(delegate(string[] paths)
            {
                MainForm form = MainForm.Current;
                if (form != null && !form.IsDisposed)
                {
                    form.EnqueueFiles(paths);
                }
            });

            try
            {
                using (var form = new MainForm(config, options.Files.ToArray()))
                {
                    Application.Run(form);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "程序遇到未处理的错误：\r\n" + ex,
                    "音视频合成器",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
            finally
            {
                Proc.KillAll();
                SingleInstance.Shutdown();
            }

            return 0;
        }
    }
}
