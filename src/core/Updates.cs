// Finds, checks and installs new versions from this project's GitHub releases. Keep this file to C# 5 syntax.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace OledLook
{
    // The parts of GitHub's release description that matter here, under GitHub's names.
    public class ReleaseInfo
    {
        public string tag_name { get; set; }
        public List<ReleaseFile> assets { get; set; }
    }

    public class ReleaseFile
    {
        public string name { get; set; }
        public string browser_download_url { get; set; }
    }

    public class Updater
    {
        public const string Page = "https://github.com/Manas-thakur/oled-look/releases/latest";
        const string Source = "https://api.github.com/repos/Manas-thakur/oled-look/releases/latest";
        const string Files = "https://github.com/Manas-thakur/oled-look/releases/download/";

        readonly Version running;
        readonly Func<string, string> fileFor;
        readonly Action<string, string> install;
        readonly object one = new object();

        public string Installed { get; private set; }   // on disk, used from the next start
        public bool Failed { get; private set; }        // the last check, so it's worth trying again soon
        public string Available { get; private set; }   // newer, but this copy has to be updated by hand

        // fileFor turns a version into the package this copy needs, or null if it can't replace itself.
        // install gets the checked package and its version.
        public Updater(Version running, Func<string, string> fileFor, Action<string, string> install)
        {
            this.running = new Version(running.Major, running.Minor, running.Build);
            this.fileFor = fileFor;
            this.install = install;
        }

        // Takes a while, so call it off the window's thread. Returns what happened, for the user.
        // Whatever goes wrong, the version already here stays in place.
        public string Check()
        {
            lock (one)
            {
                Failed = false;
                try { return Run(); }
                catch (Exception e)
                {
                    Failed = true;
                    if (e is HttpRequestException || e is OperationCanceledException) return "Couldn't get an answer from GitHub. Check your internet connection, then try again.";
                    return "Couldn't update: " + e.Message;
                }
            }
        }

        string Run()
        {
            // Tests serve their own release from this computer. Nothing else is accepted.
            string test = Environment.GetEnvironmentVariable("OLEDLOOK_UPDATES");
            bool local = !string.IsNullOrEmpty(test) && test.StartsWith("http://127.0.0.1:", StringComparison.Ordinal);
            using (HttpClient web = new HttpClient())
            {
                web.Timeout = TimeSpan.FromMinutes(5);
                web.DefaultRequestHeaders.Add("User-Agent", "OLED-Look");
                ReleaseInfo r = Json.Read<ReleaseInfo>(web.GetStringAsync(local ? test : Source).GetAwaiter().GetResult());
                Match tag = Regex.Match(r == null ? "" : r.tag_name ?? "", @"^v(\d{1,5}\.\d{1,5}\.\d{1,5})$");
                if (!tag.Success) throw new InvalidDataException("the latest version couldn't be read.");
                string version = tag.Groups[1].Value;
                Version newest = new Version(version);
                if (newest <= running) return "You have the latest version, " + running + ".";
                if (Installed != null && newest <= new Version(Installed)) return ReadyText();
                string file = fileFor(version);
                if (file == null) { Available = version; return "Version " + version + " is available."; }

                string from = local ? "http://127.0.0.1:" : Files;
                byte[] sums = web.GetByteArrayAsync(Link(r, "SHA256SUMS.txt", from)).GetAwaiter().GetResult();
                string expected = System.Text.Encoding.ASCII.GetString(sums).Split('\n').Select(l => l.Trim().Split(new[] { ' ', '*' }, StringSplitOptions.RemoveEmptyEntries))
                    .Where(p => p.Length == 2 && p[1] == file).Select(p => p[0]).FirstOrDefault();
                byte[] package = web.GetByteArrayAsync(Link(r, file, from)).GetAwaiter().GetResult();
                string actual;
                using (SHA256 sha = SHA256.Create()) actual = BitConverter.ToString(sha.ComputeHash(package)).Replace("-", "");
                if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("the download didn't match its checksum.");

                string dir = Path.Combine(Path.GetTempPath(), "oled-look-update-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                try
                {
                    string path = Path.Combine(dir, file);
                    File.WriteAllBytes(path, package);
                    install(path, version);
                }
                finally
                {
                    // The update counts even when an antivirus program is still looking at the download.
                    try { Directory.Delete(dir, true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                Installed = version;
                return ReadyText();
            }
        }

        string ReadyText() { return "Version " + Installed + " is installed. It starts the next time OLED Look does."; }

        static string Link(ReleaseInfo r, string name, string from)
        {
            ReleaseFile f = (r.assets ?? new List<ReleaseFile>()).FirstOrDefault(a => a != null && a.name == name);
            if (f == null || f.browser_download_url == null || !f.browser_download_url.StartsWith(from, StringComparison.Ordinal))
                throw new InvalidDataException("the release has no " + name + ".");
            return f.browser_download_url;
        }
    }
}
