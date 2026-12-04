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
    godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --out=/tmp/anim --units=human,human_far,human_archer,human_archer_far
    godot --path . -- --world=generated:3:5 --ragdoll-shots=/tmp/dolls
    godot --path . -- --no-splash --battle-shots=/tmp/b --scenario=archers_demo

The `.png.import` files must keep `mipmaps/generate=true` and
`process/fix_alpha_border=false`: the second would repaint every cloth dot, because
cloth is where alpha is 0.

## Another model of this kind

Give it a name in `UNIT`, and under each `if UNIT == ...` say how its weapon is found
(or made), what its stance is and what its height is measured to. Then: entries in
`SoldierLayer`'s four path tables, joints in `RagdollParts`, a line in `build.sh`, the
review tool's unit table, and a look at its bands in the shader. The farmer's and the
archer's are cut by piece wherever a collar, tunic or bow made the block soldiers'
height bands wrong (`piece` in `soldier.gdshader`).
