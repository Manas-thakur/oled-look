using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;

namespace OledLook
{
    // For the copy from the Microsoft Store. The Store updates it, and Windows starts it at sign-in through the package.
    static class StorePackage
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        public static readonly bool Is = Check();

        static bool Check()
        {
            int length = 0;
            return GetCurrentPackageFullName(ref length, null) != 15700;   // "no package"
        }

        // Windows can't pass --tray here, so ask why the app was started.
        public static bool StartedAtSignIn()
        {
            IActivatedEventArgs why = AppInstance.GetActivatedEventArgs();
            return why != null && why.Kind == ActivationKind.StartupTask;
        }

        public static bool StartupEnabled()
        {
            StartupTaskState s = Wait(StartupTask.GetAsync("OledLook")).State;
            return s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy;
        }

        // Returns null on success, otherwise a message for the user.
        public static string SetStartup(bool on)
        {
            StartupTask t = Wait(StartupTask.GetAsync("OledLook"));
            if (!on) { t.Disable(); return null; }
            StartupTaskState s = Wait(t.RequestEnableAsync());
            return s == StartupTaskState.Enabled || s == StartupTaskState.EnabledByPolicy ? null
                : "Windows has this turned off. Open Settings > Apps > Startup and turn on OLED Look there.";
        }

        static T Wait<T>(IAsyncOperation<T> work)
        {
            for (int i = 0; i < 500 && work.Status == AsyncStatus.Started; i++) Thread.Sleep(10);
            return work.GetResults();
        }
    }
}
