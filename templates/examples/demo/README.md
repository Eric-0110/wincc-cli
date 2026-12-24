# Example: demo plant

A small made-up project that shows every part of the `nav`, `popup` and `button` configs:

- `nav.json` — framework picture `Start.Pdl` with two station tabs, a level-2 bar per station, a sidebar, three pages, and two jump areas (`jumps`: a click area inside a page that shows another page of the same sidebar).
- `popup.json` — a dimming diagnosis popup with two pages and a non-dimming alarm popup opened by a button.
- `button.json` — select / pair buttons, a door animation played by a button program, status dots (one follows the
  door motion, two are randomly simulated with `"sim": true`).

The offline tests run on it without WinCC (`tests\selftest.ps1` does): copy the files into `<project>\.wincc\configs\` and run
`button test`, `popup test`, `nav test`. For `plan` / `apply` the pictures, objects (`Ell_PumpDot`, ...), graphic lists and
images named here must exist in your project; rename them to yours.