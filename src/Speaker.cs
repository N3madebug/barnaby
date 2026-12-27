// Speaks with a British Piper voice on this PC, falling back to the Windows voice.
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Media;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;

public class Speaker : IDisposable
{
    // Every Piper voice in the voices folder, then the one built into Windows.
    public static string[] Voices = { "windows" };

    public static string Label(string voice)
    {
        return System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(voice.Split('_')[0]);
    }

    readonly string folder;
    readonly Action finished;
    readonly object gate = new object();
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    string pending;
    volatile int turn;
    volatile bool isClosing;
    volatile string voice;
    Process piper;
    string piperVoice;
    int failures;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern uint SetErrorMode(uint mode);

    public Speaker(string folder, string voice, Action finished)
    {
        this.folder = folder;
        string voices = Path.Combine(folder, "voices");
        if (Directory.Exists(voices))
            Voices = Directory.GetFiles(voices, "*.onnx").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n).Concat(new[] { "windows" }).ToArray();
        // A voice that can't start fails quietly, with no Windows error box.
        SetErrorMode(0x8003);
        this.voice = Array.IndexOf(Voices, voice) >= 0 ? voice : Voices[0];
        this.finished = finished;
        new Thread(Run) { IsBackground = true }.Start();
    }

    public string Voice { get { return voice; } set { voice = value; } }

    public void Say(string text)
    {
        lock (gate) { pending = text.Replace('\r', ' ').Replace('\n', ' '); turn++; }
        wake.Set();
    }

    public void Cancel()
    {
        lock (gate) { pending = null; turn++; }
    }

    void Run()
    {
        // Start the voice early, so the first reply is not slow.
        try { StartPiper(voice); } catch (Exception) { }
        while (!isClosing)
        {
            wake.WaitOne(500);
            string text;
            int mine;
            lock (gate) { text = pending; pending = null; mine = turn; }
            if (text == null) continue;
            try
            {
                var wav = Make(text, voice);
                using (var player = new SoundPlayer(new MemoryStream(wav)))
                {
                    if (mine == turn)
                    {
                        player.Load();
                        player.Play();
                        int length = (int)((wav.Length - 44) * 1000L / BitConverter.ToInt32(wav, 28)) + 150;
                        for (int t = 0; t < length && mine == turn && !isClosing; t += 30) Thread.Sleep(30);
                        player.Stop();
                    }
                }
            }
            catch (Exception) { }
            if (mine == turn && !isClosing) finished();
        }
    }

    public byte[] Make(string text, string with)
    {
        if (with != "windows" && failures < 2)
        {
            try { var wav = Polish(FromPiper(text, with)); failures = 0; return wav; }
            catch (Exception) { failures++; StopPiper(); }
        }
        using (var windows = new SpeechSynthesizer())
        using (var sound = new MemoryStream())
        {
            windows.SetOutputToWaveStream(sound);
            windows.Speak(text);
            windows.SetOutputToNull();
            return Pack(Samples(sound.ToArray()), 22050);
        }
    }

    void StartPiper(string with)
    {
        if (with == "windows" || (piper != null && !piper.HasExited && piperVoice == with)) return;
        StopPiper();
        string temp = Path.Combine(Path.GetTempPath(), "barnaby-voice");
        Directory.CreateDirectory(temp);
        piper = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(folder, @"piper\piper.exe"),
            Arguments = "--model \"" + Path.Combine(folder, "voices", with + ".onnx") + "\" --output_dir \"" + temp + "\" --length_scale 1.06 --sentence_silence 0.3 --quiet",
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true
        });
        piperVoice = with;
    }

    // Piper stays open; each line in gives the path of one sound file out.
    byte[] FromPiper(string text, string with)
    {
        StartPiper(with);
        var line = Encoding.UTF8.GetBytes(text + "\n");
        piper.StandardInput.BaseStream.Write(line, 0, line.Length);
        piper.StandardInput.BaseStream.Flush();
        var reply = piper.StandardOutput.ReadLineAsync();
        if (!reply.Wait(20000) || reply.Result == null) throw new IOException("the voice did not answer");
        string path = reply.Result.Trim();
        var wav = File.ReadAllBytes(path);
        File.Delete(path);
        return wav;
    }

    void StopPiper()
    {
        if (piper == null) return;
        try { if (!piper.HasExited) piper.Kill(); } catch (Exception) { }
        piper.Dispose();
        piper = null;
    }

    public static short[] Samples(byte[] wav)
    {
        int at = 12;
        while (at + 8 < wav.Length && Encoding.ASCII.GetString(wav, at, 4) != "data") at += 8 + BitConverter.ToInt32(wav, at + 4);
        int start = Math.Min(at + 8, wav.Length);
        var samples = new short[(wav.Length - start) / 2];
        Buffer.BlockCopy(wav, start, samples, 0, samples.Length * 2);
        return samples;
    }

    public static byte[] Pack(short[] samples, int rate)
    {
        using (var stream = new MemoryStream())
        using (var w = new BinaryWriter(stream))
        {
            int size = samples.Length * 2;
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + size); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16);
            w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write(Encoding.ASCII.GetBytes("data")); w.Write(size);
            var bytes = new byte[size];
            Buffer.BlockCopy(samples, 0, bytes, 0, size);
            w.Write(bytes);
            w.Flush();
            return stream.ToArray();
        }
    }

    // A touch deeper, with faint short echoes: a voice in the room and not in a box.
    static byte[] Polish(byte[] wav)
    {
        var dry = Samples(wav);
        int[] delays = { 420, 790, 1230, 1870 };
        double[] amounts = { 0.16, 0.12, 0.09, 0.06 };
        var wet = new short[dry.Length + 4000];
        for (int i = 0; i < wet.Length; i++)
        {
            double v = i < dry.Length ? dry[i] * 0.82 : 0;
            for (int d = 0; d < delays.Length; d++)
                if (i >= delays[d] && i - delays[d] < dry.Length) v += dry[i - delays[d]] * amounts[d];
            wet[i] = (short)Math.Max(-32000, Math.Min(32000, v));
        }
        return Pack(wet, 21500);
    }

    // As above, with every quiet moment muted, the way some headsets do it.
    public static byte[] Gate(byte[] sound, double below)
    {
        for (int at = 0; at + 640 <= sound.Length; at += 640)
        {
            double sum = 0;
            for (int i = 0; i < 640; i += 2) { double v = BitConverter.ToInt16(sound, at + i); sum += v * v; }
            if (Math.Sqrt(sum / 320) < below) Array.Clear(sound, at, 640);
        }
        return sound;
    }

    // For the self-check: the voice as the microphone would deliver it.
    public static byte[] ToMicrophone(byte[] wav, double volume)
    {
        int rate = BitConverter.ToInt32(wav, 24);
        var from = Samples(wav);
        var random = new Random(7);
        int quiet = 8000;
        var to = new short[(int)(from.Length * 16000L / rate) + quiet * 2];
        for (int i = 0; i < to.Length; i++)
        {
            double at = (i - quiet) * (double)rate / 16000, v = 0;
            int k = (int)at;
            if (at >= 0 && k + 1 < from.Length) v = from[k] + (from[k + 1] - from[k]) * (at - k);
            to[i] = (short)(v * volume + (random.NextDouble() - 0.5) * 120);
        }
        var bytes = new byte[to.Length * 2];
        Buffer.BlockCopy(to, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    public void Dispose()
    {
        isClosing = true;
        turn++;
        wake.Set();
        StopPiper();
    }
}
