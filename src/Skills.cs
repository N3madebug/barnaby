// Barnaby's everyday skills: timers, reminders, alarms, notes and websites.
// Everything is kept in two plain files beside the app: reminders.txt and notes.txt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public class Reminder
{
    public DateTime Due;
    public bool IsTimer;
    public string Text;

    public string Spoken()
    {
        return IsTimer ? "Your " + Text + " timer is done. I do hope nothing is on fire." : "You asked me to remind you: " + Text + ".";
    }
}

public class Skills
{
    const string Number = @"(?:\d{1,4}(?:[.,]\d+)?(?: and a half)?|half an?|a|an|one|two|three|four|five|six|seven|eight|nine|ten|fifteen|twenty|thirty|forty five|forty|sixty|ninety)";
    const string Unit = @"(?:hours?|hrs?|h|minutes?|mins?|min|m|seconds?|secs?|sec|s)\b";
    const string Piece = Number + @"[\s-]*" + Unit + @"(?:\s+and a half)?";
    const string Span = Piece + @"(?:(?:\s*,)?\s*(?:and\s+)?" + Piece + @")*";
    const string Clock = @"(?:(?:tomorrow|tonight|today)\s+)?(?:at\s+)?(?:noon|midnight|\d{1,2}(?:[:.]\d{2})?(?:\s*[ap]\.?m\b\.?)?)(?:\s+(?:tomorrow|tonight|today))?";
    const string When = @"(?:in\s+" + Span + @"|(?:(?:tomorrow|tonight|today)\s+)?at\s+" + Clock + @")";

    static readonly Dictionary<string, double> Words = new Dictionary<string, double> {
        { "half a", 0.5 }, { "half an", 0.5 }, { "a", 1 }, { "an", 1 }, { "one", 1 }, { "two", 2 }, { "three", 3 },
        { "four", 4 }, { "five", 5 }, { "six", 6 }, { "seven", 7 }, { "eight", 8 }, { "nine", 9 }, { "ten", 10 },
        { "fifteen", 15 }, { "twenty", 20 }, { "thirty", 30 }, { "forty", 40 }, { "forty five", 45 }, { "sixty", 60 }, { "ninety", 90 } };

    static readonly Dictionary<string, string> Sites = new Dictionary<string, string> {
        { "youtube", "www.youtube.com" }, { "google", "www.google.com" }, { "gmail", "mail.google.com" },
        { "google maps", "maps.google.com" }, { "maps", "maps.google.com" }, { "google drive", "drive.google.com" },
        { "netflix", "www.netflix.com" }, { "facebook", "www.facebook.com" }, { "instagram", "www.instagram.com" },
        { "messenger", "www.messenger.com" }, { "whatsapp", "web.whatsapp.com" }, { "tiktok", "www.tiktok.com" },
        { "twitter", "x.com" }, { "x", "x.com" }, { "reddit", "www.reddit.com" }, { "twitch", "www.twitch.tv" },
        { "amazon", "www.amazon.com" }, { "wikipedia", "www.wikipedia.org" }, { "github", "github.com" },
        { "claude ai", "claude.ai" }, { "google translate", "translate.google.com" }, { "translate", "translate.google.com" } };

    readonly string reminderFile, noteFile;
    readonly List<Reminder> reminders = new List<Reminder>();

