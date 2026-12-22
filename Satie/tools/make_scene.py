#!/usr/bin/env python3
"""Writes Satie/scene.satie, samples.json and scene.contract.json, then compiles them into
Assets/Resources/SatieCore. Every sound is one Satie event named after its file; a sound the
game loops also gets a loop whose level and pitch follow two signals (<name>_level, <name>_pitch).
Run from the project root: python3 Satie/tools/make_scene.py"""
import glob, hashlib, json, os, re, subprocess, urllib.parse

SOUNDS = 'Assets/Sounds'
# The game's own recordings that are compiled in. Unused music (L1 to L5 stingers, credits) stays out.
INCLUDE = ['SFX', 'Background']
# Sounds the game plays as loops (AudioPlayer.loop or SquirrelMovementAudio).
MUSIC = {'forrest_ambient', 'cave_forrest_ambient', 'c_drone', 'drone_warm', 'drone_air', 'drone_bloom', 'cave_drone', 'cave_warm', 'cave_air', 'cave_bloom'}
LOOPS = MUSIC | {'footsteps', 'climbing', 'glide', 'snake_movement', 'sense'}
# The cave's acoustics. Every sound that is not music has a twin, cave_<name>, that rings in this room;
# SatieAudio plays the twin while a cave scene is open.
# Synth sounds that carry their own long reverb stay out of the cave's.
DRY = ('acorn_melody_', 'upgrade_', 'ability_', 'skill_')
# Those are written in C mixolydian. Played a fourth lower they are in G mixolydian, the notes of A aeolian,
# the cave's key: their cave twin is the same take at this speed.
CAVE_PITCH = 0.7492
# The forest's acorn phrases are one chord each: C, G minor, F, F minor. The F minor one (7) has a note
# that falls outside A aeolian when moved down, so the cave plays phrase 3 in its place.
CAVE_PHRASE = {1: 1, 2: 2, 3: 3, 4: 4, 5: 5, 6: 6, 7: 3, 8: 8, 9: 9}
# Satie sends every positioned voice with no room of its own to the first room declared, so a voice that
# must stay dry says so itself (DRY_LINE): a voice with its own reverb line is sent to no room.
DRY_LINE = '    reverb wet 0 size 0 damping 0'
ROOMS = ['room cave', '    size 45 14 70', '    floor stone', '    walls stone', '    ceiling stone', '    rt60 3.4', '']
# Music and effects written for Satie's synthesizer: Satie/music/takes.tsv lists them, patches.json has the notes.
# The drone is named c_drone so the level's drone player (clip C-DRONE, volume 0.1, its fades) drives it unchanged.
TAKES = 'https://nfcuwfkfctfpdrwkgvtm.supabase.co/storage/v1/object/public/community-samples/45060458-4fd2-4dc1-b352-01cf22268731/'
SYNTH = [l.rstrip('\n').split('\t') for l in open('Satie/music/takes.tsv') if l.strip() and not l.startswith('#')]
COMMIT = subprocess.run(['git', 'rev-parse', 'HEAD'], capture_output=True, text=True).stdout.strip()
RAW = f'https://raw.githubusercontent.com/Piecewise13/TheLastAcorn/{COMMIT}/'

def name_of(path):
    """Same rule as SatieAudio.Name in C#: file name, lower case, anything else becomes _."""
    stem = os.path.splitext(os.path.basename(path))[0].lower()
    return re.sub(r'[^a-z0-9]+', '_', stem).strip('_')

def measure(path):
    """Seconds, mean dB and peak dB of a file."""
    err = subprocess.run(['ffmpeg', '-hide_banner', '-nostats', '-i', path, '-af', 'volumedetect', '-f', 'null', '-'],
                         capture_output=True, text=True).stderr
    d = re.search(r'Duration: (\d+):(\d+):([\d.]+)', err)
    return (int(d[1]) * 3600 + int(d[2]) * 60 + float(d[3]), float(re.search(r'mean_volume: (-?[\d.]+)', err)[1]),
            float(re.search(r'max_volume: (-?[\d.]+)', err)[1]))

def shorter_loop(path, out, seconds, fade=4.0):
    """A seamless loop of the first `seconds` of a file: what follows them is faded in over the start.
    Satie's bundle has a size limit and long stereo loops fill it."""
    import numpy as np
    raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', path, '-f', 'f32le', '-ac', '2', '-ar', '48000', '-'], capture_output=True, check=True).stdout
    a = np.frombuffer(raw, dtype=np.float32).reshape(-1, 2)
    n, x = int(seconds * 48000), int(fade * 48000)
    body, tail = a[:n].copy(), a[n:n + x]
    t = np.linspace(0, np.pi / 2, x)[:, None]
    body[:x] = body[:x] * np.sin(t) + tail * np.cos(t)
    subprocess.run(['ffmpeg', '-v', 'error', '-y', '-f', 'f32le', '-ac', '2', '-ar', '48000', '-i', '-', '-b:a', '192k', out], input=body.tobytes(), check=True)

