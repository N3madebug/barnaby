// Barnaby's hands: windows, keys, screenshots, power, weather, look-ups and routines.
// It has no way to delete files, send messages or press Enter.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public class Pc
{
    delegate bool EachWindow(IntPtr window, IntPtr extra);
    [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow each, IntPtr extra);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out uint process);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr w, int how);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr w, uint message, IntPtr a, IntPtr b);
    [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Keys Key; }
    [StructLayout(LayoutKind.Explicit, Size = 32)] struct Keys
    {
        [FieldOffset(0)] public ushort Code; [FieldOffset(2)] public ushort Scan; [FieldOffset(4)] public uint Flags;
        [FieldOffset(16)] public IntPtr Extra;
    }

    class Win { public IntPtr Handle; public string Title, Process; }

    // The window the user was last in, kept up to date by the Barnaby window.
    public static IntPtr Last;

    readonly string folder;
    readonly Brain brain;

    public Pc(string folder, Brain brain) { this.folder = folder; this.brain = brain; }

    // ---- What Barnaby remembers about the user, in small text files
    string Remembered(string name)
    {
        string path = Path.Combine(folder, name + ".txt");
        return File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8).Trim() : "";
    }

    Action Remember(string name, string value)
    {
        return () => File.WriteAllText(Path.Combine(folder, name + ".txt"), value, new UTF8Encoding(true));
    }

    public string Name { get { return Remembered("name"); } }
    string Called { get { return Name == "" ? "" : ", " + Name; } }

    // ---- Windows
    static List<Win> Windows()
    {
        var found = new List<Win>();
        int own = Process.GetCurrentProcess().Id;
        EnumWindows((w, _) =>
        {
            var title = new StringBuilder(300);
            GetWindowText(w, title, 300);
            uint id;
            GetWindowThreadProcessId(w, out id);
            if (!IsWindowVisible(w) || title.Length == 0 || id == own) return true;
            string process = "";
            try { using (var p = Process.GetProcessById((int)id)) process = p.ProcessName; } catch (ArgumentException) { }
            if (title.ToString() != "Program Manager") found.Add(new Win { Handle = w, Title = title.ToString(), Process = process });
            return true;
        }, IntPtr.Zero);
        return found;
    }

    List<Win> Matching(string wanted)
    {
        var names = new List<string> { Brain.Plain(wanted) };
        string installed = brain.AppName(wanted);
        if (installed != null) names.Add(Brain.Plain(installed));
        string[] browsers = { "brave", "chrome", "msedge", "firefox", "opera" };
        var all = Windows();
        if (wanted == "browser" || wanted == "my browser") return all.Where(w => browsers.Contains(w.Process.ToLower())).ToList();
        if (wanted == "edge") names.Add("msedge");
        var exact = all.Where(w => names.Contains(w.Process.ToLower()) || names.Contains(Brain.Plain(w.Title))).ToList();
        if (exact.Count > 0) return exact;
        // A page title in a browser is not an app of that name.
        return all.Where(w => names.Any(n => n.Length >= 4 && (w.Process.ToLower().Contains(n) || (!browsers.Contains(w.Process.ToLower()) && Brain.Plain(w.Title).EndsWith(n))))).ToList();
    }

    static void Focus(IntPtr w)
    {
        if (w == IntPtr.Zero) return;
        if (IsIconic(w)) ShowWindow(w, 9);
        // Windows lets a program change the front window only just after a key press.
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        SetForegroundWindow(w);
        Thread.Sleep(120);
    }

    static Action Press(params byte[] keys)
    {
        return () =>
        {
            Focus(Last);
            foreach (var k in keys) keybd_event(k, 0, 0, UIntPtr.Zero);
            foreach (var k in keys.Reverse()) keybd_event(k, 0, 2, UIntPtr.Zero);
        };
    }

    static void Type(string text)
    {
        Focus(Last);
        foreach (char c in text.Where(c => !char.IsControl(c)))
        {
            var down = new Input { Type = 1, Key = new Keys { Scan = c, Flags = 4 } };
            var up = new Input { Type = 1, Key = new Keys { Scan = c, Flags = 6 } };
            SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(Input)));
            Thread.Sleep(4);
        }
    }

    static void Shell(string call)
    {
        var type = System.Type.GetTypeFromProgID("Shell.Application");
        type.InvokeMember(call, System.Reflection.BindingFlags.InvokeMethod, null, Activator.CreateInstance(type), null);
    }

    static Action Run(string program, string options)
    {
        return () => Process.Start(new ProcessStartInfo(program, options) { UseShellExecute = true });
    }

    static Action Hidden(string options)
    {
        return () => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe"), options) { UseShellExecute = false, CreateNoWindow = true });
    }

    static string Screenshot()
    {
        string place = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Barnaby");
        Directory.CreateDirectory(place);
        string path = Path.Combine(place, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".png");
        var area = System.Windows.Forms.SystemInformation.VirtualScreen;
        using (var picture = new System.Drawing.Bitmap(area.Width, area.Height))
        {
            using (var g = System.Drawing.Graphics.FromImage(picture)) g.CopyFromScreen(area.Location, System.Drawing.Point.Empty, area.Size);
            picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }
        return path;
    }

    // ---- The internet, only when asked
    static string Fetch(string url)
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent = "DesktopAssistant/1.0";
        request.Timeout = request.ReadWriteTimeout = 10000;
        using (var reply = request.GetResponse())
        using (var reader = new StreamReader(reply.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
    }

    static string Field(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\\[?\\s*(?:\"((?:[^\"\\\\]|\\\\.)*)\"|(-?[\\d.]+))");
        return m.Groups[1].Success ? Regex.Unescape(m.Groups[1].Value.Replace("\\/", "/")) : m.Groups[2].Value;
    }

    static int Whole(string number) { return (int)Math.Round(double.Parse(number, CultureInfo.InvariantCulture)); }

    static string Weather(string city, bool isTomorrow)
    {
        string place = Fetch("https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&name=" + Uri.EscapeDataString(city));
        if (Field(place, "latitude") == "") return "I couldn't find a place called " + city + ".";
        string all = Fetch("https://api.open-meteo.com/v1/forecast?latitude=" + Field(place, "latitude") + "&longitude=" + Field(place, "longitude")
            + "&current=temperature_2m,weather_code&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=2");
        string now = all.Substring(all.IndexOf("\"current\":", StringComparison.Ordinal)), day = all.Substring(all.IndexOf("\"daily\":", StringComparison.Ordinal));
        if (isTomorrow)
        {
            // Each daily list holds today, then tomorrow.
            string chance = Second(day, "precipitation_probability_max");
            return "Tomorrow in " + Field(place, "name") + ": " + Sky(Whole(Second(day, "weather_code"))) + ", " + Whole(Second(day, "temperature_2m_min")) + " to " + Whole(Second(day, "temperature_2m_max"))
                + " degrees" + (chance == "" ? "." : ", with a " + chance + " percent chance of rain or snow.");
        }
        string sky = Sky(Whole(Field(now, "weather_code")));
        string rain = Field(day, "precipitation_probability_max");
        return "It's " + Whole(Field(now, "temperature_2m")) + " degrees and " + sky + " in " + Field(place, "name") + ". Today's range is " + Whole(Field(day, "temperature_2m_min"))
            + " to " + Whole(Field(day, "temperature_2m_max")) + (rain == "" ? "." : ", with a " + rain + " percent chance of rain or snow.");
    }

    static string Second(string json, string name) { return Regex.Match(json, "\"" + name + "\"\\s*:\\s*\\[[^,\\]]*,\\s*(-?[\\d.]+)").Groups[1].Value; }

    static string Sky(int code)
    {
        return code == 0 ? "clear" : code <= 2 ? "partly cloudy" : code == 3 ? "overcast" : code <= 48 ? "foggy" : code <= 57 ? "drizzling" : code <= 67 ? "raining"
            : code <= 77 ? "snowing" : code <= 82 ? "showery" : code <= 86 ? "snowing" : "stormy";
    }

    static string LookUp(string topic)
    {
        string found = Fetch("https://en.wikipedia.org/w/api.php?action=query&generator=search&gsrlimit=1&prop=extracts&exintro=1&explaintext=1&exsentences=2&format=json&gsrsearch=" + Uri.EscapeDataString(topic));
        string text = Regex.Replace(Regex.Replace(Field(found, "extract"), @"\s*\([^()]*\)", ""), @"\s+", " ").Trim();
        return text == "" ? "Wikipedia has nothing on " + topic + "." : text;
    }

    // ---- Reports
    string Diagnostic()
    {
        var disk = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory));
        var heavy = Process.GetProcesses().GroupBy(p => p.ProcessName).Select(g => new { g.Key, Size = g.Sum(p => { try { return p.WorkingSet64; } catch (Exception) { return 0L; } }) })
            .Where(g => g.Key != "llama-server" && g.Key != "Memory Compression").OrderByDescending(g => g.Size).First();
        var up = TimeSpan.FromMilliseconds(Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency);
        uint memory = Brain.Memory();
        return "Diagnostic complete. Processor at " + brain.Cpu.ToString("0") + " percent, memory at " + memory + " percent, " + disk.AvailableFreeSpace / (1L << 30) + " gigabytes free. The hungriest program is "
            + heavy.Key + ". Running for " + (up.TotalHours >= 24 ? (int)up.TotalDays + (up.TotalDays < 2 ? " day." : " days.") : (int)up.TotalHours + (up.TotalHours < 2 && up.TotalHours >= 1 ? " hour." : " hours."))
            + (memory > 90 ? " Memory is rather tight." : " Nothing alarming.");
    }

    string Welcome()
    {
        var now = DateTime.Now;
        var us = CultureInfo.GetCultureInfo("en-US");
        string text = "Welcome home" + Called + ". It's " + now.ToString("h:mm tt", us) + " on " + now.ToString("dddd", us) + ". ";
        string city = Remembered("city");
        if (city != "") try { text += Weather(city, false) + " "; } catch (Exception) { }
        var next = brain.Skills.Next();
        text += next == null ? "Nothing is on your list. " : "Next on your list: " + (next.IsTimer ? "a timer" : next.Text) + ". ";
        return text + (Brain.Memory() > 90 ? "The PC is a little short of memory." : "All systems are running nicely.") + (now.Hour < 5 ? " It is, however, absurdly late." : "");
    }

    // ---- Routines: one phrase that does several things, kept in routines.txt
    string RoutineFile
    {
        get
        {
            string path = Path.Combine(folder, "routines.txt");
            if (!File.Exists(path))
                File.WriteAllText(path, "# One routine to a line:  name = command; command; command\r\n# Say \"party routine\" to run the first one.\r\n"
                    + "party = open spotify; open discord; set volume to 60\r\nclean slate = minimize everything\r\nwelcome home = open spotify\r\n", new UTF8Encoding(true));
            return path;
        }
    }

    Dictionary<string, string> Routines()
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadAllLines(RoutineFile, Encoding.UTF8))
        {
            int at = line.IndexOf('=');
            if (at > 0 && !line.TrimStart().StartsWith("#")) all[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
        }
        return all;
    }

    public Action RunAll(string commands)
    {
        // Off the window's own thread, so the orb keeps turning.
        return () => OnThread(() =>
        {
            foreach (var one in commands.Split(';').Select(c => c.Trim()).Where(c => c != ""))
            {
                var r = brain.BuiltIn(one);
                // Power, closing and guesses never run unattended.
                if (r.Act == null || r.IsOffer || r.IsUnknown || Spoken.NeedsYes(one) || Regex.IsMatch(one, "routine", RegexOptions.IgnoreCase)) continue;
                try { r.Act(); } catch (Exception) { }
                Thread.Sleep(500);
            }
        });
    }

    static void OnThread(ThreadStart work)
    {
        var thread = new Thread(work) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    static Reply Ask(string question, Action act) { return new Reply(question + " Yes or no.", act) { IsOffer = true }; }

    static Match Try(string text, string pattern) { return Regex.Match(text, "^(?:" + pattern + ")$"); }

    // text: lowercase, without the name. raw: as typed or heard. Null when it is something else.
    public Reply Answer(string text, string raw)
    {
        Match m;

        // Coming home
        if (Regex.IsMatch(text, @"^(?:i'?m|i am) (?:back|home)$|^honey i'?m home$"))
        {
            string extra;
            Routines().TryGetValue("welcome home", out extra);
            return new Reply("Welcome home" + Called + ".", extra == null ? null : RunAll(extra)) { Later = Welcome, IsGrand = true };
        }
        if (Regex.IsMatch(text, @"^(?:run|do|start|give me)?\s*(?:a |full |system )*(?:diagnostics?|system check|scan)$|^(?:how are|check) (?:the |my )?systems$"))
            return new Reply("Running diagnostics.", null) { Later = Diagnostic, IsGrand = true };

        // Routines
        // The commas tell the steps apart; when speech leaves them out, each new verb starts a step.
        string listed = Regex.Replace(raw.Trim().TrimEnd('.', '!', '?').ToLower(), @"\s+", " ");
        m = Try(listed, @"(?:create|make|add|new) (?:a )?(?:new )?routine (?:called |named )?(?<n>[^:=]+?)(?:\s*(?::|=|\bto|\bthat|\bdoes)\s+|\s+(?=(?:open|close|launch|play|set|minimi[sz]e|mute)\b))(?<c>.+)");
        if (!m.Success) m = Try(listed, @"when i say (?<n>.+?),? (?:then )?(?:do |please )?(?<c>(?:open|close|play|set|minimize|start|launch|volume|mute|timer|search|note)\b.*)");
        if (m.Success)
        {
            string name = Regex.Replace(m.Groups["n"].Value.Trim(' ', '"', ','), " routine$", "").Replace("=", "");
            string does = Regex.Replace(m.Groups["c"].Value, @"\s*(?:;|,? and then |,? then |,? and |, |\s(?=(?:open|close|launch|set volume|minimi[sz]e|mute)\b))\s*", "; ");
            return Ask("Routine " + name + " would do this: " + does + ". Shall I save it?", () =>
                File.AppendAllText(RoutineFile, name + " = " + does + "\r\n", Encoding.UTF8));
        }
        if (Regex.IsMatch(text, @"^(?:edit|change|open) (?:my |the )?routines$")) return new Reply("Here are your routines. Save the file when you're done.", Run(RoutineFile, ""));
        if (Regex.IsMatch(text, @"^(?:(?:list|show|what are)(?: me)?(?: my| the| your)? )?routines$"))
            return new Reply("Your routines: " + string.Join(", ", Routines().Keys) + ". Say edit routines to change them.", null);
        string wantedRoutine = Regex.Replace(text, @"^(?:(?:run|start|initiate|activate|engage|begin|execute|initiated?) )?(?:the )?|\s*routine$", "");
        string steps;
        if (Routines().TryGetValue(wantedRoutine, out steps))
            return new Reply(char.ToUpper(wantedRoutine[0]) + wantedRoutine.Substring(1) + " routine, underway.", RunAll(steps)) { IsGrand = true };
        if (text.EndsWith(" routine")) return new Reply("I have no routine by that name. Yours are: " + string.Join(", ", Routines().Keys) + ".", null);

        // Facts about the user
        m = Regex.Match(raw, @"\b(?:call me|my name is) (?<n>[\p{L}' -]{1,30}?)[.!]?$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            string name = m.Groups["n"].Value.Trim();
            name = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
            if (name == "Sir" || name == "Boss" || name.StartsWith("Ma")) name = name == "Sir" || name == "Boss" ? name.ToLower() : name;
            return new Reply("Very good, " + name + ".", Remember("name", name));
        }
        m = Regex.Match(raw, @"^(?:.*?\b" + Regex.Escape(Settings.Wake) + @"[\s,]+)?(?:i live in|my city is|set my city to|i'?m from) (?<c>[\p{L}' .-]{2,40}?)[.!]?$", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            string city = m.Groups["c"].Value.Trim();
            return new Reply(city + ". I'll use that for the weather.", Remember("city", city));
        }

        if (Regex.IsMatch(text, @"^(?:what(?:'s| is) my name|who am i)$")) return new Reply(Name == "" ? "You haven't told me. Say: call me, and then your name." : "You're " + Name + ".", null);
        if (Regex.IsMatch(text, @"^(?:where do i live|what(?:'s| is) my city)$")) return new Reply(Remembered("city") == "" ? "You haven't told me. Say: I live in, and then the city." : Remembered("city") + ", so you told me.", null);

        // Weather and look-ups
        m = Try(text, @"(?:what(?:'s| is) (?:the )?|how(?:'s| is) (?:the )?|check (?:the )?|tell me (?:the )?|look up (?:the )?|the )?(?:weather|temperature|forecast)(?: going to be)?(?: like)?(?: for)?(?: today| tomorrow| now| outside)*(?: in (?<c>.+?))?(?: today| tomorrow| now| like| outside)*|how (?:hot|cold|warm) is it(?: outside| today| now)*(?: in (?<c>.+?))?(?: today| now)?|(?:what(?:'s| is)|how(?:'s| is)) it (?:like )?outside(?: (?:in|at) (?<c>.+?))?(?: today| now)?|(?:is it|will it)(?: going to| gonna)?(?: be| get)? (?:cold|warm|hot|rain|raining|snow|snowing)(?: outside| today| tomorrow)*(?: (?:in|at) (?<c>.+?))?(?: today| tomorrow)?|do i need (?:an umbrella|a jacket|a coat)(?: today| tomorrow)?");
        if (m.Success)
        {
            bool isTomorrow = Regex.IsMatch(text, @"\btomorrow\b");
            string city = m.Groups["c"].Success ? m.Groups["c"].Value : Remembered("city");
            if (city == "") return new Reply("Which city are you in? Say: I live in, and then the city.", null);
            return new Reply("Checking the sky.", null) { Later = () => Weather(city, isTomorrow) };
        }
        m = Try(text, @"(?:look up|wikipedia|read up on|what does wikipedia say about) (?<t>.+)");
        if (m.Success) return new Reply("Looking that up.", null) { Later = () => LookUp(m.Groups["t"].Value) };

        // Music
        m = Try(text, @"play (?!(?:some |the |my )?(?:music|spotify)$|(?:the )?(?:previous|last|next) (?:song|track|one)$|something on youtube)(?:me )?(?:some )?(?<t>.+?)(?: on spotify)?");
        if (m.Success) return new Reply("Here is " + m.Groups["t"].Value + " in Spotify. Press play on the one you like.", Run("spotify:search:" + Uri.EscapeDataString(m.Groups["t"].Value), ""));
        m = Try(text, @"(?:set |turn |put )?(?:the )?volume (?:to |at )?(?<n>\d{1,3}|max(?:imum)?|full|half)(?: ?%| percent)?");
        if (m.Success)
        {
            string wanted = m.Groups["n"].Value;
            int level = wanted == "half" ? 50 : char.IsDigit(wanted[0]) ? Math.Min(100, int.Parse(wanted)) : 100;
            return new Reply("Volume at " + level + " percent.", () =>
            {
                for (int i = 0; i < 50; i++) Native.Tap(0xAE);
                for (int i = 0; i < level / 2; i++) Native.Tap(0xAF);
            });
        }

        // Windows
        if (Regex.IsMatch(text, @"^(?:close|quit|exit) (?:all|everything|all (?:my |the )?(?:windows|apps|programs))$"))
            return new Reply("I'd rather not close everything at once. Say minimize everything, or name one to close.", null);
        if (Regex.IsMatch(text, @"^(?:exit|leave|close|stop) full ?screen$")) return new Reply("Back to normal.", Press(0x7A));
        if (Regex.IsMatch(text, @"^(?:open|show(?: me)?) (?:the |my )?(?:last |latest )?screenshots?$"))
        {
            string shots = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Barnaby");
            return Directory.Exists(shots) ? new Reply("Here are your screenshots.", Run(shots, "")) : new Reply("You haven't taken any yet. Say take a screenshot.", null);
        }
        if (Regex.IsMatch(text, @"^(?:show (?:me )?(?:the |my )?desktop|minimi[sz]e (?:everything|all|all windows)|hide everything|clear the screen)$")) return new Reply("Clearing the view.", () => Shell("MinimizeAll"));
        if (Regex.IsMatch(text, @"^(?:bring (?:everything|it all|my windows) back|restore (?:everything|all windows|windows))$")) return new Reply("As you were.", () => Shell("UndoMinimizeAll"));
        if (Regex.IsMatch(text, @"^minimi[sz]e(?: this| it| the)?(?: window)?$")) return new Reply("Out of the way.", () => ShowWindow(Last, 6));
        if (Regex.IsMatch(text, @"^maximi[sz]e(?: this| it| the)?(?: window)?$")) return new Reply("Full size.", () => ShowWindow(Last, 3));
        if (Regex.IsMatch(text, @"^(?:snap|move)(?: this| it| the)?(?: window)?(?: to the)? left$")) return new Reply("To the left.", Press(0x5B, 0x25));
        if (Regex.IsMatch(text, @"^(?:snap|move)(?: this| it| the)?(?: window)?(?: to the)? right$")) return new Reply("To the right.", Press(0x5B, 0x27));
        if (Regex.IsMatch(text, @"^(?:close|shut) (?:this|the|this window|the window|it)$")) return new Reply("Closing it.", () => PostMessage(Last, 0x10, IntPtr.Zero, IntPtr.Zero));
        if (Regex.IsMatch(text, @"^(?:next|switch) window$")) return new Reply("Next window.", Press(0x12, 0x09));
        if (Regex.IsMatch(text, @"^(?:open )?(?:a )?new tab$")) return new Reply("New tab.", Press(0x11, 0x54));
        if (Regex.IsMatch(text, @"^close (?:the |this )?tab$")) return new Reply("Closing the tab.", Press(0x11, 0x57));
        if (Regex.IsMatch(text, @"^(?:reopen|bring back|restore) (?:the |that |my )?(?:last |closed )?tab$")) return new Reply("Bringing it back.", Press(0x11, 0x10, 0x54));
        if (Regex.IsMatch(text, @"^(?:refresh|reload)(?: the| this)?(?: page)?$")) return new Reply("Refreshing.", Press(0x74));
        if (Regex.IsMatch(text, @"^(?:go |page )back$")) return new Reply("Going back.", Press(0x12, 0x25));
        if (Regex.IsMatch(text, @"^(?:scroll|page) down$")) return new Reply("Down we go.", Press(0x22));
        if (Regex.IsMatch(text, @"^(?:scroll|page) up$")) return new Reply("Back up.", Press(0x21));
        if (Regex.IsMatch(text, @"^full ?screen$")) return new Reply("Full screen.", Press(0x7A));
        if (Regex.IsMatch(text, @"^copy(?: that| this| it)?$")) return new Reply("Copied.", Press(0x11, 0x43));
        if (Regex.IsMatch(text, @"^paste(?: that| this| it)?$")) return new Reply("Pasted.", Press(0x11, 0x56));
        if (Regex.IsMatch(text, @"^select all$")) return new Reply("All selected.", Press(0x11, 0x41));
        if (Regex.IsMatch(text, @"^undo(?: that| this| it)?$")) return new Reply("Undone.", Press(0x11, 0x5A));
        if (Regex.IsMatch(text, @"^save(?: this| it| the file)?$")) return new Reply("Saving.", Press(0x11, 0x53));
        m = Regex.Match(raw, @"^(?:.*?\b" + Regex.Escape(Settings.Wake) + @"[\s,]+)?(?:type|write out)[: ]+(?<t>.+)$", RegexOptions.IgnoreCase);
        if (m.Success) return new Reply("Typing.", () => Type(m.Groups["t"].Value));

        m = Try(text, @"(?:close|quit|exit|shut(?! ?(?:down|up)|.* down$)) (?:the |my )?(?<a>.+?)(?: app| window| windows)?");
        if (m.Success && m.Groups["a"].Value != "down")
        {
            var windows = Matching(m.Groups["a"].Value);
            if (windows.Count == 0) return new Reply("I don't see " + m.Groups["a"].Value + " open.", null);
            // The same polite close as the X button, so unsaved work still gets its question.
            return new Reply("Closing " + m.Groups["a"].Value + ".", () => { foreach (var w in windows) PostMessage(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); });
        }
        m = Try(text, @"(?:switch to|focus|show me|bring up|go to) (?:the |my )?(?<a>.+)");
        if (m.Success)
        {
            var windows = Matching(m.Groups["a"].Value);
            if (windows.Count > 0) return new Reply("Here you are.", () => Focus(windows[0].Handle));
            if (!text.StartsWith("go to")) { var opened = brain.Answer("open " + m.Groups["a"].Value); if (opened.Act != null) return opened; }
        }
        if (Regex.IsMatch(text, @"^(?:what(?:'s| is) open|which (?:apps|windows) are open|list windows)$"))
        {
            var names = Windows().Select(w => w.Process).Where(p => p != "" && p != "TextInputHost" && p != "ApplicationFrameHost").Distinct().Take(8).ToList();
            return new Reply(names.Count == 0 ? "Nothing at all." : "Open now: " + string.Join(", ", names) + ".", null);
        }

        // Files and pictures
        if (Regex.IsMatch(text, @"^(?:take |make |grab )?(?:a )?(?:screenshot|screen shot|picture of (?:the|my) screen)$"))
            return new Reply("Captured. It's in Pictures, in the Barnaby folder.", () => Screenshot());
        m = Try(text, @"(?:find|search for|look for|where is) (?:the |my |a )?files? (?:called |named )?(?<f>.+)");
        if (m.Success) return new Reply("Searching your files for " + m.Groups["f"].Value + ".",
            Run("explorer.exe", "\"search-ms:query=" + Uri.EscapeDataString(m.Groups["f"].Value) + "&crumb=location:" + Uri.EscapeDataString(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) + "\""));

        // Power: always asked first, with a minute to change your mind
        if (Regex.IsMatch(text, @"^(?:shut ?down|turn off|power off|power down|switch off)(?: the| my)?(?: pc| computer| system| everything)?$|^(?:shut|turn|power) (?:the |my )?(?:pc|computer) (?:down|off)$"))
            return Ask("Shut the PC down in one minute?", Hidden("/s /t 60"));
        if (Regex.IsMatch(text, @"^(?:restart|reboot)(?: the| my)?(?: pc| computer| system)?$")) return Ask("Restart the PC in one minute?", Hidden("/r /t 60"));
        if (Regex.IsMatch(text, @"^(?:cancel|stop|abort) (?:the )?(?:shut ?down|restart|reboot)$")) return new Reply("Cancelled. We stay up.", Hidden("/a"));
        if (Regex.IsMatch(text, @"^(?:go to sleep|sleep|(?:put )?(?:the |my )?(?:pc|computer) (?:to )?sleep|sleep mode)$"))
            return Ask("Put the PC to sleep?", () => System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false));
        return null;
    }
}

