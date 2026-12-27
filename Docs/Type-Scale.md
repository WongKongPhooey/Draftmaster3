# Type scale

One set of text sizes for the whole game. Code: `Assets/Scripts/Controls/UIType.cs`
(`Draftmaster.Controls.UIType`, `TypeRole`). Tests: `Assets/Tests/Editor/TypeScaleTests.cs`.

Text is asked for by **role**, not by number. A role has one size in kit pixels — the 640x360 grid the
Iron Oval kit is drawn on — and every surface converts that to its own canvas:

| Role | Kit px | 1080p screen | Use it for |
|---|---:|---:|---|
| **Title** | 24 | 72 | the name of a whole screen |
| **Heading** | 16 | 48 | a window or section name, a place name, a big readout (cash) |
| **Body** | 16 | 48 (Pixelify: 40) | prose: blurbs, descriptions, tutorial text |
| **Dialogue** | 16 | 48 | what somebody says |
| **Data** | 16 | 48 | rows, columns, numbers, part lists, status lines |
| **Label** | 8 | 24 | buttons, small caps captions, map keys, footers — **the floor** |

Faces: **Heading**, **Data**, **Body**, **Dialogue** and button captions are Fixedsys (16px cell, true
lower case). **Label** — the 8px tier: footers, key hints, captions over a readout — stays Silkscreen,
because nothing with lower case draws cleanly at 8; it reads as small caps.

Nothing is smaller than **Label**. On a 1080p screen that is 24px; on any canvas it is
`8 * referenceHeight / 360`.

## Where the numbers come from

The objective strip (`WeekendObjectiveHUD`) is the reference Josh picked as reading right on a phone
(2026-09-28): its detail line is the data face at one cell (16 kit px) and its title the display face at
two cells (16 kit px of Silkscreen). The IMGUI panels (`PixelGUI`, scale = screen height / 360) and the
640x360 Iron Oval canvases (`IronOvalUI`, whose roles now read their sizes from `UIType`) were already on
those sizes. What drifted were the canvases authored at **1920x1080** with sizes picked by eye — on a
1080-tall canvas one kit pixel is three canvas pixels, so a `fontSize` of 16 there is a third of the size
the race panels draw the same row at. The satnav's side panel was the case that showed it.

## Using it

- **1920x1080 canvas:** `UIType.CanvasPx(role, 1080f, PixelGUI.FontCell(font, 0))` — 48 for Data, 24
  for Label, snapped onto the face's cell.
- **640x360 canvas (`IronOvalUI`)**: the kit sizes as they are — `IronOvalUI.Apply` does this.
- **IMGUI (`PixelGUI`)**: `UIType.KitPx(role) * PixelGUI.Scale`, snapped to the face's cell.
- **Header bars of the full-screen menus** (Single Race, Master Draft) and Single Race's footer: scaled by `HandheldType.HeaderRatio` - on a
  phone the must-read size off the screen (4 px per design pixel at 1080p), whatever scale the canvas is at. Preview
  with `ForceHandheld` on either screen.
- Sizes snap to the face's pixel cell (Silkscreen 8, VT323 / fixedsys 16, Pixelify Sans 20) so bitmap
  faces stay sharp, and never round down under the floor (`UIType.Snap`).
- Bigger type needs room. When a panel does not fit at these sizes, make it wider or let it scroll
  (the satnav side panel does both) rather than shrinking the type.
- Change the scale in one place — `UIType.KitPx` — and `TypeScaleTests` says what that breaks.

## Finding text that is too small

`Draftmaster > UI > Audit Text Sizes` measures every uGUI `Text` / `TextMeshProUGUI` in every prefab
(and any open, saved scene) as it would come out on a 1920x1080 screen, through its canvas's
`CanvasScaler`, and lists everything under the floor in `Docs/TextSizeAudit.md`, worst first. It reports;
it does not fix (bigger text needs its box checked). World-space text (speech bubbles, signs) and IMGUI
panels are not measured. Scenes have to be open to be audited — the tool never opens one itself.

Known exception: the satnav's node names (`TravelMap/MapPlot/Nodes/*/Label`) are authored at 8 and 16
and zoom with the board (2.4x when the map opens), so they read at roughly 19 and 38px there. They are
kept small on purpose — at full size the middle of the country turns into a wall of overlapping names.

## Buttons

Every button in the game is one size, taken from the pause menu (`RacePauseMenu`). Code:
`Assets/Scripts/Controls/UIButton.cs`. Tests: `Assets/Tests/Editor/ButtonStandardTests.cs`.

| | Kit px | 1080p screen | 1920x1080 canvas |
|---|---:|---:|---:|
| **Plate height** | 26 | 78 | 78 |
| **Caption** | 16 (Data) | 48 | 48 |

The caption is the data face (Fixedsys 16), regular weight, no extra tracking, centred — Fixedsys because
most captions are Title Case and Silkscreen has no lower case. A plain button is the red plate with
`text`-coloured caption; a tab is the flat plate with a `textDim` caption (gold or white when selected). A
caption wider than its plate widens the plate; the height never changes.

