#!/bin/sh
# Rebuilds the painted soldiers' models and pictures from their Meshy sources and puts them
# in assets/units. Run from anywhere; needs Blender (4.0 was used) on the path.
#   build.sh            both units          build.sh farmer | archer     one of them
set -e
here=$(cd "$(dirname "$0")" && pwd)
out=${TMPDIR:-/tmp}/warhost_unit_convert
mkdir -p "$out"
run() { src=$1; shift; blender -b --factory-startup --python "$here/convert_unit.py" -- "$here/source/$src" "$out" "$@" 2>&1 | grep -E "Error|Traceback|line [0-9]|cannot reach|off by|output:|corners:|scale|scraps|bow, string" || true; }
build() {   # unit, source file, name of the files
    echo "$1, full model:"; run "$2" --unit=$1
    echo "$1, light copy:"; run "$2" --unit=$1 --far --tris=650 --smooth=120 --name=$3_far
    cp "$out/$3.glb" "$out/$3.png" "$out/$3_far.glb" "$out/$3_far.png" "$here/../../assets/units/"
    echo "  copied to assets/units; the numbers the game wants are in $out/$3.json"
}
case "${1:-all}" in
    farmer) build farmer farmer_meshy.glb human_farmer ;;
    archer) build archer archer_meshy.glb human_bowman ;;
    all)    build farmer farmer_meshy.glb human_farmer; build archer archer_meshy.glb human_bowman ;;
    *)      echo "build.sh [farmer|archer]"; exit 1 ;;
esac
echo "Now: godot --headless --path . --import   (the .png.import files keep mipmaps on and fix_alpha_border off: leave them so)"
