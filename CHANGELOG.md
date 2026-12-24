# Changelog

## 1.3.0 — 2026-12-24
Jump from a content page to a sibling page (found on a real project: four overview cards, each must open its own single-machine picture).
- **`nav.json` `contentFollowsState: true`**: the content window `Nav_Content` of every level-3 frame gets a dynamic dialog on `PictureName` that follows the state tag (code -> page; any other code -> the light "not configured" content picture). Sidebar clicks stay as they were (direct connections), and writing a sibling's code into `Nav_Page` now switches content and highlight together. Verified in the Runtime without a mouse: `runtime tag Nav_Page 10305` showed the 2# page with the 2# sidebar item highlighted.
- **`nav.json` `jumps`**: per entry `picture`, `name`, `rect` (page coordinates), `station` / `l2` / `l3` of the target. `nav apply` puts a transparent rectangle on top of that content page (popup objects `Pop_*` stay above it) whose OnClick is one direct connection "target code -> state tag"; no VBS. The page is backed up first (`backups\nav`), edited in place and saved; an open page with unsaved changes is refused. `nav verify` checks geometry, transparency, the connection and the z-order; `nav plan` / `nav dump` list the jumps; the state cache skips an unchanged page.
- `nav test` simulates the follow rule and clicks every jump area in every reachable state (8 Runtime variants); a jump must show its target and highlight it.
- The demo example (`templates\examples\demo`) uses both, so `tests\selftest.ps1` covers them offline.
- `WINCC_CLI_TRACE=1` prints the stack trace of an unexpected nav error.
## 1.2.2 — 2026-12-24
From a test on a real project (55 pictures, 1197 tags): defects fixed, and the missing picture building blocks added.
- **`picture add-object <pic> <type> <name>`**: any object (`text rect roundrect ellipse line polyline polygon iofield button bar graphic status`, or any `HMI...` type) **and ActiveX controls** (`trend alarm table functiontrend`, or a ProgID). `--rect x,y,w,h`, `--set "Prop=value;Prop=#RRGGBB"` (value typed by the property: colour, yes / no, number, text), `--trend "Name=Tag,#color,width,dash;..."` (online trend control), `--columns Time,Text1` (alarm control). Checks everything first, nothing is saved when one value is wrong. Why this was missing: `AddHMIObject` cannot create a control (E_FAIL); the interface is `AddActiveXControl`, and only on a picture opened as "visible" type.
- **`picture set-props <pic> --match <name pattern> [--type T] --set "..."`**: change properties of many objects (regex, or `btn_*` / `?` style), all objects and values are checked first; a failure puts everything back.
- **`picture set-script <pic> <object> <event> --file x.vbs | --code "..."`** (`--replace` / `--add`): attach a VBS action to an event; compiled before saving. (The late-bound COM way fails because the event name property is `EventName`, not `Name`; the tool uses the type library.)
- **`picture clone <src> <new> [--rename old=new] [--force]`** and **`picture new --back #RRGGBB`**.
- **`project restart-designer --force`**: ends the Graphics Designer although pictures are unsaved (they are listed as `discarded`).
- **Project detection when WinCC Explorer has the project open**: if the window title does not show a usable path (empty, shortened, UNC, other language), the project manager is asked (the share path is turned into the local folder through the registry, no administrator rights). `WINCC_CLI_DETECT=manager` forces that way.
- **Read-only picture commands survive a Graphics Designer crash**: up to three attempts with a new Designer (3 s apart) instead of an error.
- `picture objects`: no property lookup of the missing `Text` on ActiveX controls (a miss makes the Designer enumerate all 200+ properties of the control).
- Self test 24 checks (+ argument checks of the new commands).