**Every red button is the pause menu's**: the `buttonRed` plate, never a flat red fill with its own outline and
shadow. **Its caption is Title Case** like every other button's ("Race Again", "Confirm"; `UIButton.RedCaption`
only brings one written in capitals to Title Case). Back beside one is `IronOvalUI.GreyButton`, the same button in slate. A panel's confirm button may carry a keycap in front of the caption on a desktop (`ENTER`, or the pad's
button; none on a phone): pass `key: InputGlyphs.ConfirmCap` to `IronOvalUI.Button` or `PixelGUI.Button`.

Where to get it, so nothing types its own number:

- **IMGUI (`PixelGUI`)**: height `PixelGUI.MenuButtonH`, drawn with `PixelGUI.Button` / `PixelGUI.Tab`.
- **640x360 canvas (`IronOvalUI`)**: `IronOvalUI.Button` / `TabButton` force the height; only the width is the caller's.
- **1920x1080 runtime panels (legacy `Text`)**: plate `IronOvalUI.ButtonHeight()`, caption `IronOvalUI.ButtonCaption(text, colour)`.
- **A button authored in a prefab or scene**: its binder calls `IronOvalUI.StandardiseButton(button)`.

`Draftmaster > UI > Audit Buttons` lists every captioned uGUI button the build reaches (build scenes +
`Resources`) in `Docs/ButtonAudit.md` with what is off. `Draftmaster > UI > Standardise Buttons In Prefabs`
fixes those prefabs in place (it touches only the buttons). Scenes are fixed through their builders.

Not buttons, and left to their own sizes: menu list rows with a cursor (title menu, SINGLE RACE rows,
OPTIONS rows, dialogue choices), on-screen interact prompts (`PixelGUI.ActionButton` / `PromptButton`),
icon and swatch buttons, a window's corner close glyph (X), the satnav's map pins, and the F-key debug
panels.

## Letter case

One rule for the whole game. Code: `Assets/Scripts/Controls/UIText.cs`. Tests:
`Assets/Tests/Editor/UITextTests.cs`.

| Text | Case | Example |
|---|---|---|
| Labels, headings, buttons, tabs, menu rows, stat names, names of things | **Title Case** | `Driver Stats`, `End Session`, `Short Tracks` |
| Sentences: notices, notes, hints, dialogue, status lines | **Sentence case** | `Out for payback. Watch your mirrors.` |
| Acronyms | capitals, wherever they sit | `DNF`, `XP`, `NASCAR` |

Small words (`of`, `the`, `to`, `and`...) stay lower case inside a title. Nothing is set in all caps for
emphasis — the colour does that (`Danger`, `Gold`).

One exception: the title screen's menu rows are capitals (`CAREER`, `SINGLE RACE`). They are written that
way in the text — row label, TMP text and `Row_<LABEL>` object name together, via
`Draftmaster > UI > All Caps The Title Menu Rows` — not cased by a style, so going back to mixed case is a
rename. The letter-case audit lists them; that is expected. Being capitals, they are set in Silkscreen
16 (tracking 2), and the `(C) Phooey 2026` footer under them in Fixedsys — swapped by
`Draftmaster > UI > Title Menu In Silkscreen, Footer In Fixedsys`. A row going back to mixed case goes back
to Fixedsys with it: Silkscreen has no lower case.

Second exception: the satnav's place names (`TravelMapScreen.LabelFor`) are Silkscreen at Label size
(24, headline names 48) on a crowded board where Fixedsys's 16px cell will not fit, so they are upper-cased
on the way to the screen. The board is zoomed by transform scale, which a `Text` does not rasterise at, so
the names' `fontSize` is their seen size and the label is scaled down by the zoom (2026-10-30).

There is no third exception: red buttons were upper-cased on 2026-12-08 and went back to Title Case on 2026-12-09.

Write the text in its case in the source. `UIText.TitleCase(key)` is for text that arrives in capitals
as a key or an enum name (a stat's sheet key, a `Standing`) and has to be shown; it leaves anything already
in mixed case alone. Otherwise never `ToUpperInvariant()` text on its way to the screen.

The fonts carry both cases (`Draftmaster > Art > Bake Pixel Fonts` bakes printable ASCII + Latin-1).

`Draftmaster > UI > Audit Letter Case` lists text still authored in all caps in the prefabs the build
reaches and the demo scenes (`Docs/LetterCaseAudit.md`), with its Title Case form beside it. Text written in
code is cased in the source; scenes are fixed through their builders.

## Phone sizes

In-race UI covers the same share of every phone's screen, to the nearest half step. Code: `HandheldScale`
(`Assets/Scripts/Controls/`). Tests: `HandheldScaleTests.EveryPhoneDrawsTheHudAtTheSameShareOfItsScreen`.

| What | Screen px per kit px | iPhone 6 (750) | 1060-line phone | iPhone 12 (1170) |
|---|---|---|---|---|
| Gauges, labels, plates (`PixelGUI.Scale`) | short side / 540 (`PhoneHudLines`) | 1.5 | 2 | 2 |
| Pedals, wheel, top row (`TouchLayout.UnitFor`) | short side / 360 (`PhoneTouchLines`) | 2 | 3 | 3.5 |

To resize one of them on every phone, change its constant. `PixelGUI.Scale` can be 1.5 on a phone, so font sizes and
paddings come from `PixelGUI.Pt()`, never `n * Scale` cast to an int. Tablets and desktops keep whole steps.
