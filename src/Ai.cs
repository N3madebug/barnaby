// Barnaby's brain (a small language model) and careful hearing (Whisper).
// Both run as hidden helper programs that only this PC can reach; nothing goes to the internet.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

public class Ai : IDisposable
{
    // Windows closes everything in the job when Barnaby ends, even after a crash.
    [StructLayout(LayoutKind.Sequential)]
    struct Limits
    {
        public long ProcessTime, JobTime; public uint Flags; public UIntPtr MinSet, MaxSet; public uint Active; public UIntPtr Affinity; public uint Priority, Scheduling;
        public ulong R1, R2, R3, R4, R5, R6; public UIntPtr ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, ref Limits limits, int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

    readonly string key = Guid.NewGuid().ToString("N");
    readonly List<Process> helpers = new List<Process>();
    readonly List<string[]> history = new List<string[]>();
    readonly IntPtr job;
    int brainPort, earPort;
    volatile bool canThink, canHear, isClosing;

    public bool CanThink { get { return canThink; } }
    public bool CanHear { get { return canHear; } }

    // folder: where whisper and brain live; null for no helpers at all.
    public Ai(string folder)
    {
        if (folder == null) return;
        SetErrorMode(0x8003);
        job = CreateJobObject(IntPtr.Zero, null);
        var limits = new Limits { Flags = 0x2000 };
        SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(typeof(Limits)));
        new Thread(() =>
        {
            earPort = Start(folder, @"whisper\whisper-server.exe", @"whisper\model.bin", "-t 6 -l en -ac 768");
            canHear = earPort != 0 && WaitFor(earPort, 60);
            brainPort = Start(folder, @"brain\llama-server.exe", @"brain\model.gguf", "-ngl 99 -c 4096 -np 1 --api-key " + key);
            if (brainPort == 0 || !WaitFor(brainPort, 60)) return;
            // The port opens before the model is loaded; a one-word question also warms it up.
            for (int i = 0; i < 120 && !isClosing && !canThink; i++)
            {
                try { Chat(new List<string[]> { new[] { "user", "Say ready." } }, 3); canThink = true; }
                catch (Exception) { Thread.Sleep(1000); }
            }
        }) { IsBackground = true }.Start();
    }

    int Start(string folder, string program, string model, string options)
    {
        program = Path.Combine(folder, program);
        model = Path.Combine(folder, model);
        if (isClosing || !File.Exists(program) || !File.Exists(model)) return 0;
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        int port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();
        try
        {
            var p = Process.Start(new ProcessStartInfo
            {
                FileName = program, WorkingDirectory = Path.GetDirectoryName(program), UseShellExecute = false, CreateNoWindow = true,
                Arguments = "-m \"" + model + "\" --host 127.0.0.1 --port " + port + " " + options
            });
            AssignProcessToJobObject(job, p.Handle);
            lock (helpers) helpers.Add(p);
            return port;
        }
        catch (Exception) { return 0; }
    }

    bool WaitFor(int port, int seconds)
    {
        for (int i = 0; i < seconds * 2 && !isClosing; i++)
        {
            try { using (var c = new TcpClient()) { c.Connect(IPAddress.Loopback, port); return true; } }
            catch (SocketException) { Thread.Sleep(500); }
        }
        return false;
    }

    static string Post(string url, string type, byte[] body, string key, int seconds)
    {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.Proxy = null;
        request.Method = "POST";
        request.ContentType = type;
        request.Timeout = request.ReadWriteTimeout = seconds * 1000;
        request.ServicePoint.Expect100Continue = false;
        if (key != null) request.Headers["Authorization"] = "Bearer " + key;
        using (var s = request.GetRequestStream()) s.Write(body, 0, body.Length);
        using (var reply = request.GetResponse())
        using (var reader = new StreamReader(reply.GetResponseStream(), Encoding.UTF8)) return reader.ReadToEnd();
    }

    static string Quote(string text)
    {
        var b = new StringBuilder("\"");
        foreach (char c in text)
            if (c == '"' || c == '\\') b.Append('\\').Append(c);
            else if (c < ' ') b.Append("\\u").Append(((int)c).ToString("x4"));
            else b.Append(c);
        return b.Append('"').ToString();
    }

