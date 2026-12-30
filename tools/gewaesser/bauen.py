#!/usr/bin/env python3
"""Builds the network of canals from the files of laden.sh: bauen.py <folder> <target.json>. Needs shapely.

A reach is a piece of water between two nodes: junctions, ends and structures. Points are latitude, longitude.
"""
import collections, json, math, pathlib, re, statistics, sys
from shapely import STRtree
from shapely.geometry import LineString, Point, Polygon
from shapely.ops import polygonize, unary_union
from shapely.validation import make_valid

folder, target = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
LAT0, LNG0 = 53.4, 7.5
KY = 111195.0
KX = KY * math.cos(math.radians(LAT0))
to_xy = lambda p: ((p["lon"] - LNG0) * KX, (p["lat"] - LAT0) * KY)
to_geo = lambda xy: [round(xy[1] / KY + LAT0, 5), round(xy[0] / KX + LNG0, 5)]
load = lambda name: json.load(open(folder / f"{name}.json"))["elements"]

# ---- Which waters ----
SMALL = re.compile(r"(tief|kanal|fehn|wieke|graben emden|ehe\b|hafen)", re.I)
# Tidal rivers without the tag of OpenStreetMap
TIDAL = re.compile(r"^(Ems|Außenems|Leda|Jümme|Emder (Vaarwater|Fahrwasser).*|Dollard|Jade|Weser|Vorhafen|Außenhafen)$")


def wanted(way):
    tags = way["tags"]
    kind = tags["waterway"]
    name = tags.get("name", "")
    if kind == "fairway" or tags.get("intermittent") == "yes" and not name:
        return False
    if kind in ("drain", "ditch", "stream") and not SMALL.search(name):
        return False
    first = way["geometry"][0]
    # Netherlands
    return not (first["lon"] < 7.2 and first["lat"] < 53.33 and name != "Ems") and not first["lon"] < 7.0


ways = [way for way in load("ways") + load("small") if wanted(way)]
key = lambda p: (round(p["lat"], 7), round(p["lon"], 7))

# ---- Structures ----
KINDS = {"lock_gate": "lock", "weir": "weir", "dam": "weir", "sluice_gate": "siel"}
used = collections.Counter(key(p) for way in ways for p in {key(q): q for q in way["geometry"]}.values())
places = {}  # node -> kind, name
stations = []
SIEL = re.compile(r"siel", re.I)
for thing in load("things"):
    tags = thing.get("tags", {})
    centre = thing if thing["type"] == "node" else thing.get("center")
    if not centre:
        continue
    name = tags.get("lock_name") or tags.get("name") or ""
    if tags.get("man_made") == "pumping_station":
        # Only those that move the water of a canal, not sewage
        if tags.get("substance", "water") in ("water", "rainwater") and "abwasser" not in name.lower():
            stations.append((centre, "pump", name or tags.get("operator", "") and "Schöpfwerk"))
    elif thing["type"] == "node" and key(centre) in used:
        kind = KINDS.get(tags.get("waterway"), "lock")
        places[key(centre)] = ("siel" if kind != "lock" and SIEL.search(name) else kind, name)
    elif tags.get("waterway") in KINDS:
        stations.append((centre, "siel" if SIEL.search(name) else KINDS[tags["waterway"]], name))
# A lock chamber without gates in the data: both ends are closed. Culverts stop everything that floats
for way in ways:
    tags = way["tags"]
    ends = [key(way["geometry"][0]), key(way["geometry"][-1])]
    if tags.get("lock") == "yes":
        for end in ends:
            places.setdefault(end, ("lock", tags.get("lock_name") or (tags.get("name", "") if "schleuse" in tags.get("name", "").lower() else "")))
            if not places[end][1] and tags.get("lock_name"):
                places[end] = (places[end][0], tags["lock_name"])
    elif tags.get("tunnel") not in (None, "no"):
        for end in ends:
            places.setdefault(end, ("culvert", ""))

# ---- Graph: split where ways meet and at structures ----
pieces = []
for way in ways:
    points, tags = way["geometry"], way["tags"]
    if tags.get("tunnel") not in (None, "no"):
        continue
    info = (tags.get("name", ""), tags["waterway"], tags.get("tidal") == "yes" or bool(TIDAL.match(tags.get("name", ""))), tags.get("width", ""))
    start = 0
    for i in range(1, len(points)):
        if i == len(points) - 1 or used[key(points[i])] > 1 or key(points[i]) in places:
            pieces.append((points[start:i + 1], info))
            start = i
ends = collections.defaultdict(list)
for n, (points, _) in enumerate(pieces):
    ends[key(points[0])].append(n)
    ends[key(points[-1])].append(n)
# Join pieces of the same water where nothing happens
done = set()
reaches = []
for n in range(len(pieces)):
    if n in done:
        continue
    done.add(n)
    points, info = list(pieces[n][0]), pieces[n][1]
    for _ in range(2):
        while True:
            end = key(points[-1])
            follow = [m for m in ends[end] if m not in done]
            if len(ends[end]) != 2 or end in places or not follow or pieces[follow[0]][1][:3] != info[:3]:
                break
            m = follow[0]
            done.add(m)
            more = pieces[m][0]
            points += more[1:] if key(more[0]) == end else more[-2::-1]
        points.reverse()
    reaches.append((points, info))

