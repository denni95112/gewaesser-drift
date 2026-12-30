#!/bin/bash
# Loads the waters of East Frisia from OpenStreetMap: laden.sh <folder>. Few times a year is enough, the service is shared with many others.
set -u
mkdir -p "$1" && cd "$1"
BOX=53.05,6.95,53.75,8.20
load() { # name, query
    [ -s "$1.json" ] && return
    curl -s --max-time 400 -A "drift-check/1.0" -X POST https://overpass-api.de/api/interpreter --data-urlencode "data=[out:json][timeout:300];$2" -o "$1.part"
    if head -c 200 "$1.part" | grep -q '"version"'; then mv "$1.part" "$1.json"; else echo "$1: the service is busy, try again later"; rm -f "$1.part"; fi
    sleep 8
}
load ways "way[\"waterway\"~\"^(river|canal|fairway|tidal_channel)\$\"]($BOX);out geom tags;"
load small "way[\"waterway\"~\"^(drain|stream|ditch)\$\"][\"name\"]($BOX);out geom tags;"
load things "(node[\"waterway\"~\"^(lock_gate|weir|dam|sluice_gate)\$\"]($BOX);way[\"waterway\"~\"^(weir|dam|lock_gate|sluice_gate)\$\"]($BOX);nwr[\"man_made\"=\"pumping_station\"]($BOX);nwr[\"lock\"=\"yes\"]($BOX);nwr[\"waterway\"=\"lock\"]($BOX););out center tags;"
load bridges "way[\"bridge\"][\"highway\"]($BOX);out geom tags;"
load water "way[\"natural\"=\"water\"]($BOX);out geom tags;"
# With "tags" the members of a relation are missing
load lakes "relation[\"natural\"=\"water\"]($BOX);out geom;"
load coast "way[\"natural\"=\"coastline\"](53.05,6.95,53.75,8.20);out geom tags;"
load coast-wide "way[\"natural\"=\"coastline\"](53.15,6.35,53.85,8.35);out geom tags;"
ls -la ./*.json
