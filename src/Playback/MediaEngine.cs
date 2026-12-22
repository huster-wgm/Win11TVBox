using System;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

partial class TV
{
    interface IPlayerEngine : IDisposable
    {
        void Send(params object[] command);
        string Poll(out object value, double timeout = 0);
        string ReadProperty(string name);
    }

    static bool HasMpv
    {
        get
        {
            return System.IO.File.Exists(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "libmpv-2.dll"));
        }
    }

    // libmpv client.h, x64. The deck owns the handle on the dispatcher thread.
    sealed class MediaEngine : IPlayerEngine
    {
        const string dll = "libmpv-2.dll";
        const int Flag = 3, Integer = 4, Number = 5;
        [StructLayout(LayoutKind.Sequential)]
        struct Event
        {
            public int Kind, Error;
            public ulong Token;
            public IntPtr Data;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Property
        {
            public IntPtr Name;
            public int Format;
            public IntPtr Data;
        }

        [DllImport(dll)]
        static extern IntPtr mpv_create();
        [DllImport(dll)]
        static extern int mpv_initialize(IntPtr ctx);
        [DllImport(dll)]
        static extern void mpv_terminate_destroy(IntPtr ctx);
        [DllImport(dll)]
        static extern int mpv_set_option_string(IntPtr ctx, string name, byte[] value);
        [DllImport(dll)]
        static extern int mpv_command_async(IntPtr ctx, ulong token, IntPtr[] args);
        [DllImport(dll)]
        static extern int mpv_observe_property(IntPtr ctx, ulong id, string name, int format);
        [DllImport(dll)]
        static extern int mpv_request_log_messages(IntPtr ctx, string level);
        [DllImport(dll)]
        static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);
        [DllImport(dll)]
        static extern IntPtr mpv_error_string(int code);
        [DllImport(dll)]
        static extern IntPtr mpv_get_property_string(IntPtr ctx, string name);
        [DllImport(dll)]
        static extern void mpv_free(IntPtr value);
        static string Utf8(IntPtr p)
        {
            if (p == IntPtr.Zero)
                return "";
            int n = 0;
            while (n < 16384 && Marshal.ReadByte(p, n) != 0)
                n++;
            if (n == 0)
                return "";
            var bytes = new byte[n];
            Marshal.Copy(p, bytes, 0, n);
            return Encoding.UTF8.GetString(bytes);
        }

        public string ReadProperty(string name)
        {
            var ctx = handle;
            if (ctx == IntPtr.Zero)
                return "";
            var p = mpv_get_property_string(ctx, name);
            if (p == IntPtr.Zero)
                return "";
            try
            {
                return Utf8(p);
            }
            finally
            {
                mpv_free(p);
            }
        }

        static void Check(int code, string action)
        {
            if (code < 0)
                throw new InvalidOperationException(action + " · " + Utf8(mpv_error_string(code)));
        }

        IntPtr handle;
        static byte[] Bytes(object value)
        {
            var s = value is bool ? ((bool)value ? "yes" : "no") : Convert.ToString(value, CultureInfo.InvariantCulture);
            if (s.IndexOf('\0') >= 0)
                throw new ArgumentException("参数含空字符");
            return Encoding.UTF8.GetBytes(s + "\0");
        }

        void Option(string key, object value)
        {
            Check(mpv_set_option_string(handle, key, Bytes(value)), key);
        }

        Action<string> startup;
        LibMpvStream ranges;
        public MediaEngine(IntPtr window, string ua, string referer, int volume, bool mute, bool audio, Action<string> trace = null, string bd5 = null)
        {
            startup = trace;
            if (!HasMpv)
                throw new InvalidOperationException("此功能需要完整版播放组件");
            try
            {
                // Start the first range before the initial DLL load and video setup.
                if (bd5 != null)
                    ranges = new LibMpvStream(bd5, ua, referer);
                handle = mpv_create();
                if (handle == IntPtr.Zero)
                    throw new InvalidOperationException("无法创建 libmpv");
                foreach (var key in new[]
                {
                    "config",
                    "load-scripts",
                    "ytdl",
                    "osc",
                    "input-default-bindings",
                    "input-vo-keyboard",
                    "input-cursor",
                    "load-unsafe-playlists",
                    "autoload-files",
                    "terminal"
                }

                )
                    Option(key, false);
                Option("idle", true);
                Option("network-timeout", window == IntPtr.Zero ? 8 : 15);
                if (!String.IsNullOrEmpty(ua))
                    Option("user-agent", ua);
                if (referer != null)
                    Option("referrer", referer);
                if (window == IntPtr.Zero)
                {
                    Option("vo", "null");
                    Option("ao", "null");
                    Option(audio ? "video" : "audio", false);
                }
                else
                {
                    Option("wid", window.ToInt64());
                    Option("volume", volume);
                    Option("mute", mute);
                    if (audio)
                        Option("video", false);
                }

                Check(mpv_initialize(handle), "初始化 libmpv");
                if (ranges != null)
                    Check(ranges.Register(handle), "立播分段读取");
                Check(mpv_request_log_messages(handle, trace == null ? "warn" : "debug"), "日志");
                ulong id = 0;
                foreach (var name in new[]
                {
                    "duration",
                    "width",
                    "height",
                    "pause",
                    "mute",
                    "time-pos"
                }

                )
                {
                    int format = name == "pause" || name == "mute" ? Flag : name == "width" || name == "height" ? Integer : Number;
                    Check(mpv_observe_property(handle, ++id, name, format), name);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Send(params object[] command)
        {
            var ctx = handle;
            if (ctx == IntPtr.Zero)
                return;
            if (ranges != null && (string)command[0] == "loadfile")
                command[1] = LibMpvStream.Location;
            var args = new IntPtr[command.Length + 1];
            try
            {
                for (int i = 0; i < command.Length; i++)
                {
                    var data = Bytes(command[i]);
                    args[i] = Marshal.AllocHGlobal(data.Length);
                    Marshal.Copy(data, 0, args[i], data.Length);
                }

                Check(mpv_command_async(ctx, (string)command[0] == "loadfile" ? 1UL : (string)command[0] == "sub-add" ? 2UL : 0UL, args), "播放指令");
            }
            finally
            {
                foreach (var p in args)
                    if (p != IntPtr.Zero)
                        Marshal.FreeHGlobal(p);
            }
        }

        // Copy event data before the next wait. Never block the window's message pump.
        public string Poll(out object value, double timeout = 0)
        {
            value = null;
            var ctx = handle;
            if (ctx == IntPtr.Zero)
                return null;
            var e = Marshal.PtrToStructure<Event>(mpv_wait_event(ctx, timeout));
            switch (e.Kind)
            {
                case 0:
                    return null;
                case 1:
                    throw new InvalidOperationException("播放内核已退出");
                case 2:
                    value = Utf8(Marshal.ReadIntPtr(e.Data, 2 * IntPtr.Size));
                    if (startup != null)
                    {
                        string msg = value as string ?? "";
                        foreach (var marker in new[]
                        {
                            "stream opened",
                            "Trying demuxers",
                            "Detected file format",
                            "first video frame"
                        }

                        )
                            if (msg.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                                startup(marker);
                    }

                    return "log";
                case 6:
                    if (startup != null)
                        startup("开始打开");
                    break;
                case 8:
                    if (startup != null)
                    {
                        startup("媒体加载完成" + (ranges == null ? "" : ranges.Stats));
                    }

                    break;
                case 17:
                    if (startup != null)
                        startup("视频输出配置");
                    break;
                case 21:
                    if (startup != null)
                    {
                        startup("播放启动");
                        startup = null;
                        mpv_request_log_messages(ctx, "warn");
                    }

                    break;
                case 5:
                    if (e.Token == 2)
                        return e.Error < 0 ? "comments-error" : "comments-ready";
                    if (e.Token == 1)
                        Check(e.Error, "打开媒体");
                    break;
                case 7:
                    int reason = Marshal.ReadInt32(e.Data);
                    if (reason == 4)
                    {
                        int code = Marshal.ReadInt32(e.Data, 4);
                        value = Utf8(mpv_error_string(code));
                        return "error";
                    }

                    if (reason == 0)
                        return "eof";
                    break;
                case 22:
                    var prop = Marshal.PtrToStructure<Property>(e.Data);
                    if (prop.Data == IntPtr.Zero)
                        break;
                    switch (prop.Format)
                    {
                        case Number:
                            value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(prop.Data));
                            break;
                        case Integer:
                            value = Marshal.ReadInt64(prop.Data);
                            break;
                        case Flag:
                            value = Marshal.ReadInt32(prop.Data) != 0;
                            break;
                        default:
                            return "";
                    }

                    return Utf8(prop.Name);
            }

            return "";
        }

        public void Dispose()
        {
            var old = handle;
            handle = IntPtr.Zero;
            // Destroying an embedded output can wait for messages on the owning HWND.
            var source = ranges;
            if (old != IntPtr.Zero || source != null)
                Task.Run(() =>
                {
                    if (source != null)
                        source.Stop();
                    if (old != IntPtr.Zero)
                        mpv_terminate_destroy(old);
                    GC.KeepAlive(source);
                });
        }
    }

    // Read status codes from the decoder without exposing request URLs or headers.
    static readonly System.Text.RegularExpressions.Regex mediaHttp = new System.Text.RegularExpressions.Regex(@"(?i)\bHTTP(?:/\d(?:\.\d)?)?\s+(?:error\s+)?([45][0-9]{2})\b|\b(403)\s+forbidden\b");
    static int HttpFailure(string message)
    {
        var m = mediaHttp.Match(message ?? "");
        return !m.Success ? 0 : Int32.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, CultureInfo.InvariantCulture);
    }

    static string StreamFailure(int code)
    {
        string reason = code == 404 || code == 410 ? "未找到视频流，线路可能已失效" : code == 403 || code == 401 ? "播放服务器拒绝了请求" : code == 429 ? "播放服务器请求过多" : code == 408 || code == 504 ? "播放服务器响应超时" : code >= 500 ? "播放服务器暂不可用" : "媒体请求失败";
        return reason + " (HTTP " + code + ")";
    }

    static int ProbeMedia(bool audio)
    {
        try
        {
            var input = Json(Encoding.UTF8.GetString(Convert.FromBase64String(Console.ReadLine())));
            var url = Read(input, "url");
            if (!Media(url))
                return 2;
            return ProbeStream(url, Read(input, "ua"), audio);
        }
        catch (Exception)
        {
            return 4;
        }
    }

    static int ProbeStream(string url, string ua, bool audio)
    {
        using (var player = new MediaEngine(IntPtr.Zero, ua, null, 0, true, audio))
        {
            player.Send("loadfile", url, "replace");
            var timer = Stopwatch.StartNew();
            bool video = false;
            int status = 0;
            while (timer.ElapsedMilliseconds < 15000)
            {
                object data;
                switch (player.Poll(out data, .1))
                {
                    case "log":
                        int code = HttpFailure(data as string);
                        if (code != 0)
                            status = code;
                        break;
                    case "error":
                    case "eof":
                        return status != 0 ? status : 3;
                    case "width":
                        video = Convert.ToInt32(data) > 0;
                        break;
                    case "time-pos":
                        status = 0;
                        if ((audio || video) && Convert.ToDouble(data) > .9)
                            return 0;
                        break;
                }
            }

            return status != 0 ? status : 5;
        }
    }

    async Task<int> CheckPlayerResponse(string url)
    {
        headerFixture = url;
        try
        {
            await Watch(new Entry { Title = "HTTP 测试", Label = "LIVE", Url = url, DirectInput = true, LiveInput = true }, true);
            return 0;
        }
        catch (Exception e)
        {
            return HttpFailure(e.Message);
        }
        finally
        {
            headerFixture = null;
        }
    }

    async Task CheckMediaErrors()
    {
        foreach (int code in new[]
        {
            403,
            404,
            410,
            429,
            500,
            503
        }

        )
        {
            var server = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            server.Start();
            try
            {
                string url = "http://127.0.0.1:" + ((System.Net.IPEndPoint)server.LocalEndpoint).Port + "/test.m3u8";
                if (Media(url))
                    throw new Exception("本机链接未被拒绝");
                var probe = CheckPlayerResponse(url);
                while (!probe.IsCompleted)
                {
                    if (!server.Pending())
                    {
                        await Task.WhenAny(probe, Task.Delay(25));
                        continue;
                    }

                    using (var client = await server.AcceptTcpClientAsync())
                    using (var stream = client.GetStream())
                    {
                        var header = new byte[4096];
                        if (await stream.ReadAsync(header, 0, header.Length) == 0)
                            continue;
                        var reply = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + " " + ((System.Net.HttpStatusCode)code).ToString() + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        await stream.WriteAsync(reply, 0, reply.Length);
                    }
                }

                int result = await probe;
                Log("HTTP 检测 " + code + " -> " + result);
                if (result != code)
                    throw new Exception("未识别 HTTP " + code);
            }
            finally
            {
                server.Stop();
            }
        }

        Log("PASS 内嵌播放内核识别 HTTP 错误，外部本机链接仍被拒绝");
    }
}
