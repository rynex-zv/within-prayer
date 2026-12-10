"""Rebuild the tiny offline catalogue from official GeoNames exports (no API dependency)."""
import datetime
import gzip
import hashlib
import io
import json
import pathlib
import urllib.request
import zipfile

ROOT = pathlib.Path(__file__).resolve().parents[1]
BASE = 'https://download.geonames.org/export/dump/'

def download(name):
    with urllib.request.urlopen(BASE + name, timeout=90) as response:
        return response.read()

def build():
    country_data = download('countryInfo.txt')
    city_data = download('cities15000.zip')
    countries = sorted([[r[0], r[4]] for line in country_data.decode('utf-8').splitlines()
                        if line and not line.startswith('#') and len(r := line.split('\t')) > 4])
    country_index = {r[0]: i for i, r in enumerate(countries)}
    with zipfile.ZipFile(io.BytesIO(city_data)) as archive:
        cities = [line.split('\t') for line in archive.read('cities15000.txt').decode('utf-8').splitlines()]
    selected = {}
    for code in country_index:
        ranked = sorted([r for r in cities if r[8] == code and r[17]], key=lambda r: (-int(r[14] or 0), int(r[0])))
        for r in ranked[:5] + [r for r in ranked if r[7] in ('PPLC', 'PPLG')]:
            selected[int(r[0])] = r
    timezones = sorted({r[17] for r in selected.values()})
    zone_index = {z: i for i, z in enumerate(timezones)}
    rows = [[int(r[0]), r[1], country_index[r[8]], 0, float(r[4]), float(r[5]), zone_index[r[17]]]
            for r in sorted(selected.values(), key=lambda r: (r[8], -int(r[14] or 0), int(r[0])))]
    result = dict(schemaVersion=1, datasetVersion='bundled-' + hashlib.sha256(city_data).hexdigest(),
                  countries=countries, timezones=timezones, regions=[''], rows=rows)
    data = json.dumps(result, ensure_ascii=False, separators=(',', ':')).encode('utf-8')
    assert len(data) < 300_000, f'Starter exceeds 300 KB: {len(data)}'
    folder = ROOT / 'WithinPrayer.Core/Resources/Geo'
    folder.mkdir(parents=True, exist_ok=True)
    (folder / 'starter.json').write_bytes(data)
    metadata = dict(downloadedUtc=datetime.datetime.now(datetime.timezone.utc).isoformat(),
                    sources=[BASE + 'countryInfo.txt', BASE + 'cities15000.zip'],
                    rule='All source countries; up to five largest cities per country plus capitals/government seats in cities15000.',
                    countries=len(countries), places=len(rows), bytes=len(data), gzipBytes=len(gzip.compress(data, mtime=0)),
                    sha256=hashlib.sha256(data).hexdigest(), attribution='GeoNames, CC BY 4.0')
    (folder / 'provenance.json').write_text(json.dumps(metadata, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(metadata, indent=2))

if __name__ == '__main__':
    build()
