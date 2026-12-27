// The Barnaby window, and where the program starts. Built with the C# compiler that ships in Windows.
// It runs only when opened, sends nothing anywhere itself, and has no delete, send or buy commands.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

public class Hud : Window
{
    static readonly Color Cyan = Color.FromRgb(0x5f, 0xe3, 0xff);
    static readonly Color Gold = Color.FromRgb(0xff, 0xc5, 0x5c);
    static readonly Brush Ice = Frozen(0xd8, 0xf6, 0xff);
    static readonly Brush Steel = Frozen(0x8f, 0xb4, 0xc5);
    static readonly Brush Panel = Frozen(0x0c, 0x20, 0x2d);

    public readonly Brain Brain;
    readonly SolidColorBrush glow = new SolidColorBrush(Cyan);
    readonly TextBlock clock = new TextBlock();
    readonly TextBlock day = new TextBlock();
    readonly TextBlock stats = new TextBlock();
    readonly TextBlock said = new TextBlock();
    readonly TextBlock next = new TextBlock();
    readonly TextBox input = new TextBox();
    readonly Speaker voice;
    readonly MediaPlayer alarm = new MediaPlayer();
    readonly TextBlock hearing = new TextBlock();
    readonly Border meter = new Border();
    readonly string voiceFile;
    readonly Listener listener;
    readonly Ai ai;
    readonly Button mic;
    DateTime listenUntil;     // until then a command needs no wake word
    Reply waiting;            // a spoken command that still needs a yes
    readonly bool isQuiet;
    readonly string data;
    bool isMuted, isListening;

    static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // data: where the user's own files live. Programs and models sit beside the app.
    public Hud(bool isQuiet, string data)
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        this.isQuiet = isQuiet;
        this.data = data;
        Settings.Load(data);
        Brain = new Brain(data, System.IO.Path.Combine(folder, "packs"));
        Title = Settings.Name;
        Width = 360;
        Height = 640;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.CanMinimize;
        FontFamily = new FontFamily("Segoe UI");
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 16;
        Top = Math.Max(area.Top, area.Bottom - Height - 16);

        voiceFile = System.IO.Path.Combine(data, "voice.txt");
        if (!isQuiet)
            voice = new Speaker(folder, File.Exists(voiceFile) ? File.ReadAllText(voiceFile).Trim() : "",
                () => Dispatcher.BeginInvoke(new Action(DoneTalking)));

