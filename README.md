<div align="center">

![KHost.Plugins.Ttml: timed word by word](docs/assets/social-preview.png)

[![KHost 2.6+](https://img.shields.io/badge/KHost-2.6%2B-c8372d)](https://github.com/riddlemd/KHost)
[![KHost contracts 1.6](https://img.shields.io/badge/KHost-contracts%201.6-2f6f78)](https://github.com/riddlemd/KHost)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Platforms](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-lightgrey)](https://github.com/riddlemd/KHost)
[![TTML](https://img.shields.io/badge/W3C-TTML-6FA8DC)](https://www.w3.org/TR/ttml2/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)

[What it reads](#what-it-reads) ·
[What it ignores](#what-it-ignores) ·
[Layout](#layout) ·
[Install](#install) ·
[Build from source](#build-from-source) ·
[License](#license)

</div>

---

A lyrics-format plugin for [KHost](https://github.com/riddlemd/KHost). It shows the words from a **TTML** file sitting
beside a song (`song.mp3` + `song.ttml`), lit word by word when the file times its words (Apple Music's lyric files do).
No catalog, no search, no network: it only reads the file next to the song.

Needs KHost 2.6.0 or later (contracts 1.6.0).

## What it reads

- **`.ttml`** and **`.dfxp`** beside a plain audio or video file, same name. `.ttml` wins when both exist. `.xml` is *not*
  claimed: KHost asks from the path alone, so the plugin cannot tell TTML from any other XML.
- A song that has a CD+G picture (an MP3+G pair, a `.cdg`, a `.zip`) is left alone, as are other plugins' containers.
- **Time expressions:** clock time (`00:01:02.500`, `hh:mm:ss:frames` with `ttp:frameRate`, `ttp:frameRateMultiplier`,
  `ttp:subFrameRate`), offset time (`12.3s`, `450ms`, `1.5m`, `1h`, `30f`, `9000t` with `ttp:tickRate`), and the two
  forms Apple writes that the specification doesn't (`1:12.350` and a bare `12.350`).
- **Containers:** `begin`, `end` and `dur` on `body`, `div`, `p` and `span`, relative to the parent's begin, or to the
  previous sibling's end under `timeContainer="seq"`. A child never outlasts a parent that states an end.
- **Absolute times:** Apple Music's files, and the AMLL database's built like them, write every time on the song's own
  clock instead, at every level, and a child may run past its parent's end (background vocals often do). A file is read
  that way when:
  - its root carries `itunes:timing`, or declares the AMLL tool's namespace (`http://www.example.com/ns/amll`); else
  - its times fit only that way: every element with a time of its own is checked against its parent both ways (a begin
    before the parent's, or a begin or end past an end the parent states, is a misfit) and the reading with fewer
    misfits wins. Apple-style times read relative put each word past its line's end; relative times read absolute put a
    child before its parent.
  - A tie goes to the specification, unless the root declares Apple's namespace (`http://music.apple.com/...`). A file
    with a `timeContainer="seq"` anywhere is always read relative.
- **Word timing:** a `p` with timed spans is sung span by span. Spans separated by white space are separate words;
  spans that touch are syllables of one word. A `p` timed only as a line has its words spread across it by length.
- **`<br/>`** ends a row; each row is shown as a line of its own (a two-line caption becomes two rolling lines).
- **Singers:** `ttm:agent` on a `p`, `div` or `body` becomes the page's voice, named from the head's `<ttm:agent>`
  `<ttm:name>` when it has one, else the id (`v1`, `v2`). A song with one unnamed agent gets no voice at all.
  Several agents on one `p` are joined with ` & `.
- **Background vocals** (`ttm:role="x-bg"`) are a line of their own on the lead line's page, smaller, just under it, in
  brackets (not doubled when the file has them). They overlap the lead in time, so sung inside its line they would
  light out of order. A line timed only as a whole keeps them in place in brackets; a line of nothing but background
  vocals is sung as an ordinary line.
- **Encodings:** the byte-order mark, else the XML declaration, else UTF-8, else Latin-1. Files over 1 MB are ignored.

## What it ignores

Regions and positions (`tts:origin`, `tts:extent`, `region`), all styling and colours (the venue theme colours the
words), `ttp:timeBase` (everything is read as media time), `wallclock()` times, animation (`set`, `animate`),
translation and romanisation spans (`x-translation`, `x-roman`), a `p` with no timing of its own and no timed spans,
and `itunes:` metadata beyond the timing mark.

A file that is not TTML, is cut off, has a `DOCTYPE` (no DTD or entity is ever processed, and nothing external is
fetched), or has nothing timed to sing gives no lyrics and a warning in KHost's log; the song plays as it would
without the plugin.

## Layout

Two rolling lines, centred (each line's box runs the screen's width and KHost centres the words in it, so nothing
guesses how wide they draw): each row appears up to four seconds early in the top or bottom slot, whichever has been
sung, and goes half a second after its last word, or when the next row in its slot is due.

A row never goes before its own last word. When both slots are still being sung as a row starts (a duet whose singers
overlap), or the free slot would show it less than a second early, it gets a third line below the two (then a fourth,
then above them; the nearest that shows it in time) for as long as the overlap lasts, rather than appearing late or
cutting another row short. A row with background vocals takes the lane under its own for them.

A count-in bar is shown before any silence of eight seconds or more.

## Install

By hand: unzip the [release](https://github.com/riddlemd/KHost.Plugins.Ttml/releases/latest) into its own folder under
KHost's `plugins/` directory, enable it on KHost's Plugins page, and restart KHost. The zip carries `manifest.json`, the
entry dll and its `.deps.json`, and never a copy of the KHost contract assemblies.

## Build from source

```
dotnet test
dotnet build src/KHost.Plugins.Ttml -c Release
```

The plugin is in `src/KHost.Plugins.Ttml/bin/Release/net10.0/`.

## License

[MIT](LICENSE) © 2026 Michael Riddle
