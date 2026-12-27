# Helping out

Thank you for looking. You don't need to be a programmer, and small changes are as welcome as large ones.

## Without programming

- **Add phrases.** Anything you said that Barnaby should have understood belongs in [`packs/english.txt`](packs/english.txt).
- **Add a language.** Copy [`packs/slovak.txt`](packs/slovak.txt), name it after your language, and translate the left side of each line. Leave out accents if you like: they are ignored when matching.
- **Report what went wrong.** Say what you said, what the small line above the box showed, and what Barnaby did.

You can edit these files on the GitHub website: open the file, choose the pencil, and GitHub walks you through sending the change.

## With programming

Build and test with nothing installed:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Test
```

The same tests run on every pull request. They never open apps or touch the PC. After running `setup.ps1`, two more are available:

```powershell
.\app\tests.exe hearing
.\app\tests.exe ask "who invented the telephone | it's too loud"
```

| File | What is in it |
| --- | --- |
| `src/Brain.cs` | Works out what a command means; opens apps |
| `src/Packs.cs` | Reads the phrase packs |
| `src/Skills.cs` | Timers, reminders, notes, websites |
| `src/Pc.cs` | Windows, keys, power, weather, routines |
| `src/Chat.cs` | Small talk and sums |
| `src/Listener.cs` | Microphone and speech recognition |
| `src/Speaker.cs` | The voice |
| `src/Ai.cs` | Starts and talks to Whisper and the language model |
| `src/Settings.cs` | The name, and what it is misheard as |
| `src/Window.cs` | The window |

The code has to compile with the C# compiler inside Windows, so it uses C# 5: no `$"..."` and no `?.`. Please add a line to `tests/Tests.cs` for each new command.

## Promises to keep

A change won't be merged if it breaks one of these:

1. No deleting files, sending messages, spending money or pressing Enter.
2. Anything disruptive asks first.
3. Sound never leaves the PC and is never saved.
4. Nothing goes online unless the user asked for something that needs it.
5. Downloads are pinned to a fingerprint, and the default ones allow any use.

## Good places to start

- A phrase pack for your language
- More app names in `Brain.cs`, for Windows in other languages
- Reminders for a weekday, such as "on Friday at 5"
- Listening in another language: Vosk and Whisper both have models for many
- Answers in the language of the phrase pack
- Starting with Windows, as a choice that is off by default
- A picture for the app icon
- Choosing the microphone inside the app

Please be kind to each other. Maintainers may remove comments or contributors that aren't.
