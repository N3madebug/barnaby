// Speaks phrases with every installed voice, straight into memory, and checks what the listener makes of them.
// Synthetic voices are easier than people, so a good score here is a floor and not a promise.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

public static class Hearing
{
    // {0} is the name. "" wants the name alone, null wants to be ignored, the rest is the expected command.
    static readonly string[][] Phrases = {
        new[] { "{0}.", "" }, new[] { "Hey {0}.", "" },
        new[] { "Hi {0}, how are you?", "how are you" }, new[] { "{0}, who are you?", "who are you" }, new[] { "{0}, tell me a joke.", "tell me a joke" },
        new[] { "{0}, open Spotify.", "open spotify" }, new[] { "Hey {0}, open YouTube.", "open youtube" }, new[] { "{0}, open settings.", "open settings" },
        new[] { "{0}, set a timer for ten minutes.", "set a timer for 10 minutes" }, new[] { "{0}, remind me in twenty minutes to check the oven.", "remind me in 20 minutes to check the oven" },
        new[] { "{0}, what time is it?", "what time is it" }, new[] { "{0}, volume up.", "volume up" }, new[] { "{0}, note buy milk.", "note buy milk" },
        new[] { "{0}, what is the weather in London?", "what is the weather in london" }, new[] { "{0}, take a screenshot.", "take a screenshot" },
        new[] { "{0}, party routine.", "party routine" }, new[] { "{0}, minimize everything.", "minimize everything" },
        new[] { "I watched a movie with a friend yesterday.", null }, new[] { "The service was very nice.", null },
        new[] { "Barnacles grow on boats.", null }, new[] { "Bring the shopping in from the car.", null } };

    // args: optionally "quick" for the fast listener alone, then a name to try in place of the usual one.
    public static int Run(string data, string[] args)
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        bool isQuick = args.Contains("quick");
        var names = args.Where(a => a != "quick").ToArray();
        if (names.Length > 0) Settings.Use(names[0], string.Join(",", names.Skip(1)));
        var brain = new Brain(data, Path.Combine(folder, "packs"));
        brain.LoadApps();
        var model = Listener.LoadModel(folder);
        if (Vosk.vosk_model_find_word(model, Vosk.Utf8(Settings.Wake)) < 0) { Console.WriteLine("The speech model does not know the word " + Settings.Name + "."); return 1; }
        int right = 0, all = 0, clear = 0;
        double longest = 0, total = 0;
        using (var ai = new Ai(isQuick ? null : folder))
        using (var speaker = new Speaker(folder, "windows", () => { }))
        {
            var clock = Stopwatch.StartNew();
            while (!isQuick && !ai.CanHear && clock.Elapsed.TotalSeconds < 60) Thread.Sleep(200);
            Console.WriteLine("careful hearing: " + ai.CanHear);
            foreach (var voice in Speaker.Voices)
                foreach (double volume in new[] { 0.5, 0.06 })
                    foreach (var test in Phrases)
                    {
                        var sound = Speaker.ToMicrophone(speaker.Make(string.Format(test[0], Settings.Name), voice), volume);
                        // Some headsets cut quiet moments to nothing.
                        if (volume < 0.1) Speaker.Gate(sound, 70);
                        clock.Restart();
                        string words = Listen(folder, brain, ai, model, sound), command = Spoken.Command(words);
                        longest = Math.Max(longest, clock.Elapsed.TotalSeconds); total += clock.Elapsed.TotalSeconds;
                        all++;
                        if (Plain(command) == Plain(test[1])) { right++; if (volume > 0.1) clear++; }
                        else Console.WriteLine("  MISS " + voice + " " + volume + ": " + string.Format(test[0], Settings.Name) + " => " + words);
                    }
        }
        Console.WriteLine(Settings.Name + ": " + clear + "/" + all / 2 + " right at normal volume, " + (right - clear) + "/" + all / 2 + " when very quiet and cut off, " + (total / all).ToString("0.0") + " s on average, " + longest.ToString("0.0") + " s at most");
        return clear >= all / 2 * 0.9 ? 0 : 1;
    }

    // Puts one question to the small AI and shows what the app would do with its answer.
    public static int Ask(string data, string question)
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        var brain = new Brain(data, Path.Combine(folder, "packs"));
        brain.LoadApps();
        using (var ai = new Ai(folder))
        {
            var clock = Stopwatch.StartNew();
            while (!ai.CanThink && clock.Elapsed.TotalSeconds < 120) Thread.Sleep(200);
            if (!ai.CanThink) { Console.WriteLine("The AI did not start. Run setup.ps1 first."); return 1; }
            foreach (var one in question.Split('|'))
            {
                clock.Restart();
                string reply = ai.Ask(one.Trim());
                var found = Hud.Resolve(brain, reply, one);
                if (found.Value.IsUnknown) found = Hud.Resolve(brain, ai.Ask(one.Trim(), false), one);
                Console.WriteLine(clock.Elapsed.TotalSeconds.ToString("0.0") + " s  " + one.Trim() + " => " + (found.Key == "" ? "" : "[" + found.Key + "] ") + found.Value.Text);
            }
        }
        return 0;
    }

    static string Plain(string text) { return text == null ? null : text.Replace("'s", " is").Replace("-", "").Replace("minimise", "minimize").Trim(); }

    static string Listen(string folder, Brain brain, Ai ai, IntPtr model, byte[] sound)
    {
        string words = "";
        int position = 0, tail = 25;
        var trial = new Listener(folder, brain, ai, (w, isDone) => { if (isDone) words = (words + " " + w).Trim(); }, _ => { });
        trial.Hear(model, () =>
        {
            if (position >= sound.Length) return tail-- > 0 ? new byte[3200] : null;
            var piece = new byte[3200];
            Buffer.BlockCopy(sound, position, piece, 0, Math.Min(3200, sound.Length - position));
            position += 3200;
            return piece;
        }, work => work());
        return words;
    }
}
