using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Threading;
using Microsoft.Win32;

namespace OledLook
{
    // Swaps the .exe. Windows lets a running program be renamed, so the app keeps working until it restarts.
    static class WindowsUpdate
    {
        static readonly string Exe = Assembly.GetExecutingAssembly().Location;
        static readonly string Old = Exe + ".old", New = Exe + ".new";
        const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B0B4C0E-6B7B-4E57-9C53-0B6C6C1F5C1D}_is1";

        public static string FileFor(string version) { return "OLED-Look-" + version + "-windows-portable.zip"; }

        public static void Install(string package, string version)
        {
            using (ZipArchive zip = ZipFile.OpenRead(package))
            {
                ZipArchiveEntry entry = zip.GetEntry("OledLook.exe");
                if (entry == null) throw new InvalidDataException("the download has no OledLook.exe.");
                entry.ExtractToFile(New, true);
            }
            try
            {
                if (AssemblyName.GetAssemblyName(New).Version.ToString(3) != version) throw new InvalidDataException("the download isn't version " + version + ".");
                File.Delete(Old);
                File.Move(Exe, Old);
                try { File.Move(New, Exe); }
                catch { File.Move(Old, Exe); throw; }
            }
            finally { File.Delete(New); }
            // Keeps the version in Windows' list of installed apps right.
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Uninstall, true))
                if (k != null) k.SetValue("DisplayVersion", version);
        }

        // Removes the version that was replaced. It can take a moment to close, so this tries for a while.
        public static void CleanUp()
        {
            if (!File.Exists(Old)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                for (int i = 0; i < 40 && File.Exists(Old); i++)
                {
                    try { File.Delete(Old); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    Thread.Sleep(500);
                }
            });
        }
    }
}