        var stack = new StackPanel { Margin = new Thickness(20, 12, 20, 18) };
        var frame = new Border
        {
            Background = Frozen(0x06, 0x12, 0x1b), BorderBrush = glow, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), Child = stack
        };
        Content = frame;
        frame.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };

        var bar = new DockPanel { LastChildFill = false };
        var name = new TextBlock { Text = Settings.Name.ToUpper(), Foreground = glow, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        bar.Children.Add(name);
        var close = MakeButton("Close", 12);
        close.Click += (s, e) => Close();
        var minimize = MakeButton("Hide", 12);
        minimize.Click += (s, e) => WindowState = WindowState.Minimized;
        var pin = MakeButton("Pin", 12);
        pin.ToolTip = "Keep this window above the others";
        pin.Click += (s, e) => { Topmost = !Topmost; pin.Content = Topmost ? "Unpin" : "Pin"; };
        foreach (var b in new[] { close, minimize, pin }) { DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }
        stack.Children.Add(bar);

        stack.Children.Add(Orb());

        clock.FontSize = 34; clock.FontWeight = FontWeights.Light; clock.Foreground = Ice;
        day.FontSize = 13; day.Foreground = Steel;
        stats.FontSize = 13; stats.Foreground = Steel; stats.Margin = new Thickness(0, 6, 0, 0);
        next.FontSize = 13; next.Foreground = Frozen(0xff, 0xc5, 0x5c); next.Margin = new Thickness(0, 6, 0, 0);
        next.Height = 18; next.TextTrimming = TextTrimming.CharacterEllipsis;
        foreach (var t in new[] { clock, day, stats, next }) { t.HorizontalAlignment = HorizontalAlignment.Center; stack.Children.Add(t); }

        said.Text = "At your service. Type help to see what I can do.";
        said.Foreground = Ice; said.FontSize = 14; said.TextWrapping = TextWrapping.Wrap;
        said.TextAlignment = TextAlignment.Center; said.VerticalAlignment = VerticalAlignment.Center;
        stack.Children.Add(new Border { Height = 82, Margin = new Thickness(0, 8, 0, 8), Child = said });

        hearing.FontSize = 12; hearing.Foreground = Steel; hearing.Height = 18; hearing.TextTrimming = TextTrimming.CharacterEllipsis;
        hearing.TextAlignment = TextAlignment.Center;
        stack.Children.Add(hearing);
        meter.Height = 3; meter.Width = 0; meter.CornerRadius = new CornerRadius(1.5); meter.Background = glow; meter.Margin = new Thickness(0, 2, 0, 6);
        stack.Children.Add(meter);
        input.Background = Panel; input.Foreground = Ice; input.CaretBrush = Ice; input.BorderBrush = Steel;
        input.FontSize = 14; input.Padding = new Thickness(8, 7, 8, 7);
        input.KeyDown += (s, e) => { if (e.Key == Key.Enter) Submit(); };
        System.Windows.Automation.AutomationProperties.SetName(input, "Command");
        stack.Children.Add(input);

        var row = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < 2; i++) { row.ColumnDefinitions.Add(new ColumnDefinition()); row.RowDefinitions.Add(new RowDefinition()); }
        row.RowDefinitions.Add(new RowDefinition());
        ai = new Ai(isQuiet ? null : folder);
        listener = new Listener(folder, Brain, ai,
            (words, isDone) => Dispatcher.BeginInvoke(new Action(() => Heard(words, isDone))),
            state => Dispatcher.BeginInvoke(new Action(() => ShowMic(state))));
        mic = MakeButton("Microphone off", 13);
        mic.ToolTip = "Turns the microphone on or off. Speech is understood on this PC and never saved or sent.";
        mic.Click += (s, e) => Listen(!isListening);
        var talk = MakeButton("Talk", 13);
        talk.ToolTip = "Speak one command without saying the name first";
        talk.Click += (s, e) =>
        {
            if (!isListening) Listen(true);
            if (!isListening) return;
            if (voice != null) voice.Cancel();
            listener.IsPaused = false;
            Await("I'm listening.", 10);
        };
        var send = MakeButton("Send", 13);
        send.Click += (s, e) => Submit();
        var mute = MakeButton("", 13);
        mute.ToolTip = "Changes the voice, or turns it off";
        Action nameVoice = () => mute.Content = "Voice: " + (isMuted || voice == null ? "off" : Speaker.Label(voice.Voice));
        nameVoice();
        mute.Click += (s, e) =>
        {
            if (voice == null) return;
            int at = Array.IndexOf(Speaker.Voices, voice.Voice);
            if (isMuted) { isMuted = false; at = 0; }
            else if (at == Speaker.Voices.Length - 1) isMuted = true;
            else at++;
            voice.Cancel();
            listener.IsPaused = false;
            nameVoice();
            if (isMuted) return;
            voice.Voice = Speaker.Voices[at];
            try { File.WriteAllText(voiceFile, voice.Voice); } catch (IOException) { }
            said.Text = "Good evening. This is how I would sound.";
            Speak(said.Text);
        };
        var test = MakeButton("Test my microphone", 13);
        test.ToolTip = "Read one sentence and find out how well I hear you";
        test.Click += (s, e) => TestMic();
        var guide = MakeButton("What can I say?", 13);
        guide.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(System.IO.Path.Combine(folder, "What can I say.txt")) { UseShellExecute = true }); } catch (Exception) { said.Text = "The list is missing from my folder."; } };
        var buttons = new[] { mic, talk, mute, send, test, guide };
        for (int i = 0; i < 6; i++) { Grid.SetColumn(buttons[i], i % 2); Grid.SetRow(buttons[i], i / 2); buttons[i].Margin = new Thickness(3); row.Children.Add(buttons[i]); }
        stack.Children.Add(row);

        var tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (s, e) => Refresh();
        tick.Start();
        Refresh();

        var finder = new Thread(() => { try { Brain.LoadApps(); } catch (Exception) { } });
        finder.SetApartmentState(ApartmentState.STA);
        finder.IsBackground = true;
        finder.Start();

        Loaded += (s, e) =>
        {
            input.Focus();
            if (isQuiet) return;
            Speak("At your service.");
            // Always on at the start; the button silences it until Barnaby is next opened.
            if (listener.IsInstalled) Listen(true);
        };
        var ears = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        ears.Tick += (s, e) => listener.IsOpen = DateTime.Now < listenUntil;
        ears.Tick += (s, e) => meter.Width = isListening ? Math.Max(4, listener.Level * 2.8) : 0;
        IntPtr own = IntPtr.Zero;
        ears.Tick += (s, e) =>
        {
            if (own == IntPtr.Zero) own = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var front = Pc.GetForegroundWindow();
            if (front != IntPtr.Zero && front != own) Pc.Last = front;
        };
        ears.Start();
        Closed += (s, e) => { listener.Stop(); ai.Dispose(); if (voice != null) voice.Dispose(); };
    }

    Button MakeButton(string text, double size)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new Thickness(9, 5, 9, 5));
        var label = new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        border.AppendChild(label);
        var button = new Button
        {
            Content = text, FontSize = size, Foreground = Ice, Background = Panel, Cursor = Cursors.Hand,
            Margin = new Thickness(4, 0, 0, 0), Template = new ControlTemplate(typeof(Button)) { VisualTree = border }
        };
        var bright = Frozen(0x1b, 0x42, 0x57);
        button.MouseEnter += (s, e) => button.Background = bright;
        button.MouseLeave += (s, e) => button.Background = Panel;
        return button;
    }

    readonly ScaleTransform power = new ScaleTransform(1, 1);

    // The orb springing open.
    void Flourish()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var grow = new DoubleAnimation(0.15, 1, TimeSpan.FromSeconds(1.6)) { EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 6 } };
        power.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        power.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
    }

    bool isTesting;

    void TestMic()
    {
        string folder = AppDomain.CurrentDomain.BaseDirectory;
        if (isTesting) return;
        if (!isListening) Listen(true);
        if (!isListening) return;
        if (voice != null) voice.Cancel();
        listener.IsPaused = false;
        StopWaiting();
        isTesting = true;
        listener.BeginTap();
        int left = 9;
        Action show = () => said.Text = "Read this out loud (" + left + "):\n\u201C" + MicCheck.Sentence + ".\u201D";
        show();
        glow.Color = Gold;
        var count = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        count.Tick += (s, e) =>
        {
            if (--left > 0) { show(); return; }
            count.Stop();
            glow.Color = Cyan;
            said.Text = "Playing back what I heard...";
            var raw = listener.EndTap();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string report;
                listener.IsPaused = true;
                try
                {
                    var clean = Listener.Clean(raw);
                    string quick = Listener.Recognize(Listener.LoadModel(folder), clean), careful = ai.CanHear ? ai.Transcribe(clean) : "", details;
                    report = MicCheck.Report(raw, quick, careful, out details);
                    var samples = new short[clean.Length / 2];
                    Buffer.BlockCopy(clean, 0, samples, 0, clean.Length);
                    using (var player = new System.Media.SoundPlayer(new MemoryStream(Speaker.Pack(samples, 16000)))) player.PlaySync();
                    // Numbers and words only; the sound itself is not kept.
                    File.WriteAllText(System.IO.Path.Combine(data, "mic-test.txt"), DateTime.Now.ToString("s") + "\r\n" + details + "\r\n" + report);
                }
                catch (Exception error) { report = "The test didn't finish: " + error.Message; }
                Dispatcher.BeginInvoke(new Action(() => { isTesting = false; listener.IsPaused = false; Do(new Reply(report, null)); }));
            });
        };
        count.Start();
    }

    UIElement Orb()
    {
        var box = new Grid { Width = 180, Height = 180, Margin = new Thickness(0, 10, 0, 4), IsHitTestVisible = false, RenderTransform = power, RenderTransformOrigin = new Point(0.5, 0.5) };
        box.Children.Add(Ring(176, 1, null, 0.4, 0));
        box.Children.Add(Ring(162, 5, new DoubleCollection { 16, 4, 3, 4 }, 0.85, 26));
        box.Children.Add(Ring(136, 2, new DoubleCollection { 1.5, 3.5 }, 0.75, -40));
        box.Children.Add(Ring(112, 9, new DoubleCollection { 2.6, 1 }, 0.55, 18));
        box.Children.Add(Ring(84, 1.5, null, 1, 0));
        var core = new Ellipse
        {
            Width = 54, Height = 54, Fill = glow,
            Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 0, Color = Cyan, Opacity = 1 }
        };
        box.Children.Add(core);
        box.Children.Add(new Ellipse { Width = 30, Height = 30, Fill = Brushes.White, Opacity = 0.85, Effect = new BlurEffect { Radius = 14 } });
        if (SystemParameters.ClientAreaAnimation)
            core.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.65, TimeSpan.FromSeconds(2)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
        return box;
    }

    // seconds: one full turn; negative turns the other way, 0 holds still.
    UIElement Ring(double size, double thick, DoubleCollection dashes, double opacity, double seconds)
    {
        var turn = new RotateTransform();
        var ring = new Ellipse
        {
            Width = size, Height = size, Stroke = glow, StrokeThickness = thick, Opacity = opacity,
            StrokeDashArray = dashes, RenderTransform = turn, RenderTransformOrigin = new Point(0.5, 0.5)
        };
        if (seconds != 0 && SystemParameters.ClientAreaAnimation)
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, seconds > 0 ? 360 : -360, TimeSpan.FromSeconds(Math.Abs(seconds))) { RepeatBehavior = RepeatBehavior.Forever });
        return ring;
    }

    void Refresh()
    {
        Brain.Sample();
        if (listenUntil != DateTime.MinValue && DateTime.Now > listenUntil) StopWaiting();
        clock.Text = DateTime.Now.ToString("h:mm tt");
        day.Text = DateTime.Now.ToString("dddd, MMMM d");
        var battery = Brain.Battery();
        stats.Text = string.Format("CPU {0:0}%   ·   Memory {1}%{2}", Brain.Cpu, Brain.Memory(), battery == null ? "" : "   ·   Battery " + battery + "%");
        Ai.UserName = Brain.Pc.Name;
        if (IsLoaded) Alert(Brain.Skills.TakeDue(DateTime.Now));
        var coming = Brain.Skills.Next();
        if (coming == null) { next.Text = ""; return; }
        var left = coming.Due - DateTime.Now;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        next.Text = (coming.IsTimer ? "Timer" : coming.Text) + "   ·   " + (left.TotalHours >= 24 ? coming.Due.ToString("MMM d, h:mm tt")
            : left.TotalHours >= 1 ? (int)left.TotalHours + left.ToString(@"\:mm\:ss") : left.ToString(@"m\:ss"));
    }

    void Alert(List<Reminder> due)
    {
        if (due.Count == 0) return;
        said.Text = string.Join(" ", due.Take(3).Select(r => r.Spoken())) + (due.Count > 3 ? " And " + (due.Count - 3) + " more." : "");
        if (isQuiet) return;
        // Come to the front once, without staying there.
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        bool isPinned = Topmost;
        Topmost = true;
        Topmost = isPinned;
        glow.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Gold, Cyan, TimeSpan.FromSeconds(1.5)) { RepeatBehavior = new RepeatBehavior(5) });
        string sound = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\Alarm01.wav");
        try { alarm.Open(new Uri(sound)); alarm.Play(); }
        catch (Exception) { System.Media.SystemSounds.Exclamation.Play(); }
        Speak(said.Text);
    }

    void Speak(string text)
    {
        if (voice == null || isMuted) return;
        listener.IsPaused = true;
        voice.Say(text);
    }

    void DoneTalking()
    {
        listener.IsPaused = false;
        // The time to answer starts once Barnaby has stopped talking.
        if (listenUntil > DateTime.Now) listenUntil = DateTime.Now.AddSeconds(8);
    }

    void Listen(bool isOn)
    {
        if (isOn && !listener.IsInstalled) { said.Text = "The speech files are missing from my folder."; return; }
        isListening = isOn;
        StopWaiting();
        if (isOn) listener.Start(); else { listener.Stop(); ShowMic("off"); }
    }

    static readonly Brush Red = Frozen(0xff, 0x8a, 0x7a);

    void ShowMic(string state)
    {
        if (!isListening) state = "off";
        mic.Content = state == "on" ? "Turn microphone off" : state == "loading" ? "Starting..." : "Turn microphone on";
        hearing.Foreground = state == "on" || state == "loading" ? Steel : Red;
        hearing.Text = state == "on" ? "Listening. Say \"" + Settings.Name + "\"." : state == "loading" ? "Waking my ears..." :
            state == "off" ? "Microphone is off. I can't hear you." : "I can't reach the microphone: " + state;
    }

    // Holds the orb gold while a command can be given without the wake word.
    void Await(string text, int seconds)
    {
        said.Text = text;
        listenUntil = DateTime.Now.AddSeconds(seconds);
        glow.BeginAnimation(SolidColorBrush.ColorProperty, null);
        glow.Color = Gold;
    }

    void StopWaiting()
    {
        listenUntil = DateTime.MinValue;
        waiting = null;
        glow.BeginAnimation(SolidColorBrush.ColorProperty, null);
        glow.Color = Cyan;
    }

    void Heard(string words, bool isDone)
    {
        if (!isListening || isTesting) return;
        bool isOpen = DateTime.Now < listenUntil;
        string command = Spoken.Command(words);
        hearing.Text = words.Length > 48 ? "..." + words.Substring(words.Length - 45) : words;
        if (!isDone)
        {
            if (command != null) { glow.BeginAnimation(SolidColorBrush.ColorProperty, null); glow.Color = Gold; }
            // Someone is mid-sentence: do not close on them.
            if (isOpen && listenUntil < DateTime.Now.AddSeconds(4)) listenUntil = DateTime.Now.AddSeconds(4);
            return;
        }
        if (command == null && !isOpen) { glow.Color = Cyan; return; }
        bool isNamed = command != null;
        if (!isNamed) command = Spoken.Tidy(words);

        if (waiting != null && (Spoken.IsYes(command) || Spoken.IsNo(command)))
        {
            var reply = waiting;
            StopWaiting();
            if (Spoken.IsYes(command)) Do(new Reply("Very good.", reply.Act));
            else { said.Text = "Very well, I'll leave it."; Speak(said.Text); }
            return;
        }
        // The name alone: a soft tone, and no talking over what comes next.
        if (command == "") { Await("Yes? I'm listening.", 10); Chime(); return; }

        if (IsMicTest(command)) { TestMic(); return; }
        var answer = Brain.Answer(command);
        // Without the name, a stray word or two is probably not for Barnaby.
        if (!isNamed && answer.IsUnknown && command.Split(' ').Length < 3) return;
        StopWaiting();
        if (answer.IsUnknown && ai.WillThink) { Think(command, answer); return; }
        if (answer.IsOffer) Offer(answer, answer.Text);
        else if (answer.Act != null && Spoken.NeedsYes(command)) Offer(answer, "Did you say " + command + "? Yes or no.");
        else
        {
            Do(answer);
            // A few seconds to carry on without saying the name again.
            listenUntil = DateTime.Now.AddSeconds(8);
        }
    }

    // Asks the brain; it may answer, or name one of the commands Barnaby already has.
    void Think(string question, Reply fallback)
    {
        said.Text = ai.CanThink ? "One moment..." : "I'm still waking up. Your answer is coming...";
        glow.BeginAnimation(SolidColorBrush.ColorProperty, null);
        glow.Color = Gold;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string reply = null;
            try
            {
                reply = ai.Ask(question);
                // A command that does not exist was never meant as one, so talk instead.
                if (reply.Contains("COMMAND:") && Resolve(Brain, reply, question).Value.IsUnknown) reply = ai.Ask(question, false);
            }
            catch (Exception) { }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (string.IsNullOrEmpty(reply)) { Offer(fallback, fallback.Text); return; }
                Carry(Resolve(Brain, reply, question));
                listenUntil = DateTime.Now.AddSeconds(8);
            }));
        });
    }

    void Carry(KeyValuePair<string, Reply> found)
    {
        // The brain only guesses at these, so nothing is written down without a yes.
        bool isGuess = System.Text.RegularExpressions.Regex.IsMatch(found.Key, "^(?:remind|timer|note)");
        if (found.Value.Act != null && (isGuess || Spoken.NeedsYes(found.Key))) Offer(found.Value, (isGuess ? "Shall I set this: " : "Shall I ") + found.Key.Replace("remind me", "remind you") + "? Yes or no.");
        else if (found.Value.IsOffer) Offer(found.Value, found.Value.Text);
        else Do(found.Value);
    }

    public static KeyValuePair<string, Reply> Resolve(Brain brain, string reply, string question)
    {
        var m = System.Text.RegularExpressions.Regex.Match(reply, @"COMMAND:\s*([^\n|]+)");
        if (!m.Success) return new KeyValuePair<string, Reply>("", new Reply(reply, null));
        string command = m.Groups[1].Value.Trim().TrimEnd('.');
        // A message for somebody must never end up in a search engine.
        if (System.Text.RegularExpressions.Regex.IsMatch(question, @"^\W*(?:please |can you |could you )?(?:text|e-?mail|message|send|tell (?!me\b)|write to|reply)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return new KeyValuePair<string, Reply>("", new Reply("I can't send messages, but I can open the app you use for them.", null));
        // A reminder or note out of nowhere is a mistake, not a wish.
        if (System.Text.RegularExpressions.Regex.IsMatch(command, "^(?:remind|timer|note)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            && !System.Text.RegularExpressions.Regex.IsMatch(question, @"\b(?:remind\w*|remember|forget|timer?|wake|alarm|note|write|minutes?|hours?|seconds?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return new KeyValuePair<string, Reply>("", new Reply("I'm listening. Tell me more, or tell me what would help.", null) { IsUnknown = true });
        var answer = brain.Answer(command);
        if (answer.IsUnknown) answer = new Reply("I'm afraid I can't do that one yet.", null) { IsUnknown = true };
        return new KeyValuePair<string, Reply>(command.ToLower(), answer);
    }

    void Offer(Reply reply, string question)
    {
        Await(question, 20);
        waiting = reply;
        Speak(question);
    }

    void Chime()
    {
        if (isMuted) return;
        try
        {
            alarm.Open(new Uri(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\Speech On.wav")));
            alarm.Play();
        }
        catch (Exception) { }
    }

    static bool IsMicTest(string text)
    {
        return System.Text.RegularExpressions.Regex.IsMatch(text, @"^(?:(?:hey |hi )?" + System.Text.RegularExpressions.Regex.Escape(Settings.Wake) + @",? )?(?:test|check) (?:my |the )?(?:mic|microphone)$|^(?:mic|microphone) test$");
    }

    void Submit()
    {
        string text = input.Text.Trim();
        if (text == "") return;
        input.Clear();
        if (IsMicTest(text.ToLower())) { TestMic(); return; }
        var held = waiting;
        StopWaiting();
        if (held != null && Spoken.IsYes(text.ToLower())) { Do(new Reply("Very good.", held.Act)); return; }
        var answer = Brain.Answer(text);
        if (answer.IsUnknown && ai.WillThink) Think(text, answer);
        else if (answer.IsOffer) Offer(answer, answer.Text);
        else Do(answer);
    }

    void Do(Reply reply)
    {
        said.Text = reply.Text;
        if (reply.IsGrand) Flourish();
        if (reply.Later != null)
        {
            if (reply.Act != null) try { reply.Act(); } catch (Exception) { }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string found;
                try { found = reply.Later(); } catch (Exception) { found = "I couldn't get through to look that up. Is the internet working?"; }
                Dispatcher.BeginInvoke(new Action(() => { Do(new Reply(found, null)); listenUntil = DateTime.Now.AddSeconds(8); }));
            });
            return;
        }
        glow.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(Gold, Cyan, TimeSpan.FromSeconds(1.5)));
        Speak(reply.Text);
        if (reply.Act == null) return;
        try { reply.Act(); }
        catch (Exception error) { said.Text = "That didn't work: " + error.Message; }
    }

    public void Shoot(string path)
    {
        var bitmap = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render((Visual)Content);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) png.Save(file);
    }
}

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Barnaby speaks English, whatever language Windows is in.
        Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        string data = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        Directory.CreateDirectory(data);
        bool isFirst;
        using (var one = new Mutex(true, "BarnabyDesktopAssistant", out isFirst))
        {
            if (!isFirst) { MessageBox.Show("Barnaby is already running.", "Barnaby"); return; }
            new Application().Run(new Hud(false, data));
        }
    }
}
