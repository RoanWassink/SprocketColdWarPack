"""Verify the live game observations and build stand-alone, offline shot views."""
import json
import math
import re
import sys
from pathlib import Path


def check(condition, message):
    if not condition:
        raise ValueError(message)


def vector(point):
    return isinstance(point, list) and len(point) == 3 and all(math.isfinite(x) for x in point)


def analyse(key, trace):
    check(not trace["Errors"] and len(trace["Batches"]) == 1, f"{key} onvolledige meting")
    shot = trace["Batches"][0]
    segments, hits = shot["Segments"], shot["Hits"]
    check(segments and segments[0]["Original"], f"{key} ontbrekend projectiel")
    effects = trace["Effects"]
    check(len(effects) == int(key != "aphe-145"), f"{key} verkeerd aantal explosies")
    if effects:
        fx = effects[0]
        scale = {"aphe": 1.129075, "hesh": 1.6, "heat": .929826 * .14}[key.split("-")[0]]
        check(fx["Asset"] == "LargeDirtExplosion" and fx["Audio"] and fx["Lifetime"] == 12
              and fx["CalibreMm"] == 120 and abs(fx["Scale"] - scale) < .001
              and vector(fx["Position"]) and any(
                  s["Original"] and vector(s["To"]) and math.dist(fx["Position"], s["To"]) < .05
                  for s in segments),
              f"{key} onjuist explosie-effect")
    # PathIndex is reused by sibling fragments. Walk parents to the first
    # non-original segment. Count each family once, even after deflections.
    roots = []
    for i, s in enumerate(segments):
        p = s["Parent"]
        check(i == s["Index"] and (-1 if i == 0 else 0) <= p < i, f"{key} herkomst van baanstuk {i}")
        check(vector(s["From"]) and vector(s["Direction"]) and
              (vector(s["To"]) or (s["To"] is None and ("ModelExit" in s["Flags"] or "Killed" in s["Flags"])))
              and all(math.isfinite(s[k]) and s[k] >= 0 for k in ("Grams", "SpeedMps")),
              f"{key} ongeldige baan {i}")
        if s["Original"]:
            check(i == 0 or segments[p]["Original"], f"{key} ongeldige voortzetting")
            s["Root"] = -1
        else:
            s["Root"] = i if segments[p]["Original"] else segments[p]["Root"]
            if s["Root"] == i:
                roots.append(s)
    expected = [(s["Index"], entity) for s in segments for entity in s["Entities"]]
    check(expected and expected == [(h["Segment"], h["Entity"]) for h in hits],
          f"{key} contacten komen niet overeen met de schadeaanroepen")
    damage = set()
    secondary = []
    for h in hits:
        check(all(math.isfinite(h[k]) for k in ("Requested", "Result"))
              and all(h[k] is None or math.isfinite(h[k]) for k in ("Before", "After")),
              f"{key} onbekende schade")
        s = segments[h["Segment"]]
        if not s["Original"]:
            secondary.append(h)
            if h["Result"] < 0:
                damage.add(s["Root"])
    if key.endswith("-175"):
        check(not damage, f"{key} schade door fragmenten achter het composiet")
    else:
        check(roots and secondary, f"{key} ontbrekende fragmenten of contacten")
    mass = sum(s["Grams"] for s in roots) / 1000
    if key == "hesh-160":
        # 60 mm PZ4 plate. Allow small intersection/float tolerances, but
        # reject a continuation falling back to the full 44.24 kg burst.
        limit = 7850 * math.pi * .120 ** 2 * .060
        check(0 < mass <= limit + .05 and "Killed" in segments[roots[0]["Parent"]]["Flags"],
              f"{key} ongeldige massa of doorvliegend projectiel ({mass:.3f} kg)")
    return dict(Shot=key, Fragments=len(roots), MassKg=round(mass, 3), Segments=len(segments),
                Contacts=len(secondary), Damaging=len(damage), Effects=len(effects),
                Exits=sum("ModelExit" in s["Flags"] and not s["Original"] for s in segments))


