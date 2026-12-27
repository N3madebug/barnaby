// Checks what each phrase would do, without doing it. Run with:  .\build.ps1 -Test
// tests.exe picture <file.png>   draws the window to a picture
// tests.exe ask "one | two"      puts questions to the small AI (needs setup.ps1 first)
// tests.exe hearing              speaks phrases into memory and checks what is heard (needs setup.ps1 first)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

public static class Tests
{
    static int passed, failed;
    static string data;
    static Brain brain;

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        data = Path.Combine(Path.GetTempPath(), "barnaby-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(data);
        try
        {
            if (args.Length == 2 && args[0] == "picture") { Picture(args[1]); return 0; }
            if (args.Length == 2 && args[0] == "ask") return Hearing.Ask(data, args[1]);
            if (args.Length >= 1 && args[0] == "hearing") return Hearing.Run(data, args.Skip(1).ToArray());
            Commands();
            SafetyRules();
            EverydaySkills();
            PhrasePacks();
            Names();
            SpokenForms();
        }
        finally { Directory.Delete(data, true); }
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }

    static void Is(string what, object got, object wanted)
    {
        if (Equals(got, wanted)) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL " + what + "\n     got:    " + got + "\n     wanted: " + wanted);
    }

    static Brain Fresh(string packs)
    {
        // A pretend list of apps, so the result does not depend on this PC. The names are Slovak on purpose.
        return new Brain(data, packs) { Apps = new List<App> {
            new App { Name = "Spotify", Id = "Spotify" }, new App { Name = "Discord", Id = "Discord" },
            new App { Name = "Kalkulačka", Id = "Microsoft.WindowsCalculator_x!App" }, new App { Name = "Poznámkový blok", Id = "Microsoft.WindowsNotepad_x!App" },
            new App { Name = "Nastavenia", Id = "windows.immersivecontrolpanel_x!App" } } };
    }

    // How a reply behaves: "acts" does something, "asks" waits for a yes, "finds" looks something up, "says" only talks.
    static string Kind(Reply r) { return r.IsUnknown ? "unknown" : r.IsOffer ? "asks" : r.Later != null ? "finds" : r.Act != null ? "acts" : "says"; }

    static void Expect(string phrase, string kind, string part)
    {
        var r = brain.Answer(phrase);
        bool isRight = Kind(r) == kind && r.Text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        Is(phrase, isRight ? "" : Kind(r) + ": " + r.Text, isRight ? "" : kind + ": ..." + part + "...");
    }

    static void Commands()
    {
        brain = Fresh(null);
        Expect("Hey Barnaby, open Spotify.", "acts", "Spotify");
        Expect("open calculator", "acts", "Kalkulačka");
        Expect("open kalkulacka", "acts", "Kalkulačka");
        Expect("open settings", "acts", "Nastavenia");
        Expect("open youtube", "acts", "youtube");
        Expect("go to bbc.com", "acts", "bbc.com");
        Expect("open zzqx", "says", "couldn't find");
        Expect("open my downloads", "acts", "downloads");
        Expect("search for cats & dogs", "acts", "cats & dogs");
        Expect("volume up", "acts", "up");
        Expect("set volume to 30%", "acts", "30 percent");
        Expect("play back in black", "acts", "back in black");
        Expect("pause", "acts", "pause");
        Expect("what time is it?", "says", "It's");
        Expect("what's the date", "says", "It's");
        Expect("status", "says", "Processor");
        Expect("what is 12 times 7", "says", "84");
        Expect("what is 15% of 80", "says", "12");
        Expect("5 / 0", "says", "Bold");
        Expect("how are you", "says", "");
        Expect("I'm home", "finds", "Welcome home");
        Expect("run a diagnostic", "finds", "diagnostics");
        Expect("weather in London", "finds", "sky");
        Expect("weather", "says", "Which city");
        Expect("look up weather in Paris", "finds", "sky");
        Expect("what is it like outside in Paris", "finds", "sky");
        Expect("is it going to be cold in Oslo", "finds", "sky");
        Expect("look up Marie Curie", "finds", "Looking");
        Expect("take a screenshot", "acts", "Captured");
        Expect("minimize everything", "acts", "Clearing");
        Expect("new tab", "acts", "tab");
        Expect("type Hello there", "acts", "Typing");
        Expect("close zzqx", "says", "don't see");
        Expect("find file invoice", "acts", "invoice");
        Expect("party routine", "acts", "underway");
        Expect("routines", "says", "clean slate");
        Expect("nonsense routine", "says", "no routine");
        Expect("who invented the telephone", "unknown", "");
        Expect("shut the door", "says", "don't see");

        brain.Answer("call me captain").Act();
        Expect("I'm home", "finds", "Captain");
        brain.Answer("I live in Paris").Act();
        Expect("weather", "finds", "sky");
    }

