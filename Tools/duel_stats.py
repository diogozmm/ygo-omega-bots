"""Match local bot logs to Omega client replays. Read-only, Python 3.10+."""
import argparse
import json
import re
import struct
import zlib
from collections import Counter
from datetime import datetime, timedelta
from pathlib import Path

DECKS = ("Angelechy", "Blitzclique", "DarkMagicianGirls", "Elfnote", "PowerPatron")
LIMIT = 16 * 1024 * 1024


def replay(path):
    """Read just the BSON GameMessages binary array. Ignore deck contents and player IDs."""
    if path.stat().st_size > LIMIT:
        raise ValueError("oversize replay")
    stream = zlib.decompressobj(-15)
    data = stream.decompress(path.read_bytes(), LIMIT)
    if not stream.eof or len(data) < 5 or struct.unpack_from("<I", data)[0] != len(data):
        raise ValueError("invalid replay size")
    key = b"\x04GameMessages\0"
    start = data.index(key) + len(key)
    end = start + struct.unpack_from("<I", data, start)[0] - 1
    if end >= len(data) or data[end] != 0:
        raise ValueError("invalid message array")
    offset = start + 4
    turns, chains, winner = [], [], None
    while offset < end:
        if data[offset] != 5:
            raise ValueError("unsupported message")
        size_at = data.index(0, offset + 1, end) + 1
        size = struct.unpack_from("<I", data, size_at)[0]
        offset = size_at + 5
        if size < 1 or offset + size > end:
            raise ValueError("invalid message size")
        msg = data[offset:offset + size]
        offset += size
        if msg[0] == 40 and size == 2:
            turns.append(msg[1])
        elif msg[0] == 70 and size >= 6:
            chains.append((len(turns), msg[5], struct.unpack_from("<I", msg, 1)[0]))
        elif msg[0] == 5 and size == 3 and offset == end:
            winner = msg[1]
    return turns, chains, winner


# A quiet opponent turn can outlast the normal matching window. Require
# independent evidence in the decision log and the bot's own public chains.
LATE_ACTIONS = {
    "PowerPatron": {"[TRIGGER] Nervedo effect": 17473466, "[TRIGGER] Jupredo effect": 43871165,
                    "[RESPOND] Artmage Impasto on": 44654994},
    "Elfnote": {"[PLAY] ArsBanish Ars Finite": 36270527, "[PLAY] ArsBanish Ars Division": 99753860,
                "[RESPOND] Typhoon on": 14883228},
}


def matches_late_actions(log, deck, chains, bot):
    actions = LATE_ACTIONS.get(deck, {})
    expected = {(int(turn), card) for turn, line in re.findall(r"^.*? T(\d+)\s+\S+\s+(.*)$", log, re.M)
                for label, card in actions.items() if line.startswith(label)}
    actual = {(turn, card) for turn, player, card in chains if player == bot}
    return len({card for _, card in expected}) >= 3 and expected <= actual


def collect(logs, replays):
    records = []
    for deck in DECKS:
        for log in (logs / deck).glob("duel-*.log"):
            text = log.read_text(encoding="utf-8-sig", errors="replace")
            stamp = re.search(r"(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)", text)
            times = re.findall(r"^(\d\d:\d\d:\d\d)\.\d+ T(\d+)", text, re.M)
            if not stamp or not times:
                continue
            start = datetime.fromisoformat(stamp[1])
            end = datetime.fromisoformat(f"{start.date()} {times[-1][0]}")
            if end < start:
                end += timedelta(days=1)
            counts = Counter(re.findall(r"^.*? T\d+\s+\S+\s+\[(\w+)\]", text, re.M))
            seat = re.search(r"Own turn \(went (first|second)\)", text)
            records.append(dict(deck=deck, log=log.name, start=start, end=end, turn=int(times[-1][1]),
                                first=seat[1] == "first" if seat else None, decisions=dict(counts), result="unknown"))
    records.sort(key=lambda r: r["start"])
    for path in sorted(replays.glob("*.bytes")):
        try:
            finish = datetime.strptime(path.stem, "%y_%m_%d-%H_%M_%S")
            matches = [r for i, r in enumerate(records) if r["first"] is not None and
                       r["end"] <= finish <= r["end"] + timedelta(seconds=240 if r["deck"] in LATE_ACTIONS else 120) and
                       (i + 1 == len(records) or finish < records[i + 1]["start"])]
            if len(matches) != 1:
                continue
            row = matches[0]
            turns, chains, winner = replay(path)
            if not turns or turns[0] not in (0, 1) or len(turns) not in (row["turn"], row["turn"] + 1):
                continue
            bot = turns[0] if row["first"] else 1 - turns[0]
            if finish - row["end"] > timedelta(seconds=120):
                text = (logs / row["deck"] / row["log"]).read_text(encoding="utf-8-sig", errors="replace")
                if not matches_late_actions(text, row["deck"], chains, bot):
                    continue
            if "replay" in row:
                row.update(result="unknown", replay="ambiguous", activations=[])
                continue
            result = {bot: "win", 1 - bot: "loss", 2: "draw"}.get(winner, "unknown")
            row.update(result=result, replay=path.name,
                       activations=[(t, "bot" if p == bot else "opponent", c) for t, p, c in chains if p in (0, 1)])
        except (OSError, ValueError, struct.error, zlib.error):
            continue
    return records


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--logs", type=Path, default=Path.home() / "Library/Logs")
    parser.add_argument("--replays", type=Path, default=Path("/Applications/YGO Omega/YGO Omega.app/Contents/Files/Replays/Client"))
    parser.add_argument("--json", action="store_true")
    args = parser.parse_args()
    if not args.logs.is_dir() or not args.replays.is_dir():
        parser.error("Informe as pastas de logs e replays com --logs e --replays")
    rows = collect(args.logs, args.replays)
    if args.json:
        print(json.dumps(rows, default=str, indent=2))
        return
    print("Bot                 Vitórias Derrotas Empates Incertos Jogadas Respostas Interrupções")
    for deck in DECKS:
        group = [r for r in rows if r["deck"] == deck]
        results = Counter(r["result"] for r in group)
        events = Counter()
        for row in group:
            events.update(row["decisions"])
        print(f"{deck:20} {results['win']:7} {results['loss']:8} {results['draw']:7} {results['unknown']:8}"
              f" {events['PLAY']:7} {events['RESPOND']:9} {events['INTERRUPTED']:12}")


if __name__ == "__main__":
    main()
