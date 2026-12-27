// Listens to the microphone and turns speech into text with Vosk, entirely on this PC.
// Sound is held in memory only while it is being recognized: nothing is saved or sent.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public static class Vosk
{
    const string Dll = "libvosk";
    const CallingConvention C = CallingConvention.Cdecl;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool SetDllDirectory(string path);
    [DllImport(Dll, CallingConvention = C)] public static extern void vosk_set_log_level(int level);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_model_new(byte[] path);
    [DllImport(Dll, CallingConvention = C)] public static extern void vosk_model_free(IntPtr model);
    [DllImport(Dll, CallingConvention = C)] public static extern int vosk_model_find_word(IntPtr model, byte[] word);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_recognizer_new(IntPtr model, float rate);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float rate, byte[] grammar);
    [DllImport(Dll, CallingConvention = C)] public static extern void vosk_recognizer_free(IntPtr rec);
    [DllImport(Dll, CallingConvention = C)] public static extern void vosk_recognizer_reset(IntPtr rec);
    [DllImport(Dll, CallingConvention = C)] public static extern int vosk_recognizer_accept_waveform(IntPtr rec, byte[] data, int length);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_recognizer_result(IntPtr rec);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_recognizer_partial_result(IntPtr rec);
    [DllImport(Dll, CallingConvention = C)] public static extern IntPtr vosk_recognizer_final_result(IntPtr rec);

    public static byte[] Utf8(string text) { return Encoding.UTF8.GetBytes(text + "\0"); }

    // Picks the words out of {"text" : "..."} or {"partial" : "..."}.
    public static string Words(IntPtr json)
    {
        int length = 0;
        while (Marshal.ReadByte(json, length) != 0) length++;
        var bytes = new byte[length];
        Marshal.Copy(json, bytes, 0, length);
        var m = Regex.Match(Encoding.UTF8.GetString(bytes), "\"(?:text|partial)\"\\s*:\\s*\"([^\"]*)\"");
        return m.Success ? m.Groups[1].Value.Trim() : "";
    }
}

// The default microphone as 16 kHz mono sound, through the audio calls built into Windows.
public class Microphone : IDisposable
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Align, Bits, Extra; }
    [StructLayout(LayoutKind.Sequential)]
    struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr device, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr device, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr device);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr device);

    const int Bytes = 3200, Count = 8;
    static readonly int Size = Marshal.SizeOf(typeof(Header));
    readonly AutoResetEvent ready = new AutoResetEvent(false);
    readonly IntPtr[] headers = new IntPtr[Count];
    IntPtr device;
    int turn;

    public Microphone()
    {
        var format = new Format { Tag = 1, Channels = 1, Rate = 16000, BytesPerSecond = 32000, Align = 2, Bits = 16 };
        int error = waveInOpen(out device, 0xFFFFFFFF, ref format, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
        if (error != 0) throw new InvalidOperationException("no microphone (" + error + ")");
        for (int i = 0; i < Count; i++)
        {
            var header = new Header { Data = Marshal.AllocHGlobal(Bytes), Length = Bytes };
            headers[i] = Marshal.AllocHGlobal(Size);
            Marshal.StructureToPtr(header, headers[i], false);
            waveInPrepareHeader(device, headers[i], Size);
            waveInAddBuffer(device, headers[i], Size);
        }
        if (waveInStart(device) != 0) { Dispose(); throw new InvalidOperationException("the microphone did not start"); }
    }

    // The next tenth of a second; null when the microphone has gone quiet for good, such as unplugged.
    public byte[] Read()
    {
        for (int waited = 0; waited < 30; waited++)
        {
            var header = (Header)Marshal.PtrToStructure(headers[turn], typeof(Header));
            if ((header.Flags & 1) != 0)
            {
                var data = new byte[header.Recorded];
                Marshal.Copy(header.Data, data, 0, data.Length);
                int error = waveInAddBuffer(device, headers[turn], Size);
                turn = (turn + 1) % Count;
                return error == 0 ? data : null;
            }
            ready.WaitOne(100);
        }
        return null;
    }

    public void Dispose()
    {
        if (device == IntPtr.Zero) return;
        waveInReset(device);
        foreach (var h in headers)
        {
            if (h == IntPtr.Zero) continue;
            var data = ((Header)Marshal.PtrToStructure(h, typeof(Header))).Data;
            waveInUnprepareHeader(device, h, Size);
            Marshal.FreeHGlobal(data);
            Marshal.FreeHGlobal(h);
        }
        waveInClose(device);
        device = IntPtr.Zero;
        ready.Dispose();
    }
}