def compile_scene(check=True):
    done = subprocess.run(['npx', '-y', 'https://www.satie.world/unity/0.1.1/satie-unity.tgz'], capture_output=True, text=True)
    if check and done.returncode: raise SystemExit(done.stdout[-600:] + done.stderr[-600:])
    return json.load(open('Assets/Resources/SatieCore/scene.manifest.json'))

def put_shaped():
    """Puts the shaped files over the takes Satie downloaded (.satie/takes); it reuses what is there. False if one is not there yet."""
    done = True
    for start, shaped in processed:
        cached = [f for f in glob.glob(f'.satie/takes/{start}*') if re.fullmatch(re.escape(start) + r'[0-9a-f]{6}\.\w+', os.path.basename(f))]
        if not cached: done = False
        for f in cached: subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', shaped, f], check=True)
    return done

# The game's own files that are filtered before Satie gets them (an ffmpeg filter each).
# name of the new sound -> (the game's sound it is made from, filter, seconds of loop kept, dB).
# In a cave the forest is heard from far off: dull, quiet, and outside the cave's reverb.
GAME_FX = {'cave_forrest_ambient': ('forrest_ambient', 'lowpass=f=650,lowpass=f=650', 14, -3.0)}
FAR = set(GAME_FX)
processed = []  # (start of the take's name in Satie's cache, the shaped file)
# name -> (file to measure, url, boost dB)
sounds = {}
# Satie's compiler caches a downloaded take by its clip name alone, so a new take under an old name is
# never fetched. A synth sound's clip name therefore carries the start of its take id.
clip_of = {}
for entry in INCLUDE:
    for folder, _, names in os.walk(os.path.join(SOUNDS, entry)):
        for n in sorted(names):
            if n.lower().endswith(('.wav', '.mp3', '.ogg')):
                path = os.path.join(folder, n)
                n1 = name_of(path)
                url = RAW + urllib.parse.quote(path)
                sounds[n1] = (path, [url], 0.0)
                for n2, (source, fx, seconds, db) in GAME_FX.items():
                    if source != n1: continue
                    tag = hashlib.sha1(f'{fx}{seconds}'.encode()).hexdigest()[:8]
                    filtered, shaped = f'Satie/music/{n2}__{tag}.all.wav', f'Satie/music/{n2}__{tag}.fx.wav'
                    if not os.path.exists(shaped):
                        subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', path, '-af', fx, filtered], check=True)
                        shorter_loop(filtered, shaped, seconds)
                        os.remove(filtered)
                    processed.append((f'{n2}_{tag}_', shaped))
                    sounds[n2] = (shaped, [url], db)
                    clip_of[n2] = f'{n2}__{tag}'
pitch_of, variants = {}, {}
for row in SYNTH:
    variants.setdefault(row[0], []).append(row)
for name, rows in variants.items():
    urls = [r[1] if r[1].startswith('http') else f'{TAKES}{r[1]}_gen.mp3' for r in rows]
    fx = rows[0][4] if len(rows[0]) > 4 else ''
    tag = hashlib.sha1((' '.join(urls) + fx).encode()).hexdigest()[:8]
    local = []
    for k, url in enumerate(urls):
        path = f'Satie/music/{name}__{tag}_{k + 1}{os.path.splitext(url)[1]}'
        if not os.path.exists(path): subprocess.run(['curl', '-fsSL', url, '-o', path], check=True)
        if fx:
            # Satie's Unity export plays a file as it is (no duration, fade or filter), so the file is shaped here.
            shaped = path.replace(f'_{k + 1}.', f'_{k + 1}.fx.')
            if os.path.exists(shaped): pass
            elif fx.startswith('loop:'): shorter_loop(path, shaped, float(fx[5:]))
            else: subprocess.run(['ffmpeg', '-v', 'error', '-y', '-i', path, '-af', fx, shaped], check=True)
            processed.append((f'{name}_{tag}_' + (f'v{k + 1}_' if k else ''), shaped))
            path = shaped
        local.append(path)
    level = rows[0][2]
    seconds, mean, peak = measure(local[0])
    boost = float(level[5:]) - peak if level.startswith('peak:') else float(level[5:]) - mean if level.startswith('mean:') else float(level)
    sounds[name] = (local[0], urls, boost)
    clip_of[name] = f'{name}__{tag}'
    if len(rows[0]) > 3 and rows[0][3]: pitch_of[name] = float(rows[0][3])

