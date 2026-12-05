# Unit conversion: the painted soldiers

Tooling, not game code (`tools/` has a `.gdignore`).

The human foot soldier and the human archer are Meshy models: each one fused, textured
skin on a Mixamo skeleton, 10,000 triangles, with two clips (`source/farmer_meshy.glb`,
`source/archer_meshy.glb`, as downloaded on 3 December 2026). The game draws soldiers as
still models bent by `view/shaders/soldier.gdshader`, with no skeletons, so
`convert_unit.py` turns the one into the other in Blender, with no handwork, and
`build.sh` runs it for each and copies the results into `assets/units`:

| Files | What |
| --- | --- |
| `human_farmer.glb`, `human_bowman.glb` | the soldier near the camera: 3,000 triangles, and a few hundred more closing the cut ends (and for the archer, his bow) |
| `human_farmer.png`, `human_bowman.png` | his paint, 1024 square. Alpha 1 is his own colour, alpha 0 is cloth that takes the side's colour (stored as a grey: how bright the blue was) |
| `..._far.glb` | the light copy for soldiers beyond `SoldierLayer.FarFrom` and for the fallen: 650 triangles, 800 to 900 stored corners |
| `..._far.png` | the light copy's own paint, 512 square, in about twenty pieces |

The orc foot soldier (`orc_brute`, 4 December 2026) goes through the same script as
`--unit=brute`, from `source/orc_meshy.glb`: a rigged orc in a T with empty hands, on a
skeleton with its own bone names (the `RIG` table at the top of the script maps them to
Mixamo's). What is his own: he is 1.6 m to the tips of his horns; red, not blue, is what
takes the side's colour (shoulder plate, headband, loincloth); his fists are closed the
way the archer's are and he is stood holding a two-handed axe across his body, stooped
a little with his left shoulder forward; and the axe is made by the script, as the
archer's bow is (piece 7, coloured from four small squares put in gaps of the picture).
His paint came dark and dull, so the script grades it (`GRADE`: lift, saturation, and
the brightness of the side's cloth; the humans have none and are as painted).
The numbers are `AXE_*` and `B_*` at the top. Nothing else in the game knows them: the
orc's attacks turn his whole upper body, axe and all.

The elf foot soldier (`elf_dancer`, the same day) is `--unit=elf`, from
`source/elf_meshy.glb`: the orc's skeleton, arms hanging out from his sides (an A, so
the palms are told from the backs of the hands by which side faces the body), empty
hands. He is 1.5 m to the top of his hair. Green is what takes the side's colour (tunic
and leaf cape). He stands on guard with a curved sword in each fist, made by the script:
the right is piece 7, the left piece 8, a hilt leaning forward out of the fist
(`E_TILT`), and the numbers are `E_*` at the top. `GRADE` brightens his cloth and warms
his plain grey sleeves and hose, which the game's looks would otherwise take for iron.

The elf archer (`elf_bowman`, the same day) is `--unit=elf_archer`, from
`source/elf_archer_meshy.glb`. He is the human archer's stance, bow and numbers on the
elf's skeleton and in the elf's colours (`BOWMAN` in the script is true for both), made
the blade-dancer's build. That is a little taller than the human archer, so everything
of his draw is higher by `ELF_ARCHER_LIFT` (0.045): the shader's painted archer attack
(`lift`) and `ArrowLayer.LaunchPoint` have the same number.

The orc spear-thrower (`orc_thrower`, the same day) is `--unit=thrower`, from
`source/orc_thrower_meshy.glb`: the orc's skeleton, arms hanging, empty hands, a long
empty quiver across his back. He stands side-on with a javelin cocked over his right
shoulder and his left fist toward the enemy (`T_*` at the top). The script makes the
javelin in his fist (piece 8, the length of the one the game throws) and three more
standing out of the quiver, which it finds on him (the red-brown leather behind his
back: its long way is its axis, its upper end its mouth) and which go with his back.
His red is told from that leather by a stricter test than the brute's (`is_scarlet`).
He came a pale lime green, so his green is moved to the brute's (`SKIN_LIKE`: the hue,
saturation and brightness of the brute's skin as built, measured from `orc_brute.png`;
the build prints what it moved from).
The shader's spear-thrower attack has a painted branch with `T_GRIP` and his throwing
shoulder in it, and `ArrowLayer.LaunchPoint` is the middle of the held javelin (the
`.json` has it as `launch_point`).

## Real animation

All four units are built with `--anim=source/UAL1.glb` (`build.sh` passes it): Quaternius's
Universal Animation Library, 120 clips on one skeleton, CC0 (`source/UAL1_License.txt`;
the file without root motion). With it the script also

- leaves out the lean of the legs (step 5): his bones move his legs now;
- writes each corner's bones into the model (four at most, as the skin had them; a made
  weapon goes wholly with the hand that holds it), as a glTF skin;
- and, from the full model's run, bakes the unit's clips into `NAME_anim.exr`: for every
  frame, every bone's turn and how far its joint has moved from where it is as he
  stands. The layout is described at `bone_map` in `view/shaders/soldier.gdshader`.

