# Changelog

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