    // The promises in the README.
    static void SafetyRules()
    {
        foreach (var phrase in new[] { "shut down the pc", "restart", "sleep", "create routine gaming: open discord, open spotify and set volume to 70" }) Expect(phrase, "asks", "Yes or no");
        foreach (var phrase in new[] { "lock my pc", "cancel all timers", "close discord", "exit", "goodbye" }) Is("spoken \"" + phrase + "\" needs a yes", Spoken.NeedsYes(phrase), true);
        foreach (var phrase in new[] { "delete all my files", "send an email to Eva", "buy a new phone", "format the disk", "press enter" })
            Is("cannot: " + phrase, Kind(brain.Answer(phrase)), "unknown");

        // The language model may only name a command, and never writes things down unasked.
        Is("model command", Kind(Hud.Resolve(brain, "COMMAND: open spotify", "put some music on").Value), "acts");
        Is("model power", Kind(Hud.Resolve(brain, "COMMAND: shut down", "turn it all off").Value), "asks");
        Is("model invention", Kind(Hud.Resolve(brain, "COMMAND: format c:", "clean up").Value), "says");
        Is("model reminder out of nowhere", Kind(Hud.Resolve(brain, "COMMAND: remind me at 6 pm to rest", "I had a rough day").Value), "says");
        foreach (var message in new[] { "text mom that I am late", "please send an email to my boss", "tell Eva I said hello" })
            Is("model never searches for: " + message, Kind(Hud.Resolve(brain, "COMMAND: search for " + message, message).Value), "says");
        Is("model may still search", Kind(Hud.Resolve(brain, "COMMAND: search for pizza near me", "tell me where to get pizza").Value), "acts");
        Is("model reminder asked for", Kind(Hud.Resolve(brain, "COMMAND: remind me at 6 pm to rest", "don't let me forget to rest at six").Value), "acts");
    }

    static void EverydaySkills()
    {
        var now = new DateTime(2026, 12, 27, 14, 0, 0);
        var skills = new Skills(data);
        Action<string, string> say = (phrase, wanted) =>
        {
            var r = skills.Answer(phrase, now);
            if (r != null && r.Act != null) r.Act();
            Is(phrase, r == null ? null : r.Text, wanted);
        };
        say("reminders", "Nothing is set.");
        say("Hey Barnaby, set a timer for 10 minutes.", "Timer set for 10 minutes.");
        say("timer for an hour and a half", "Timer set for 1 hour 30 minutes.");
        say("timer half an hour", "Timer set for 30 minutes.");
        say("timer", "For how long? Try: timer 10 minutes.");
        say("remind me in 20 minutes to check the oven", "I'll remind you in 20 minutes: check the oven.");
        say("Remind me to call Mom at 6 pm", "I'll remind you at 6:00 PM: call Mom.");
        say("remind me at 3 to stretch", "I'll remind you at 3:00 PM: stretch.");
        say("remind me tomorrow at 9:30 to pay rent", "I'll remind you at 9:30 AM tomorrow: pay rent.");
        say("remind me to look at 5 emails in 2 hours", "I'll remind you in 2 hours: look at 5 emails.");
        say("remind me to pay on Friday at 5", "I can only set reminders for today or tomorrow by time, or in a number of hours.");
        say("set an alarm for 7:30", "Alarm set for 7:30 PM.");
        say("note Kľúče sú u Evy", "Noted: Kľúče sú u Evy.");
        say("last note", "2026-12-27 14:00  Kľúče sú u Evy");
        say("cancel reminder about oven", "Cancelled: check the oven.");
        say("open spotify", null);

        var again = new Skills(data);
        Is("reminders survive a restart", again.TakeDue(now.AddDays(2)).Count, 8);
        Is("and are gone once given", new Skills(data).Next(), null);
    }

