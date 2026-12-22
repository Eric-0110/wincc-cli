# Changelog

## Unreleased
- Docs: COM interface survey (`docs\COM接口调研.md`), tools in `tools\com-survey\` (type library exporter, ASO probe, HMIGO demo). No program changes.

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