public class Listener
{
    readonly string folder;
    readonly Action<string, bool> heard;   // words, and whether the sentence is finished
    readonly Action<string> status;        // "on", "off", "loading" or what went wrong
    readonly Brain brain;
    readonly Ai ai;
    static readonly object loading = new object();
    static IntPtr shared;
    readonly object thinking = new object();
    // While true, speech needs no name in front, so all of it is heard carefully.
    public volatile bool IsOpen;
    volatile bool isWanted, isPaused;
    Thread thread;
    double loudest = 1500;
    volatile int level;

    // How loud it is right now, 0 to 100, before any boost.
    public int Level { get { return isPaused ? 0 : level; } }

    public Listener(string folder, Brain brain, Ai ai, Action<string, bool> heard, Action<string> status)
    {
        this.folder = folder;
        this.brain = brain;
        this.ai = ai;
        this.heard = heard;
        this.status = status;
    }

    public bool IsInstalled
    {
        get { return File.Exists(Path.Combine(folder, @"vosk\libvosk.dll")) && Directory.Exists(Path.Combine(folder, "model")); }
    }

    // While Barnaby talks, so it does not answer itself.
    public bool IsPaused { set { isPaused = value; } }

    public void Start()
    {
        isWanted = true;
        if (thread != null && thread.IsAlive) return;
        thread = new Thread(Run) { IsBackground = true };
        thread.Start();
    }

    public void Stop() { isWanted = false; }

    // Brings a quiet microphone up to a level speech is recognized at.
    public static int Boost(byte[] data, ref double loudest)
    {
        int peak = 0;
        for (int i = 0; i + 1 < data.Length; i += 2) peak = Math.Max(peak, Math.Abs((int)BitConverter.ToInt16(data, i)));
        loudest = Math.Max(peak, Math.Max(1500, loudest * 0.985));
        double gain = Math.Max(1, Math.Min(8, 14000 / loudest));
        for (int i = 0; i + 1 < data.Length; i += 2)
        {
            int v = (int)Math.Max(-32000, Math.Min(32000, BitConverter.ToInt16(data, i) * gain));
            data[i] = (byte)v;
            data[i + 1] = (byte)(v >> 8);
        }
        return (int)Math.Min(100, Math.Sqrt(peak / 32768.0) * 130);
    }

    public static IntPtr LoadModel(string folder)
    {
        // Loaded once and kept, since a sentence may still be in use when listening stops.
        lock (loading) { if (shared == IntPtr.Zero) shared = OpenModel(folder); return shared; }
    }

    static IntPtr OpenModel(string folder)
    {
        Vosk.SetDllDirectory(Path.Combine(folder, "vosk"));
        Vosk.vosk_set_log_level(-1);
        var model = Vosk.vosk_model_new(Vosk.Utf8(Path.Combine(folder, "model")));
        if (model == IntPtr.Zero) throw new InvalidOperationException("the speech model did not load");
        return model;
    }

