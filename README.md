# clip-to-file

<p>
  <a href="https://github.com/intisor/clip-to-file/actions/workflows/test.yml"><img alt="tests" src="https://github.com/intisor/clip-to-file/actions/workflows/test.yml/badge.svg"></a>
  <img alt="platform" src="https://img.shields.io/badge/.NET-10-512bd4?style=flat-square&labelColor=111">
  <img alt="windows" src="https://img.shields.io/badge/platform-Windows-0078d4?style=flat-square">
  <img alt="build" src="https://img.shields.io/badge/build-0_warnings_0_errors-2ea44f?style=flat-square">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-blue?style=flat-square">
</p>

**Copy a large block of text, get a real file on your clipboard.** Press `Ctrl+V` in
ChatGPT, Claude, Gemini or any other AI web chat and it arrives as an **attachment** instead
of 3,000 lines pasted into the message box.

> Agents and editors: [`llms.txt`](llms.txt) is the machine-readable spec — the CLI contract,
> extension sniffing table, and the clipboard/STA traps.

```
 copy 4,000 lines of logs
        |
        v
 clip-to-file writes logs_20261201_143022.txt
  and puts the FILE back on the clipboard
        |
        v
 Ctrl+V in the browser  ->  attached document
```

## The problem

Web chat boxes accept file pastes, but plain `Ctrl+C` only ever produces text. So you paste
a stack trace and the composer scrolls for a screen and a half, the model truncates it, and
you spend the next message re-explaining what got cut. Wrapping the text in a file first
makes the paste path take the upload route.

## Install

Needs the [.NET 10 runtime](https://dotnet.microsoft.com/download) (or publish self-contained).

```powershell
dotnet publish src -c Release -r win-x64 --self-contained false
# -> src/bin/Release/net10.0-windows/win-x64/publish/clip-to-file.exe
```

Build once, put a shortcut in `shell:startup`, forget it exists.

## Use

```powershell
clip-to-file
#  clip-to-file
#    watching : C:\Users\you\AppData\Local\clip-to-file\clips
#    threshold: 2,500 chars (shorter copies are left alone)
#    ctrl-c   : stop
#
#  14:30:22 [+]    4,102 chars -> shell_20261201_143022.sh
```

Copy something short and nothing happens. Copy something long and the file lands on the
clipboard, ready to paste as an attachment.

| Flag | Default | |
| :--- | :--- | :--- |
| `--dir <path>` | `%LOCALAPPDATA%\clip-to-file\clips` | where clips are written |
| `--min-chars <n>` | `2500` | threshold; below this the clipboard is untouched |
| `--interval <ms>` | `700` | poll interval |
| `--keep-days <n>` | `7` | auto-delete old clips (`0` keeps all) |
| `--once` | off | handle one clip and exit, for scripting |
| `--quiet` | off | no banner, no per-clip line |

## Details that matter

- **Extension is sniffed from content**, not guessed from a filename that does not exist.
  JSON, HTML, SQL, Python, C#, JS, diffs, shell, Markdown and CSV are detected; everything
  else becomes `.txt`. A browser that filters by MIME type behaves much better when the file
  is `query.sql` than `notes.txt`.
- **Duplicates are suppressed** by SHA-256 of the text, so a clipboard that keeps returning
  the same value does not write a hundred files.
- **Your clipboard is not clobbered on small copies.** Under the threshold it is left alone
  entirely.
- **Windows-only, by design.** It uses `Clipboard.SetFileDropList`, the actual CF_HDROP
  mechanism browsers read for file pastes. There is no portable equivalent worth faking.
- **Files are pruned** after `--keep-days`, so the folder cannot quietly become a disk
  problem. Files currently on the clipboard are locked by the shell and skipped safely.

## Privacy

Every clip is written to disk in plain text. If you copy passwords, tokens or customer data,
that is now a file on your machine. Point `--dir` somewhere you control, or set
`--keep-days 1`. The tool does no network I/O of any kind — verify with
`clip-to-file --help` and a firewall.

## Layout

```
clip-to-file/
├── README.md
├── src/
│   ├── ClipToFile.csproj    net10.0-windows, single-file publish
│   ├── Program.cs           clipboard loop, writer, pruning, sniffing
│   ├── Options.cs?          (records live in Program.cs)
│   └── app.manifest         long paths, DPI
```

## License

MIT © 2026 Abdulawwal Intisor

---

<sub>Built by **[INTItech.dev](https://intitech.dev)** — Intisor Abdulawwal</sub>
