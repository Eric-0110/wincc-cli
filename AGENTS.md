# AGENTS.md — wincc-cli (read this first)

Command-line tool for Siemens WinCC (V8.1 tested). Every WinCC change goes through it. Rules and commands for agents:
`skills\cli-anything-wincc\SKILL.md`; user manual (Chinese): `docs\使用手册.md`; WinCC internals and traps: `WINCC.md`.
This page: **layout, how to be fast, pitfalls**. Project-specific notes: `<project>\.wincc\AGENTS.md` — read that too.

## Layout
| What | Where |
|---|---|
| CLI (this repo) | program, sources `src\`, docs, `templates\`, `figma2pdl\`. **No project data.** |
| exe | `bin\cli-anything-wincc.exe` (32-bit). Build: `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1` (plain `.\build.ps1` is blocked by the execution policy on most PCs) |
| Project | the WinCC project folder (`*.mcp`, `GraCS\`) |
| Project data | `<project>\.wincc\`: `project.json`, `configs\*.json`, `assets\`, `AGENTS.md`, `tools\`, `tests\`; output in `backups\<module>\` and `work\` (cache: `work\.state\`) |
| Which project | `--project <folder or .mcp>` > `WINCC_PROJECT` > current folder or a parent > project open in WinCC Explorer. `project status` shows `found_by` |
| Sources | `src\modules\<buttons|popup|nav|iofields|graphiclists|seqbutton>\`, commands registered in `src\commands\*Commands.cs`, project context `src\utils\Backend.cs` |

New project: `project create <empty folder> --picture start --templates` (blank project, ~35 s; WinCC holds one project at a time: `project close` or `--close-current` first) -> edit `.wincc\configs\` -> plan / test / apply / verify.
Existing project: `project open --project <folder>` -> `project init --templates` -> ...

## Fast usage
- **Unchanged = skipped**: `button / popup / nav / iofield` apply and verify remember, per picture, the generated model + that
  module's sources + the PDL file hash of the last good run. Nothing changed: **0.3 s** without the Graphics Designer.
  - Config change: button rewrites only pictures whose generated model changed (one picture ~30 s instead of all).
  - Someone saved a picture in the Graphics Designer: its hash changes, it is checked again.
  - Changed shared code (`src\modules\nav\Designer.cs`, Kit/Table in `NavModel.cs`, `src\utils\`): other modules' caches stay -> use `--full`.
  - In doubt: `--full` (check / write everything, refresh the cache).
- **One picture**: `button apply|verify|plan <picture.Pdl>`, `iofield pictures <picture.Pdl>`.
- **Runtime checks in one command** (no hand-written 32-bit PowerShell):
  ```text
  runtime probe --tags "Pop_Page=5,Unlock=1" --wait 2500 ^
      --click "IO_Field@256,17;IO_Field_HitL;930,1050" --esc --type "4321{ENTER}" ^
      --read "tag:Par01,IO_Field.BackColor" --watch 8 --out work\x.png --crop 370,780,760,200
  ```
  - `--click`: item names (items inside picture windows / popups are positioned through the window chain), `item@dx,dy` from its
    top-left, `x,y` in start-picture coordinates. After each step: focus (ActiveScreenItem) and `--read` values (colours also #RRGGBB).
  - `--tags` are put back afterwards (`--keep` keeps them). One tag: `runtime tag <name> [value]`. Moves the real mouse.
- Offline, seconds: `button test`, `popup test`, `nav test` (every click in every state, no WinCC). Run them before writing pictures.

## One change, the standard way
1. `project status` (not open: `project open`; Runtime: `runtime start`).
2. Edit `<project>\.wincc\configs\*.json` (or sources -> build).
3. `<module> test` (offline) -> `<module> apply` (writes only changed pictures, verifies afterwards).
4. Runtime: reopening a popup / switching the page loads the new picture; new tags or graphic lists need `runtime restart`.
5. `runtime probe ...`; report the backup paths.

## Pitfalls (each one cost a round before)
- `wincc.cmd` goes through cmd.exe: arguments with `|` `^` `&` -> call the exe directly.
- Runtime COM (`CCHMIRuntime.HMIRuntime`) and Graphics Designer COM (`Grafexe.Application`) are 32-bit only. Own scripts:
  `C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe`. Prefer `runtime probe`.
- `--json picture objects --props Text`: JSON has both `text` and `Text` -> PowerShell `ConvertFrom-Json` fails on duplicate keys; rename `"Text":` first.
- Source files mix CRLF and LF: normalise line ends before text replacements, or anchors do not match.
- Graphics Designer COM costs ~1 ms per call; looking up a property the object type does not have enumerates all ~100 properties
  (cached per type now) — do not TrySet missing properties in loops.
- Runtime: a transparent-fill I/O field takes clicks only on its digits; the outer pixel of a transparent rectangle takes no clicks
  (input-box click strips overlap the field by 2 px).
- `Pop_*` and `Nav_Dim` must stay top-most: generators call `PopupModel.KeepOnTop`; `Sim_Clock` is sent to the back.
- Graphics Designer / Runtime / WinCC Explorer may have been closed by someone: COM 80080005 or "not running" -> `project status`.
- Never commit secrets: the Figma token lives in `%APPDATA%\wincc-cli\figma.token`.