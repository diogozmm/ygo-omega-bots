"""Build the offline card index from a YGOPRODeck /api/v7/cardinfo.php JSON export.
Store identifiers, names and deck placement only. No art, prices or card text.
Run from DuelBotWrapper: python3 Tools/build_card_catalog.py cards.json cards.cdb
"""
import json
import sys
import sqlite3
from pathlib import Path

rows = json.loads(Path(sys.argv[1]).read_text())["data"]
cards = {}
for row in rows:
    kind = row["type"]
    if kind in ("Token", "Skill Card"):
        continue
    zone = "extra" if any(term in kind for term in ("XYZ", "Fusion", "Synchro", "Link")) else "main"
    if "Pendulum" in kind or "Link" in kind:
        zone += "-restricted"
    name = {69678646: "Stellarnova Binding"}.get(row["id"], row["name"])
    cards[row["id"]] = (row["id"], name, zone)
for row in rows:
    if row["id"] in cards:
        for art in row["card_images"]:
            cards.setdefault(art["id"], cards[row["id"]])
# Some YGOPRODeck primary images differ from the printed code used by the game.
with sqlite3.connect(f"file:{sys.argv[2]}?mode=ro", uri=True) as db:
    aliases = dict(db.execute("select id,alias from datas where alias>0"))
for i, (original, name, zone) in cards.items():
    if original in aliases and aliases[original] in cards and cards[aliases[original]][0] == original:
        cards[i] = (aliases[original], name, zone)
# Alternate prints in the Omega starter decks.
for code in (92377323, 55273580, 78661358, 30531545):
    cards[code] = cards[code - 20]
for code, name in [(121191284, "Room for Growth"), (121191280, "Machine Angel Ascension"), (121191371, "Battle City Bestie")]:
    cards[code] = (code, name, "skill")
with Path("BotTest/Decks/cards.tsv").open("w") as out:
    for code, (original, name, zone) in sorted(cards.items()):
        print(code, original, zone, " ".join(name.split()), sep="\t", file=out)