## 1.2.1 — 2026-12-24
Fixes found while building a dynamic screen designed by an AI on a scratch project.
- `button`: offline test and `apply` accept **native pairs without slice graphics** in every start state (`initial` 0 / 2 / 4); before, the test compared the look with graphic-list indexes and aborted `apply` with 27 false failures.
- `button apply`: design objects it hides carry the mark `#tb-hidden` in `UserData`; a button or status removed from the config **shows its design object again** on the next apply (it used to stay hidden forever). `button verify` reports a marked object that is hidden but no longer replaced.
- `project close` / `project startup --reopen`: **142 s → 19 s**. WinCC Explorer waits about two minutes for a Graphics Designer that was started through COM (it has no window, so a close request does nothing); such a Designer is now ended at once, and the Runtime is awaited first. `--reopen` closes with a 240 s limit, refuses while pictures are unsaved, and no longer fails when Explorer is slow.
- `project restart-designer` uses the same rule (windowless Designer ended at once, one with a window gets the close request).
- `picture capture` and figma2pdl's visual check **render through the Designer's EMF export (`Document.Export`)**: no window is shown, moved or captured, nothing is left unsaved when it fails. `picture capture --window` (or `FIGMA2PDL_CAPTURE=window`) selects the old screen capture. Limits: embedded images lose their transparency in the EMF (black behind icons, the method string says so); objects with Visible = False or Transparency 100 are removed from the throw-away copy, including objects inside groups (taken out of the group first, a direct delete fails with E_FAIL).
- figma2pdl: a hidden Designer's never-saved empty canvases (`NewPdl0` ...) left by an aborted run are closed before writing; the written picture is closed again after writing (a leftover open picture used to block the next write with "unsaved changes").
- `runtime view` and `runtime click` use the Runtime's real zoom (the Runtime shows the start picture 1:1 in a larger window; `view` used to squash the whole client area into the picture size). `--crop` of `runtime probe` splits on a comma again.
- `runtime start`: a project that is activated but has no graphics Runtime any more (the Designer crashed, the Runtime was closed by hand) is deactivated first; activating it again fails with 0x80046113.
- `picture objects --props Text` fills the existing `text` column instead of adding a second key that differs only in case (PowerShell's `ConvertFrom-Json` rejected the output).
- `--config` of every module and of `alarm` / `archive`: relative to `.wincc\` (`configs\x.json`) or to `configs\` (`x.json`); it used to turn `configs\x.json` into `configs\configs\x.json` for some modules.
- A Graphics Designer that dies during a command (0x800706BE, 0x80010105, ...) is reported as such, with the advice to run the command again.
- Self test 23 checks (+ native pairs in every start state, `--config` forms).

## 1.2.0 — 2026-12-22
Everything the COM survey found usable is now a command, tested on a live project (`tests\live-test.ps1`).
- `tag add / info / delete`: tags of any type through the project automation interface (HMIGO); the tag group is created when missing.
- `alarm`: classes, types and messages (HMIGO + alarm ASO), multi-language texts, trigger tag + bit; `plan / apply / verify` from `alarm.json`, idempotent, `--replace` for conflicting messages.
- `archive`: triggers, archives and archive tags (HMIGO); `plan / apply / verify` from `archive.json`.
- `user`: list / add / remove users (user ASO).
- `script`: Global Script **VBS** project modules (`ScriptLib\*.bmo` + `.json`) and actions (`ScriptAct\*.bac`, with a standard-cycle trigger) written in the editor's own file format and listed in `Config\UsedVBSModules.cvb`; `vbs-check` / `vbs-run` use WinCC's VBScript host (compile errors, results, run-time errors; needs the project activated). Verified: a CLI-written module + action run in the Runtime every 2 s. C project functions are listed only (compressed binary format).
- `project start-picture`, `project window` (GraCS.ini); `project languages / language-add / language-remove` (text ASO, font per language); `project startup` (Runtime start list: Global Script, Alarm Logging, Tag Logging ... on / off, `--reopen`). `project create --picture` now also sets the start picture.
- `project open` releases a project the project manager still holds after WinCC Explorer died (a new Explorer used to exit silently).
- Build: `build.ps1` exports the interop assemblies for `HMIGenObjects.dll` and `CCVBScriptingHost.exe` with `tools\com-survey\TlbImp.cs`.
- `runtime click` and `runtime probe --click / --type / --esc` move the real mouse or send keystrokes: refused unless `--ui` is given. `--tags`, `--read`, `--watch` and `runtime tag` use the Runtime object model only.
- Self test 21 checks (files, INI, argument checks); live test 9 checks (+ Runtime check with `-Runtime`).
- README: rewritten; new section on connecting AI agents (Codex, Claude Code, Cursor, GitHub Copilot, Gemini CLI, Trae, Windsurf, Cline, Aider, own scripts) with a ready-to-paste rules snippet, JSON contract and permission levels; diagram `docs\assets\agents.svg`. `SKILL.md` updated for 1.2.0 (new groups, no-UI rule, `commands` discovery).
- Docs: COM interface survey (`docs\COM接口调研.md`), tools in `tools\com-survey\` (type library exporter, ASO probe, HMIGO demo).

## 1.1.0 — 2026-12-22
Create projects from the command line.
- New `project create <folder>`: empty single-user project through WinCC's project-management COM interface (no dialogs, ~10 s), releases it from the project manager so WinCC Explorer can open it, writes `.wincc\`. Options `--name --screen --templates --open --picture <name> --close-current --dry-run`. With `--picture` the whole chain (create, open, first picture, init) takes ~35 s.
- New `picture new <name.Pdl> [--size WxH]`: empty picture saved by the Graphics Designer.
- `project close` works without administrator rights: CCCleaner needs elevation, so it falls back to deactivate, close Designer, close Explorer and confirm its exit dialog (~10 s).
- Tested on WinCC V8.1: create, open, picture, init, `--close-current`, `project close` on a blank project.
## 1.0.0 — 2026-12-21
First standalone release: one CLI for every WinCC project.
- Project data moved out of the tool: `<project>\.wincc\` (project.json, configs, assets, backups, work). New `project init`.
- Project selection: `--project`, `WINCC_PROJECT`, current folder, or the project open in WinCC Explorer.
- Configuration database found from the project's `.mdf`; WinCC folder from the registry; screen size from project.json / the start picture.
- No project names in defaults (tag groups `<project>_Nav` / `<project>_Sim`, popup host from nav.json).
- Config paths: relative to `.wincc\`, placeholders `{data}` `{project}` `{gracs}` `{tool}`.
- figma2pdl bundled and built with the CLI; Figma token moved to `%APPDATA%\wincc-cli\figma.token`.
- Incremental apply / verify (unchanged pictures skipped), `--full`; `button apply|verify|plan <picture>`.
- `runtime probe`, `runtime tag`; uniform Runtime zoom for clicks.
- Templates and a complete demo example (`templates\examples\demo`), offline self test (`tests\selftest.ps1`).

## 0.2.0 — 2026-12
Built inside a three-station production project (navigation, scriptless buttons, popups, I/O fields, graphic lists, Figma import).