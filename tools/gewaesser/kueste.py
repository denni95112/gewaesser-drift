#!/usr/bin/env python3
"""Coastline between the Ems mouth and the Jade from coast-wide.json (laden.sh): kueste.py <folder> <target.json>. Needs shapely."""
import json, math, pathlib, sys
from shapely.geometry import LineString
from shapely.ops import linemerge

LAT0, LNG0, KY = 53.4, 7.5, 111195.0
KX = KY * math.cos(math.radians(LAT0))
lines = [LineString([((p["lon"] - LNG0) * KX, (p["lat"] - LAT0) * KY) for p in way["geometry"]]) for way in json.load(open(pathlib.Path(sys.argv[1]) / "coast-wide.json"))["elements"]]
merged = linemerge(lines)
parts = [line.simplify(12) for line in getattr(merged, "geoms", [merged]) if line.length > 300]
json.dump([[value for x, y in line.coords for value in (round(y / KY + LAT0, 5), round(x / KX + LNG0, 5))] for line in parts], open(sys.argv[2], "w"), separators=(",", ":"))
print(len(parts), "lines", round(sum(line.length for line in parts) / 1000), "km", pathlib.Path(sys.argv[2]).stat().st_size, "bytes")