`ANIMS` at the top of the script says what each unit plays in each slot (idle, run, two
attacks) and how: a slot takes either the whole body from a library clip, or only the
legs and hips with the rest as he stands (so two hands stay on a fork or a drawn bow)
plus the clip's movement of the back and head. A clip is fitted to a unit's skeleton by
giving each bone the turn the library's bone has made from its own rest pose; arms and
legs are first lined up with the library's, because the units are not all rigged in the
same pose. Look at a change in the review tool (`--units=orc --states=idle,run,atk1,atk2`,
and `--dummy=0.9` to see whether a blow reaches).

Things found on the way: the library's sword cuts turn the body half round, which is
right for a weapon in one hand (the orc, the elf) and points a fork held in both hands
behind the farmer, so his attacks are its push and its punch; it has nothing for a bow.

## What the script does, in order

1. **Joins the skin.** The file stores a corner once per texture seam and hard edge; left
   like that, reducing triangles tears the model along every one of them.
2. **Farmer: finds the pitchfork** (a straight shaft through the right fist, tines above
   the hat, and not skin or cloth) and hangs all of it on the right hand. The auto-rig had
   hung it on the legs, spine and head, which is why the clips that came with the model
   bend it like rope. Neither model's clips are used.
3. **Reduces triangles**, sparing the face, the farmer's tines and the archer's hands.
4. **Poses him** with his own skeleton. The arms are solved directly (two bones to a
   point); the numbers are at the top of the script, and `--stage=pose` saves pictures of
   the stance.
   - *Farmer:* the fork is slid up through the fist so the fist is near the butt, then
     levelled forward and a little across the body, right fist by the hip, left hand
     under the shaft, left shoulder forward.
   - *Archer:* he comes in a T with open hands and no bow. The finger half of each hand
     is bent round into a fist (in the skin: there are no finger bones), and he is stood
     half side-on at full draw: bow arm out, string hand under the chin beside the jaw.
5. **Turns him to game space** (x forward, y up, z to his right), feet on the ground, and
   gives the legs the lean every soldier model has (right foot back), by the same bands
   the shader's run uses to undo it. The farmer is 1.5 m to the top of his hat; the
   archer is made the same build (by the height of the head bone).
6. **Names the ragdoll piece of every triangle** from the skin weights (pelvis, torso,
   head, arms, legs, weapon) and closes each piece's cut ends with a cap. The piece is
   written on every corner as the green of its colour; the red is the natural mask.
   `RagdollRig` and the shader read those (`SoldierLayer.IsPainted`).
7. **Makes the picture**: cloth is told from the rest by its blue, the black between the
   texture's scraps is filled outward so it does not leak in at a distance, and for the
   light copy the model is unwrapped afresh and its picture copied across from the source.
8. **Archer: makes his bow, string and arrow** (the download has none) as plain rods in
   the finished model's space: the bow and string are piece 7, the arrow on the string
   piece 8, and the blue of a string corner says how far it follows the string hand.
   They are coloured from five small squares of flat colour put in gaps of the picture.

## Numbers that live in two places

- The script prints the joints for `RagdollParts.Joints` and the body's box for
  `SoldierLayer.CoreMin`/`CoreMax` (and writes them to a `.json`): put them in by hand if
  a stance changes.
- **The archer's draw** (`NOCK`, `GRIP_AHEAD`, `DRAW`, `ARROW_LEN` at the top of the
  script) is also in the shader's human archer attack (`nock`, `bow_at`, the 0.235 the
  string straightens by: look for `piece >= 0` under `idle_style == 4`) and in
  `ArrowLayer.LaunchPoint` (the middle of the nocked arrow; the `.json` has it as
  `launch_point`). Change one, change all three, and look at `atk1` in the review tool.

## After a rebuild

    godot --headless --path . --import
    godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --out=/tmp/anim --units=human,human_far,human_archer,human_archer_far,orc,orc_far,elf,elf_far,elf_archer,elf_archer_far,orc_archer,orc_archer_far
    godot --path . -- --world=generated:3:5 --ragdoll-shots=/tmp/dolls
    godot --path . -- --no-splash --battle-shots=/tmp/b --scenario=archers_demo

The `_anim.exr.import` files must have `detect_3d/compress_to=0` and
`process/fix_alpha_border=false`. The `.png.import` files must keep `mipmaps/generate=true` and
`process/fix_alpha_border=false` (a new picture is imported with neither: set both in
its `.import` file and import again): the second would repaint every cloth dot, because
cloth is where alpha is 0.

## Another model of this kind

Give it a name in `UNIT`, and under each `if UNIT == ...` say how its weapon is found
(or made), what its stance is and what its height is measured to. Then: entries in
`SoldierLayer`'s four path tables, joints in `RagdollParts`, a line in `build.sh`, the
review tool's unit table, and a look at its bands in the shader. The farmer's and the
archer's are cut by piece wherever a collar, tunic or bow made the block soldiers'
height bands wrong (`piece` in `soldier.gdshader`).
