using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Debloater
{
    public class AdbResult
    {
        public int ExitCode;
        public string Output;
        public string Error;

        public string Combined
        {
            get { return ((Output ?? "") + "\n" + (Error ?? "")).Trim(); }
        }
    }

    public class AdbDevice
    {
        public string Serial;
        public string State;
        public string Model;
    }

    /// <summary>Thin wrapper around adb.exe. Every call is synchronous; callers run them via Task.Run.</summary>
    public static class Adb
    {
        public static string AdbPath;

        static readonly Regex SafePackage = new Regex(@"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)*$");

        public static bool IsSafePackageName(string pkg)
        {
            return !string.IsNullOrEmpty(pkg) && pkg.Length < 256 && SafePackage.IsMatch(pkg);
        }

        // ---------------------------------------------------------------- locating adb

        public static string AppDataDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Debloater"); }
        }

        public static string OwnPlatformToolsDir
        {
            get { return Path.Combine(AppDataDir, "platform-tools"); }
        }

        public static string FindAdb()
        {
            var candidates = new List<string>();
            candidates.Add(Path.Combine(OwnPlatformToolsDir, "adb.exe"));
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "platform-tools", "adb.exe"));
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "adb.exe"));
            candidates.AddRange(RunningAdbPaths()); // e.g. the adb that ships with scrcpy

            string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in pathVar.Split(';'))
            {
                if (dir.Trim().Length == 0) continue;
                try { candidates.Add(Path.Combine(dir.Trim().Trim('"'), "adb.exe")); }
                catch (ArgumentException) { }
            }
            string sdk = Environment.GetEnvironmentVariable("ANDROID_HOME") ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
            if (!string.IsNullOrEmpty(sdk)) candidates.Add(Path.Combine(sdk, "platform-tools", "adb.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe"));

            foreach (string c in candidates)
            {
                try { if (File.Exists(c)) return c; }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>Paths of adb.exe processes already running (an adb server started by another tool).</summary>
        static List<string> RunningAdbPaths()
        {
            var result = new List<string>();
            Process[] procs;
            try { procs = Process.GetProcessesByName("adb"); }
            catch (Exception) { return result; }
            foreach (Process p in procs)
            {
                try
                {
                    string file = p.MainModule.FileName;
                    if (!string.IsNullOrEmpty(file) && !result.Contains(file)) result.Add(file);
                }
                catch (Exception) { } // access denied or the process just exited
                finally { p.Dispose(); }
            }
            return result;
        }

        // ---------------------------------------------------------------- running adb

        static ProcessStartInfo MakeStartInfo(string args)
        {
            var psi = new ProcessStartInfo(AdbPath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;
            return psi;
        }

        public static AdbResult Run(string args, int timeoutMs = 60000)
        {
            if (AdbPath == null) throw new InvalidOperationException("adb not found");
            using (var p = new Process())
            {
                p.StartInfo = MakeStartInfo(args);
                p.Start();
                p.StandardInput.Close();
                Task<string> err = p.StandardError.ReadToEndAsync();
                Task<string> outp = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    return new AdbResult { ExitCode = -1, Output = "", Error = "Timed out: adb " + args };
                }
                p.WaitForExit();
                return new AdbResult { ExitCode = p.ExitCode, Output = outp.Result, Error = err.Result };
            }
        }

        /// <summary>Runs adb and hands every stdout line to <paramref name="onLine"/> as it arrives.</summary>
        public static AdbResult RunStreaming(string args, Action<string> onLine, int timeoutMs = 300000)
        {
            if (AdbPath == null) throw new InvalidOperationException("adb not found");
            using (var p = new Process())
            {
                p.StartInfo = MakeStartInfo(args);
                p.Start();
                p.StandardInput.Close();
                Task<string> err = p.StandardError.ReadToEndAsync();
                var sw = Stopwatch.StartNew();
                string line;
                while ((line = p.StandardOutput.ReadLine()) != null)
                {
                    onLine(line.TrimEnd('\r'));
                    if (sw.ElapsedMilliseconds > timeoutMs)
                    {
                        try { p.Kill(); } catch (Exception) { }
                        break;
                    }
                }
                p.WaitForExit(10000);
                int code = p.HasExited ? p.ExitCode : -1;
                return new AdbResult { ExitCode = code, Output = "", Error = err.Wait(2000) ? err.Result : "" };
            }
        }

        public static string Q(string s)
        {
            return "\"" + s.Replace("\"", "") + "\"";
        }

        public static AdbResult Shell(string serial, string command, int timeoutMs = 60000)
        {
            return Run("-s " + Q(serial) + " shell " + command, timeoutMs);
        }

        // ---------------------------------------------------------------- devices

        public static List<AdbDevice> Devices()
        {
            var list = new List<AdbDevice>();
            AdbResult r = Run("devices -l", 30000);
            foreach (string raw in r.Output.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("*") || line.StartsWith("List of devices")) continue;
                string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                var d = new AdbDevice { Serial = parts[0], State = parts[1] };
                foreach (string part in parts)
                {
                    if (part.StartsWith("model:")) d.Model = part.Substring(6).Replace('_', ' ');
                }
                list.Add(d);
            }
            return list;
        }

        public static void StartServer()
        {
            Run("start-server", 30000);
        }

        public static void KillServer()
        {
            try { Run("kill-server", 10000); } catch (Exception) { }
        }
    }
}
