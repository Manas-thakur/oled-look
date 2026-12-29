using System;
using System.IO;
using System.Linq;
using System.Threading;
using OledLook;

// Runs against the real display, then puts back the curve and brightness it found.
// Quit OLED Look and Magnifier first: only one app at a time can control saturation and dimming.
static class EngineTest
{
    static int failed;
    static void Check(string what, bool ok) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failed++; }

    [STAThread]
    static int Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "oledlook-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        ushort[] startRamp = DisplayEngine.ReadRamp();
        int? startLevel = WmiBrightness.Read();
        File.WriteAllText(Path.Combine(dir, "original-ramp.txt"),
            string.Join(",", Enumerable.Range(0, 768).Select(i => ((i % 256) * 257).ToString())));
        DisplayEngine e = new DisplayEngine(dir);
        BrightnessControl b = new BrightnessControl(WmiBrightness.Read, WmiBrightness.Write);
        try
        {
            foreach (Profile p in Settings.Defaults().Profiles) TryLook(e, p);
            int[] contrast = { 0, 100 }, depth = { -50, 100 }, warmth = { 0, 100 };
            foreach (int c in contrast) foreach (int d in depth) foreach (int w in warmth)
                TryLook(e, new Profile { Name = "limits c" + c + " d" + d + " w" + w, Contrast = c, Depth = d, Warmth = w });

            float[] m = DisplayEngine.ColorMatrix(40, 0);
            bool grey = true;
            for (int col = 0; col < 3; col++) grey &= Math.Abs(m[col] + m[5 + col] + m[10 + col] - 1) < 1e-4;
            Check("saturation keeps greys neutral", grey);
            string err = e.Apply(new Profile { Saturation = 40 });
            float[] back = e.ReadColorEffect();
            Check("saturation accepted and read back " + err, err == null && back != null && back.Zip(m, (x, y) => Math.Abs(x - y)).Max() < 1e-3);

            err = e.Apply(new Profile { Dim = 100 });
            back = e.ReadColorEffect();
            Check("extra dim lowers white to 30% " + err, err == null && back != null && Math.Abs(back[0] + back[5] + back[10] - 0.3) < 1e-3);

            if (startLevel == null) Console.WriteLine("SKIP  brightness: this screen's can't be set");
            else
            {
                b.Request(30); b.WaitIdle(5000); Thread.Sleep(500);
                Check("brightness set to 30, reads " + WmiBrightness.Read(), WmiBrightness.Read() == 30);
                b.Request(null); b.WaitIdle(5000); Thread.Sleep(500);
                Check("brightness put back to " + startLevel + ", reads " + WmiBrightness.Read(), WmiBrightness.Read() == startLevel);
            }

            Store store = new Store(dir);
            Settings s = store.Load();
            s.Profiles.Add(new Profile { Name = "Mine", Contrast = 12, Depth = -7 });
            s.Active = "Mine";
            store.Save(s); store.Save(s);
            Settings again = new Store(dir).Load();
            Check("profiles survive save and load", again.Active == "Mine" && again.Find("mine").Depth == -7 && again.Profiles.Count == 7);
            File.WriteAllText(Path.Combine(dir, "profiles.json"), "{\"Profiles\":[null,{\"Name\":\"A\",\"Contrast\":900},{\"Name\":\"a\"}],\"Active\":\"gone\"}");
            again = new Store(dir).Load();
            Check("bad values repaired", again.Profiles.Count == 2 && again.Profiles[0].Locked && again.Find("A").Contrast == 100 && again.Active == "A" && again.Off);
            e.Apply(Settings.Defaults().Profiles[1]);
            Check("nothing to repair while the curve is in place", !e.WasReset());
            e.RestoreCurves(); e.Apply(Settings.Defaults().Profiles[1]);
            DisplayEngine other = new DisplayEngine(dir);   // stands in for a game that puts the plain curve back
            other.RestoreCurves();
            Check("a curve wiped by another program is noticed", e.WasReset());
            e.Apply(new Profile { Contrast = 50 });
            Check("the original curve is known after a crash", new DisplayEngine(dir).Apply(new Profile()) == null && DisplayEngine.ReadRamp().Zip(Look.Straight(768), (x, y) => Math.Abs(x - y)).Max() <= 256);
            foreach (string bad in new[] { "", "null", "{oops", "{\"x\":null}", "{\"x\":[1,2]}", "[]" })
            {
                File.WriteAllText(Path.Combine(dir, "original-curves.json"), bad);
                Check("starts with a damaged curve file: " + bad, new DisplayEngine(dir).Apply(new Profile()) == null);
            }
            CoreTest.Run(Check);
        }
        finally
        {
            e.Restore();
            // Put back exactly what was on screen before the test.
            File.WriteAllText(Path.Combine(dir, "original-ramp.txt"), string.Join(",", startRamp));
            new DisplayEngine(dir).Restore();
        }
        Check("starting curve put back", DisplayEngine.ReadRamp().SequenceEqual(startRamp));
        Directory.Delete(dir, true);
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        return failed;
    }

    static void TryLook(DisplayEngine e, Profile p)
    {
        ushort[] want = DisplayEngine.BuildRamp(p, Look.Straight(768));
        bool rising = true;
        for (int i = 1; i < 768; i++) if (i % 256 != 0 && want[i] < want[i - 1]) rising = false;
        string err = e.Apply(p);
        ushort[] got = DisplayEngine.ReadRamp();
        int off = Enumerable.Range(0, 768).Max(i => Math.Abs(want[i] - got[i]));
        Check(p.Name + ": rising, accepted, read back (max error " + off + ") " + err, rising && err == null && off <= 256);
    }
}
