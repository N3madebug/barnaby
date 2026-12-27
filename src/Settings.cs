// What the assistant is called, and which mishearings of that name to double-check.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public static class Settings
{
    const string Greeting = @"^((?:hey|hi|hello|ok|okay|yo|a|the) )?";

    public static string Name { get; private set; }
    public static string Wake { get; private set; }     // the name as speech recognition writes it
    public static string[] Near { get; private set; }   // words the recognizer writes when it misses the name

    static Settings() { Use("Barnaby", ""); }

    public static void Use(string name, string near)
    {
        name = name.Trim();
        if (!Regex.IsMatch(name, @"^\p{L}{3,20}$")) name = "Barnaby";
        Name = char.ToUpperInvariant(name[0]) + name.Substring(1);
        Wake = name.ToLowerInvariant();
        Near = near.ToLowerInvariant().Split(',').Select(n => n.Trim()).Where(n => n != "" && n != Wake).ToArray();
    }

    // Reads settings.txt, writing one with the defaults the first time.
    public static void Load(string data)
    {
        string path = Path.Combine(data, "settings.txt");
        if (!File.Exists(path))
            File.WriteAllText(path, "# The name to listen for: one English word. Restart the app after a change.\r\nname = Barnaby\r\n\r\n"
                + "# Words that appear when the name is misheard, separated by commas. The app listens again when it sees one.\r\n"
                + "also heard as = \r\n", new UTF8Encoding(true));
        var found = Read(File.ReadAllLines(path, Encoding.UTF8));
        string name, near;
        found.TryGetValue("name", out name);
        found.TryGetValue("also heard as", out near);
        Use(name ?? "Barnaby", near ?? "");
    }

    static Dictionary<string, string> Read(IEnumerable<string> lines)
    {
        var all = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
        {
            int at = line.IndexOf('=');
            if (at > 0 && !line.TrimStart().StartsWith("#")) all[line.Substring(0, at).Trim()] = line.Substring(at + 1).Trim();
        }
        return all;
    }

    // Letters to add, drop or change to turn one word into the other.
    public static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (int i = 1; i <= a.Length; i++)
        {
            int corner = row[0];
            row[0] = i;
            for (int k = 1; k <= b.Length; k++)
            {
                int above = row[k];
                row[k] = Math.Min(Math.Min(row[k], row[k - 1]) + 1, corner + (a[i - 1] == b[k - 1] ? 0 : 1));
                corner = above;
            }
        }
        return row[b.Length];
    }

    static bool IsAlike(string word) { return word[0] == Wake[0] && Distance(word, Wake) <= Math.Max(1, Wake.Length / 3); }

    // The text after something that sounds like the name, or null when nothing does.
    public static string AfterNear(string text)
    {
        string body = Regex.Replace(text, Greeting, "");
        foreach (var near in Near.OrderByDescending(n => n.Length))
            if (body == near || body.StartsWith(near + " ")) return body.Substring(near.Length).Trim();
        var first = Regex.Match(body, @"^([\p{L}']+) ?(.*)$");
        return first.Success && IsAlike(first.Groups[1].Value) ? first.Groups[2].Value : null;
    }

    // Worth the slower, more careful look? Cheap to say yes to, since nothing acts on this alone.
    public static bool IsMaybeCalled(string text)
    {
        return AfterNear(text) != null || Regex.IsMatch(text, @"^(?:hey|hi|hello|ok|okay|yo|" + Regex.Escape(Wake.Substring(0, 2)) + @"\w*)\b");
    }

    // Spells the name the usual way when the careful transcription is a letter or two off.
    public static string FixName(string text)
    {
        var m = Regex.Match(text, @"^((?:hey|hi|hello|ok|okay|yo) )?([\p{L}']+)(.*)$");
        return m.Success && IsAlike(m.Groups[2].Value) ? m.Groups[1].Value + Wake + m.Groups[3].Value : text;
    }
}