def main(folder, keys):
    for name in ("bepinex.log", "player.log"):
        log = (folder / name).read_text(encoding="utf-8-sig", errors="replace")
        check(not re.search(r"Value of name '(?:Inherited Velocity|Calibre|High Detail)' was not found|\[(?:Impact|Fire) graph\]|\[Loader ignition\] Cannot confirm", log),
              f"{name} bevat een fout in het explosie-effect")
    template = Path(__file__).with_name("FragmentView.html").read_text(encoding="utf-8")
    rows = []
    for key in keys:
        trace = json.loads((folder / f"{key}-trace.json").read_text(encoding="utf-8-sig"))
        row = analyse(key, trace)
        station = int(key.split("-")[1])
        if station in (100, 115, 130):
            rack = json.loads((folder / f"{key}-rack.json").read_text(encoding="utf-8-sig"))
            log = (folder / "bepinex.log").read_text(encoding="utf-8-sig")
            check("[Loader ignition] Occupied ammunition checks enabled." in log, "Ontstekingscontrole uit")
            lines = log.split(f"Fire {key} id=", 1)[1].split(f"Trace {key}-trace.json", 1)[0]
            consumed = re.findall(r"\[Carousel damage\] Basket (\d+): native cookoff, (\d+) remaining rounds consumed", lines)
            stock = (station - 100) // 15 * 9
            check(rack["Before"] == stock and rack["After"] in (0, stock)
                  and consumed == ([(str(rack["Basket"]), str(stock))] if stock and not rack["After"] else []),
                  f"{key} voorraad en ontsteking komen niet overeen")
            b = trace["Batches"][0]
            contacts = [h for h in b["Hits"] if h["Entity"] == rack["Basket"]]
            check(contacts and all(not b["Segments"][h["Segment"]]["Original"] for h in contacts)
                  and any(h["Result"] < 0 for h in contacts),
                  f"{key} vereist schade aan de carrousel door uitsluitend fragmenten")
            eligible = []
            for h in contacts:
                s = b["Segments"][h["Segment"]]
                a = s["Ammo"]
                check(a and a["Stock"] == stock and a["Basket"] == rack["Basket"]
                      and (stock or not a["Occupied"])
                      and a["Eligible"] == (s["Grams"] >= a["MinimumGrams"] and s["SpeedMps"] > 0),
                      f"{key} ongeldige meting van de munitie")
                if a["Eligible"] and a["Occupied"]:
                    eligible.append(h)
            damaging = [h for h in eligible if h["Result"] < 0 or
                        (h["Before"] == 0 and h["After"] == 0 and h["Requested"] < 0)]
            check(not consumed or damaging,
                  f"{key} ontsteking zonder schade door een zwaar fragment op aanwezige munitie")
            fires = trace["Fires"]
            pops = [fire for fire in fires if fire["Asset"] == "TurretPopExplosion"]
            check(all(fire["Offset"] < .01 and fire["Lifetime"] == -1 and fire["Bound"] for fire in pops)
                  and all(fire["Audio"] for fire in pops) and (not consumed or fires),
                  f"{key} ontbrekend of verkeerd geplaatst brandeffect")
            row.update(TurretExplosions=len(pops), FireEffects=len(fires))
            row.update(EligibleContacts=len(eligible), EligibleDamage=len(damaging))
            row.update(rack, BasketContacts=len(contacts),
                       BasketFragments=sum(not b["Segments"][h["Segment"]]["Original"] for h in contacts))
        rows.append(row)
        data = json.dumps(trace["Batches"][0], allow_nan=False, separators=(",", ":")).replace("<", r"\u003c")
        view = template.replace("@SHOT@", key).replace("@BATCH@", data)
        (folder / f"{key}-spall.html").write_text(view, encoding="utf-8")
    (folder / "spall-summary.json").write_text(json.dumps(rows, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main(Path(sys.argv[1]), sys.argv[2:])
