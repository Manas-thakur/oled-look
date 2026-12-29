using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OledLook;

// Checks the shared rules without touching the screen: automation, sharing, old settings files, looks.
static class CoreTest
{
    static int Main()
    {
        int failed = 0;
        Run(delegate(string what, bool ok) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) failed++; });
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        return failed;
    }

    static DateTime At(int h, int m) { return new DateTime(2026, 5, 4, h, m, 0); }

    // Runs one automation step and returns the active profile, as the app would.
    static string Step(AutoPilot pilot, Settings s, DateTime now, string app)
    {
        Profile p = pilot.Step(s, now, app);
        if (p != null) s.Active = p.Name;
        return s.Active;
    }

    public static void Run(Action<string, bool> check)
    {
        Settings s = Settings.Defaults();
        s.Repair();
        string first = s.Profiles[1].Name, reading = "Reading", movie = s.Profiles[2].Name;
        s.ScheduleOn = true;
        s.Schedule.Add(new ScheduleEntry { Time = "21:00", Profile = reading });
        s.Schedule.Add(new ScheduleEntry { Time = "07:00", Profile = first });
        AutoPilot pilot = new AutoPilot();
        check("schedule: morning", Step(pilot, s, At(8, 0), null) == first);
        s.Active = movie;
        check("schedule: a manual pick stays", Step(pilot, s, At(20, 59), null) == movie);
        check("schedule: next time takes over", Step(pilot, s, At(21, 0), null) == reading);
        check("schedule: after midnight last night's still counts", s.CurrentSlot(At(2, 0)).Profile == reading && Step(pilot, s, At(2, 0), null) == reading);

        s.AppsOn = true;
        s.Apps.Add(new AppRule { App = "Game", Profile = movie });
        s.Apps.Add(new AppRule { App = "Editor", Profile = first });
        pilot = new AutoPilot();
        Step(pilot, s, At(22, 0), "other");
        check("app rule: starts when the app is in front, any case", Step(pilot, s, At(22, 1), "game") == movie);
        check("app rule: one app to another", Step(pilot, s, At(22, 2), "Editor") == first);
        check("app rule: goes back afterwards", Step(pilot, s, At(22, 3), "other") == reading);
        Step(pilot, s, At(22, 4), "Game");
        check("app rule: wins over the schedule", Step(pilot, s, At(7, 0), "Game") == movie);
        check("app rule: leaves to the newer scheduled profile", Step(pilot, s, At(7, 1), "other") == first);

        s.Rename(s.Find(movie), "Cinema");
        check("rename follows into the rules", s.Apps[0].Profile == "Cinema");
        check("move keeps the original first", !s.Move(s.Profiles[1], -1) && s.Move(s.Profiles[2], -1) && s.Profiles[1].Name == "Cinema" && s.Original.Locked);

        Settings old = Json.Read<Settings>("{\"Profiles\":[{\"Name\":\"Original\",\"Locked\":true},{\"Name\":\"Mine\",\"Contrast\":20}],\"Active\":\"Original\",\"TrayTipShown\":true}");
        old.Repair();
        check("1.1 settings: Original becomes off", old.Off && old.Active == "Mine" && old.Fade && old.Shortcuts && old.TrayTipShown && old.Current.Dim == 0);
        old = Json.Read<Settings>("{\"Profiles\":[{\"Name\":\"Original\",\"Locked\":true},{\"Name\":\"Mine\",\"Contrast\":20}],\"Active\":\"Mine\"}");
        old.Repair();
        check("1.1 settings: active profile stays on", !old.Off && old.Active == "Mine");

        string file = ProfileFile.Write(new[] { old.Original, new Profile { Name = "Mine", Contrast = 33, Dim = 40 } });
        List<Profile> added = ProfileFile.AddTo(old, file);
        check("import: free name, same look, no original", added.Count == 1 && added[0].Name != "Mine" && added[0].Contrast == 33 && added[0].Dim == 40 && old.Profiles.Count == 3);
        check("import: other files are refused", ProfileFile.AddTo(old, "[1,2]").Count == 0 && ProfileFile.AddTo(old, "hello").Count == 0 && ProfileFile.AddTo(old, "{}").Count == 0 && old.Profiles.Count == 3);

        // Off and on again while a game is in front must not lose the way back.
        s = Settings.Defaults(); s.AppsOn = true;
        s.Apps.Add(new AppRule { App = "Game", Profile = "Dark games" });
        pilot = new AutoPilot();
        Step(pilot, s, At(9, 0), "desk"); Step(pilot, s, At(9, 1), "Game"); pilot.Reset();
        check("app rule: still on after off and on", Step(pilot, s, At(9, 2), "Game") == "Dark games");
        check("app rule: goes back after off and on", Step(pilot, s, At(9, 3), "desk") == "OLED look");
        s.Active = "Reading";
        check("app rule: a later pick stays", Step(pilot, s, At(9, 4), "desk") == "Reading");

        string name = new string('x', 40);
        for (int i = 0; i < 12; i++) { name = s.UniqueName(name + " copy"); s.Profiles.Add(new Profile { Name = name }); }
        check("names: copies of copies stay short and different", s.Profiles.All(p => p.Name.Length <= 40) && s.Profiles.Select(p => p.Name.ToLower()).Distinct().Count() == s.Profiles.Count);
        string emoji = Settings.Cut(new string('a', 39) + "\U0001F600", 40);
        check("names: never half an emoji", emoji == new string('a', 39));
        s = Json.Read<Settings>("{\"Profiles\":[null,{\"Name\":\"" + new string('y', 90) + "\"},{\"Name\":\"" + new string('y', 95) + "\"}],\"Active\":\"" + new string('y', 95) + "\",\"Schedule\":[null,{\"Time\":\"25:99\"},{\"Time\":\"08:00\",\"Profile\":\"" + new string('y', 90) + "\"}],\"Apps\":null}");
        s.Repair();
        check("names: long ones in a file are shortened, rules follow", s.Profiles.Count == 3 && s.Profiles.All(p => p.Name.Length <= 40) && s.Active == s.Profiles[2].Name && !s.Off && s.Schedule.Count == 1 && s.Schedule[0].Profile == s.Profiles[1].Name);

        Files(check);

        Profile dark = new Profile { Dim = 100 };
        check("extra dim: white at 30%", Math.Abs(Look.Curve(dark, 0, 1) - 0.3) < 1e-6);
        Profile half = Look.Blend(new Profile(), new Profile { Contrast = 100, Warmth = 50 }, 0.5);
        check("fade: halfway", half.Contrast == 50 && half.Warmth == 25);
        byte[] scene = Scene.Render(112, 72);
        byte[] same = Scene.Apply(scene, new Profile()), warm = Scene.Apply(scene, new Profile { Warmth = 100 });
        check("picture: untouched by a neutral profile", same.SequenceEqual(scene));
        check("picture: warmth lowers blue", warm.Where((v, i) => i % 4 == 0).Sum(v => (int)v) < scene.Where((v, i) => i % 4 == 0).Sum(v => (int)v) * 0.7);
    }

    // Everything that can happen to the settings file.
    static void Files(Action<string, bool> check)
    {
        string dir = Path.Combine(Path.GetTempPath(), "oledlook-files-" + Guid.NewGuid().ToString("N")), file = Path.Combine(dir, "profiles.json");
        Store store = new Store(dir);
        Settings s = store.Load();
        s.Profiles.Add(new Profile { Name = "Mine", Contrast = 12 });
        store.Save(s); store.Save(s);
        string good = File.ReadAllText(file);
        int back = 0, bad = 0;
        Random dice = new Random(7);
        List<string> broken = new List<string> { "", " ", "null", "{not json", "[]", "7", new string('\0', 300), "{\"Profiles\":7}", "{\"Profiles\":[{\"Contrast\":\"high\"}]}" };
        for (int i = 0; i < 200; i++) broken.Add(good.Substring(0, dice.Next(good.Length - 1)));   // cut off by a power failure
        foreach (string text in broken)
        {
            File.WriteAllText(file, text);
            Store again = new Store(dir);
            Settings r = again.Load();
            if (r.Find("Mine") != null && again.Problem != null) back++; else { bad++; Console.WriteLine("      not recovered: " + text.Substring(0, Math.Min(60, text.Length))); }
            again.Save(r);
        }
        check("files: " + back + " damaged files all recovered from the last good copy", bad == 0);

        // Random edits must never throw or lose the way back to the original.
        bool sound = true;
        for (int i = 0; i < 2000; i++)
        {
            char[] c = good.ToCharArray();
            for (int k = 0; k < 4; k++) c[dice.Next(c.Length)] = (char)dice.Next(32, 126);
            File.WriteAllText(file, new string(c));
            Settings r = new Store(dir).Load();
            sound &= r.Profiles.Count >= 2 && r.Original.Locked && r.Current != null && r.Profiles.All(p => p.Name.Length <= 40 && p.Contrast >= 0 && p.Contrast <= 100);
            foreach (Profile p in r.Profiles) p.Summary();
            if (i % 50 == 0) { File.WriteAllText(file, good); File.WriteAllText(file + ".bak", good); }
        }
        check("files: 2000 randomly changed files all load", sound);

        File.WriteAllText(file, good);
        if (Path.DirectorySeparatorChar == '\\')   // only Windows locks files this way
            using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Store locked = new Store(dir);
                Settings r = locked.Load();
                locked.Save(r);
                check("files: a locked file starts with the basics and is not replaced", r.Profiles.Count == 6 && locked.Problem != null);
            }
        check("files: the locked profiles are still there", new Store(dir).Load().Find("Mine") != null);
        Directory.Delete(dir, true);
    }
}
