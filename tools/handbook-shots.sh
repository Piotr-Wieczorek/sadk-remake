#!/usr/bin/env bash
# The pictures of the map editor's handbook (src/Base/core.mapeditor/assets/mapeditor/handbook/handbook.<language>.md):
# one run of the game per picture, the editor driven by intents (docs/development.md "Map editor"), the window saved with
# --shot, scaled down and kept as a JPEG in .../handbook/pictures/ (English) and .../handbook/pictures/de/ (German).
# The pictures show the original game's art converted from the player's own installation, so they are NOT part of the
# repository (the folder is in .gitignore): take them again whenever the editor changes. A picture that is missing shows its
# caption in the handbook instead.
#
# Usage: tools/handbook-shots.sh [picture names...]       (no names: every picture, in every language)
# Environment:
#   SADK_INSTALL     the original installation (default ~/sadk_game)
#   GODOT            the Godot 4.7.2 .NET executable (default: godot)
#   HANDBOOK_LANGS   the languages to take (default "en de")
#   HANDBOOK_WIDTH   the pictures' width in pixels (default 1200)
#   HANDBOOK_RUN     a command that runs the game with a display: it is called as  $HANDBOOK_RUN <project root> <game args...>
#                    (the arguments after the root are the game's own, after Godot's `--`; the command adds Godot's options
#                    and the window size 1600x900 itself). Default: Godot under xvfb-run with the compatibility renderer.
#   HANDBOOK_LIMIT   seconds a run may take at most (default 150)
# The game must be built (dotnet build src/Sadk.Game/Sadk.Game.sln) and imported (godot --headless --import) first.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
OUT=$ROOT/src/Base/core.mapeditor/assets/mapeditor/handbook/pictures
INSTALL=${SADK_INSTALL:-$HOME/sadk_game}
GODOT=${GODOT:-godot}
LANGS=${HANDBOOK_LANGS:-"en de"}
WIDTH=${HANDBOOK_WIDTH:-1200}
LIMIT=${HANDBOOK_LIMIT:-150}
WORK=$(mktemp -d "${TMPDIR:-/tmp}/handbook-shots.XXXXXX")
trap 'rm -rf "$WORK"' EXIT

# the picture table: name | map | the steps (seconds after the editor opened : intent or script step), then a ; between steps
# The map opens at second 2 and is there by about 22; the picture is taken 6 seconds after the last step.
S=MP_2P_steinfjord
A=MP_6P_ship_ahoi
M=core.mapeditor
TABLE=$(cat <<TABLE_END
screen|$S|
look-plain|$S|26:$M.look?look=plain
toolbar-upright|$S|26:$M.toolbar?place=before
new-map|$S|26:$M.new
mode-add|$S|26:$M.mode?id=$M.add;28:move 900 450
mode-remove|$S|26:$M.mode?id=$M.remove;28:move 900 450
mode-heights|$S|26:$M.mode?id=$M.heights;28:move 900 450
mode-cliffs|$S|26:$M.mode?id=$M.cliffs;28:move 900 450
mode-brushes|$S|26:$M.mode?id=$M.brushes;28:move 900 450
mode-copy|$S|26:$M.mode?id=$M.copy;28:move 900 450
mode-fill|$S|26:$M.mode?id=$M.fill;28:move 900 450
mode-select|$S|26:$M.mode?id=$M.select;28:drag 700 350 1000 550 left 12
mode-starts|$S|26:$M.mode?id=$M.starts
mode-rotate|$S|26:$M.mode?id=$M.rotate;28:move 900 450
mode-mirror|$S|26:$M.mode?id=$M.mirror
mode-harbours|$A|26:$M.mode?id=$M.harbours
mode-routes|$A|26:$M.mode?id=$M.routes
brush-editor|$S|26:$M.mode?id=$M.brushes;28:$M.dialog?id=$M.brusheditor
environment|$S|26:$M.dialog?id=$M.environment
water|$S|26:$M.dialog?id=$M.water
tribes|$S|26:$M.dialog?id=$M.tribes
logic|$S|26:$M.dialog?id=$M.logic
swap|$S|26:$M.dialog?id=$M.swap
resize|$S|26:$M.dialog?id=$M.resize
generate-settings|$S|26:$M.dialog?id=$M.generate.settings
generate-map|$S|26:$M.dialog?id=$M.generate.map
heightmap|$S|26:$M.dialog?id=$M.heightmap
format|$S|26:$M.dialog?id=$M.format
mods|$S|26:$M.format.set?format=remake;28:$M.dialog?id=$M.mods
scripts|$S|26:$M.format.set?format=remake;28:$M.dialog?id=$M.scripts
texture|$S|26:$M.format.set?format=remake;28:$M.dialog?id=$M.content.texture
check|$S|26:$M.check
statistics|$S|26:$M.statistics
map-data|$S|26:$M.mapdata
keys|$S|26:$M.help.keys
test-play-setup|$S|26:$M.testplay.setup
overlay-buildingspots|$S|26:$M.overlay?id=$M.overlay.buildingspots
overlay-resources|$S|26:$M.overlay?id=$M.overlay.resources
overlay-deposits|$S|26:$M.overlay?id=$M.overlay.deposits
overlay-starts|$S|26:$M.overlay?id=$M.overlay.logicalgrid;27:$M.overlay?id=$M.overlay.starts
TABLE_END
)

