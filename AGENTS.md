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
      --read "tag:Par01" --ui --click "IO_Field@256,17;IO_Field_HitL;930,1050" --esc --type "4321{ENTER}" ^
      --read "tag:Par01,IO_Field.BackColor" --watch 8 --out work\x.png --crop 370,780,760,200
  ```
  - `--click`: item names (items inside picture windows / popups are positioned through the window chain), `item@dx,dy` from its
    top-left, `x,y` in start-picture coordinates. After each step: focus (ActiveScreenItem) and `--read` values (colours also #RRGGBB).
  - `--tags` are put back afterwards (`--keep` keeps them). One tag: `runtime tag <name> [value]`.
  - **No window driving by default.** `--click`, `--type`, `--esc` and `runtime click` move the real mouse / send keys and are refused unless `--ui` is given. Drive logic with `--tags` / `runtime tag` and check with `--read`: Runtime object model only.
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

## Alarms, archives, users, scripts, languages, start list (1.2.0)
All of these work on the project **open in WinCC Explorer** and are tested by `tests\live-test.ps1 -Project <scratch project> [-Runtime]` (never run it on a real project: it creates and deletes objects).
| Command group | Interface | Notes |
|---|---|---|
| `tag add/info/delete` | HMIGO (`src\utils\Hmigo.cs`) | delete needs the project **not activated**; group is created on demand |
| `alarm` | HMIGO (messages, texts) + alarm ASO (classes, types) | message trigger tag is an index into `CC_Alg_VarList`, not a tag id: never write `MSGVAR` yourself |
| `archive` | HMIGO | tags must exist first; `plan / apply / verify` from `archive.json` |
| `user` | user ASO | no passwords / authorizations |
| `project language-*` | text ASO | fonts per language; default language cannot be removed |
| `project startup` | DM ASO (`MCPTSTARTUNIT.STARTPRIORITY`) | **WinCC reads the start list when the project is opened**: `--reopen` or `project close` + `open` |
| `project start-picture / window` | `<project>\<computer>\GraCS\GraCS.ini` | plain INI, no COM |
| `script` | files in `ScriptLib\`, `ScriptAct\`, `Config\UsedVBSModules.cvb`; VBScript host `CCVBScriptingHost` | host only starts while the project is activated; Runtime needs `gscrt.exe` in the start list (`project startup script on --reopen`) |
Pitfalls found on the way: ASO `Read` keys are arrays (`new object[]{ id }`) except the DM start list (scalar key, 1-D data for `Modify`); a SQL alias named `trigger` is a keyword (use `[trigger]`); never name a PowerShell helper `rd` / `ls` / `cd` (aliases win over functions: `Rd file` deleted files); do not drive WinCC editors with mouse / keyboard automation (Chinese IME eats letters, the licence pop-up and Task View steal focus): use the files and COM interfaces above.
- Never kill WinCC Explorer while a project is open and then call `CloseProject2` (or call it while Explorer is open): `CCProjectMgr` hangs and only an administrator (`Reset_WinCC.vbs`) or a reboot frees it. `project close` closes Explorer through its own exit dialog; `CloseProject2` is only for a project left behind after Explorer exited by itself.
- 1.2.1 findings: a Graphics Designer started through COM has **no window**: a close request does nothing and WinCC Explorer then waits ~2 min for it, so `project close` ends it at once (142 s -> 19 s). `picture capture` renders through the Designer's EMF export, not a screen capture (`--window` = old way); EMF drops the transparency of embedded images. A direct `Delete()` of an object inside a group fails with E_FAIL: take it out of the group (`GroupedHMIObjects.Remove`) first. `button apply` marks the design objects it hides (`#tb-hidden` in UserData) and shows them again when the config no longer replaces them. The hidden Designer crashes now and then (`Grafexe.exe`, ntdll heap corruption; most often with trend / alarm ActiveX controls in the picture): commands report "Graphics Designer stopped answering", nothing was saved by the failed step, run it again. A pipeline of several commands must stop at the first failure (check the exit code), otherwise the next steps work on the old picture.
- 1.7.0: figma convert / framework write in the Designer: `PdlWriter.Create` works on a `Surface` / `SObj` (WriterSurface.cs): `ComSurface` = the COM calls at once (reference / fallback), `OpsSurface` = the same calls recorded as ops, run by one macro (new ops `addbare`, `group`, `rminvisible`, results back as "K" lines in `VbaHost.Results`). Capture (`CaptureEmf`) removes the invisible objects with `rminvisible` and has to re-activate the view of its document before `Export` (the macro run makes the helper the active document). Figma2Pdl.dll compiles `src\utils\VbaHost.cs / VbaSource.cs / Prof.cs / StepLog.cs` as internal copies (obj\shared): build figma2pdl inside the repo; build.ps1 generates VbaSource.cs first. Test hook FIGMA2PDL_FAIL_MACRO=1 (macro fails, COM fallback). The macro watchdog timeout scales with the op list (`VbaHost.TimeoutHint`). Compare a new port like before: cached job (`-Offline`, copy `cache` + `renders` of a job under work\ to a scratch -WorkRoot, `-OutDir` scratch), COM (WINCC_CLI_NO_VBA=1) vs macro, `picture objects --scripts --props ...` 0 differences. In PowerShell `R` is an alias (Invoke-History) too: never name a helper `R`, `Rd`, `ls`, `cd`.
- 1.6.0: the writers run in the Designer: ops in `OpList.cs` (add / set / tryset / dialog / wire / copyprops / copylang / setlang / setld / vbs / cyclic / stack / toback / ontop / grpadd / trygrpadd / vardirect / closeconnect), executed by one macro run (`helper.vba` op "apply", per-op timing with WINCC_CLI_PROFILE=1). `button` (ButtonOps.cs, ButtonSnap.cs), `iofield` (IoOps.cs; InputBox works on dump rows), `popup` (PopupOps.cs), `text` (ZhHant.WriteTexts), nav Start picture + jump areas (FrameOps.cs MainInDesigner / JumpsInDesigner). Verify = `Snap.Read` (one pass, checks in memory; Compiled + trigger once per distinct expression, WINCC_CLI_VERIFY_DEEP=1 for all). Dialog = create on the expression "0", table, then SourceCode (reads of trigger / Compiled are then free). Every COM path is still there as fallback (WINCC_CLI_NO_VBA=1) and was compared object by object with the macro result: keep doing that for a new port (scratch copy `zzp-*`, `picture objects --scripts --props ...` dumps, 0 differences) and never test on real pictures. Floor: ~48 ms per call that changes a dynamic. In PowerShell never name a helper `Rd` / `ls` / `cd` (aliases win over functions: `Rd` deleted four files once).
- 1.5.0: nav apply / verify also run in the Designer: op "apply" (FrameOps.cs turns a Pic into ops: add/set/tryset/dialog/connect/clearev/openconnect/docprop) and op "snap" (NavSnap.cs reads a picture back, FrameVerify.VerifyFast checks it; VerifyCom is the reference). Edit src\utils\vba\helper.vba, not VbaSource.cs (build.ps1 regenerates it; the helper picture is made again when the source changes). Compare the macro way with WINCC_CLI_NO_VBA=1 on a scratch copy (zzp-* pictures + a copied nav.json) before changing an op. The dynamic dialogs (~55 ms + 49 ms per row + 62 ms Compiled + 71 ms trigger read) cost the same inside the Designer.
- 1.4.0: reads run inside the Graphics Designer: picture objects / texts / set-props use a VBA macro in a helper picture (src\utils\VbaHost.cs + VbaSource.cs, files in %LOCALAPPDATA%\cli-anything-wincc\vba) opened through COM; 10 - 190x faster, same output (compare old and new with --json before changing the macro). Falls back to COM by itself (stderr "note:"). Never edit the VBA source without testing it: a compile error is a modal box, a runtime error in break mode blocks Documents.Open (the watchdog answers boxes and presses Reset after WINCC_CLI_VBA_TIMEOUT s). project vba-check [--hang s], project status -> vba_helper, WINCC_CLI_NO_VBA=1, WINCC_CLI_PROFILE=1 (per-step table on stderr). Do not remember "type X has no property Y" per type for HMIGroup.
- 1.3.0: a content page can switch to a sibling page of its sidebar without VBS: nav.json "contentFollowsState": true (Nav_Content.PictureName follows Nav_Page) + "jumps" (transparent click area in the page, OnClick = direct connection code -> Nav_Page). Check without a mouse: runtime tag Nav_Page <code> and runtime view. WINCC_CLI_TRACE=1 prints the stack trace of a nav error.
- 1.2.2: build pictures with picture add-object (also ActiveX controls: AddHMIObject cannot create them, AddActiveXControl on a picture opened as visible type can), set-props, set-script, clone; do not hand-write Designer COM scripts for this (GetActiveObject("Grafexe.Application") fails with MK_E_UNAVAILABLE: CreateInstance in a 32-bit STA process; the event name property is EventName). A read-only picture command retries up to three times when the Designer dies; project restart-designer --force discards unsaved pictures.
