#!/bin/bash
# Sends one job to the running animation review server and waits for it.
#   tools/anim_review/shoot.sh --out=/some/folder --units=orc --states=atk1 ...
# The server is started with:
#   godot --path . --fixed-fps 60 --disable-vsync -s tools/anim_review/anim_review.gd -- --serve=$ANIM_QUEUE
# With no server running, pass the same arguments straight to the harness instead (see README.md).
Q="${ANIM_QUEUE:-/tmp/anim_review_queue}"
id="$(date +%s%N)_$$"
printf '%s\n' "$@" > "$Q/$id.tmp" && mv "$Q/$id.tmp" "$Q/$id.job"
for i in $(seq 1 1300); do
    [ -f "$Q/$id.done" ] && break
    sleep 0.1
done
if [ ! -f "$Q/$id.done" ]; then
    echo "TIMEOUT: no answer from the server in 130 s (is it running? see $Q/server.log)"
    rm -f "$Q/$id.job"
    exit 2
fi
cat "$Q/$id.done"
# Anything the engine complained about while this job ran (shader compile errors land here).
if [ -f "$Q/server.log" ]; then
    sed -n "/=== JOB $id BEGIN/,/=== JOB $id END/p" "$Q/server.log" | grep -v "=== JOB" | grep -iE "error|warning|at: \(null\)|^E +[0-9]+->" | head -30
fi
rm -f "$Q/$id.done"