# ---- Widths, measured across the water areas ----
areas = []
for element in load("water") + load("lakes"):
    if element["type"] == "way":
        ring = [to_xy(p) for p in element["geometry"]]
        if len(ring) >= 4 and ring[0] == ring[-1]:
            areas.append(Polygon(ring))
    else:
        parts = {role: [LineString([to_xy(p) for p in member["geometry"]]) for member in element.get("members", []) if member.get("role") == role and len(member.get("geometry", [])) > 1] for role in ("outer", "inner")}
        outer = unary_union(list(polygonize(unary_union(parts["outer"]))) or [Polygon()]) if parts["outer"] else Polygon()
        inner = unary_union(list(polygonize(unary_union(parts["inner"])))) if parts["inner"] else Polygon()
        areas.append(outer.difference(inner))
areas = [area if area.is_valid else make_valid(area) for area in areas if not area.is_empty]
tree = STRtree(areas)


# The banks of the wide tidal rivers are drawn as coastline
shores = [LineString([to_xy(p) for p in way["geometry"]]) for way in load("coast") if way["tags"].get("natural") == "coastline"]
shore_tree = STRtree(shores)


def width_at(line, at, tidal=False):
    point, ahead = line.interpolate(at), line.interpolate(min(line.length, at + 1))
    dx, dy = ahead.x - point.x, ahead.y - point.y
    length = math.hypot(dx, dy)
    near = [areas[j] for j in tree.query(point, predicate="intersects")] if length else []
    if not near and tidal and length:
        # Nearest shore on both sides
        found = []
        for side in (-1, 1):
            ray = LineString([(point.x, point.y), (point.x - side * dy / length * 2500, point.y + side * dx / length * 2500)])
            hits = [ray.intersection(shores[j]).distance(point) for j in shore_tree.query(ray, predicate="intersects")]
            if not hits:
                return None
            found.append(min(hits))
        return sum(found)
    if not near:
        return None
    across = LineString([(point.x - dy / length * 400, point.y + dx / length * 400), (point.x + dy / length * 400, point.y - dx / length * 400)])
    cut = unary_union([area.intersection(across) for area in near])
    parts = [cut] if cut.geom_type == "LineString" else [part for part in getattr(cut, "geoms", []) if part.geom_type == "LineString"]
    return max((part.length for part in parts if part.distance(point) < 0.5), default=None)


