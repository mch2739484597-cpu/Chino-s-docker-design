"""Regenerate the offline GeoNames index from the two local archives in README.md."""
import ctypes
import gzip
import re
from collections import defaultdict
from pathlib import Path
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
HAN = re.compile("[一-龥]{2,12}")


def simplified(text):
    result = ctypes.create_unicode_buffer(32)
    if not ctypes.windll.kernel32.LCMapStringW(0x0804, 0x02000000, text, -1, result, len(result)):
        raise ctypes.WinError()
    return result.value


with ZipFile(HERE / "cities15000.zip") as archive:
    cities = [line.decode("utf8").split("\t") for line in archive.open("cities15000.txt")]
china = {row[0] for row in cities if row[8] == "CN"}
names = defaultdict(set)
with ZipFile(HERE / "CN.zip") as archive:
    for line in archive.open("CN.txt"):
        if b"\tzh" not in line:
            continue
        fields = line.decode("utf8").rstrip("\n").split("\t")
        _, key, lang, name, preferred, short, colloquial, historic = fields[:8]
        if key in china and lang in ("zh", "zh-CN", "zh-Hans") and not (short or historic) and HAN.fullmatch(name):
            names[key].add(simplified(name))


def label(row):
    key, kind, country, population = row[0], row[7], row[8], int(row[14])
    if country == "CN":
        # Omit neighbourhood and village names. Some entries only include a short city name.
        if kind in ("PPLC", "PPLA", "PPLA2", "PPLA3", "PPL"):
            for name in sorted(names[key]):
                if name.endswith("市") and (len(name) >= 3 or name in ("芒市", "津市")):
                    return name
            if kind in ("PPLC", "PPLA", "PPLA2") and len(names[key]) == 1:
                name = next(iter(names[key]))
                if name in ("深圳", "太原", "丽水", "郴州", "崇左", "林芝"):
                    return name + "市"
                if not name.endswith("区"):
                    return name
        return None
    if country in ("MO", "HK"):
        return {"HK": "香港", "MO": "澳门"}[country] if kind == "PPLC" else None
    if kind not in ("PPLC", "PPLA", "PPLA2", "PPL") or (kind != "PPLC" and population < 200000):
        return None
    # Other countries have untagged aliases. Only accept an unambiguous Chinese name.
    aliases = {simplified(s) for s in row[3].split(",") if HAN.fullmatch(s)}
    roots = {s[:-1] if s.endswith("市") and len(s) > 2 else s for s in aliases}
    if len(roots) == 1:
        root = next(iter(roots))
        return root + "市" if country == "TW" and root + "市" in aliases else root
    if key == "1880252" and "新加坡" in aliases:
        return "新加坡"
    return None


rows = set()
for city in cities:
    name = label(city)
    if name:
        rows.add((round(float(city[4]) * 100), round(float(city[5]) * 100), name))
data = "".join(f"{lat}\t{lon}\t{name}\n" for lat, lon, name in sorted(rows)).encode("utf8")
payload = gzip.compress(data, compresslevel=9, mtime=0)
if len(payload) > 600000 or "北京市" not in {r[2] for r in rows}:
    raise ValueError("Unexpected city data")
(HERE / "cities.gz").write_bytes(payload)
print(len(rows), "locations,", len(payload), "compressed bytes")
