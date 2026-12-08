using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace IslaDesktop
{
    internal sealed class LedgerWorker : IDisposable
    {
        public static readonly string DataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IslaDesktop", "ledger");
        private static readonly string[] PackageFiles = {
            "usage_ledger.py", "external_prices.py", "extra_usage.py", "pricing.json", "dsh_decode.js", "THIRD_PARTY_NOTICES.md"
        };
        private Process process;
        private string script;
        private DateTime nextStart, firstAttempt;

        public bool Starting { get { return firstAttempt != DateTime.MinValue &&
            DateTime.UtcNow - firstAttempt < TimeSpan.FromSeconds(40); } }

        public void Tick()
        {
            var now = DateTime.UtcNow;
            if (process != null && !process.HasExited) return;
            if (now < nextStart) return;
            nextStart = now.AddSeconds(20);
            if (firstAttempt == DateTime.MinValue) firstAttempt = now;
            if (process != null) { process.Dispose(); process = null; }

            try
            {
                if (script == null) script = Unpack();
                string configured = Environment.GetEnvironmentVariable("ISLA_PYTHON_PATH");
                string bundledPython = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".cache", "codex-runtimes", "codex-primary-runtime", "dependencies", "python", "python.exe");
                string arguments = "-B -X utf8 \"" + script + "\" --data \"" + DataDirectory + "\"";
                if (!string.IsNullOrEmpty(configured)) process = TryStart(configured, arguments);
                if (process == null && File.Exists(bundledPython)) process = TryStart(bundledPython, arguments);
                if (process == null) process = TryStart("py.exe", "-3 " + arguments);
                if (process == null) process = TryStart("python.exe", arguments);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static Process TryStart(string executable, string arguments)
        {
            try
            {
                return Process.Start(new ProcessStartInfo(executable, arguments) {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true
                });
            }
            catch (Win32Exception) { return null; }
        }

        private static string Unpack()
        {
            using (var bundle = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ledger.zip"))
            using (var sha = SHA256.Create())
            {
                if (bundle == null) throw new InvalidDataException("Ledger.zip");
                string version = BitConverter.ToString(sha.ComputeHash(bundle)).Replace("-", "");
                bundle.Position = 0;
                string folder = Path.Combine(DataDirectory, "worker", version);
                Directory.CreateDirectory(folder);
                using (var zip = new ZipArchive(bundle, ZipArchiveMode.Read, true))
                {
                    foreach (string name in PackageFiles)
                    {
                        string path = Path.Combine(folder, name);
                        if (File.Exists(path)) continue;
                        ZipArchiveEntry entry = zip.GetEntry(name);
                        if (entry == null) throw new InvalidDataException(name);
                        string temporary = path + ".tmp";
                        using (var source = entry.Open())
                        using (var output = File.Create(temporary)) source.CopyTo(output);
                        File.Move(temporary, path);
                    }
                }
                return Path.Combine(folder, "usage_ledger.py");
            }
        }

        public void Dispose()
        {
            if (process == null) return;
            try { process.StandardInput.Close(); } catch (IOException) { }
            process.Dispose();
            process = null;
        }
    }
}
