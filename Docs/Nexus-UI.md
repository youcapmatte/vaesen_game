# Nexus UI

The look of the game's interface: one theme, a handful of reusable widgets that draw themselves from it, and the
screens built from those widgets. A screen never carries a colour, a font or a picture of its own.

```
UNexusUITheme  (DA_NexusUITheme, the one place the look is kept)
    ├── UNexusPanel          a framed panel
    ├── UNexusButton         secondary, primary, tab, nav, close
    ├── UNexusTextBlock      text by role: title, heading, body, value...
    ├── UNexusEditableTextBox  a box to type in
    ├── UNexusImage / UNexusBorder   a picture or frame of the theme
    ├── UNexusProgressBar    a bar
    ├── UNexusKeyHint        a key cap and what it does
    └── UNexusStatRow        a label and its value
            ↓
    the in-game menu, the inventory, (later) trading, crafting, character, quests
```

![The inventory in the menu](Nexus-UI-Inventory.png)

## The palette

Always these, and only these. They are `ENexusColor` in code and `Palette` on the theme asset; a widget names a
colour, never a value.

| Name | Hex | `ENexusColor` | Used for |
| --- | --- | --- | --- |
| Background | `#0B0E10` | `Background` | The backdrop behind everything |
| Panel | `#141818` | `Panel` | Panels and windows |
| Surface | `#23282C` | `Surface` | Raised parts: wells, rules, the rest of a bar |
| Antique brass | `#8E7648` | `Brass` | Frames, rules, borders |
| Accent | `#D6B874` | `Accent` | What is selected, hovered or active |
| Primary text | `#E6DDC5` | `Text` | Text |
| Secondary text | `#9D9582` | `Muted` | Labels, hints, what is unavailable |
| Health | `#74332E` | `Health` | Health, danger, what is refused |

Two more from the kit's bar pictures, for bars only: Stamina `#526747`, Focus `#425C77`.

The kit's own token file is kept beside the pictures: `Scripts/NexusUI/DesignTokens.json`.

## The fonts

Cinzel for what is a title or is pressed, Cormorant Garamond for what is read. Both are under the SIL Open Font
License (the licences are in `Scripts/NexusUI/Fonts`). Each is one Font asset with a typeface per weight
(`/Game/Nexus/UI/Fonts/F_Nexus_Title`, `F_Nexus_Body`), made from the static font files: a variable font file
only shows its default weight in Unreal.

| Where | Font | `ENexusTextRole` |
| --- | --- | --- |
| The logo, brand | Cinzel Regular | `Brand` |
| Window headings | Cinzel Medium | `Title`, `Heading`, `Nav` |
| Buttons, key caps | Cinzel SemiBold | `Button`, `KeyCap` |
| Tagline | Cormorant Garamond Medium Italic | `Tagline` |
| Descriptions, labels | Cormorant Garamond Medium | `Body`, `Muted`, `Caption` |
| Fields, values | Cormorant Garamond SemiBold | `Field`, `Value`, `Small` |
| Connection status | Cormorant Garamond Medium | `Muted` |

## Where things are

| What | Where |
| --- | --- |
| Theme class, palette, roles | `Source/VaesenGame/Public/UI/Nexus/NexusUITheme.h` |
| The reusable widgets | `Source/VaesenGame/Public/UI/Nexus/NexusWidgets.h` |
| Which theme asset is used | Project Settings > Game > Nexus UI (`[/Script/VaesenGame.NexusUISettings]`) |
| The theme asset | `/Game/Nexus/UI/DA_NexusUITheme` |
| Pictures (source) | `Scripts/NexusUI/Textures`, made by `Scripts/NexusUI/make_textures.py` |
| Pictures (imported) | `/Game/Nexus/UI/Textures` |
| Widget Blueprints | `/Game/Nexus/UI/Widgets` (`WBP_Nexus_*`) |
| What builds the assets | `VaesenCreateNexusUI` commandlet (`Source/VaesenGameEditor`) |
| The in-game menu | `UVaesenGameMenuWidget`, `WBP_Nexus_GameMenu`; Project Settings > Vaesen > Game Menu Widget |

## Making a new screen

1. Build it from the Nexus widgets (they are in the UMG palette under "Nexus"). Pick a role for each text, a
   variant for each button, a picture for each image. Don't set colours, fonts or brushes on them.
2. For anything the widgets don't cover, read it from the theme: `UNexusUITheme::Get()->GetColor(ENexusColor::Brass)`.
3. To add it to the in-game menu, give `WBP_Nexus_GameMenu` a page for it in `PageSwitcher` under the name
   `UVaesenGameMenuWidget` expects (CharacterPage, JournalPage, MapPage, CompanyPage, SettingsPage). A tab without a
   page is shown but can't be chosen.

## Changing the look