    public Skills(string folder)
    {
        reminderFile = Path.Combine(folder, "reminders.txt");
        noteFile = Path.Combine(folder, "notes.txt");
        if (!File.Exists(reminderFile)) return;
        foreach (var line in File.ReadAllLines(reminderFile, Encoding.UTF8))
        {
            var parts = line.Split(new[] { '\t' }, 3);
            DateTime due;
            if (parts.Length == 3 && DateTime.TryParseExact(parts[0], "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out due))
                reminders.Add(new Reminder { Due = due, IsTimer = parts[1] == "timer", Text = parts[2] });
        }
    }

    void Save(List<Reminder> wanted)
    {
        // Disk first: a reminder that could not be saved is not promised.
        File.WriteAllLines(reminderFile, wanted.Select(r =>
            r.Due.ToString("s", CultureInfo.InvariantCulture) + "\t" + (r.IsTimer ? "timer" : "reminder") + "\t" + r.Text), new UTF8Encoding(true));
        if (!ReferenceEquals(wanted, reminders)) { reminders.Clear(); reminders.AddRange(wanted); }
    }

    public Reminder Next()
    {
        return reminders.OrderBy(r => r.Due).FirstOrDefault();
    }

    // Removes and returns everything due.
    public List<Reminder> TakeDue(DateTime now)
    {
        var due = reminders.Where(r => r.Due <= now).OrderBy(r => r.Due).ToList();
        if (due.Count == 0) return due;
        foreach (var r in due) reminders.Remove(r);
        // If the file is locked the alert must still be given.
        try { Save(reminders); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        return due;
    }

    static Match Try(string text, string pattern)
    {
        return Regex.Match(text, "^(?:" + pattern + ")$", RegexOptions.IgnoreCase);
    }

    public static TimeSpan? Duration(string text)
    {
        double seconds = 0;
        foreach (Match m in Regex.Matches(text, "(" + Number + @")[\s-]*(" + Unit + @")(\s+and a half)?", RegexOptions.IgnoreCase))
        {
            string word = m.Groups[1].Value.ToLowerInvariant();
            double amount, extra = word.EndsWith(" and a half") ? 0.5 : 0;
            word = word.Replace(" and a half", "");
            if (!Words.TryGetValue(word, out amount))
                amount = double.Parse(word.Replace(',', '.'), CultureInfo.InvariantCulture);
            amount += extra;
            if (m.Groups[3].Success) amount += 0.5;
            char unit = char.ToLowerInvariant(m.Groups[2].Value[0]);
            seconds += amount * (unit == 'h' ? 3600 : unit == 'm' ? 60 : 1);
        }
        if (seconds < 1) return null;
        return TimeSpan.FromSeconds(Math.Round(seconds));
    }

    // Without am or pm, today means whichever comes next; tomorrow reads as a 24-hour clock.
    public static DateTime? At(string text, DateTime now)
    {
        text = text.ToLowerInvariant();
        bool isTomorrow = text.Contains("tomorrow"), isTonight = text.Contains("tonight");
        int hour, minute = 0;
        bool isExact = true;
        if (text.Contains("noon")) hour = 12;
        else if (text.Contains("midnight")) hour = 0;
        else
        {
            var m = Regex.Match(text, @"(\d{1,2})(?:[:.](\d{2}))?\s*([ap])?");
            if (!m.Success) return null;
            hour = int.Parse(m.Groups[1].Value);
            if (m.Groups[2].Success) minute = int.Parse(m.Groups[2].Value);
            if (minute > 59 || hour > 23) return null;
            if (m.Groups[3].Success)
            {
                if (hour < 1 || hour > 12) return null;
                hour = hour % 12 + (m.Groups[3].Value == "p" ? 12 : 0);
            }
            else if (isTonight && hour >= 1 && hour < 12) hour += 12;
            else isExact = isTomorrow || hour == 0 || hour > 12;
        }
        var day = isTomorrow ? now.Date.AddDays(1) : now.Date;
        var first = day.AddHours(hour).AddMinutes(minute);
        if (!isExact) return Soonest(first, now);
        return isTomorrow || first > now ? first : first.AddDays(1);
    }

    static DateTime Soonest(DateTime time, DateTime now)
    {
        var other = time.AddHours(-12);
        while (other <= now) other = other.AddHours(12);
        return other;
    }

    static string Say(TimeSpan t)
    {
        var parts = new List<string>();
        int hours = (int)t.TotalHours;
        if (hours > 0) parts.Add(hours + (hours == 1 ? " hour" : " hours"));
        if (t.Minutes > 0) parts.Add(t.Minutes + (t.Minutes == 1 ? " minute" : " minutes"));
        if (t.Seconds > 0) parts.Add(t.Seconds + (t.Seconds == 1 ? " second" : " seconds"));
        return string.Join(" ", parts);
    }

    static string Say(DateTime due, DateTime now)
    {
        string time = due.ToString("h:mm tt", CultureInfo.GetCultureInfo("en-US"));
        if (due.Date == now.Date) return time;
        if (due.Date == now.Date.AddDays(1)) return time + " tomorrow";
        return time + " on " + due.ToString("MMMM d", CultureInfo.GetCultureInfo("en-US"));
    }

    Reply Add(DateTime due, bool isTimer, string text, string reply)
    {
        var item = new Reminder { Due = due, IsTimer = isTimer, Text = text.Replace('\t', ' ') };
        return new Reply(reply, () => Save(reminders.Concat(new[] { item }).ToList()));
    }

    static Action Open(string target)
    {
        return () => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
    }

    public static IEnumerable<string> SiteNames() { return Sites.Keys; }

    public static Reply Site(string wanted)
    {
        string address;
        if (Sites.TryGetValue(wanted, out address))
            return new Reply("Opening " + wanted + ".", Open("https://" + address));
        wanted = Regex.Replace(Regex.Replace(wanted, "^https?://", ""), @"\s+dot\s+", ".");
        if (Regex.IsMatch(wanted, @"^(?:[a-z0-9-]+\.)+[a-z]{2,}(?:/\S*)?$") && !Regex.IsMatch(wanted, @"\.(?:exe|msi|bat|cmd|txt|lnk)$"))
            return new Reply("Opening " + wanted + ".", Open("https://" + wanted));
        return null;
    }

    // Null when the request is for something else.
    public Reply Answer(string raw, DateTime now)
    {
        string text = Regex.Replace(raw.Trim().TrimEnd('.', '!', '?', ' '), @"\s+", " ");
        text = Regex.Replace(text, @"^(?:(?:hey|hi|hello|ok|okay|" + Regex.Escape(Settings.Wake) + @"|please|can you|could you)\b[\s,]*)+", "", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @",? please$", "", RegexOptions.IgnoreCase);
        // "Half past six" and "quarter to seven" become 6:30 and 6:45.
        text = Regex.Replace(text, @"\b(?:a )?(half|quarter) (past|to) (\d{1,2}|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)\b", m2 =>
        {
            double hour;
            string said = m2.Groups[3].Value.ToLowerInvariant();
            if (!double.TryParse(said, out hour)) hour = Array.IndexOf(new[] { "", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve" }, said);
            bool isTo = m2.Groups[2].Value.ToLowerInvariant() == "to", isHalf = m2.Groups[1].Value.ToLowerInvariant() == "half";
            if (isTo) hour = hour == 1 ? 12 : hour - 1;
            return (int)hour + ":" + (isHalf ? "30" : isTo ? "45" : "15");
        }, RegexOptions.IgnoreCase);
        Match m;

        m = Try(text, @"(?:search youtube for|youtube) (?<q>.+)|(?:play|search for|search|find) (?<q>.+) on youtube");
        if (m.Success)
            return new Reply("Searching YouTube for " + m.Groups["q"].Value + ".",
                Open("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(m.Groups["q"].Value)));

        // Notes
        if (Try(text, @"(?:(?:show|open|read|see)(?: me)?(?: my| the)? )?notes").Success)
        {
            if (!File.Exists(noteFile)) return new Reply("You have no notes yet. Try: note buy milk.", null);
            return new Reply("Here are your notes.", Open(noteFile));
        }
        if (Try(text, @"(?:(?:show|read|what is|what's)(?: me)?(?: my| the)? )?last note").Success)
        {
            string last = File.Exists(noteFile) ? File.ReadAllLines(noteFile, Encoding.UTF8).LastOrDefault(l => l.Trim() != "") : null;
            return new Reply(last == null ? "You have no notes yet." : last, null);
        }
        m = Try(text, @"(?:(?:take|make|add|write)(?: down)?(?: an?)? note|note(?: down)?|write down|remember)(?: that| to self)?\s*[:,]?\s+(?<t>.+)");
        if (m.Success)
        {
            string note = m.Groups["t"].Value;
            return new Reply("Noted: " + note + ".", () =>
                File.AppendAllText(noteFile, now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  " + note + Environment.NewLine, new UTF8Encoding(true)));
        }

        if (Try(text, @"(?:(?:take|make|add|write)(?: down)?(?: an?)? )?note").Success) return new Reply("What shall I write? Try: note buy milk.", null);

        // Looking at and cancelling what is set
        if (Try(text, @"(?:(?:show|list|read|what are|check|do i have|are there)(?: me| any)?(?: my| the| all)* )?(?:reminders|timers|alarms|reminders and timers)|how (?:long|much time)(?: is| do i have)? left(?: on (?:my|the) timer)?").Success)
        {
            if (reminders.Count == 0) return new Reply("Nothing is set.", null);
            var shown = reminders.OrderBy(r => r.Due).Take(3).Select(r => r.IsTimer
                ? r.Text + " timer, " + Say(TimeSpan.FromSeconds(Math.Max(1, Math.Ceiling((r.Due - now).TotalSeconds)))) + " left"
                : r.Text + ", " + Say(r.Due, now));
            return new Reply(string.Join("; ", shown) + (reminders.Count > 3 ? "; and " + (reminders.Count - 3) + " more" : "") + ".", null);
        }
        m = Try(text, @"(?:cancel|stop|delete|remove|clear)(?: my| the| all)* (?<k>timers?|reminders?|alarms?)(?: (?:to|about|for) (?<w>.+))?");
        if (m.Success)
        {
            bool isTimer = m.Groups["k"].Value.StartsWith("t", StringComparison.OrdinalIgnoreCase);
            bool isAlarm = m.Groups["k"].Value.StartsWith("a", StringComparison.OrdinalIgnoreCase);
            string which = m.Groups["w"].Value;
            var gone = reminders.Where(r => r.IsTimer == isTimer && (isTimer || isAlarm == (r.Text == "alarm"))
                && r.Text.IndexOf(which, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (gone.Count == 0) return new Reply("I found nothing like that to cancel.", null);
            // One word for one thing: never wipe several unless asked for all of them.
            bool isPlural = Regex.IsMatch(m.Value, @"\ball\b|s(?: (?:to|about|for) |$)", RegexOptions.IgnoreCase);
            if (gone.Count > 1 && !isPlural)
                return new Reply("There are " + gone.Count + (isAlarm ? ". To clear them, say cancel all alarms." : isTimer ? ". Say cancel timer for " + gone[0].Text + ", or cancel all timers." : ". Say cancel reminder about " + gone[0].Text + ", or cancel all reminders."), null);
            return new Reply("Cancelled: " + string.Join("; ", gone.Take(3).Select(r => r.Text)) + (gone.Count > 3 ? " and " + (gone.Count - 3) + " more" : "") + ".",
                () => Save(reminders.Except(gone).ToList()));
        }

        // Timers
        text = Regex.Replace(text, @"^(?:wake me(?: up)?|i need to wake up) in ", "timer ", RegexOptions.IgnoreCase);
        m = Try(text, @"(?:(?:set|start)(?: an?| the)? |an? )?(?:timer(?: for| of)? (?<d>" + Span + @")|(?<d>" + Span + @") timer)");
        if (m.Success)
        {
            var length = Duration(m.Groups["d"].Value);
            if (length != null)
                return Add(now + length.Value, true, Say(length.Value), "Timer set for " + Say(length.Value) + ".");
        }
        if (Regex.IsMatch(text, @"^(?:(?:set|start) (?:an? |the )?)?timer\b", RegexOptions.IgnoreCase))
            return new Reply("For how long? Try: timer 10 minutes.", null);

        // Alarms
        m = Try(text, @"(?:set )?(?:an? )?(?:alarm|wake me(?: up)?)(?: for)? (?<c>" + Clock + ")");
        if (m.Success)
        {
            var due = At(m.Groups["c"].Value, now);
            if (due != null) return Add(due.Value, false, "alarm", "Alarm set for " + Say(due.Value, now) + ".");
        }
        if (Regex.IsMatch(text, @"^(?:(?:set )?(?:an? )?alarm|wake me)\b", RegexOptions.IgnoreCase))
            return new Reply("For what time? Try: set an alarm for 7:30.", null);

        // Reminders
        m = Try(text, @"(?:remind me|(?:set|add|make) (?:a )?reminder)(?<r> .+)?");
        if (!m.Success) return null;
        string rest = Regex.Replace(m.Groups["r"].Value.Trim(), @"^(?:to|about|that|for)\s+", "", RegexOptions.IgnoreCase);
        const string how = "When should I remind you? Try: remind me in 20 minutes to check the oven.";
        if (Regex.IsMatch(rest, @"\b(?:mon|tues|wednes|thurs|fri|satur|sun)day\b|\bnext (?:week|month|year)\b|\bevery (?:day|week|morning|evening|hour)\b|\bin (?:\w+) (?:days?|weeks?|months?)\b", RegexOptions.IgnoreCase))
            return new Reply("I can only set reminders for today or tomorrow by time, or in a number of hours.", null);
        var start = Try(rest, "(?<w>" + When + @")\s*,?\s+(?:(?:to|about|that)\s+)?(?<t>.+)");
        if (!start.Success) start = Try(rest, @"(?<t>.+?)\s+(?<w>" + When + ")");
        if (!start.Success && Regex.IsMatch(rest, @"^tomorrow\b|\btomorrow$", RegexOptions.IgnoreCase))
            return new Reply("What time tomorrow? Try: remind me tomorrow at 9 to call Mom.", null);
        if (!start.Success)
            return new Reply(Try(rest, When).Success ? "What about? Try: remind me in 20 minutes to check the oven." : how, null);

        string when = start.Groups["w"].Value, about = start.Groups["t"].Value;
        if (when.StartsWith("in", StringComparison.OrdinalIgnoreCase))
        {
            var length = Duration(when);
            if (length == null) return new Reply(how, null);
            return Add(now + length.Value, false, about, "I'll remind you in " + Say(length.Value) + ": " + about + ".");
        }
        var at = At(when, now);
        if (at == null) return new Reply(how, null);
        return Add(at.Value, false, about, "I'll remind you at " + Say(at.Value, now) + ": " + about + ".");
    }
}