def write(trim):
    """trim: per sound, the gain that undoes Satie's loudness evening, scaled so the largest is 1."""
    script = ['# The Last Acorn. Written by Satie/tools/make_scene.py: change that, not this.',
              '# No spl lines on purpose: every sound plays at its file level times the volume the game asks for.', '']
    script += ROOMS
    samples, events, signals = {}, [], []
    for n in sorted(sounds):
        v = round(trim.get(n, 1.0), 4)
        lv = round(trim.get(n + '_loop', 1.0), 4)
        clip = clip_of.get(n, n)
        urls = sounds[n][1]
        for k, url in enumerate(urls):
            key = clip if k == 0 else f'{clip}#{k + 1}'
            samples['Audio/' + key] = {'url': url, 'name': key.replace('#', '_v'), 'source': 'provided', 'license': 'The Last Acorn'}
        # Music is only ever looped, and has its own reverb: no one-shot, no cave twin.
        for room in ([''] if n in MUSIC else ['', 'cave']):
            e = f'{room}_{n}' if room else n
            melodic = bool(room) and n.startswith(DRY)
            ring = [f'    in {room}'] if room and not melodic else [DRY_LINE]
            pitch = pitch_of.get(n, 1.0) * (CAVE_PITCH if melodic else 1.0)
            # Only a positioned voice is sent to a room: the cave's loops sit at the ears, which never move.
            spot = ['    place 0 0 0'] if room else []
            ec, ev = clip, v
            if room and n.startswith('acorn_melody_'):
                source = f'acorn_melody_{CAVE_PHRASE[int(n[13:])]}'
                ec, ev = clip_of.get(source, source), round(trim.get(source, 1.0), 4)
            if n not in MUSIC:
                script += [f'on {e} {ec}', f'    source_id {e}', f'    volume {ev}']
                if len(urls) > 1: script += [f'    variants {len(urls)}']
                if pitch != 1.0: script += [f'    pitch {round(pitch, 4)}']
                script += ring + ['    visual none', '']
                events.append({'name': e, 'description': sounds[n][0]})
            if n in LOOPS:
                script += [f'loop {clip}', f'    source_id {e}_loop',
                           f'    volume follow {e}_level 0to1 0to{v if room else lv}', f'    pitch follow {e}_pitch 0.25to4 0.25to4'] + (ring + spot if room else [DRY_LINE, '    place 0 0 0'] if n in FAR else []) + ['    visual none', '']
                signals += [{'name': f'{e}_level', 'unit': 'normalized', 'min': 0, 'max': 1, 'initial': 0},
                            {'name': f'{e}_pitch', 'unit': 'ratio', 'min': 0.25, 'max': 4, 'initial': 1}]
    open('Satie/scene.satie', 'w').write('\n'.join(script))
    json.dump(samples, open('Satie/samples.json', 'w'), indent=1)
    json.dump({'version': 'satie.scene/v1', 'scene': {'engine': 'unity', 'listener': 'third_person',
               'events': events, 'signals': signals, 'states': [], 'objects': []}}, open('Satie/scene.contract.json', 'w'), indent=1)

# What calibrate.py compares the render with: name, seconds, mean dB of the file, boost dB.
with open('Satie/tools/files.tsv', 'w') as out:
    for n in sorted(sounds):
        seconds, mean, _ = measure(sounds[n][0])
        out.write(f'{n}\t{seconds}\t{mean}\t{sounds[n][2]}\n')

# Pass 1 compiles at volume 1 to learn how much Satie evened each file; pass 2 writes the trims that undo it.
write({})
if not put_shaped():
    compile_scene(check=False)  # downloads the takes; may stop at the size limit before the loops are shortened
    put_shaped()
manifest = compile_scene()
names = sorted(sounds, key=len, reverse=True)
undo = {}
for asset in manifest['assets']:
    n = next(k for k in names if asset['file'].startswith(k + '_'))
    # The first asset of a sound is its first variant, the file the level was measured on.
    undo.setdefault(n, 10 ** ((sounds[n][2] - asset['gainDb']) / 20))
undo.update({n + '_loop': undo[n] for n in LOOPS if n in undo})
# What is still off after that (pan law, stereo fold-down), measured by Satie/tools/calibrate.py.
if os.path.exists('Satie/tools/calibration.json'):
    for n, err_db in json.load(open('Satie/tools/calibration.json')).items():
        if n in undo: undo[n] *= 10 ** (-err_db / 20)
master = max(undo.values())
write({n: u / master for n, u in undo.items()})
compile_scene()
# The game multiplies Satie's output by this to land on the files' own level.
open('Assets/Resources/SatieCore/master_gain.txt', 'w').write(f'{master:.4f}')
print(f'{len(sounds)} sounds, master gain {master:.3f}')