Change the theme asset (or the defaults in `UNexusUITheme`'s constructor and the commandlet, so a fresh theme is
the same). Every widget follows; nothing else needs touching.

The pictures are generated: change `Scripts/NexusUI/make_textures.py`, run it (it needs Pillow), then run the
commandlet with `-ReplaceTheme`.

```
UnrealEditor-Cmd.exe VaesenGame.uproject -run=VaesenCreateNexusUI [-Replace] [-ReplaceTheme]
```

Without switches it only makes what is missing, so what was changed by hand in the editor stays. `-Replace` makes
the Widget Blueprints anew; `-ReplaceTheme` the theme and the textures too. The fonts are only made when missing.

## The inventory in the menu

The menu opens on the inventory (I, or a chest). The game logic is what it was: the screen, panel and slot classes
are the same ones (`UVaesenInventoryScreenWidget` and so on), with new, optional parts:

- **Filter tabs** (All, Equipment, Consumables, Materials, Quest) on the player's panel: `EVaesenItemFilter`.
- **Selection**: click a stack to see it in the details panel; E uses it, X drops it. The details show what the
  item really has (damage, reach, protection, pages, weight, value...).
- **Character summary**: the name and the six attributes from the ability system, updated by its change events.
- **Slots wrap** to the width (six per row at 1920x1080).

What the kit's picture shows but the game doesn't have is left out, not faked: level and XP, health/stamina/focus
bars (the pools are deliberately never shown as bars), rarity, durability, a weight limit, Inspect and Compare.
The rarity slot frames and the bar styles are in the theme for when there is something to show.

## The login screen

`WBP_Nexus_Login` (parent `UVaesenLoginWidget`, set in Project Settings > Vaesen > Login Screen Widget): the
picture behind (`ENexusBrush::LoginBackground`), the logo (`ENexusBrush::Logo`), its line, and a panel with the
username, the password (hidden as it is typed) and Log in. `WBP_Nexus_LoginProgress` is the box over it while
logging in. The text boxes are `UNexusEditableTextBox`. The old `WBP_Login` is still there, unused.

![The login screen](Nexus-UI-Login.png)

`Vaesen.UI.TestShot [seconds] [name] [quit]` takes one picture of whatever is on screen (start on `L_Login`).

## Looking at it without playing

`Vaesen.UI.TestMenu [quit] [item class paths...]` (not in shipping builds) opens the menu, selects, filters and
takes pictures to `Saved/NexusUI`. With the editor's game mode, off-screen:

```
UnrealEditor-Cmd.exe VaesenGame.uproject /Game/Vaesen/Maps/L_Gyllencreutz -game -RenderOffscreen -windowed
  -ResX=1920 -ResY=1080 -ForceRes -ExecCmds="r.SetRes 1920x1080w,Vaesen.UI.TestMenu quit"
```

## The kit's pictures

Only the transparent frame and the four bar fills of the supplied kit were usable as they were. The rest were
small crops of the mock-up (buttons 100x33, slots 65x65, icons 39x37), opaque, some with a neighbour's ornament
or lettering in them, so they are drawn anew in the same colours by `make_textures.py`. Still wanted from an
artist, at two to four times the size and with real transparency:

- the header's skyline vignette and the logo (the kit's sheet names `T_UI_Logo_Nexus`, but it wasn't supplied)
- icons for the menu's tabs and the filter tabs
- corner ornaments and flourishes for the panel frame
- item pictures (most items have no Thumbnail yet and show their name instead)

## The ornate button (WBP_VaesenButton)

One button for Log in, Continue, Play, Accept and the like, on every screen: `WBP_VaesenButton`
(`/Game/Nexus/UI/Widgets`), class `UVaesenOrnateButton`. Put it in a screen and set **Button Text**, **Button Width**
and **Button Height**; bind to **On Clicked**. Do not rebuild it per screen.

- Layers: `Img_Plate` (bronze), `Img_Frame` (gold, a point at each end), `Img_GlowTop` / `Img_GlowBottom` (light on
  the edges), `Txt_Label`. The `Btn_Action` button around them draws nothing; mouse, keyboard and gamepad work as for
  any button.
- States: normal, hovered or focused (plate bright, light full, 150 ms), pressed (dark, scale 0.985), disabled (no
  colour, no light). **Glow Intensity**, **Enable Hover Animation**, and hover and click sounds (none set) are options.
- Label: Cinzel Medium 24, letter spacing 200, text colour from the palette (text role `OrnateButton` in the theme).
- Pictures: `Scripts/NexusUI/make_ornate_button.py` draws `T_UI_OrnateButton_*` (1024x144, twice the shown size).
  Painted replacements with the same names and sizes drop in: run the generator with `-Replace -ReplaceTheme`.
- The login screen uses it as `LoginOrnateButton`. The older "Hero" style of `UNexusButton` is no longer used there.