    void Run()
    {
        IntPtr model = IntPtr.Zero;
        try
        {
            status("loading");
            model = LoadModel(folder);
            if (Vosk.vosk_model_find_word(model, Vosk.Utf8(Settings.Wake)) < 0) { status("I can't hear the name " + Settings.Name + ". Pick another in settings.txt."); return; }
            while (isWanted)
            {
                // Each pass opens the microphone; a failed one is tried again.
                // Each reading stops at once when the microphone is turned off.
                try { using (var mic = new Microphone()) { status("on"); Hear(model, () => isWanted ? mic.Read() : null, work => ThreadPool.QueueUserWorkItem(_ => work())); } }
                catch (InvalidOperationException e) { status(e.Message); }
                for (int i = 0; i < 30 && isWanted; i++) Thread.Sleep(100);
            }
            status("off");
        }
        catch (Exception e) { status(e.Message); }
    }

    List<byte> tap;

    // For the microphone test: everything heard from now until EndTap, untouched and in memory only.
    public void BeginTap() { lock (loading) tap = new List<byte>(); }

    public byte[] EndTap() { lock (loading) { var all = tap == null ? new byte[0] : tap.ToArray(); tap = null; return all; } }

    // Trims the silence before a sentence, evens out its loudness, and fills muted gaps with a whisper of noise,
    // because a headset that cuts quiet sound to nothing confuses the recognizer.
    public static byte[] Clean(byte[] raw)
    {
        int count = raw.Length / 2, peak = 1, first = -1;
        for (int i = 0; i < count; i++)
        {
            int v = Math.Abs((int)BitConverter.ToInt16(raw, i * 2));
            peak = Math.Max(peak, v);
        }
        for (int i = 0; i < count && first < 0; i++) if (Math.Abs((int)BitConverter.ToInt16(raw, i * 2)) > peak / 12) first = i;
        int start = Math.Max(0, first - 8000);
        double gain = Math.Min(25, 20000.0 / peak);
        var random = new Random(3);
        var clean = new byte[(count - start) * 2];
        for (int i = start; i < count; i++)
        {
            int v = (int)Math.Max(-32000, Math.Min(32000, BitConverter.ToInt16(raw, i * 2) * gain + (random.NextDouble() - 0.5) * 60));
            clean[(i - start) * 2] = (byte)v;
            clean[(i - start) * 2 + 1] = (byte)(v >> 8);
        }
        return clean;
    }

    // read: the next tenth of a second, or null at the end. later: runs the slow part.
    public void Hear(IntPtr model, Func<byte[]> read, Action<Action> later)
    {
        var rec = Vosk.vosk_recognizer_new(model, 16000f);
        try
        {
            string last = "";
            var sentence = new List<byte>();
            bool wasPaused = false;
            string held = "";      // the first part of a sentence that may go on
            int patience = 0;      // tenths of a second left to go on in
            Action finish = () =>
            {
                string text = held;
                var sound = Clean(sentence.ToArray());
                bool wasOpen = IsOpen;
                held = "";
                sentence.Clear();
                // On another thread, so the microphone is never left waiting.
                later(() =>
                {
                    lock (thinking)
                    {
                        string final = text;
                        try { final = Understand(model, brain, ai, sound, text, wasOpen); } catch (Exception) { }
                        heard(final, true);
                    }
                });
            };
            while (true)
            {
                var data = read();
                if (data == null) { if (held != "") finish(); return; }
                bool isTapped;
                lock (loading) { isTapped = tap != null; if (isTapped) tap.AddRange(data); }
                var raw = (byte[])data.Clone();
                level = Boost(data, ref loudest);
                if (isPaused || isTapped) { wasPaused = true; continue; }
                if (wasPaused) { sentence.Clear(); held = ""; Vosk.vosk_recognizer_reset(rec); wasPaused = false; last = ""; }
                // At most twelve seconds; dropped as soon as the sentence ends.
                sentence.AddRange(raw);
                if (sentence.Count > 384000) sentence.RemoveRange(0, sentence.Count - 384000);
                if (Vosk.vosk_recognizer_accept_waveform(rec, data, data.Length) != 0)
                {
                    string text = Vosk.Words(Vosk.vosk_recognizer_result(rec));
                    last = "";
                    if (text != "") { held = (held + " " + text).Trim(); patience = 7; }
                    else if (held == "") sentence.Clear();
                }
                else
                {
                    string part = Vosk.Words(Vosk.vosk_recognizer_partial_result(rec));
                    if (part != last && part != "") { heard((held + " " + part).Trim(), false); }
                    last = part;
                }
                // A short pause, or a gap cut by the headset, is not the end of a sentence.
                if (held != "" && last == "" && --patience <= 0) finish();
            }
        }
        finally { Vosk.vosk_recognizer_free(rec); }
    }

