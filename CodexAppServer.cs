using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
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
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = UsagePanel.EmptyWorkDir()
            }))
            {
                process.ErrorDataReceived += delegate { };
                process.BeginErrorReadLine();
                var serializer = new JavaScriptSerializer();
                var clock = Stopwatch.StartNew();
                // Write UTF-8 strictly WITHOUT BOM. If .NET Framework's Process.StandardInput initialized
                // with a UTF-8 BOM preamble (e.g. UTF-8 Windows locale or console host), flush a leading
                // newline so the JSON-RPC initialize request begins cleanly on column 1.
                var stdin = new StreamWriter(process.StandardInput.BaseStream, new UTF8Encoding(false)) { NewLine = "\n" };
                try
                {
                    if (process.StandardInput.Encoding.GetPreamble().Length > 0)
                    {
                        stdin.Write('\n');
                        stdin.Flush();
                    }
                    Send(stdin, serializer, new { id = 1, method = "initialize",
                        @params = new { clientInfo = new { name = "isla_desktop", version = "1.0" } } });
                    if (ReadReply(process, serializer, clock, "1") == null) return null;
                    Send(stdin, serializer, new { method = "initialized" });
                    Send(stdin, serializer, new { id = 2, method = "account/rateLimits/read", @params = new { } });
                    return ReadReply(process, serializer, clock, "2");
                }
                finally
                {
                    try
                    {
                        stdin.Close();
                        if (!process.WaitForExit(1000)) process.Kill();
                    }
                    catch (IOException) { }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                }
            }
        }

        private static void Send(StreamWriter stdin, JavaScriptSerializer serializer, object message)
        {
            stdin.WriteLine(serializer.Serialize(message));
            stdin.Flush();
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
