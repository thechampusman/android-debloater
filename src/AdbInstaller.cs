using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Threading.Tasks;

namespace Debloater
{
    /// <summary>Downloads Google's official platform-tools (adb) and puts it on the user PATH.</summary>
    public static class AdbInstaller
    {
        const string Url = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

        public static async Task<string> InstallAsync(Action<int> progress, Action<string> status)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;

            string baseDir = Adb.AppDataDir;
            Directory.CreateDirectory(baseDir);
            string zip = Path.Combine(baseDir, "platform-tools.zip");
            string target = Adb.OwnPlatformToolsDir;

            status("Downloading ADB from Google...");
            using (var wc = new WebClient())
            {
                wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e) { progress(e.ProgressPercentage); };
                await wc.DownloadFileTaskAsync(new Uri(Url), zip);
            }

            status("Extracting...");
            await Task.Run(delegate
            {
                // If our own copy of adb is running, stop it so the files can be replaced.
                string existing = Path.Combine(target, "adb.exe");
                if (File.Exists(existing))
                {
                    string saved = Adb.AdbPath;
                    Adb.AdbPath = existing;
                    Adb.KillServer();
                    Adb.AdbPath = saved;
                }

                string staging = Path.Combine(baseDir, "extract-tmp");
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                ZipFile.ExtractToDirectory(zip, staging);

                string extracted = Path.Combine(staging, "platform-tools");
                if (!File.Exists(Path.Combine(extracted, "adb.exe")))
                    throw new InvalidDataException("Downloaded archive does not contain adb.exe");

                if (Directory.Exists(target)) Directory.Delete(target, true);
                Directory.Move(extracted, target);
                Directory.Delete(staging, true);
                File.Delete(zip);
            });

            status("Adding ADB to your PATH...");
            await Task.Run(delegate { AddToUserPath(target); });

            return Path.Combine(target, "adb.exe");
        }

        static void AddToUserPath(string dir)
        {
            try
            {
                string current = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.User) ?? "";
                foreach (string part in current.Split(';'))
                {
                    if (string.Equals(part.Trim().TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
                }
                string updated = current.Length == 0 ? dir : current.TrimEnd(';') + ";" + dir;
                Environment.SetEnvironmentVariable("Path", updated, EnvironmentVariableTarget.User);
            }
            catch (Exception)
            {
                // Not fatal - the app uses its own copy of adb anyway.
            }
        }
    }
}
