# GUI - The Stone for Godot

30 ready-to-use, fully editable UI panels for Godot 4.3 and later. Every panel is a plain `.tscn` scene built from Godot's own `Control` nodes — no custom importers, no external runtime dependencies, and nothing to activate.

## Install

1. Unzip the archive.
2. Copy the `addons` folder into your Godot project root, merging it with any
   existing `addons` folder.
3. Reopen the project so Godot imports the textures and fonts.

There is no plugin to enable. The panels are ordinary scenes.

## Browse the demo

Open `addons/layer_lab/gui_the_stone/demo/PanelGallery.tscn` and run the current
scene (`F6`). Use the `Prev` and `Next` buttons, the panel selector, or the keyboard's
left and right arrow keys to browse every included panel. The counter shows the current
position and wraps from the last panel back to the first.

## Use a panel

Open any scene under `addons/layer_lab/gui_the_stone/scenes/panels/` in the
editor, or instance it from code:

```gdscript
var panel := load("res://addons/layer_lab/gui_the_stone/scenes/panels/General/ActionText.tscn").instantiate()
add_child(panel)
```

Each panel keeps its original design size (1920x1080) and scales to fit its
parent `Control`, letterboxing to preserve the aspect ratio. To change that behaviour, select
the panel's root node and edit the exported properties of `runtime/responsive_panel.gd`:

- `design_size` — the reference resolution the layout was authored at.
- `scale_mode` — `fit` (default), `cover`, `width`, `height`, or `none`.

Panels are grouped into category folders so they are easy to find in the
FileSystem dock. `previews/` holds a thumbnail of every panel under its
category, and `package_manifest.json` lists each panel with its scene path,
preview path, category, and design size.

## Interactive controls

Artwork keeps its original scene hierarchy. Interactive elements contain a native Godot
`UIControl` child: `Button`, toggle-mode `Button`, `HSlider`/`VSlider`, `ProgressBar`,
`LineEdit`/`TextEdit`, or `OptionButton`. Scroll regions support wheel and drag input.
The runtime binds these controls to the original artwork, including button tint/sprite
states, checkmarks, slider fills and handles, and text input.

Move or resize the artwork parent together with its children. `UIControl` fills that
parent's bounds; use it for signals and values, and edit the artwork nodes to customize
the skin. The artwork bindings belong to the panel root. Reuse the complete panel scene
for automatic bindings; extracting or duplicating individual artwork subtrees requires
your own binding code. Copying only `UIControl` does not include the artwork.

Select the `UIControl` child in the editor to connect `pressed`, `toggled`,
`value_changed`, `text_changed`, or `item_selected`. After adding a panel to the scene
tree, you can also discover controls through its public API:

```gdscript
for button in panel.get_ui_controls("Button"):
    button.pressed.connect(_on_ui_button_pressed.bind(button.get_parent().name))

for progress in panel.get_ui_controls("ProgressBar"):
    progress.value = 0.5
```

`get_ui_controls()` returns all controls; passing a kind filters the result. Available
kinds are `Button`, `Toggle`, `Slider`, `ProgressBar`, `InputField`, `Dropdown`, and
`ScrollRect`. `get_ui_control(artwork_path)` returns the control for an artwork node,
using a path relative to the panel root. Sliders preserve their original minimum and
maximum; standalone progress bars use the range 0–1.

These signals are integration points for your game. Connect them to your own navigation,
purchases, inventory, or other application logic. Original Unity C# game callbacks are
not executed in Godot. Button prefabs from explicit button-role folders are also enabled
when the Unity artwork did not contain a Button component.

## Panel catalog

| Category | Count | Panels |
| --- | --- | --- |
| `Component` | 2 | `Component_1`, `Component_2` |
| `General` | 26 | `ActionText`, `Complete`, `ItemIcons`, `Items`, `Language`, `LevelUp`, `Login`, `Lose`, `LuckyBox`, `LuckyBoxObjects`, `Message`, `Mission`, `MyInfo`, `MyInfoPopup`, `Pause`, `Popup`, `Ranking`, `Settings`, `ShopCoin`, `ShopGem`, `ShopSoulGem`, `Signup`, `Stage`, `StageLock`, `StageReady`, `Title` |
| `PictoIcon` | 2 | `PictoIcon_1`, `PictoIcon_2` |

## Fonts

Fonts live in `fonts/` and are used directly by the panels. To match the
package typography in your own labels, load a font from that folder and assign
it to a `LabelSettings` or theme. Font licenses and attributions are in
`THIRD-PARTY-NOTICES.md` and `fonts/licenses/`.

When distributing a game that includes these font files or reusable bitmap
font resources, preserve the applicable copyright notices and full licenses.
Godot may exclude `.txt` and `.md` files from an export by default: explicitly
include the notices and license texts, or provide them with your distribution.
Renamed bitmap fonts remain under their original font license.

If the editor crashes while importing multiple fonts, disable Project Settings
(Advanced) > Editor > Import > Use Multiple Threads, then import again.
An intermittent threaded font-import crash was observed during Godot 4.7.1
validation; the package was validated with serial resource import. This
setting affects editor import, not the font files or runtime typography.
See https://github.com/godotengine/godot/issues/111039 for a related engine issue.



## Textures

All artwork is exported as external PNGs in `textures/`, deduplicated by
content — identical images across panels are stored once. Files keep their
original Unity asset names (content-distinct files sharing a name get a
numeric suffix, generated mask variants a `_Mask` suffix, tiled pattern
variants a `_Tiled` suffix, and other generated variants a content-hash
name). See `textures_manifest.json` for each file's source asset path, content
hash, and the panels and nodes that use it.

---

Version `1.2.0` · 30 panels · Godot 4.3+ (tested on 4.7.1)
