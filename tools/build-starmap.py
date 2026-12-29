"""Builds data/starmap/starmap.json, the map Optimus ships with.

    python tools/build-starmap.py <folder holding VerseTime's bodies.csv and locations.csv>

Stanton and Pyro come from VerseTime (https://github.com/dydrmr/VerseTime, GPL-3.0, the same
licence as Optimus). VerseTime has no Nyx. The names and positions in ADDED below were read in the
game data published by the Star Citizen Wiki (github.com/StarCitizenWiki/scunpacked-data, which
states no licence): only these few facts are used, the file itself is not redistributed.
Distances are in kilometres.
"""
import csv
import json
import pathlib
import sys

KINDS = {
    "Star": "star", "Planet": "planet", "Moon": "moon",
    "Lagrange Point": "lagrange", "Jump Point": "jump",
    "City": "city", "Landing zone": "city",
    "Space station": "station", "Space Station": "station", "Asteroid base": "station",
    "Outpost": "outpost", "Forward operating base": "outpost",
    "Settlement": "settlement", "Emergency shelter": "shelter", "Underground bunker": "bunker",
    "Distribution center": "facility", "Planetary alignment facility": "facility",
    "Depot": "facility", "Scrapyard": "facility", "Orbital laser platform": "facility",
    "CommArray": "comm", "Asteroid cluster": "asteroids",
    "Racetrack": "landmark", "Ruins": "landmark", "Landmark": "landmark", "Cave": "landmark",
    "Shipwreck": "landmark", "Prison": "landmark",
}

# The jump that used to lead to Magnus now opens on Nyx.
RENAMED = {
    "GrimHEX": "Grim HEX",
    "Magnus Gateway (Stanton)": "Nyx Gateway (Stanton)",
    "Stanton-Magnus JP": "Stanton-Nyx JP",
}

ADDED = [  # system, name, kind, parent, x, y, z, radius
    ("Stanton", "Wikelo Emporium Dasi Station", "station", "Stanton", 14333387, 2001162, 0, 0),
    ("Stanton", "Wikelo Emporium Selo Station", "station", "Stanton", -20156592, -1263140, 0, 0),
    ("Stanton", "Wikelo Emporium Kinga Station", "station", "Stanton", 23761435, 39225377, 0, 0),
    ("Pyro", "Pyro-Nyx JP", "jump", "Pyro", 32994002, -38151692, 0, 0),
    ("Pyro", "Nyx Gateway (Pyro)", "station", "Pyro-Nyx JP", -20, -38, 7, 0),
    ("Pyro", "Stanton Gateway (Pyro)", "station", "Pyro-Stanton JP", -19, -38, 7, 0),
    ("Nyx", "Nyx", "star", None, 0, 0, 0, 365600),
    ("Nyx", "Nyx I", "planet", "Nyx", 6469339, -3794425, 0, 1000),
    ("Nyx", "Nyx-Pyro JP", "jump", "Nyx", -12000044, 20784584, 0, 0),
    ("Nyx", "Nyx-Stanton JP", "jump", "Nyx", -13499936, -23382715, 0, 0),
    ("Nyx", "Pyro Gateway (Nyx)", "station", "Nyx-Pyro JP", -1, -3, -39, 0),
    ("Nyx", "Stanton Gateway (Nyx)", "station", "Nyx-Stanton JP", 4, 13, -37, 0),
    ("Nyx", "Levski", "city", "Nyx", -9641673, -11490734, -94, 0),
    ("Nyx", "People's Service Station Alpha", "station", "Nyx", -45804304, -14351319, 30, 0),
    ("Nyx", "People's Service Station Delta", "station", "Nyx", 6448258, -3813504, 6, 0),
    ("Nyx", "People's Service Station Lambda", "station", "Nyx", 43327760, 20656827, 26, 0),
    ("Nyx", "People's Service Station Theta", "station", "Nyx", 40472701, -25806232, 41, 0),
    ("Nyx", "QV Breaker Station BRK-127", "station", "Nyx", 47270353, -8335028, 0, 0),
    ("Nyx", "QV Breaker Station BRK-204", "station", "Nyx", -45105002, 16416858, 0, 0),
    ("Nyx", "QV Breaker Station BRK-320", "station", "Nyx", -27531183, 39318601, 0, 0),
    ("Nyx", "QV Breaker Station BRK-425", "station", "Nyx", 27531032, -39318356, 0, 0),
    ("Nyx", "QV Breaker Station BRK-546", "station", "Nyx", 16416937, 45105181, 0, 0),
    ("Nyx", "Transit Point Glaciem Alpha", "landmark", "Nyx", -13592383, 6338234, 0, 0),
    ("Nyx", "Transit Point Glaciem Bravo", "landmark", "Nyx", 9640229, -11488780, 0, 0),
    ("Nyx", "Transit Point Glaciem Charlie", "landmark", "Nyx", 9640231, 11488780, 0, 0),
]
COLORS = {"Nyx I": "8FA6B8", "Stanton": "FFE9B8", "Pyro": "FF9A5C", "Nyx": "CFE0FF"}


