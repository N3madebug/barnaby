// Phrase packs: plain text files that teach new phrases, or a whole language, without any code.
//   otvor {what} = open {what}
//   (movie|film) night = open netflix; set volume to 40
//   ping = say: Pong. | Yes, still here.
// A phrase can only stand for commands that already exist, so a pack cannot do anything new to the PC.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

public class Packs
{
    class Phrase { public Regex Pattern; public string Does, From; public bool IsOwn; }

    // Full stops, question and exclamation marks, also the Chinese, Japanese, Arabic and Hindi ones.
    static readonly char[] Ends = { ' ', '.', '!', '?', '\u3002', '\uff01', '\uff1f', '\u061f', '\u0964' };

    readonly List<Phrase> phrases = new List<Phrase>();
    public readonly List<string> Problems = new List<string>();
    public int Count { get { return phrases.Count; } }

    // The user's own file comes first, so it wins over a pack that says something else.
    public Packs(string folder, string own)
    {
        if (File.Exists(own)) Load(own, true);
        if (Directory.Exists(folder))
            foreach (var path in Directory.GetFiles(folder, "*.txt").OrderBy(p => p)) Load(path, false);
    }

    void Load(string path, bool isOwn)
    {
        int number = 0;
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            number++;
            if (line.Trim() == "" || line.TrimStart().StartsWith("#")) continue;
            string from = Path.GetFileName(path) + " line " + number;
            int at = line.IndexOf('=');
            string phrase = at < 0 ? "" : line.Substring(0, at).Trim(), does = at < 0 ? "" : line.Substring(at + 1).Trim();
            if (phrase == "" || does == "") { Problems.Add(from + ": needs a phrase, an = sign and a command"); continue; }
            try
            {
                var pattern = new Regex("^" + Pattern(Brain.Plain(phrase.Normalize())) + "$", RegexOptions.CultureInvariant);
                var known = pattern.GetGroupNames();
                var missing = Regex.Matches(does, @"\{(\w+)\}").Cast<Match>().FirstOrDefault(m => !known.Contains(m.Groups[1].Value));
                if (missing != null) { Problems.Add(from + ": " + missing.Value + " is not in the phrase"); continue; }
                phrases.Add(new Phrase { Pattern = pattern, Does = does, From = from, IsOwn = isOwn });
            }
            catch (ArgumentException) { Problems.Add(from + ": the brackets don't match up"); }
        }
    }

    // (a|b) one of them, [x] may be left out, {x} any words.
    static string Pattern(string phrase)
    {
        phrase = Regex.Replace(phrase, @"\s+", " ");
        var made = new StringBuilder();
        for (int i = 0; i < phrase.Length; i++)
        {
            char c = phrase[i];
            if (c == ' ')
            {
                // A space belongs to the optional word after it when that word ends the phrase.
                var last = Regex.Match(phrase.Substring(i), @"^ \[([^\[\]]*)\]$");
                if (last.Success) return made.Append(@"(?:\s+(?:" + Pattern(last.Groups[1].Value) + "))?").ToString();
                made.Append(@"\s+");
            }
            else if (c == '[')
            {
                int end = phrase.IndexOf(']', i);
                if (end < 0) throw new ArgumentException();
                bool isSpaced = end + 1 < phrase.Length && phrase[end + 1] == ' ';
                made.Append("(?:(?:" + Pattern(phrase.Substring(i + 1, end - i - 1)) + ")" + (isSpaced ? @"\s+" : "") + ")?");
                i = isSpaced ? end + 1 : end;
            }
            else if (c == '{')
            {
                var name = Regex.Match(phrase.Substring(i), @"^\{([a-z]\w*)\}");
                if (!name.Success) throw new ArgumentException();
                made.Append("(?<" + name.Groups[1].Value + ">.+?)");
                i += name.Length - 1;
            }
            else if (c == ']' || c == '}') throw new ArgumentException();
            else if (c == '(') made.Append("(?:");
            else if (c == ')' || c == '|') made.Append(c);
            else made.Append(Regex.Escape(c.ToString()));
        }
        return made.ToString();
    }

    // The commands a phrase stands for, or null when no pack knows it.
    public List<string> Find(string raw)
    {
        string text = Regex.Replace(raw.Normalize().Replace('\u2019', '\''), @"\s+", " ").Trim().TrimEnd(Ends).TrimStart('\u00bf', '\u00a1');
        text = Regex.Replace(text, "^(?:(?:hey|hi|hello|ok|okay) )?" + Regex.Escape(Settings.Wake) + @"\b[\s,\u3001\uff0c\u060c]*", "", RegexOptions.IgnoreCase);
        // Accents come off for matching but stay on in what is passed along, so remember where each letter came from.
        var made = new StringBuilder();
        var from = new List<int>();
        for (int i = 0; i < text.Length; i++)
        {
            int length = char.IsSurrogatePair(text, i) ? 2 : 1;
            string plain = Brain.Plain(text.Substring(i, length));
            for (int n = 0; n < plain.Length; n++) from.Add(i);
            made.Append(plain);
            i += length - 1;
        }
        from.Add(text.Length);

        // The user's own phrases win. Among the packs the phrase with the fewest free words wins,
        // so "open {x}" in one language can't take "open the calculator" from another.
        Phrase best = null;
        Match found = null;
        int free = int.MaxValue;
        foreach (var phrase in phrases)
        {
            if (best != null && best.IsOwn) break;
            var m = phrase.Pattern.Match(made.ToString());
            if (!m.Success) continue;
            int words = phrase.Pattern.GetGroupNames().Where(g => g != "0").Sum(g => m.Groups[g].Length);
            if (words >= free) continue;
            best = phrase; found = m; free = words;
        }
        if (best == null) return null;
        var steps = best.Does.StartsWith("say:") ? new[] { best.Does } : best.Does.Split(';');
        return steps.Select(s => Regex.Replace(s, @"\{(\w+)\}", hole => { var g = found.Groups[hole.Groups[1].Value]; return text.Substring(from[g.Index], from[g.Index + g.Length] - from[g.Index]); }).Trim())
            .Where(s => s != "").ToList();
    }

    // Every phrase with its commands, for the tests: holes are filled with the given word.
    public IEnumerable<KeyValuePair<string, List<string>>> All(string filler)
    {
        return phrases.Select(p => new KeyValuePair<string, List<string>>(p.From, p.Does.StartsWith("say:") ? new List<string>()
            : p.Does.Split(';').Select(s => Regex.Replace(s, @"\{\w+\}", filler).Trim()).Where(s => s != "").ToList()));
    }
}
