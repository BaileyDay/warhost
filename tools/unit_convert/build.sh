#!/bin/sh
# Rebuilds the painted soldiers' models and pictures from their Meshy sources and puts them
# in assets/units. Run from anywhere; needs Blender (4.0 was used) on the path.
#   build.sh            every unit          build.sh farmer | archer | brute | elf | elf_archer | thrower     one of them
set -e
here=$(cd "$(dirname "$0")" && pwd)
out=${TMPDIR:-/tmp}/warhost_unit_convert
mkdir -p "$out"
run() { src=$1; shift; blender -b --factory-startup --python "$here/convert_unit.py" -- "$here/source/$src" "$out" "$@" 2>&1 | grep -E "Error|Traceback|line [0-9]|cannot reach|off by|output:|corners:|scale|scraps|bow, string|skin:|axe:|swords:|javelins:|animation:" || true; }
build() {   # unit, source file, name of the files, and "anim" for a unit with real animation (its clips are in the script's ANIMS)
    anim=""; [ "$4" = anim ] && anim="--anim=$here/source/UAL1.glb"
    echo "$1, full model:"; run "$2" --unit=$1 $anim
    echo "$1, light copy:"; run "$2" --unit=$1 --far --tris=650 --smooth=120 --name=$3_far $anim
    cp "$out/$3.glb" "$out/$3.png" "$out/$3_far.glb" "$out/$3_far.png" "$here/../../assets/units/"
    [ "$4" = anim ] && cp "$out/$3_anim.exr" "$here/../../assets/units/"
    echo "  copied to assets/units; the numbers the game wants are in $out/$3.json"
}
case "${1:-all}" in
    farmer) build farmer farmer_meshy.glb human_farmer anim ;;
    archer) build archer archer_meshy.glb human_bowman anim ;;
    brute)  build brute orc_meshy.glb orc_brute anim ;;
    elf)    build elf elf_meshy.glb elf_dancer anim ;;
    elf_archer) build elf_archer elf_archer_meshy.glb elf_bowman anim ;;
    thrower) build thrower orc_thrower_meshy.glb orc_thrower anim ;;
    guard)   build guard human_guard_meshy.glb human_guard anim ;;
    ogre)    build ogre orc_ogre_meshy.glb orc_ogre anim ;;
    warden)  build warden elf_warden_meshy.glb elf_warden anim ;;
    all)    build farmer farmer_meshy.glb human_farmer anim; build archer archer_meshy.glb human_bowman anim; build brute orc_meshy.glb orc_brute anim; build elf elf_meshy.glb elf_dancer anim; build elf_archer elf_archer_meshy.glb elf_bowman anim; build thrower orc_thrower_meshy.glb orc_thrower anim; build guard human_guard_meshy.glb human_guard anim; build ogre orc_ogre_meshy.glb orc_ogre anim; build warden elf_warden_meshy.glb elf_warden anim ;;
    *)      echo "build.sh [farmer|archer|brute|elf|elf_archer|thrower|guard|ogre|warden]"; exit 1 ;;
esac
echo "Now: godot --headless --path . --import   (the .png.import files keep mipmaps on and fix_alpha_border off: leave them so)"