    // Vosk is quick and decides whether anyone is talking to Barnaby; Whisper is slower and gets the words right.
    public static string Understand(IntPtr model, Brain brain, Ai ai, byte[] sound, string text, bool isOpen)
    {
        text = Recheck(model, brain, sound, text);
        string quick = Spoken.Command(text);
        bool isMaybe = quick != null || isOpen || Settings.IsMaybeCalled(text);
        if (ai == null || !ai.CanHear || !isMaybe) return text;
        string careful = ai.Transcribe(sound);
        careful = Settings.FixName(careful);
        if (careful == "") return text;
        if (Spoken.Command(careful) == null && quick != null)
        {
            // Vosk was sure of the name, so whatever Whisper wrote in its place is the name.
            if (quick == "") return Settings.Wake;
            careful = Settings.Wake + " " + Regex.Replace(careful, @"^(?:(?:hey|hi|hello|ok|okay) )?\S+ ?", "");
        }
        if (Spoken.Command(careful) == null && !isOpen) return text;
        return Recheck(model, brain, sound, careful);
    }

    // An "open ..." that names nothing known is heard again against the names that are.
    public static string Recheck(IntPtr model, Brain brain, byte[] sound, string text)
    {
        // Words that sound like the name are heard again against the name itself.
        string rest = Settings.AfterNear(text);
        if (rest != null && Spoken.Command(text) == null)
        {
            string wake = Settings.Wake;
            var choices = new[] { wake, "hey " + wake, "hi " + wake, "hello " + wake }.Concat(Settings.Near.Concat(new[] { "the", "is" })
                .Where(n => n.Split(' ').All(w => Vosk.vosk_model_find_word(model, Vosk.Utf8(w)) >= 0)));
            string name = Recognize(model, sound, "[" + string.Join(",", choices.Select(c => "\"" + c + "\"")) + ",\"[unk]\"]");
            if (Regex.IsMatch(name, @"^(?:(?:hey|hi|hello|the|\[unk\]) )?" + Regex.Escape(wake) + @"\b")) text = wake + " " + rest;
        }
        string command = Spoken.Command(text);
        bool hasWake = command != null;
        if (!hasWake) command = Spoken.Tidy(text);
        var verb = Regex.Match(command, @"^(?:open|opens|opened|start|launch)\b");
        if (!verb.Success || brain.CanOpen(command)) return text;
        var names = brain.Names().Where(n => n.Split(' ').All(w => Vosk.vosk_model_find_word(model, Vosk.Utf8(w)) >= 0)).ToList();
        var lines = names.Select(n => "open " + n).Concat(names.Select(n => Settings.Wake + " open " + n)).Concat(names.Select(n => "hey " + Settings.Wake + " open " + n));
        string grammar = "[" + string.Join(",", lines.Select(l => "\"" + l + "\"")) + ",\"[unk]\"]";
        string again = Recognize(model, sound, grammar);
        if (again == "" || again.Contains("[unk]") || (hasWake && Spoken.Command(again) == null)) return text;
        return brain.CanOpen(Spoken.Command(again) ?? again) ? again : text;
    }

