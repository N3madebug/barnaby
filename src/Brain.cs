// Barnaby's brain stem: decides what a typed or spoken command means.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
public class App
{
    public string Name;
    public string Id;
}

public class Reply
{
    public bool IsUnknown;   // nothing matched
    public Func<string> Later;   // slower work that gives the real answer
    public bool IsGrand;         // worth a flourish
    public bool IsOffer;     // Act runs only after a yes
    public string Text;
    public Action Act;
    public Reply(string text, Action act) { Text = text; Act = act; }
}

public static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public class MemoryStatus
    {
        public uint Length = 64;
        public uint Load;
        public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended;
    }

    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatus m);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern bool LockWorkStation();

    public static void Tap(byte key)
    {
        keybd_event(key, 0, 1, UIntPtr.Zero);
        keybd_event(key, 0, 3, UIntPtr.Zero);
    }

}

public class Brain
{
    public List<App> Apps = new List<App>();
    public double Cpu;
    public readonly Skills Skills;

    public readonly Pc Pc;
    public readonly Packs Packs;

    // data: where the user's own files live. packs: the phrase files that ship with the app.
    public Brain(string data, string packs)
    {
        Skills = new Skills(data);
        Pc = new Pc(data, this);
        Packs = new Packs(packs, Path.Combine(data, "my phrases.txt"));
    }

    public string AppName(string wanted) { var app = Find(wanted); return app == null ? null : app.Name; }

    long lastIdle, lastTotal;

