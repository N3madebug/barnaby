# Barnaby

A desktop butler for Windows that listens, talks back and gets on with it. The speech recognition, the voice and the AI all run on your own PC: no account, no subscription, no cloud.

<img src="docs/window.png" alt="The Barnaby window: a glowing ring, the time, processor and memory use, and a box to type in" width="300">

> "Barnaby, set a timer for ten minutes."
> "Barnaby, open Spotify."
> "Barnaby, when I say movie night, open Netflix and mute."
> "Barnaby, why is the sky blue?"

## What it does

- **Listens for its name**, then carries out commands: apps, windows, timers, reminders, notes, music, screenshots, weather. The [full list](docs/COMMANDS.md) fits on a page.
- **Answers questions** with a small language model on your PC, including follow-ups.
- **Learns phrases from plain text files.** Teaching it something new, or a new language, takes [one line and no code](#teach-it-a-phrase).
- **Builds with what Windows already has.** No Visual Studio, no Python, no administrator rights.

## Install

You need 64-bit Windows 10 or 11 and about 2 GB of free disk space. The setup downloads about 1.5 GB.

1. On this page choose **Code**, then **Download ZIP**, and unpack it where you want Barnaby to live.
2. Open PowerShell in that folder and run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\setup.ps1 -Shortcut
   ```

3. Open Barnaby from the desktop shortcut and say "Barnaby, how are you?"

`-ExecutionPolicy Bypass` lets this one script run without changing your Windows settings. It is short, so do [read it](setup.ps1) first.

| Option | What it does |
| --- | --- |
| `-Brain small` | The default AI, 1.1 GB, Apache 2.0 license |
| `-Brain large` | A smarter AI, 2.1 GB, licensed for non-commercial use only |
| `-Brain none` | No AI. Every built-in command still works |

Only want to try the typed commands? Run `build.ps1` in the same way instead. It downloads nothing and takes seconds.

To remove Barnaby, delete the folder and the shortcut. Outside that folder it only makes the screenshots you ask for, in Pictures, and a small `barnaby-voice` folder in your temporary files.

## Teach it a phrase

Put lines like these in `app\data\my phrases.txt`, then restart Barnaby:

```text
fire up [the] {what} = open {what}
(movie|film) night = open netflix; set volume to 40
who is the best cat = say: Mittens. | Mittens, obviously.
```

`(a|b)` means either one, `[x]` may be left out, `{x}` stands for any words, and `;` means "then".

A phrase only ever stands for commands Barnaby already has, so a pack from a stranger can't make it do anything new. If one of the commands is risky, Barnaby still asks first or skips it.

Languages work the same way: type "otvor kalkulačku", "Wie spät ist es?" or "電卓を開いて". There are [packs](packs) for Arabic, Chinese, Czech, Danish, Dutch, Finnish, French, German, Greek, Hindi, Hungarian, Indonesian, Italian, Japanese, Korean, Norwegian, Polish, Portuguese, Romanian, Russian, Slovak, Spanish, Swedish, Turkish, Ukrainian and Vietnamese. All but Slovak were written with the help of AI, so corrections from native speakers are very welcome.

Listening understands English only for now, and most answers are in English too.

## Privacy and safety

- **Sound stays on your PC.** It is held in memory while it is being understood, then dropped. Nothing is recorded to disk.
- **It goes online only to answer you:** the weather (Open-Meteo), look-ups (Wikipedia), and websites or searches it opens in your browser. The AI may choose one of these for a question it can't answer itself, and then your question, in its words, goes to that site.
- **It can't delete files, send messages, buy things or press Enter.** There is no code for any of those.
- **It asks before anything disruptive** that you say aloud, such as closing an app or locking the PC. Shutting down always needs a yes and leaves a minute to change your mind.
- **The AI can't act alone.** It can only suggest one of the built-in commands, which then goes through the same checks.
- **Every download is checked** against a fingerprint written in `setup.ps1`.

Your name, notes, reminders and settings are plain text files in `app\data`.

## Change its name

Edit `app\data\settings.txt`. Pick one English word of two or three syllables: common short words set it off by accident.

## How well does it hear?

Tested with synthetic voices reading 21 phrases, two voices each, it got nearly every one right at normal volume and about eight in ten when the sound was very quiet with gaps cut out of it. People, accents and noisy rooms are harder than that. **Test my microphone** in the app shows how it does with you.

## How it works

```text
microphone -> Vosk (quick: was that my name?) -> Whisper (careful: what was said?)
                                                      |
typed text -------------------------------------> phrase packs -> built-in commands
                                                                        | nothing matched
                                                                 Qwen, through llama.cpp
                                                                        |
                                                               Piper reads the answer
```

About 2,500 lines of C# in [`src`](src). It is written for the compiler that ships inside Windows, which is why the code sticks to C# 5.

## Help out

Phrases, languages and bug reports are all welcome, and most need no programming. [CONTRIBUTING.md](CONTRIBUTING.md) has a list of good places to start.

## Credits

Barnaby's icon was designed by Mohamed ([@mohaaraa099](https://github.com/mohaaraa099)). Thank you!

## License

The code is under the [MIT license](LICENSE). The parts that setup downloads have their own licenses, listed in [THIRD-PARTY.md](THIRD-PARTY.md).
