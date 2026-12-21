---
name: >-
  cli-anything-wincc
description: >-
  Command-line harness for Siemens WinCC (V8.1 tested), any project: inspect pictures, tags and graphic
  lists; generate native objects (graphic lists, button + sequence-frame playback, status callouts, I/O fields with
  simulated tags, framework navigation, Traditional Chinese texts, Figma -> PDL); align/compose images; control and
  capture the Runtime. Use for any WinCC picture, animation or configuration task.
---

# cli-anything-wincc

Exe: `<CLI folder>\bin\cli-anything-wincc.exe` (32-bit; `build.ps1`). Read `<CLI folder>\AGENTS.md` and `<project>\.wincc\AGENTS.md` first.
Launchers `wincc.cmd` / `cli-anything-wincc.cmd` go through cmd.exe: arguments with `|`, `^`, `&` need the exe.
User manual (Chinese): `docs\使用手册.md`; generated command reference: `docs\命令参考.md`; WinCC internals: `WINCC.md`.

## Rules for agents
1. Always pass `--json`. stdout is one object `{command, ok, exit_code, data, log, elapsed_ms, error{type,message}}`,
   non-ASCII escaped. Success = `ok`; results in `data`; progress lines in `log`.
2. Start with `project status` (+ `runtime status`): it shows which project (`found_by`) and its data folder. Pick the project with
   `--project <folder|.mcp>` (or WINCC_PROJECT / current folder / the project open in WinCC Explorer). Not open: `project open`.
   New project: `project init --templates` creates `<project>\.wincc\` (project.json, configs\, assets\).
3. Look before you change: `picture objects`, `tag list`, `<module> plan`, `--dry-run`. Writes back up first
   (`backups\<module>\`) and verify; report the backup path. Undo with `picture restore`.
4. Never edit `.Pdl` files directly or write to the configuration database. Change `<project>\.wincc\configs\*.json`, then plan/apply.
   Relative paths in configs are relative to `.wincc\`; placeholders `{data}` `{project}` `{gracs}` `{tool}`.
5. Pictures open in the Graphics Designer with unsaved user edits are saved together with your change - say so.
   `project close` / `runtime restart --hard` refuse while there are unsaved pictures.
6. After new images or graphic lists: `project restart-designer`; for Runtime: `runtime restart` (internal tags reset).
   If WinCC does not answer: `runtime restart --hard` (CCCleaner like Reset_WinCC.vbs, reopen, activate).
7. Do not click in Runtime while a person is using it (check `runtime capture` first).
8. Several configs per module are fine: `--config configs\seqbutton-station2.json` (relative to `.wincc\`).
9. Speed (read AGENTS.md first): `button|popup|nav|iofield` apply/verify skip pictures whose generated model, module source and PDL file are
   unchanged since their last good run (0.3 s when nothing changed; `--full` = everything). `button apply|verify|plan <picture.Pdl>` and
   `iofield pictures <picture.Pdl>` work on one picture. Runtime checks: `runtime probe --tags A=1 --click item;item@dx,dy;x,y --read item.Prop,tag:T
   --type keys --esc --watch s --out png --crop x,y,w,h` (items by name, popups included; tags restored) and `runtime tag <name> [value]` -
   do not hand-write 32-bit PowerShell scripts for this.
## Command groups
| Group | Commands |
|---|---|
| project | status, init [--screen WxH --start pdl --templates --force], open, close [--force], restart-designer |
| runtime | status (stale pictures), start, stop, restart [--hard] [--force], capture [--out], view [--out], click <x> <y> [--wait --out] (moves the real mouse), probe (see rule 9), tag <name> [value] |
| picture | list, info, objects [--match re --type T --props a,b --scripts --limit n], texts [--lang --cjk], capture [--out --transparent a,b], backup, restore [backup] [--as], set-image <pdl> <object> <png>, rules, scripts [pdl] [--all] (audit against the interaction rules) |
| tag | groups, list [--group --match pat* --system], create <name> [--start --group --comment] |
| graphiclist | plan, apply (add-only), update (replace changed pictures), verify |
| seqbutton | plan, apply [--relayout | --relayout-only a,b], verify |
| iofield | plan, tags [tag], pictures [pdl] [--full], verify [--full] |
| nav | plan, apply, verify, dump (work\nav\nav-model.md), test (offline Runtime simulation, every click in every state) |
| button | plan, apply, verify, test (offline: every click in every state, every program frame by frame), live (read-only Runtime check) - scriptless buttons + frame sequences (configs\button.json) |
| popup | plan, apply, verify, test (offline), live (read-only Runtime) - popups: picture windows in Start driven by tag Pop_Page, dims Nav_Dim/Pop_Dim (configs\popup.json); re-import from Figma at 2x: tools\figma-popups.ps1 |
| text | plan, apply, verify [--picture] |
| figma | convert <figma2pdl args>, framework [--content-only --pages a,b (required with --content-only)], render --ids, layers --node --shift --offline, compose --group --exclude --verify --offline |
| image | align <ref> <cand> [--scales], compare <a> <b> [--rect --only-b --heat], recompose <spec.json>, recolor, button-states <normal.png> --out prefix |

## Model of the generated objects
- Buttons: status display `Btn_<key>` (Index 0 normal / 1 running / 2 done) + `Btn_<key>_Txt` / `_Sub`; press = OnLButtonDown.
  Partner buttons re-enable each other; `partner` = itself makes a repeatable cycle button; `step:false` + `target` jumps.
- Sequences `Seq_*` advanced by `Seq_Clock` (250 ms). Frame count comes from the graphic list (no `last` needed).
- Status callouts `Sts_<id>_Txt/_Dot/_Halo` change via button `onDone`. Draw order via `stack`.
- I/O fields `IO_<text>` bound to internal tags (group MyProject_Sim), simulated by `Sim_Clock` in Start.Pdl.
  Tags carry VARFLAGS 0x40 (DM_HAS_STARTUP_VALUE) so Runtime starts them at the configured start value; `iofield tags` repairs older tags.
  One tag may back several fields (overview card + detail page) when start/sim/input agree. Read live values without touching the screen:
  32-bit `CCHMIRuntime.HMIRuntime`.Tags(name).Read().
- Navigation is a three-level frame (configs\nav.json): Start.Pdl (station tabs, `Nav_Hit_S*`) -> picture window `Nav_Frame2`
  shows `Frame2-<station>.Pdl` (that station's own level-2 bar) -> `Nav_Frame3` shows `Frame3-<station>-<l2>.Pdl`
  (sidebar) -> `Nav_Content` shows the page. Every switch is a direct connection: constant picture name -> PictureName of
  the window below (OnClick). Tag `Nav_Page` = tab*10000 + level2*100 + level3 code; frames write their code on open,
  highlights (tabs, `Nav2_*`, `Nav3_*`) are dynamic dialogs on it. Items without pages show `Frame3-Empty.Pdl` /
  `Content-Empty.Pdl` (text follows `Nav_Page`). Each station has its own level-2 items (e.g. 11 and 14).
  Frame pictures are generated whole by `nav apply`: never edit them by hand, change nav.json.- Scriptless buttons (`button`, C-Unit1.Pdl): one internal tag per group (group MyProject_Btn). OnLButtonDown/Up direct connections write
  codes; status display `Tb_<key>` (graphic list -0 normal / -1 selected / -2 disabled), `_Txt`/`_Sub` colours and status texts `Tb_Sts_*`
  are dynamic dialogs on the tag. Kinds: pair (done button disabled via `Operation`, partner available), momentary, select, cycle.
  Frame sequences: `model` (Tb_M_ images, Tb_A_ frame displays with Index = tag C1_A_<id>, stacked above `stackAbove`); button `program`
  [[anim, target], ...] played by the one script `Tb_Clock` (250 ms, one program at a time). After apply: switch the page away and back
  (or runtime restart for new tags/lists), then `button live`. Designer crash RPC_E_SERVERFAULT: restart-designer, WINCC_TRACE=<file>.
- Popups (`popup`): one tag Pop_Page (0 = none) shows/switches the Pop_* picture windows in Start (OnTop, Visible + PictureName dialogs); clicks are direct connections; picture windows are opaque, so every layer dims itself (Nav_Dim from nav apply with nav.json "overlay", Pop_Dim in content pages) and the dim blocks clicks (modal). Pop_ objects must stay top-most: generators call PopupModel.KeepOnTop. After figma framework: nav apply + popup apply.
  Design objects under each button are hidden; re-apply rebuilds only `Tb_*`.- Design objects are hidden, never deleted; re-apply deletes and rebuilds only generated prefixes, keeping user-moved positions.

## Recipes
```text
swap sequence pictures (same count/size): edit fileLists -> graphiclist update -> project restart-designer -> runtime restart
pictures changed size: image align <known frame> <new frame 1> -> new rect -> seqbutton apply --relayout-only Seq_X
new button pair / cycle button: fileLists (+ image button-states) -> graphiclist apply -> sequences/buttons/stack -> seqbutton apply
remove a baked-in moving part: figma compose <key> --group <model> --exclude <layers> --verify --offline -> picture set-image
check the result: picture capture <pdl>; image compare <capture> <figma render> --rect ... --only-b (mean < 5 is good)
new station / new page: figma convert (one per page) -> figma2pdl\framework.json Pages -> figma framework --content-only --pages a,b
  -> nav icons (-0/-1: sidebar 54x54, level 2 134x49) in graphiclists fileLists -> graphiclist apply -> project restart-designer
  -> nav.json stations (level2, frame) / level2 / level3 / sidebars / pages -> nav test -> nav apply -> runtime restart
Figma 429 "limit type low, plan tier starter": viewer seat on a Starter team, renders blocked for hours. Another account's token
  (FIGMA_TOKEN) that can open the file works; never rebuild everything with `figma framework` just to add a page (it rewrites Start).
```

## Facts
- Examples in this file come from the project the CLI was built on (config examples: `templates\examples\demo\`): Start.Pdl 1920 x 1080, `Nav_Frame2` 0,80 1920 x 965,
  `Nav_Frame3` 0,140 1920 x 905, `Nav_Content` 140,140 1780 x 905. Your project's facts belong in `<project>\.wincc\AGENTS.md`.
- Colours are WinCC integers: R + G*256 + B*65536.
- Direct connections: a constant source and a tag target go in `ObjectName` (`AutomationName` empty); `AutomationName` is only an object's property name. Anything else saves fine but does nothing at Runtime.