if [ "${1:-}" = "--list" ]; then printf '%s\n' "$TABLE" | cut -d'|' -f1; exit 0; fi
ONLY=" $* "

# a user folder of its own for every run, so that nothing one picture sets (the look, the icon bar's place, the overlays) is there
# in the next: it links the real conversion and caches (see .claude/tools/test-userdata.sh in a maintainer's checkout)
REAL=${XDG_DATA_HOME:-$HOME/.local/share}/sadk-remake
fresh_user() {
    rm -rf "$WORK/user"
    mkdir -p "$WORK/user/sadk-remake/maps" "$WORK/user/sadk-remake/saves" "$WORK/user/sadk-remake/profiles"
    for d in converted cache vfs-cache shader_cache vulkan; do [ -e "$REAL/$d" ] && ln -sfn "$REAL/$d" "$WORK/user/sadk-remake/$d"; done
    [ -e "$REAL/installation.txt" ] && cp "$REAL/installation.txt" "$WORK/user/sadk-remake/"
    return 0
}

run_game() { # <game args...>
    if [ -n "${HANDBOOK_RUN:-}" ]; then
        $HANDBOOK_RUN "$ROOT" "$@"
    else
        timeout "$LIMIT" xvfb-run -a -s "-screen 0 1600x900x24" "$GODOT" --path "$ROOT/src/Sadk.Game" \
            --rendering-driver opengl3 --rendering-method gl_compatibility --audio-driver Dummy --resolution 1600x900 -- "$@"
    fi
}

scale() { # <png> <jpg>
    python3 -I -c '
import sys
from PIL import Image
im = Image.open(sys.argv[1]).convert("RGB")
w = int(sys.argv[3])
if im.width > w: im = im.resize((w, round(im.height * w / im.width)), Image.LANCZOS)
im.save(sys.argv[2], "JPEG", quality=84, optimize=True)' "$1" "$2" "$WIDTH"
}

taken=0; failed=0
for lang in $LANGS; do
    if [ "$lang" = en ]; then dir=$OUT; else dir=$OUT/$lang; fi
    mkdir -p "$dir"
    while IFS='|' read -r name map steps; do
        [ -n "$name" ] || continue
        if [ "$ONLY" != "  " ] && [[ "$ONLY" != *" $name "* ]]; then continue; fi
        flow=$WORK/$name.txt
        echo "2 $M.open?map=$map&distance=150" > "$flow"
        last=2
        IFS=';' read -ra parts <<< "$steps"
        for part in "${parts[@]}"; do
            [ -n "$part" ] || continue
            echo "${part%%:*} ${part#*:}" >> "$flow"
            last=${part%%:*}
        done
        png=$WORK/$name.png
        rm -f "$png"
        fresh_user
        export XDG_DATA_HOME=$WORK/user
        echo "== $lang/$name"
        run_game --install="$INSTALL" --no-border-scroll --language="$lang" --script="$flow" --shot-after=$((last + 6)) --shot="$png" --quit \
            > "$WORK/$name.log" 2>&1 || true
        # the game's own folder may have got a settings.xml from the run; it is the player's, not a picture's
        rm -f "$ROOT/src/Sadk.Game/settings.xml"
        if [ -s "$png" ]; then scale "$png" "$dir/$name.jpg"; taken=$((taken + 1))
        else echo "   no picture (see the last lines of the run):"; tail -n 5 "$WORK/$name.log" | sed 's/^/   /'; failed=$((failed + 1)); fi
    done <<< "$TABLE"
done
echo "$taken pictures taken, $failed failed, in $OUT"
[ "$failed" -eq 0 ]
