#!/usr/bin/env python3
"""Compares what Satie renders for each sound with its file and adds what is still off to
Satie/tools/calibration.json. Arguments: the probe's render (tab separated: kind, name, energy).
Run make_scene.py again afterwards."""
import json, math, os, sys
CAL = 'Satie/tools/calibration.json'
files = {l.split('\t')[0]: [float(x) for x in l.split('\t')[1:]] for l in open('Satie/tools/files.tsv')}
master = float(open('Assets/Resources/SatieCore/master_gain.txt').read())
cal = json.load(open(CAL)) if os.path.exists(CAL) else {}
worst = 0.0
for line in open(sys.argv[1]):
    kind, name, energy = line.split('\t')
    seconds, mean_db, boost_db = files[name]
    # Unity plays a 2D file at its own level in both speakers.
    want = 10 ** ((mean_db + boost_db) / 10) * seconds * 48000 * 2
    err = 10 * math.log10(float(energy) * master * master / want)
    key = name + ('_loop' if kind == 'loop' else '')
    cal[key] = round(cal.get(key, 0.0) + err, 2)
    worst = max(worst, abs(err))
json.dump(cal, open(CAL, 'w'), indent=1, sort_keys=True)
print(f'worst error {worst:.2f} dB over {len(files)} sounds')
