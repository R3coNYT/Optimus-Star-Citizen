"""Builds data/mining/signatures.json: which mineral gives which scan number.

    python tools/build-mining.py <folder holding resources.json and locations.json>

Both files come from the game data published by the Star Citizen Wiki
(github.com/StarCitizenWiki/scunpacked-data, which states no licence): only the facts below are
kept, the files themselves are not redistributed. One rock gives its mineral's signature; a cluster
gives that number times its rocks. Only deposits that some location really spawns are kept: the
files also hold signatures nothing uses.
"""
import collections
import json
import pathlib
import re
import sys

FRENCH = {
    "Beryl": "béryl", "Gold": "or", "Titanium": "titane", "Tungsten": "tungstène", "Tin": "étain",
    "Quartz": "quartz", "Corundum": "corindon", "Copper": "cuivre", "Silicon": "silicium",
    "Iron": "fer", "Aluminum": "aluminium", "Ice": "glace",
}

# Gems all share one number per way of mining them: the scan cannot tell which one it is.
SHARED = {
    3000: ("hand-mined gems", "gemmes à ramasser à la main"),
    4000: ("ground vehicle gems", "gemmes à miner en véhicule"),
}


def main():
    folder = pathlib.Path(sys.argv[1])
    resources = {r["UUID"]: r for r in json.loads((folder / "resources.json").read_text("utf-8"))}
    most = collections.Counter()

    for location in json.loads((folder / "locations.json").read_text("utf-8")):
        for deposit in (d for group in location["Groups"] for d in group["Deposits"]):
            resource = resources.get(deposit["ResourceUUID"])
            if not resource or resource["Kind"] != "mineable" or not resource.get("Signature"):
                continue
            clustering = deposit.get("Clustering")
            sizes = [c.get("MaxSize") or 1 for c in clustering.get("Params") or [clustering]] if clustering else [1]
            name = (resource.get("Composition") or {}).get("DepositName") or resource["Key"]
            name = re.sub(r"^Raw | \(.*\)$", "", name)  # "Gold (Ore)" and "Raw Ice" are gold and ice
            key = (int(resource["Signature"]), name)
            most[key] = max(most[key], *sizes)

    minerals = {}
    for (signature, name), rocks in most.items():
        english, french = SHARED.get(signature) or (name, FRENCH.get(name, name))
        known = minerals.setdefault(signature, {"name": english, "fr": french, "signature": signature, "max": 0})
        assert known["name"] == english, f"{signature}: {known['name']} or {english}?"
        known["max"] = max(known["max"], rocks)

    target = pathlib.Path(__file__).parent.parent / "data" / "mining" / "signatures.json"
    target.parent.mkdir(exist_ok=True)
    lines = ",\n".join("    " + json.dumps(minerals[s], ensure_ascii=False) for s in sorted(minerals))
    target.write_text('{\n  "minerals": [\n' + lines + "\n  ]\n}\n", "utf-8", newline="\n")
    print(len(minerals), "signatures")


main()
