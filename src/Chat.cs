// Barnaby's small talk and quick sums. Set answers, chosen by pattern: this is manners, not thinking.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

public static class Chat
{
    static readonly Random random = new Random();

    public static string Pick(params string[] lines) { return lines[random.Next(lines.Length)]; }

    static readonly KeyValuePair<string, string[]>[] Talk = {
        Line(@"how are you|how are you doing|how(?:'s| is) it going|how do you feel|are you (?:ok|okay|alright|good)|you (?:ok|good)|what'?s up|how have you been",
            "Running perfectly, thank you. And yourself?", "All systems nominal. Kind of you to ask.", "Quite well. No fires, which I consider a good day."),
        Line(@"(?:i'?m|i am|im|doing) (?:good|fine|great|ok|okay|well|alright|doing good|doing well|very good)(?: thanks| thank you)?",
            "Glad to hear it. What shall we do?", "Excellent. I'm at your disposal."),
        Line(@"(?:i'?m|i am|i feel|feeling) (?:so |very |really |a bit )?(?:tired|sleepy|exhausted)", "Then may I suggest sleep? I hear it's very popular."),
        Line(@"(?:i'?m|i am) (?:so |very |really )?bored", "I could open YouTube, play some music, or tell you a joke. I advise against the joke."),
        Line(@"(?:i'?m|i am|i feel|feeling) (?:so |very |really |a bit )?(?:sad|down|lonely|depressed|not good|bad)", "I'm sorry to hear that. I'm only a small program, but someone who cares about you would want to know. Is there somebody you could call?"),
        Line(@"who are you|what are you|what(?:'s| is) your name|introduce yourself|tell me about yourself",
            "I'm " + Settings.Name + ", your desktop assistant. I look after your apps, timers, reminders and notes, with as much dignity as possible."),
        Line(@"who (?:made|created|built) you", "People who share their code for free. The good parts were my idea."),
        Line(@"are you (?:real|human|alive|an ai|a robot|there|awake|listening)|can you hear me|do you hear me|hear me|you there",
            "Here, and listening.", "Present. I can hear you."),
        Line(@"thank you.*|thanks.*|thank you very much|cheers", "My pleasure.", "Not at all.", "Always."),
        Line(@"good morning", "Good morning. Shall we be productive, or shall we have coffee first?"),
        Line(@"good (?:afternoon|evening)", "Good to see you. What can I do?"),
        Line(@"i(?:'m| am) (?:leaving|going out|off|heading out)(?: now)?", "Enjoy yourself. I'll be here, naturally.", "Safe travels. Say lock my PC if you'd like it locked."),
        Line(@"good ?night", "Good night. I'll keep an eye on things."),
        Line(@"(?:tell me |say )?(?:a |another )?joke|make me laugh|tell me something funny",
            "I would tell you a joke about UDP, but you might not get it.",
            "Why do programmers prefer dark mode? Because light attracts bugs.",
            "I asked the printer for a favour. We are no longer speaking."),
        Line(@"(?:you(?:'re| are) |that(?:'s| is) |well )?(?:very |so |really )?(?:good job|well done|great|awesome|amazing|cool|the best|smart|nice|good|perfect|brilliant)(?: job| work)?",
            "You're too kind. Do go on.", "I try to be adequate."),
        Line(@"(?:you(?:'re| are) )(?:so |very |really |such )?(?:a |an )?(?:stupid|dumb|useless|an idiot|idiot|bad|terrible|shit|trash|not smart)", "Noted. I shall endeavour to disappoint you less."),
        Line(@"i love you|do you love me", "I'm very fond of you too, in a strictly professional capacity."),
        Line(@"what are you doing|what(?:'re| are) you up to", "Watching the processor and waiting for instructions. It's more exciting than it sounds."),
        Line(@"sorry|my bad", "Think nothing of it."),
        Line(@"(?:never ?mind|forget it|nothing|no|nope|stop|stop talking|shut up|be quiet|quiet|silence)", "Very well."),
        Line(@"flip a coin|heads or tails|toss a coin", "Heads.", "Tails."),
        Line(@"roll (?:a |the )?(?:dice|die)", "One.", "Two.", "Three.", "Four.", "Five.", "Six."),
        Line(@"(?:are )?you up", "Always. Sleep is for people with pillows."),
        Line(@"what would i do without you", "Your own typing, I imagine."),
        Line(@"testing|test", "Received, loud and clear.")
    };

    static KeyValuePair<string, string[]> Line(string pattern, params string[] lines)
    {
        return new KeyValuePair<string, string[]>("^(?:" + pattern + ")$", lines);
    }

    public static string Answer(string text)
    {
        // "how are you today barnaby" is still "how are you".
        text = Regex.Replace(text, @"[\s,]+(?:today|" + Regex.Escape(Settings.Wake) + "|buddy|bro|man|mate|then|now|there)$", "");
        foreach (var line in Talk)
            if (Regex.IsMatch(text, line.Key)) return Pick(line.Value);
        return Sum(text);
    }

    static string Sum(string text)
    {
        const string number = @"(-?\d+(?:\.\d+)?)";
        // Several numbers added or taken away, one after another.
        var chain = Regex.Match(text, @"^(?:what(?:'s| is)|calculate|how much is)?\s*(\d+(?:\.\d+)?)(?:\s*(plus|\+|minus|-)\s*(\d+(?:\.\d+)?)){2,}$");
        if (chain.Success)
        {
            double total = double.Parse(chain.Groups[1].Value, CultureInfo.InvariantCulture);
            for (int i = 0; i < chain.Groups[2].Captures.Count; i++)
                total += (chain.Groups[2].Captures[i].Value[0] == 'p' || chain.Groups[2].Captures[i].Value == "+" ? 1 : -1) * double.Parse(chain.Groups[3].Captures[i].Value, CultureInfo.InvariantCulture);
            return "That's " + Math.Round(total, 4).ToString(CultureInfo.InvariantCulture) + ".";
        }
        var m = Regex.Match(text, @"^(?:what(?:'s| is)|calculate|how much is)?\s*" + number + @"\s*(plus|\+|minus|-|times|x|\*|multiplied by|divided by|over|/|percent of|% of)\s*" + number + "$");
        if (!m.Success) return null;
        double a = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), b = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), r;
        switch (m.Groups[2].Value)
        {
            case "plus": case "+": r = a + b; break;
            case "minus": case "-": r = a - b; break;
            case "times": case "x": case "*": case "multiplied by": r = a * b; break;
            case "percent of": case "% of": r = a * b / 100; break;
            default: if (b == 0) return "Dividing by zero. Bold, but no."; r = a / b; break;
        }
        return "That's " + Math.Round(r, 4).ToString(CultureInfo.InvariantCulture) + ".";
    }
}