def number(text):
    return float(text) if text else 0.0


def read(folder, name):
    with open(folder / name, encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def main():
    folder = pathlib.Path(sys.argv[1])
    systems = {"Stanton": [], "Pyro": [], "Nyx": []}
    absolute = {}

    for r in read(folder, "bodies.csv"):
        name = RENAMED.get(r["name"], r["name"])
        spot = {"name": name, "kind": KINDS[r["type"]]}
        if r["parentBody"]:
            spot["parent"] = r["parentBody"]
        at = [number(r["coordinate" + a]) for a in "XYZ"]
        absolute[name] = at
        spot["at"] = [round(v, 1) for v in at]
        if number(r["bodyRadius"]):
            spot["radius"] = number(r["bodyRadius"])
        if number(r["rotationRate"]):
            spot["day_hours"] = number(r["rotationRate"])
            spot["day_offset"] = number(r["rotationCorrection"])
        if r["themeColorR"]:
            spot["color"] = "".join(f"{int(r['themeColor' + c]):02X}" for c in "RGB")
        elif name in COLORS:
            spot["color"] = COLORS[name]
        if r["ringRadiusInner"]:
            spot["ring"] = [number(r["ringRadiusInner"]), number(r["ringRadiusOuter"])]
        systems[r["parentStar"] or name].append(spot)

    for r in read(folder, "locations.csv"):
        parent = RENAMED.get(r["parentBody"], r["parentBody"])
        name = RENAMED.get(r["name"], r["name"])
        point = parent[-3:-1] == "-L"
        at = [number(r["coordinate" + a]) for a in "XYZ"]
        orbiting = point or parent.endswith(" JP") or parent[-2:-1] == "L"
        if not r["coordinateX"] and not orbiting:
            continue  # nobody has recorded where it is
        if orbiting and max(abs(a - b) for a, b in zip(at, absolute[parent])) < 1000:
            at = [0, 0, 0]  # given from the star instead of from the point
        if point and r["type"] == "Space station" and not name.startswith("INS "):
            name = f"{parent} {name}"  # the name the game shows
        systems[r["parentStar"]].append(
            {"name": name, "kind": KINDS[r["type"]], "parent": parent, "at": [round(v, 2) for v in at]})

    for system, name, kind, parent, x, y, z, radius in ADDED:
        spot = {"name": name, "kind": kind, "at": [x, y, z]}
        if parent:
            spot["parent"] = parent
        if radius:
            spot["radius"] = radius
        if name in COLORS:
            spot["color"] = COLORS[name]
        systems[system].append(spot)

    lines = ['{', '  "source": "Stanton and Pyro: VerseTime (GPL-3.0). Nyx and recent stations: game data published by the Star Citizen Wiki. See tools/build-starmap.py.",',
             '  "systems": [']
    for i, (name, spots) in enumerate(systems.items()):
        lines.append(f'    {{ "name": "{name}", "spots": [')
        lines += ["      " + json.dumps(s, ensure_ascii=False) + ("," if j < len(spots) - 1 else "")
                  for j, s in enumerate(spots)]
        lines.append("    ] }" + ("," if i < len(systems) - 1 else ""))
    lines += ["  ]", "}", ""]
    out = pathlib.Path(__file__).parent.parent / "data" / "starmap" / "starmap.json"
    out.parent.mkdir(exist_ok=True)
    out.write_text("\n".join(lines), encoding="utf-8", newline="\n")
    print({k: len(v) for k, v in systems.items()}, out.stat().st_size, "bytes")


main()
