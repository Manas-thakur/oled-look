using System;
using System.Collections.Generic;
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

        Profile dark = new Profile { Dim = 100 };
        check("extra dim: white at 30%", Math.Abs(Look.Curve(dark, 0, 1) - 0.3) < 1e-6);
        Profile half = Look.Blend(new Profile(), new Profile { Contrast = 100, Warmth = 50 }, 0.5);
        check("fade: halfway", half.Contrast == 50 && half.Warmth == 25);
        byte[] scene = Scene.Render(112, 72);
        byte[] same = Scene.Apply(scene, new Profile()), warm = Scene.Apply(scene, new Profile { Warmth = 100 });
        check("picture: untouched by a neutral profile", same.SequenceEqual(scene));
        check("picture: warmth lowers blue", warm.Where((v, i) => i % 4 == 0).Sum(v => (int)v) < scene.Where((v, i) => i % 4 == 0).Sum(v => (int)v) * 0.7);
    }
}