    static void PhrasePacks()
    {
        string folder = Path.Combine(data, "packs");
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "a.txt"), new[] {
            "# comment", "fire up [the] {what} = open {what}", "(movie|film) night [please] = open spotify; volume up", "ping = say: Pong.",
            "good riddance {what} = close {what}", "lights out = lock my pc", "loop = loop", "no command", "bad {hole} = open {other}", "odd (bracket = mute" });
        File.WriteAllText(Path.Combine(data, "my phrases.txt"), "ping = say: Mine.");
        brain = Fresh(folder);
        Is("mistakes are reported", string.Join(" / ", brain.Packs.Problems.Select(p => p.Substring(0, p.IndexOf(':')))), "a.txt line 8 / a.txt line 9 / a.txt line 10");
        Expect("Barnaby, fire up the Spotify", "acts", "Spotify");
        Expect("fire up kalkulačka", "acts", "Kalkulačka");
        Expect("film night please", "acts", "");
        Expect("ping", "says", "Mine.");
        Expect("lights out", "asks", "lock my pc");
        Expect("loop", "unknown", "");
        File.Delete(Path.Combine(data, "my phrases.txt"));

        // The packs that ship: no mistakes, and every line leads to a real command.
        string shipped = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "packs");
        brain = Fresh(shipped);
        Is("shipped packs have no mistakes", string.Join("; ", brain.Packs.Problems), "");
        // Some holes want a number and some a name, so either may work.
        foreach (var pair in brain.Packs.All("7").Zip(brain.Packs.All("spotify"), (a, b) => new { a.Key, Steps = a.Value.Zip(b.Value, (x, y) => new[] { x, y }) }))
            foreach (var step in pair.Steps) Is(pair.Key + " leads somewhere: " + step[1], step.All(s => Kind(brain.BuiltIn(s)) == "unknown"), false);
        Expect("otvor kalkulačku", "acts", "Kalkulačka");
        Expect("Barnaby, otvor Spotify", "acts", "Spotify");
        Expect("časovač na 5 minút", "acts", "5 minutes");
        Expect("pripomeň mi o 20 minút vypnúť rúru", "acts", "20 minutes: vypnúť rúru");
        Expect("vypni počítač", "asks", "Yes or no");
        Expect("zamkni", "asks", "lock");
        Expect("počasie v Bratislave", "finds", "sky");
        Expect("movie night", "acts", "");
        Expect("time for tea", "acts", "4 minutes");
        Expect("I can barely hear this song", "acts", "up");
    }

    static void Names()
    {
        Is("name alone", Spoken.Command("barnaby"), "");
        Is("name first", Spoken.Command("hey barnaby what time is it"), "what time is it");
        Is("no name", Spoken.Command("i met someone called barnaby"), null);
        Is("distance", Settings.Distance("barnaby", "barnabee"), 2);
        Is("a letter off", Settings.FixName("hey barnabee open spotify"), "hey barnaby open spotify");
        Is("another word", Settings.FixName("banana bread is nice"), "banana bread is nice");
        Settings.Use("Winston", "winds ton, wins tin");
        Is("own name", Spoken.Command("winston open spotify"), "open spotify");
        Is("own mishearing", Settings.AfterNear("hey winds ton open spotify"), "open spotify");
        Is("old name is just a word", Spoken.Command("barnaby open spotify"), null);
        Expect("Winston, open Spotify", "acts", "Spotify");
        Settings.Use("not a name!", "");
        Is("bad name falls back", Settings.Name, "Barnaby");
        Settings.Load(data);
        Is("settings file is written", File.Exists(Path.Combine(data, "settings.txt")), true);
        Is("and read back", Settings.Name, "Barnaby");
    }

    static void SpokenForms()
    {
        Is("numbers", Spoken.Tidy("set a timer for twenty five minutes"), "set a timer for 25 minutes");
        Is("clock", Spoken.Tidy("wake me up at seven thirty"), "wake me up at 7:30");
        Is("yes", Spoken.IsYes("yes please"), true);
        Is("no", Spoken.IsNo("never mind"), true);
        Is("not a yes", Spoken.IsYes("yesterday was fine"), false);
        Is("stop the music is harmless", Spoken.NeedsYes("stop the music"), false);
    }

    static void Picture(string path)
    {
        var app = new Application();
        var hud = new Hud(true, data) { ShowActivated = false };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (s, e) => { timer.Stop(); hud.Shoot(path); hud.Close(); app.Shutdown(); };
        timer.Start();
        app.Run(hud);
    }
}
