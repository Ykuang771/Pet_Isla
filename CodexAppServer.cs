using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace IslaDesktop
{
    internal static class CodexAppServer
    {
        public static Dictionary<string, object> ReadRateLimits()
        {
            using (var process = Process.Start(new ProcessStartInfo(FindExecutable(), "app-server") {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                WorkingDirectory = UsagePanel.EmptyWorkDir()
            }))
            {
                process.ErrorDataReceived += delegate { };
                process.BeginErrorReadLine();
                var serializer = new JavaScriptSerializer();
                var clock = Stopwatch.StartNew();
                try
                {
                    Send(process, serializer, new { id = 1, method = "initialize",
                        @params = new { clientInfo = new { name = "isla_desktop", version = "1.0" } } });
                    if (ReadReply(process, serializer, clock, "1") == null) return null;
                    Send(process, serializer, new { method = "initialized" });
                    Send(process, serializer, new { id = 2, method = "account/rateLimits/read", @params = new { } });
                    return ReadReply(process, serializer, clock, "2");
                }
                finally
                {
                    try
                    {
                        process.StandardInput.Close();
                        if (!process.WaitForExit(1000)) process.Kill();
                    }
                    catch (IOException) { }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
        }

        private static void Send(Process process, JavaScriptSerializer serializer, object message)
        {
            process.StandardInput.WriteLine(serializer.Serialize(message));
            process.StandardInput.Flush();
        }

        private static Dictionary<string, object> ReadReply(Process process, JavaScriptSerializer serializer,
            Stopwatch clock, string expected)
        {
            while (clock.ElapsedMilliseconds < 25000)
            {
                Task<string> read = process.StandardOutput.ReadLineAsync();
                if (!read.Wait(Math.Max(1, 25000 - (int)clock.ElapsedMilliseconds)) || read.Result == null) return null;
                var reply = serializer.Deserialize<Dictionary<string, object>>(read.Result);
                object id, result;
                if (reply == null || !reply.TryGetValue("id", out id) ||
                    Convert.ToString(id, CultureInfo.InvariantCulture) != expected) continue;
                return reply.TryGetValue("result", out result) ? result as Dictionary<string, object> : null;
            }
            return null;
        }

        private static string FindExecutable()
        {
            string configured = Environment.GetEnvironmentVariable("ISLA_CODEX_PATH");
            if (!string.IsNullOrEmpty(configured) && File.Exists(configured)) return configured;
            foreach (string name in new[] { "ChatGPT", "Codex" })
            {
                foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        string module = process.MainModule.FileName;
                        string bundled = Path.Combine(Path.GetDirectoryName(module), "resources", "codex.exe");
                        if (File.Exists(bundled)) return bundled;
                        if (module.EndsWith(@"\resources\codex.exe", StringComparison.OrdinalIgnoreCase)) return module;
                    }
                    catch (Win32Exception) { }
                    catch (InvalidOperationException) { }
                }
            }
            return "codex.exe";
        }
    }
}
