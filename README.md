# K2 Control

A small Windows app for the **Keychron K2** keyboard (wired mode): lighting, key remapping, macros, profiles and a key tester.
Unofficial project, not affiliated with Keychron.

![Lighting](screenshots/light.png)

## What it does

- **Lighting**: 19 built-in effects, brightness, speed, direction, rainbow; paint keys one by one, ready gradients, country flags. Changes go to the keyboard right away.
- **Keys**: give any key another key, a shortcut (copy, paste, screenshot…), media or mouse action; swap two keys; swap Del and Insert.
- **Macros**: record key presses, add text, pauses and mouse clicks, repeat once, N times or until pressed again.
- **Profiles**: lighting, keys and macros together under one name, switch with one click.
- **Key test**: press every key and see which ones work.
- **Settings**: start with Windows, disable the Win key for games, Windows key repeat delay and speed, reset.
- Everything saves automatically. Languages: English, Chinese, French, Georgian, German, Portuguese, Russian, Spanish, Turkish, Ukrainian; on first start the app follows the Windows language.

Key remaps and macros are done by the app itself, so it keeps running in the tray when you close the window.

## Requirements

- Windows 10 or 11 with .NET Framework 4.x (already built in).
- Keychron K2 connected **by cable**, side switch on **Cable**.

## Build

No Visual Studio needed: run `build.cmd`. It compiles `K2.exe` with the C# compiler that ships with Windows and runs the self-test.
Put the `lang` folder next to `K2.exe`.

## Translations

`lang/xx.txt` holds lines `Russian text⇒translation`. Copy `lang/en.txt`, translate the right side, name the file with the two-letter language code. Most translations were made with a local AI model, so corrections from native speakers are very welcome.

## Feedback

This is a one-person hobby project. If something doesn't work on your K2, or you have an idea, please open an [issue](../../issues): it helps a lot, and I'll be grateful for any feedback.

