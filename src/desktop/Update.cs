using System;
using System.Diagnostics;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;

namespace OledLook
{
    // Swaps the whole app folder: the .app on a Mac, or what install.sh set up on Linux.
    // The .deb and .rpm belong to the system's package manager, so those are only pointed to the new file.
    static class DesktopUpdate
    {
        static readonly string Exe = Environment.ProcessPath ?? "";
        static string Folder => OperatingSystem.IsMacOS() ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Exe), "..", "..")) : Path.GetDirectoryName(Exe);
        static string Old => Path.Combine(Path.GetDirectoryName(Folder), ".oled-look-old");
        static string New => Path.Combine(Path.GetDirectoryName(Folder), ".oled-look-new");

        static bool CanReplace()
        {
            if (OperatingSystem.IsMacOS() ? !Folder.EndsWith(".app") || Folder.StartsWith("/Volumes/") || Folder.Contains("/AppTranslocation/") : Path.GetFileName(Folder) != "oled-look-app") return false;
            try
            {
                Directory.CreateDirectory(New);
                Directory.Delete(New, true);
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        }

        public static string FileFor(string version)
        {
            if (!CanReplace()) return null;
            bool arm = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
            return OperatingSystem.IsMacOS() ? "OLED-Look-" + version + "-macos-" + (arm ? "apple-silicon" : "intel") + ".dmg"
                : "oled-look-" + version + "-linux-" + (arm ? "arm64" : "x64") + ".tar.gz";
        }

        public static void Install(string package, string version)
        {
            try
            {
                if (OperatingSystem.IsMacOS()) CopyFromDmg(package); else CopyFromTar(package);
                if (Directory.Exists(Old)) Directory.Delete(Old, true);
                Directory.Move(Folder, Old);
                try { Directory.Move(New, Folder); }
                catch { Directory.Move(Old, Folder); throw; }
            }
            finally { if (Directory.Exists(New)) Directory.Delete(New, true); }
        }

        static void CopyFromDmg(string package)
        {
            string mount = Path.Combine(Path.GetDirectoryName(package), "mount");
            Directory.CreateDirectory(mount);
            Need("hdiutil", "attach", "-nobrowse", "-readonly", "-mountpoint", mount, package);
            try { Need("ditto", Path.Combine(mount, "OLED Look.app"), New); }
            finally { Shell.Run("hdiutil", new[] { "detach", "-force", mount }, 60000); }
            Need("codesign", "--verify", "--deep", "--strict", New);
        }

        static void CopyFromTar(string package)
        {
            string open = Path.Combine(Path.GetDirectoryName(package), "open");
            Directory.CreateDirectory(open);
            using (FileStream f = File.OpenRead(package))
            using (GZipStream z = new(f, CompressionMode.Decompress))
                TarFile.ExtractToDirectory(z, open, false);
            string app = Directory.GetDirectories(open).Select(d => Path.Combine(d, "app")).FirstOrDefault(d => File.Exists(Path.Combine(d, "OledLook")))
                ?? throw new InvalidDataException("the download has no app in it.");
            Need("cp", "-r", app, New);   // the download can be on another disk, where a move wouldn't work
        }

        static void Need(string program, params string[] args)
        {
            if (Shell.Run(program, args, 120000) == null) throw new IOException(program + " didn't work.");
        }

        // Removes the version that was replaced, once it has closed.
        public static void CleanUp()
        {
            try { if (CanReplace() && Directory.Exists(Old)) Directory.Delete(Old, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }

        // Starts the new version, which waits for this one to close. Returns null, or what went wrong.
        public static string Start(bool show)
        {
            string[] args = show ? new[] { "--after-update" } : new[] { "--after-update", "--tray" };
            // macOS stops what an app started when the app closes, so "open" has to finish first.
            if (OperatingSystem.IsMacOS()) return Shell.Run("open", new[] { "-n", Folder, "--args" }.Concat(args), 20000) == null ? "macOS didn't open the new version." : null;
            try
            {
                using Process p = Process.Start(Exe, args);
                return null;
            }
            catch (System.ComponentModel.Win32Exception e) { return e.Message; }
        }
    }
}