def width(line, tag, kind, tidal=False):
    steps = max(1, int(line.length // 100))
    found = [value for i in range(steps) if (value := width_at(line, line.length * (i + 0.5) / steps, tidal))]
    if found:
        return round(statistics.median(found), 1), True
    try:
        value = float(re.sub(r"[^\d.]", "", tag.replace(",", ".")))
        if 1 <= value <= 200:
            return value, False
    except ValueError:
        pass
    return {"river": 8, "canal": 8}.get(kind, 4), False


# A pumping station that stands across the water closes it, one on the bank does not
rest = []
for centre, kind, name in stations:
    point = Point(to_xy(centre))
    n, line = min(((n, LineString([to_xy(p) for p in points])) for n, (points, _) in enumerate(reaches)
                   if any(abs(p["lat"] - centre["lat"]) < 0.02 and abs(p["lon"] - centre["lon"]) < 0.03 for p in points)), key=lambda entry: entry[1].distance(point), default=(None, None))
    at = line.project(point) if line is not None else 0
    if line is None or line.distance(point) > min(30, 0.4 * (width_at(line, at) or 8)) or not 15 < at < line.length - 5:
        rest.append((centre, kind, name))
        continue
    points, info = reaches[n]
    along, i = 0, 0
    while along + math.dist(to_xy(points[i]), to_xy(points[i + 1])) < at:
        along += math.dist(to_xy(points[i]), to_xy(points[i + 1]))
        i += 1
    lat, lon = to_geo(line.interpolate(at).coords[0])
    cut = {"lat": lat + 1e-7 * (n % 7), "lon": lon}
    reaches[n] = (points[:i + 1] + [cut], info)
    reaches.append(([cut] + points[i + 1:], info))
    places[key(cut)] = (kind, name)
stations = rest

nodes, numbers = [], {}


def node(point):
    k = key(point)
    if k not in numbers:
        numbers[k] = len(nodes)
        nodes.append(to_geo(to_xy(point)))
    return numbers[k]


names, name_numbers = [], {}


def name_of(name):
    if name not in name_numbers:
        name_numbers[name] = len(names)
        names.append(name)
    return name_numbers[name]


lines, out = [], []
for points, (name, kind, tidal, tag) in reaches:
    line = LineString([to_xy(p) for p in points])
    if line.length < 1:
        continue
    broad, measured = width(line, tag, kind, tidal)
    simple = line.simplify(1.0)
    lines.append(line)
    out.append({"a": node(points[0]), "b": node(points[-1]), "n": name_of(name), "w": broad, "m": int(measured), "t": int(tidal),
                "p": [value for xy in simple.coords for value in to_geo(xy)]})

# Tidal is what hangs together with the Ems without a lock: not the harbour of Leer, but the lower ends of some side waters
RIVER = {"Ems", "Eems / Ems", "Leda", "Jümme"}
SIDE = {"Nordgeorgsfehnkanal", "Barßeler Tief", "Aper Tief", "Sagter Ems", "Nordloher Tief", "Soeste"}
at_node = collections.defaultdict(list)
for number, reach in enumerate(out):
    at_node[reach["a"]].append(number)
    at_node[reach["b"]].append(number)
shut = {numbers[k] for k, (kind, _) in places.items() if k in numbers and kind in ("lock", "culvert")}
queue = [reach["a"] for reach in out if names[reach["n"]] == "Ems"][:1]
seen_nodes, connected = set(queue), set()
while queue:
    here = queue.pop()
    for number in at_node[here]:
        reach = out[number]
        if number in connected or not (reach["t"] or names[reach["n"]] in SIDE):
            continue
        connected.add(number)
        reach["t"] = 1
        for end in (reach["a"], reach["b"]):
            if end not in seen_nodes and end not in shut:
                seen_nodes.add(end)
                queue.append(end)
for number, reach in enumerate(out):
    if reach["t"] and names[reach["n"]] in RIVER and number not in connected:
        reach["t"] = 0
        if names[reach["n"]] == "Leda":
            reach["n"] = name_of("Hafen Leer")  # the old arm of the river behind the sea lock
# Between Pogum and Emden the banks are missing in the data, the width is that of the piece before
for number in connected:
    if names[out[number]["n"]] == "Eems / Ems" and not out[number]["m"]:
        out[number]["w"] = 750
bad = [names[reach["n"]] for reach in out if reach["t"] and names[reach["n"]] in RIVER and reach["w"] < 20]
if bad:
    sys.exit(f"Tidal rivers without a width: {bad}")
reach_tree = STRtree(lines)

degree = collections.Counter(end for reach in out for end in (reach["a"], reach["b"]))
structures = []
for k, (kind, name) in places.items():
    if k not in numbers:
        continue
    index = numbers[k]
    if degree[index] == 1 or kind == "lock" or kind != "culvert" and degree[index] == 2:
        structures.append({"i": index, "k": kind, "n": name})
    elif kind != "culvert":  # a weir in a side branch does not close the canal from which it goes off
        structures.append({"i": None, "p": nodes[index], "k": kind, "n": name})
taken = {s["i"] for s in structures if s["i"] is not None}
positions = [Point((p[1] - LNG0) * KX, (p[0] - LAT0) * KY) for p in nodes]
node_tree = STRtree(positions)
for centre, kind, name in stations:
    point = Point(to_xy(centre))
    near = sorted((positions[j].distance(point), int(j)) for j in node_tree.query(point.buffer(90)))
    # Most of them stand at the end of a water. One beside it does not close it
    end = next((j for distance, j in near if degree[j] == 1 and j not in taken), None)
    if end is not None:
        structures.append({"i": end, "k": kind, "n": name})
        taken.add(end)
    elif near or len(reach_tree.query(point.buffer(60))):
        structures.append({"i": None, "p": to_geo(to_xy(centre)), "k": kind, "n": name})

# ---- Bridges for cars: places to take off and to look down ----
CAR = {"primary", "secondary", "tertiary", "unclassified", "residential", "living_street", "service", "track", "road"}
bridges = []
for bridge in load("bridges"):
    tags = bridge["tags"]
    if tags["highway"] not in CAR or tags.get("access") in ("private", "no"):
        continue
    road = LineString([to_xy(p) for p in bridge["geometry"]])
    for j in reach_tree.query(road, predicate="intersects"):
        cross = lines[j].intersection(road)
        point = cross.centroid if not cross.is_empty else None
        if point is not None:
            bridges.append({"r": int(j), "s": round(lines[j].project(point)), "n": tags.get("name") or tags.get("ref") or "", "p": to_geo((point.x, point.y))})
seen, single = set(), []
for bridge in sorted(bridges, key=lambda b: (b["r"], b["s"])):  # two lanes are one bridge
    if single and single[-1]["r"] == bridge["r"] and bridge["s"] - single[-1]["s"] < 40:
        continue
    single.append(bridge)

target.parent.mkdir(parents=True, exist_ok=True)
json.dump({"source": "© OpenStreetMap-Mitwirkende, ODbL 1.0", "names": names, "nodes": nodes, "reaches": out, "structures": structures, "bridges": single},
          open(target, "w"), ensure_ascii=False, separators=(",", ":"))
print(f"{len(out)} reaches, {sum(line.length for line in lines) / 1000:.0f} km, {len(nodes)} nodes, {collections.Counter(s['k'] for s in structures)}, {len(single)} bridges, {target.stat().st_size / 1e6:.1f} MB")
measured = sum(line.length for line, reach in zip(lines, out) if reach["m"])
print(f"width measured for {measured / 1000:.0f} km")
