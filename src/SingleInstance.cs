using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace AvMuxer
{
    /// <summary>
    /// 单实例：第二次拖入文件时，把路径通过命名管道交给已运行的窗口。
    /// </summary>
    internal static class SingleInstance
    {
        private const string MutexName = "Local\\AvMuxer.SingleInstance.v1";
        private const string PipeName = "AvMuxer.Pipe.v1";

        private static Mutex _mutex;
        private static bool _owned;
        private static Thread _serverThread;
        private static volatile bool _stopping;
        private static Action<string[]> _onArgs;

        public static bool Acquire()
        {
            bool createdNew;
            _mutex = new Mutex(true, MutexName, out createdNew);
            _owned = createdNew;
            return createdNew;
        }

        public static void StartServer(Action<string[]> onArgs)
        {
            _onArgs = onArgs;
            _serverThread = new Thread(ServerLoop);
            _serverThread.IsBackground = true;
            _serverThread.Name = "SingleInstancePipe";
            _serverThread.Start();
        }

        public static bool Forward(string[] paths)
        {
            string payload = new JavaScriptSerializer().Serialize(paths ?? new string[0]);
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);

            while (DateTime.UtcNow < deadline)
            {
                try
                {
                    using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut))
                    {
                        client.Connect(500);
                        var writer = new StreamWriter(client, new UTF8Encoding(false));
                        writer.AutoFlush = true;
                        var reader = new StreamReader(client, Encoding.UTF8);
                        writer.WriteLine(payload);
                        string ack = reader.ReadLine();
                        return ack == "OK";
                    }
                }
                catch
                {
                    Thread.Sleep(100);
                }
            }

            return false;
        }

        public static void Shutdown()
        {
            _stopping = true;

            try
            {
                if (_owned && _mutex != null)
                {
                    _mutex.ReleaseMutex();
                }
            }
            catch
            {
            }

            try
            {
                if (_mutex != null)
                {
                    _mutex.Dispose();
                }
            }
            catch
            {
            }

            _mutex = null;
            _owned = false;
        }

        private static void ServerLoop()
        {
            while (!_stopping)
            {
                try
                {
                    using (var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.InOut,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.None))
                    {
                        server.WaitForConnection();

                        var reader = new StreamReader(server, Encoding.UTF8);
                        var writer = new StreamWriter(server, new UTF8Encoding(false));
                        writer.AutoFlush = true;

                        string payload = reader.ReadLine();
                        string[] paths = Deserialize(payload);
                        Action<string[]> callback = _onArgs;
                        if (callback != null)
                        {
                            callback(paths);
                        }

                        writer.WriteLine("OK");
                    }
                }
                catch (Exception)
                {
                    if (!_stopping)
                    {
                        Thread.Sleep(150);
                    }
                }
            }
        }

        private static string[] Deserialize(string payload)
        {
            if (string.IsNullOrEmpty(payload))
            {
                return new string[0];
            }

            try
            {
                string[] parsed = new JavaScriptSerializer().Deserialize<string[]>(payload);
                return parsed ?? new string[0];
            }
            catch
            {
                return new string[0];
            }
        }
    }
}
