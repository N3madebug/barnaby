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
    class Phrase { public Regex Pattern; public string Does, From; }

    readonly List<Phrase> phrases = new List<Phrase>();
    public readonly List<string> Problems = new List<string>();
    public int Count { get { return phrases.Count; } }

    // The user's own file comes first, so it wins over a pack that says something else.
    public Packs(string folder, string own)
    {
        if (File.Exists(own)) Load(own);
        if (Directory.Exists(folder))
            foreach (var path in Directory.GetFiles(folder, "*.txt").OrderBy(p => p)) Load(path);
    }

    void Load(string path)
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
                phrases.Add(new Phrase { Pattern = pattern, Does = does, From = from });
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
        string text = Regex.Replace(raw.Normalize(), @"\s+", " ").Trim().TrimEnd('.', '!', '?', ' ');
        text = Regex.Replace(text, "^(?:(?:hey|hi|hello|ok|okay) )?" + Regex.Escape(Settings.Wake) + @"\b[\s,]*", "", RegexOptions.IgnoreCase);
        string plain = Brain.Plain(text);
        // Accents come off for matching but stay on in what is passed along.
        string kept = plain.Length == text.Length ? text : plain;
        foreach (var phrase in phrases)
        {
            var m = phrase.Pattern.Match(plain);
            if (!m.Success) continue;
            var steps = phrase.Does.StartsWith("say:") ? new[] { phrase.Does } : phrase.Does.Split(';');
            return steps.Select(s => Regex.Replace(s, @"\{(\w+)\}", hole => { var g = m.Groups[hole.Groups[1].Value]; return kept.Substring(g.Index, g.Length); }).Trim())
                .Where(s => s != "").ToList();
        }
        return null;
    }

    // Every phrase with its commands, for the tests: holes are filled with the given word.
    public IEnumerable<KeyValuePair<string, List<string>>> All(string filler)
    {
        return phrases.Select(p => new KeyValuePair<string, List<string>>(p.From, p.Does.StartsWith("say:") ? new List<string>()
            : p.Does.Split(';').Select(s => Regex.Replace(s, @"\{\w+\}", filler).Trim()).Where(s => s != "").ToList()));
    }
}
