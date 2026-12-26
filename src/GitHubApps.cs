using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Debloater
{
    public class ReleaseAsset
    {
        public string Name;
        public string Url;
        public long Size;
        public string Sha256;   // GitHub's digest of the file ("" for files uploaded before GitHub started publishing them)
    }

    public class Release
    {
        public string Tag;
        public DateTime Published;
        public List<ReleaseAsset> Assets = new List<ReleaseAsset>();
    }

    /// <summary>Finds and downloads apps from their developers' GitHub releases. All methods block.</summary>
    public static class GitHubApps
    {
        public static string DownloadDir
        {
            get { return Path.Combine(Adb.AppDataDir, "downloads"); }
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var wc = new WebClient();
            wc.Headers[HttpRequestHeader.UserAgent] = "Debloater";
            wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            wc.Encoding = Encoding.UTF8;
            return wc;
        }

        static readonly Regex SafeRepo = new Regex(@"^[A-Za-z0-9_.\-]+/[A-Za-z0-9_.\-]+$");

        /// <summary>The newest release that isn't a draft or marked as a pre-release.</summary>
        public static Release Latest(string repo)
        {
            if (!SafeRepo.IsMatch(repo ?? "")) throw new ArgumentException("bad repository name");
            string json;
            using (WebClient wc = Client())
            {
                try { json = wc.DownloadString("https://api.github.com/repos/" + repo + "/releases?per_page=15"); }
                catch (WebException ex)
                {
                    var resp = ex.Response as HttpWebResponse;
                    if (resp != null && (int)resp.StatusCode == 403)
                        throw new InvalidOperationException("GitHub limits how often it can be asked; try again in an hour.");
                    throw new InvalidOperationException("Couldn't reach GitHub: " + ex.Message);
                }
            }
            var list = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(json) as object[];
            if (list == null) throw new InvalidOperationException("GitHub sent an unexpected answer.");
            foreach (object o in list)
            {
                var r = o as Dictionary<string, object>;
                if (r == null || True(r, "draft") || True(r, "prerelease")) continue;
                var rel = new Release { Tag = Str(r, "tag_name") };
                DateTime.TryParse(Str(r, "published_at"), out rel.Published);
                var assets = r.ContainsKey("assets") ? r["assets"] as object[] : null;
                if (assets == null) continue;
                foreach (object ao in assets)
                {
                    var a = ao as Dictionary<string, object>;
                    if (a == null) continue;
                    string digest = Str(a, "digest");
                    rel.Assets.Add(new ReleaseAsset
                    {
                        Name = Str(a, "name"),
                        Url = Str(a, "browser_download_url"),
                        Size = a.ContainsKey("size") && a["size"] != null ? Convert.ToInt64(a["size"]) : 0,
                        Sha256 = digest.StartsWith("sha256:") ? digest.Substring(7).ToLowerInvariant() : ""
                    });
                }
                if (rel.Assets.Count > 0) return rel;
            }
            throw new InvalidOperationException(repo + " has no release with files to download.");
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        static bool True(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v is bool && (bool)v;
        }

        /// <summary>The first asset matching the patterns in order; "{abi}" is tried with each of the phone's CPU types.</summary>
        public static ReleaseAsset Pick(Release release, string[] patterns, string[] abis)
        {
            foreach (string pattern in patterns)
            {
                var tries = new List<string>();
                if (pattern.Contains("{abi}"))
                {
                    foreach (string abi in abis ?? new string[0]) tries.Add(pattern.Replace("{abi}", Regex.Escape(abi)));
                }
                else
                {
                    tries.Add(pattern);
                }
                foreach (string t in tries)
                {
                    var rx = new Regex(t, RegexOptions.IgnoreCase);
                    ReleaseAsset a = release.Assets.FirstOrDefault(x => rx.IsMatch(x.Name));
                    if (a != null) return a;
                }
            }
            return null;
        }

        /// <summary>
        /// Downloads an asset to %LOCALAPPDATA%\Debloater\downloads\folder\name (reusing a complete earlier download)
        /// and checks it against GitHub's published SHA-256 when there is one.
        /// </summary>
        public static string Download(ReleaseAsset asset, string folder, Action<int> progress)
        {
            if (!Regex.IsMatch(folder ?? "", @"^[A-Za-z0-9_.\-]+$")) throw new ArgumentException("bad folder");
            string name = Regex.Replace(asset.Name, @"[^A-Za-z0-9_.\-+]", "_");
            string dir = Path.Combine(DownloadDir, folder);
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, name);
            if (File.Exists(file) && (asset.Size <= 0 || new FileInfo(file).Length == asset.Size) && DigestOk(file, asset))
            {
                if (progress != null) progress(100);
                return file;
            }
            string part = file + ".part";
            using (WebClient wc = Client())
            {
                wc.Headers.Remove(HttpRequestHeader.Accept);
                var done = new System.Threading.ManualResetEvent(false);
                Exception error = null;
                wc.DownloadProgressChanged += delegate(object s, DownloadProgressChangedEventArgs e) { if (progress != null) progress(e.ProgressPercentage); };
                wc.DownloadFileCompleted += delegate(object s, System.ComponentModel.AsyncCompletedEventArgs e)
                {
                    error = e.Error;
                    done.Set();
                };
                wc.DownloadFileAsync(new Uri(asset.Url), part);
                done.WaitOne();
                if (error != null)
                {
                    TryDelete(part);
                    throw new InvalidOperationException("The download failed: " + error.Message);
                }
            }
            if (!DigestOk(part, asset))
            {
                TryDelete(part);
                throw new InvalidOperationException("The downloaded file doesn't match the checksum GitHub published for it. Try again.");
            }
            TryDelete(file);
            File.Move(part, file);
            return file;
        }

        public static string Sha256Of(string file)
        {
            using (FileStream f = File.OpenRead(file))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        static bool DigestOk(string file, ReleaseAsset asset)
        {
            return string.IsNullOrEmpty(asset.Sha256) || Sha256Of(file) == asset.Sha256;
        }

        static void TryDelete(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception) { }
        }
    }
}