    static string Field(string json, string name)
    {
        var m = Regex.Match(json, "\"" + name + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
        return m.Success ? Regex.Unescape(m.Groups[1].Value.Replace("\\/", "/")).Trim() : "";
    }

    public static string UserName = "";

    static string Manner()
    {
        return "You are " + Settings.Name + ", a calm, courteous British AI butler with a dry wit, living on the user's Windows PC. Your words are spoken aloud: answer in one to three short sentences of plain text, with no lists and no emoji. "
            + "Answer general questions directly and correctly. " + (UserName == "" ? "Never guess the user's gender. " : "Address the user as " + UserName + " now and then. ") + "If you are unsure, say so. You cannot see the screen or the internet, so for news, prices or scores say you cannot look that up, and offer to search the web. "
            + "It is " + DateTime.Now.ToString("dddd, MMMM d yyyy, h:mm tt") + ".\n"
            + "If, and only if, the user wants something done on the PC, reply with COMMAND: and exactly one of these: open <app or website> | search for <words> | timer <length> | remind me in <length> to <thing> | remind me at <time> to <thing> | note <text> | volume up | volume down | mute | pause | next song | lock my pc | status | close <app> | switch to <app> | minimize everything | take a screenshot | set volume to <number> | play <song or artist> | weather in <city> | weather | look up <topic> | find file <name> | shut down | restart | sleep\n"
            + "Use look up for facts about people, places, films or events that you are not certain of.\n"
            + "Anything else on the PC, such as deleting files, sending messages or buying things, you cannot do: say so. Never claim to have done something.";
    }

    static readonly string[][] Examples = {
        new[] { "user", "it's too loud" }, new[] { "assistant", "COMMAND: volume down" },
        new[] { "user", "I can't hear the music" }, new[] { "assistant", "COMMAND: volume up" },
        new[] { "user", "put some music on" }, new[] { "assistant", "COMMAND: open spotify" },
        new[] { "user", "bring up my browser" }, new[] { "assistant", "COMMAND: open browser" },
        new[] { "user", "how far is the moon" }, new[] { "assistant", "About 384,000 kilometres. I would pack a lunch." },
        new[] { "user", "find me a pizza place" }, new[] { "assistant", "COMMAND: search for pizza near me" },
        new[] { "user", "I need to get up in ten minutes" }, new[] { "assistant", "COMMAND: timer 10 minutes" },
        new[] { "user", "I'm stressed today" }, new[] { "assistant", "I'm sorry to hear it. Would you like to tell me what happened?" },
        new[] { "user", "who was Nikola Tesla" }, new[] { "assistant", "COMMAND: look up Nikola Tesla" },
        new[] { "user", "write a haiku about snow" }, new[] { "assistant", "Snow settles softly. The garden forgets its name. Kettle on, I think." },
        new[] { "user", "will I need a coat in Rome" }, new[] { "assistant", "COMMAND: weather in Rome" },
        new[] { "user", "get rid of discord" }, new[] { "assistant", "COMMAND: close discord" },
        new[] { "user", "delete my documents" }, new[] { "assistant", "I can't delete files, and I'm rather glad of it." } };

    string Chat(List<string[]> turns, int length)
    {
        var all = new List<string[]> { new[] { "system", Manner() } };
        all.AddRange(Examples);
        all.AddRange(turns);
        string body = "{\"max_tokens\":" + length + ",\"temperature\":0.5,\"messages\":[" + string.Join(",", all.Select(t => "{\"role\":\"" + t[0] + "\",\"content\":" + Quote(t[1]) + "}")) + "]}";
        return Field(Post("http://127.0.0.1:" + brainPort + "/v1/chat/completions", "application/json; charset=utf-8", Encoding.UTF8.GetBytes(body), key, 40), "content");
    }

    // Remembers the last few exchanges, in memory only.
    public string Ask(string text)
    {
        List<string[]> turns;
        lock (history) turns = history.Concat(new[] { new[] { "user", text } }).ToList();
        string reply = Chat(turns, 160);
        lock (history)
        {
            history.Add(new[] { "user", text });
            history.Add(new[] { "assistant", reply });
            if (history.Count > 12) history.RemoveRange(0, history.Count - 12);
        }
        return reply;
    }

    // 16 kHz mono sound in, lowercase words out.
    public string Transcribe(byte[] sound)
    {
        const string edge = "----barnaby";
        using (var body = new MemoryStream())
        using (var w = new BinaryWriter(body))
        {
            Action<string> text = s => w.Write(Encoding.UTF8.GetBytes(s));
            text("--" + edge + "\r\nContent-Disposition: form-data; name=\"response_format\"\r\n\r\njson\r\n");
            text("--" + edge + "\r\nContent-Disposition: form-data; name=\"temperature\"\r\n\r\n0\r\n");
            text("--" + edge + "\r\nContent-Disposition: form-data; name=\"prompt\"\r\n\r\n" + string.Format("Hey {0}, open Spotify. {0}, set a timer for ten minutes. Hi {0}, how are you?", Settings.Name) + "\r\n");
            text("--" + edge + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"a.wav\"\r\nContent-Type: audio/wav\r\n\r\n");
            text("RIFF"); w.Write(36 + sound.Length); text("WAVEfmt "); w.Write(16); w.Write((short)1); w.Write((short)1);
            w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16); text("data"); w.Write(sound.Length);
            w.Write(sound);
            text("\r\n--" + edge + "--\r\n");
            w.Flush();
            string heard = Field(Post("http://127.0.0.1:" + earPort + "/inference", "multipart/form-data; boundary=" + edge, body.ToArray(), null, 20), "text").ToLowerInvariant();
            heard = Regex.Replace(heard, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*", " ");
            heard = Regex.Replace(heard, @"[,!?;""]|\.(?!\d)", " ");
            heard = Regex.Replace(heard, @"\b([ap]) m\b", "$1m");
            return Regex.Replace(heard, @"\s+", " ").Trim();
        }
    }

    public void Dispose()
    {
        isClosing = true;
        canThink = canHear = false;
        lock (helpers)
            foreach (var p in helpers) { try { if (!p.HasExited) p.Kill(); } catch (Exception) { } }
    }
}
