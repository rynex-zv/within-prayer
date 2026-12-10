"""Extract the app starter labels from the verified GeoNames/CLDR Arabic snapshot."""
import argparse, gzip, hashlib, json, pathlib
parser = argparse.ArgumentParser()
parser.add_argument("--source", type=pathlib.Path, required=True, help="GeoArabicCatalogue ar.json.gz snapshot")
args = parser.parse_args()
root = pathlib.Path(__file__).resolve().parents[1]
folder = root / "WithinPrayer.Core/Resources/Geo"
source = args.source.read_bytes()
data = json.loads(gzip.decompress(source))
starter = json.loads((folder / "starter.json").read_text(encoding="utf-8"))
rows = {str(row[0]): row for row in starter["rows"]}
result = dict(countries=data["countries"], names={id: data["names"][id] for id in rows if id in data["names"]},
    originalNames={id: row[1] for id,row in rows.items()}, countryCodes={id: starter["countries"][row[2]][0] for id,row in rows.items()},
    order=[row[0] for row in starter["rows"]])
encoded = (json.dumps(result, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
assert len(encoded) + (folder / "starter.json").stat().st_size < 300000
(folder / "display-names.ar.json").write_bytes(encoded)
provenance = dict(sourceResourceSha256=hashlib.sha256(source).hexdigest(), sources=data["sourceChecksums"], sourceGeneratedUtc=data["generatedUtc"],
    scope="Verified starter-ID Arabic names only; country names from Unicode CLDR; no guessed translations.",
    places=len(rows), localizedPlaces=len(result["names"]), bytes=len(encoded))
(folder / "display-names-provenance.json").write_text(json.dumps(provenance, indent=2) + "\n", encoding="utf-8")
print(json.dumps(provenance, indent=2))