    public void LoadApps()
    {
        var found = new List<App>();
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            string id = item.Path;
            if (name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) < 0)
                found.Add(new App { Name = name, Id = id });
        }
        Apps = found;
    }

    public void Sample()
    {
        long idle, kernel, user;
        if (!Native.GetSystemTimes(out idle, out kernel, out user)) return;
        long total = kernel + user;
        if (lastTotal != 0 && total > lastTotal)
            Cpu = 100.0 * (1.0 - (double)(idle - lastIdle) / (total - lastTotal));
        lastIdle = idle;
        lastTotal = total;
    }

    public static uint Memory()
    {
        var m = new Native.MemoryStatus();
        Native.GlobalMemoryStatusEx(m);
        return m.Load;
    }

    // Null when the PC has no battery.
    public static int? Battery()
    {
        var p = System.Windows.Forms.SystemInformation.PowerStatus;
        if ((p.BatteryChargeStatus & System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) != 0) return null;
        if (p.BatteryLifePercent > 1) return null;
        return (int)Math.Round(p.BatteryLifePercent * 100);
    }

    // English names for Windows apps, matched on their ID since their shown names follow the PC's language.
    static readonly Dictionary<string, string> English = new Dictionary<string, string> {
        { "notepad", "WindowsNotepad" }, { "calculator", "WindowsCalculator" }, { "settings", "immersivecontrolpanel" },
        { "file explorer", "Microsoft.Windows.Explorer" }, { "explorer", "Microsoft.Windows.Explorer" },
        { "files", "Microsoft.Windows.Explorer" }, { "file manager", "Microsoft.Windows.Explorer" },
        { "paint", "Microsoft.Paint" }, { "camera", "WindowsCamera" }, { "clock", "WindowsAlarms" }, { "alarms", "WindowsAlarms" },
        { "weather", "BingWeather" }, { "photos", "OneDrive.Photos" }, { "snipping tool", "ScreenSketch" },
        { "sticky notes", "MicrosoftStickyNotes" }, { "terminal", "WindowsTerminal" }, { "command prompt", "cmd.exe" },
        { "task manager", "{C2333C9C-F636-82D7-647E-A023826DD023}" }, { "control panel", "Microsoft.Windows.ControlPanel" },
        { "media player", "ZuneMusic" }, { "voice recorder", "WindowsSoundRecorder" }, { "sound recorder", "WindowsSoundRecorder" },
        { "phone link", "YourPhone" }, { "magnifier", "magnify.exe" }, { "windows security", "SecHealthUI" },
        { "store", "WindowsStore" }, { "edge", "MSEdge" } };

    // Lowercase and without accents, so "poznamkovy blok" finds the accented name.
    public static string Plain(string text)
    {
        var kept = text.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark);
        return new string(kept.ToArray());
    }

    App Find(string spoken)
    {
        string wanted = Plain(spoken), id;
        var byLength = Apps.OrderBy(a => a.Name.Length).ToList();
        var exact = byLength.FirstOrDefault(a => Plain(a.Name) == wanted);
        if (exact != null) return exact;
        if (English.TryGetValue(wanted, out id))
        {
            var known = byLength.FirstOrDefault(a => a.Id.IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0);
            if (known != null) return known;
        }
        if (wanted.Length < 3) return null;
        return byLength.FirstOrDefault(a => Plain(a.Name).StartsWith(wanted))
            ?? byLength.FirstOrDefault(a => Plain(a.Name).Contains(wanted));
    }
    // Plain names a spoken "open ..." can mean.
    public List<string> Names()
    {
        return English.Keys.Concat(Skills.SiteNames()).Concat(Apps.Select(a => a.Name.ToLowerInvariant()))
            .Concat(new[] { "downloads", "documents", "pictures", "videos", "browser" })
            .Where(n => Regex.IsMatch(n, "^[a-z]{2,}(?: [a-z]+)*$")).Distinct().ToList();
    }

    public bool CanOpen(string command) { var a = Answer(command); return a.Act != null && !a.IsUnknown; }

    static string After(string text, params string[] starts)
    {
        foreach (var s in starts)
            if (text.StartsWith(s + " ")) return text.Substring(s.Length + 1).Trim();
        return null;
    }

    static Action Open(string target)
    {
        return () => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    // Decides what to do; nothing happens until the caller runs Act.
    public Reply Answer(string raw) { return FromPack(raw) ?? BuiltIn(raw); }

    // A phrase from a pack stands for ordinary commands, so every safety question still applies.
    Reply FromPack(string raw)
    {
        var steps = Packs.Find(raw);
        if (steps == null) return null;
        if (steps[0].StartsWith("say:")) return new Reply(Chat.Pick(steps[0].Substring(4).Split('|').Select(s => s.Trim()).ToArray()), null);
        if (steps.Count > 1) return new Reply(Chat.Pick("Very good.", "Right away."), Pc.RunAll(string.Join(";", steps)));
        var reply = BuiltIn(steps[0]);
        if (reply.Act != null && !reply.IsOffer && Spoken.NeedsYes(steps[0])) { reply.IsOffer = true; reply.Text = "Shall I " + steps[0] + "? Yes or no."; }
        return reply;
    }

    public Reply BuiltIn(string raw)
    {
        string text = raw.Trim().TrimEnd('.', '!', '?').ToLower().Replace(",", "");
        foreach (var lead in new[] { "hey ", "hi ", "hello ", "ok ", "okay ", Settings.Wake + " ", "so ", "and ", "please ", "can you ", "could you " })
            if (text.StartsWith(lead)) text = text.Substring(lead.Length).Trim();
        if (text.EndsWith(" please")) text = text.Substring(0, text.Length - 7).Trim();

        var skill = Skills.Answer(raw, DateTime.Now);
        if (skill != null) return skill;
        if (text == "" || text == Settings.Wake || text == "hello" || text == "hi" || text == "hey")
            return new Reply(Chat.Pick("At your service.", "Hello. What can I do for you?", "Good to hear from you."), null);
        if (text == "help" || text == "what can you do")
            return new Reply("Ask me anything, or try: I'm home. Weather. Party routine. Take a screenshot. The full list is under What can I say.", null);

        var pc = Pc.Answer(text, raw.Trim());
        if (pc != null) return pc;
        string talk = Chat.Answer(text);
        if (talk != null) return new Reply(talk, null);

        string query = After(text, "search the web for", "search for", "search", "google", "look up");
        if (!string.IsNullOrEmpty(query))
            return new Reply("Searching the web for " + query + ".",
                Open("https://www.google.com/search?q=" + Uri.EscapeDataString(query)));

        string wanted = After(text, "open up", "open", "launch", "start", "go to");
        if (!string.IsNullOrEmpty(wanted))
        {
            wanted = After(wanted, "the", "my") ?? wanted;
            if (wanted == "browser" || wanted == "internet")
                return new Reply("Opening your browser.", Open("https://www.google.com"));
            foreach (var place in new[] { "downloads", "documents", "pictures", "music", "videos", "desktop" })
                if (wanted == place || wanted == place + " folder")
                    return new Reply("Opening " + place + ".", Open("shell:" + (place == "downloads" ? "Downloads" :
                        place == "documents" ? "Personal" : place == "pictures" ? "My Pictures" :
                        place == "music" ? "My Music" : place == "videos" ? "My Video" : "Desktop")));
            // An installed app wins over a website of the same name.
            var site = Apps.Any(a => Plain(a.Name) == Plain(wanted)) ? null : Skills.Site(wanted);
            if (site != null) return site;
            var app = Find(wanted);
            if (app == null)
                return new Reply(Apps.Count == 0 ? "I'm still finding your apps. Try again in a moment."
                    : "I couldn't find an app called " + wanted + ".", null);
            return new Reply(Chat.Pick("Opening " + app.Name + ".", app.Name + ", as requested.", "Right away. " + app.Name + "."),
                () => Process.Start("explorer.exe", "\"shell:AppsFolder\\" + app.Id + "\""));
        }

        if (text.Contains("volume up") || text == "louder" || text.Contains("turn it up"))
            return new Reply("Turning it up.", () => { for (int i = 0; i < 5; i++) Native.Tap(0xAF); });
        if (text.Contains("volume down") || text == "quieter" || text.Contains("turn it down"))
            return new Reply("Turning it down.", () => { for (int i = 0; i < 5; i++) Native.Tap(0xAE); });
        if (text == "mute" || text == "unmute")
            return new Reply("Switching the sound on or off.", () => Native.Tap(0xAD));
        if (text == "play" || text == "pause" || text == "play music" || text == "pause music" || text == "stop music" || text == "stop the music" || text == "pause the music" || text == "resume")
            return new Reply("Pressing play or pause.", () => Native.Tap(0xB3));
        if (text == "next" || text == "next song" || text == "skip")
            return new Reply("Next track.", () => Native.Tap(0xB0));
        if (text == "previous song" || text == "last song")
            return new Reply("Previous track.", () => Native.Tap(0xB1));
        if (text == "lock" || text == "lock my pc" || text == "lock my computer" || text == "lock the pc")
            return new Reply("Locking up.", () => Native.LockWorkStation());
        if (text == "goodbye" || text == "bye" || text == "close" || text == "exit" || text == "quit")
            return new Reply("Goodbye.", () => Application.Current.Shutdown());
        if (Regex.IsMatch(text, @"^time$|\b(?:what|the|tell me the) time\b"))
            return new Reply("It's " + DateTime.Now.ToString("h:mm tt") + "." + (DateTime.Now.Hour < 5 ? " I mention it purely as an observation." : ""), null);
        if (Regex.IsMatch(text, @"^date$|\b(?:the|today's) date\b|\bwhat day\b"))
            return new Reply("It's " + DateTime.Now.ToString("dddd, MMMM d") + ".", null);
        if (text.Contains("status") || text.Contains("how is my pc") || text.Contains("battery"))
        {
            var battery = Battery();
            return new Reply(string.Format("Processor at {0:0} percent, memory at {1} percent{2}.", Cpu, Memory(),
                battery == null ? "" : ", battery at " + battery + " percent"), null);
        }
        return new Reply("That one is beyond me for now. Shall I search the web for it?",
            Open("https://www.google.com/search?q=" + Uri.EscapeDataString(text))) { IsUnknown = true, IsOffer = true };
    }
}