// Reads one sentence from the user and says what is wrong with the sound, if anything.
public static class MicCheck
{
    public static string Sentence { get { return Settings.Name + ", open Spotify and set a timer for ten minutes"; } }

    // raw: 16 kHz mono sound before any boost.
    public static string Report(byte[] raw, string quick, string careful, out string details)
    {
        int parts = raw.Length / 640, silent = 0, clipped = 0, peak = 0;
        var loud = new List<double>();
        for (int p = 0; p < parts; p++)
        {
            double sum = 0; int most = 0;
            for (int i = 0; i < 320; i++)
            {
                int v = Math.Abs((int)BitConverter.ToInt16(raw, p * 640 + i * 2));
                sum += (double)v * v; most = Math.Max(most, v);
                if (v > 32000) clipped++;
            }
            if (most <= 3) silent++;
            peak = Math.Max(peak, most);
            loud.Add(Math.Sqrt(sum / 320));
        }
        loud.Sort();
        double speech = loud.Count == 0 ? 0 : loud[(int)(loud.Count * 0.9)], noise = loud.Count == 0 ? 0 : loud[(int)(loud.Count * 0.1)];
        int gate = parts == 0 ? 0 : 100 * silent / parts;
        var wanted = Words(Sentence);
        var best = new[] { quick, careful }.OrderByDescending(h => wanted.Count(w => Words(h).Contains(w))).First();
        int score = 100 * wanted.Count(w => Words(best).Contains(w)) / wanted.Count;
        string problem = peak < 200 ? "I heard almost nothing. Check the mute switch on the headset or its cable." :
            clipped > 40 ? "You're too loud and it distorts. Move the mic away a little." :
            speech < 350 ? "You're very quiet. Bring the mic close to your mouth, at the corner, not in front." :
            noise > speech / 4 ? "There's a lot of background noise. Move away from the fan or speakers." :
            score < 70 && gate > 15 ? "The headset cuts off quiet sounds. Speak a bit louder and closer, and don't trail off." :
            score < 70 ? "The sound is fine, but I misread the words. Try a little slower." : "The microphone is fine.";
        details = "speech " + speech.ToString("0") + ", background " + noise.ToString("0") + ", peak " + peak + ", clipped " + clipped + ", muted by headset " + gate + "%, words right " + score + "%\r\nquick: " + quick + "\r\ncareful: " + careful;
        return "I got " + score + " percent of the words. " + problem;
    }

    static List<string> Words(string text)
    {
        return Regex.Replace(Spoken.Tidy(text.ToLowerInvariant().Replace(",", "")), "[^a-z0-9 ]", "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
    }
}