    public static string Recognize(IntPtr model, byte[] sound, string grammar = null)
    {
        var rec = grammar == null ? Vosk.vosk_recognizer_new(model, 16000f) : Vosk.vosk_recognizer_new_grm(model, 16000f, Vosk.Utf8(grammar));
        if (rec == IntPtr.Zero) return "";
        var parts = new List<string>();
        for (int at = 0; at < sound.Length; at += 3200)
        {
            var piece = sound.Skip(at).Take(3200).ToArray();
            if (Vosk.vosk_recognizer_accept_waveform(rec, piece, piece.Length) != 0) parts.Add(Vosk.Words(Vosk.vosk_recognizer_result(rec)));
        }
        parts.Add(Vosk.Words(Vosk.vosk_recognizer_final_result(rec)));
        Vosk.vosk_recognizer_free(rec);
        return string.Join(" ", parts.Where(p => p != ""));
    }
}

// Spoken words into the form the typed commands use.
public static class Spoken
{
    static readonly string[] Ones = { "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen" };
    static readonly string[] Tens = { "", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety" };

    // What follows the wake word, "" for the wake word alone, null when it was not said near the start.
    public static string Command(string text)
    {
        var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length && i < 3; i++)
            if (Regex.IsMatch(words[i], "^" + Regex.Escape(Settings.Wake) + "(?:'s)?$", RegexOptions.IgnoreCase))
                return Tidy(string.Join(" ", words.Skip(i + 1)));
        return null;
    }

    public static string Tidy(string text)
    {
        text = Regex.Replace(text, @"\byou tube\b", "youtube");
        text = Regex.Replace(text, @"\bnote pad\b", "notepad");
        text = Regex.Replace(text, @"\bo'?clock\b", "");
        text = Regex.Replace(text, @"\b(?:one|a) hundred\b", "100");
        // Said quickly, "in ten minutes" often comes out as "and ten minutes".
        text = Regex.Replace(text, @"\bremind me and\b", "remind me in");
        // Common mishearings at the very start of a command.
        text = Regex.Replace(text, @"^(?:note|not|no) (?:by|buy|buying|bye) ", "note buy ");
        text = Regex.Replace(text, @"^(?:remained|reminded|remind mean|remind) (?:me )?(?=in |at |to |\d)", "remind me ");
        var made = new List<string>();
        var words = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            int ten = Array.IndexOf(Tens, words[i]), one = Array.IndexOf(Ones, words[i]);
            if (ten >= 2)
            {
                int extra = i + 1 < words.Length ? Array.IndexOf(Ones, words[i + 1]) : -1;
                if (extra >= 1 && extra <= 9) { made.Add((ten * 10 + extra).ToString()); i++; }
                else made.Add((ten * 10).ToString());
            }
            else if (one >= 0) made.Add(one.ToString());
            else made.Add(words[i]);
        }
        text = string.Join(" ", made);
        text = Regex.Replace(text, @"\b([ap]) ?\.? ?m\b\.?", "$1m");
        // "at 7 30" is a time; "7 30" anywhere else is left alone.
        text = Regex.Replace(text, @"\b(at|for) (\d{1,2}) ([1-5]\d)\b(?! (?:hour|minute|second))", "$1 $2:$3");
        return text.Trim();
    }

    public static bool IsYes(string text)
    {
        return Regex.IsMatch(text, @"^(?:yes|yeah|yep|sure|do it|confirm|go ahead)\b");
    }

    public static bool IsNo(string text)
    {
        return Regex.IsMatch(text, @"^(?:no|nope|nah|don't|do not|never ?mind|forget it)\b");
    }

    // Mishearing one of these would be a nuisance, so a spoken one is checked first.
    public static bool NeedsYes(string command)
    {
        return Regex.IsMatch(command, @"^(?:lock|cancel(?! (?:the )?(?:shut ?down|restart|reboot))|stop(?!$| talking| full|(?: the| my)? ?(?:music|song|spotify))|delete|remove|clear|goodbye|bye|close(?! (?:the |this )?tab)|exit(?! full)|quit)\b");
    }
}
