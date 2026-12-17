"""Cross-check offline shader-manifest inventories and optional package fallbacks.

No game data, identifiers of players or measured frames are emitted. A validated
translation is only a candidate. Validator results do not imply visual parity.
"""
from argparse import ArgumentParser
from collections import defaultdict
from pathlib import Path
import re

PROFILES = ('nvidia', 'amd', 'amd-rdna2', 'amd-rdna4', 'amd-wine')
STAGES = {'cs':'compute', 'ps':'pixel', 'vs':'vertex', 'ms':'mesh'}
FORMS = {'base', 'base-lean', 'quad', 'quad-lean'}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def inspect(path, ids):
    for suffix in ('', '.facts'):
        require(Path(str(path)+suffix).read_bytes() == Path(str(path)+'.child'+suffix).read_bytes(),
                'worker mismatch in '+path.name+suffix)
    metadata = dict(s.split('=',1) for s in Path(str(path)+'.facts').read_text(encoding='utf8').splitlines())
    require(metadata['profile'] == path.stem and int(metadata['programs']) == len(ids), 'wrong profile/count')
    population, failed, passed = {}, set(), set()
    for line in path.read_text(encoding='utf8').splitlines():
        short, full, stage, form, result, dxil, abi, body, check, _ = line.split('\t')
        require(re.fullmatch('[a-f0-9]{64}', full) and full[:16] == short and short in ids, 'bad shader identity')
        require(form in FORMS and stage in STAGES, 'unexpected shader form')
        key = (short, form)
        require(key not in population, 'duplicate variant')
        population[key] = (full, stage)
        if result == 'unsupported' and check == 'na':
            failed.add(short)
        else:
            require(result == 'ok' and check == 'pass', 'translator or validator failure '+short)
            for digest, length in ((dxil,64),(abi,64),(body,16)):
                require(len(digest) == length and re.fullmatch('[a-f0-9]+',digest), 'bad digest')
            if form == 'base':
                passed.add(stage)
    require(set(STAGES) <= passed, 'missing validated stage')
    for short in ids:
        base = population.get((short, 'base'))
        require(base and population.get((short, 'base-lean')) == base, 'missing or mismatched base')
        quad = population.get((short, 'quad'))
        require(quad == population.get((short, 'quad-lean')) and quad in (None,base), 'mismatched quad')
    return population, failed


def verify(folder, selection, replacements, previous=None):
    ids = set(selection.read_text(encoding='ascii').splitlines())
    require(bool(ids), 'empty selection')
    population, needs = None, defaultdict(list)
    for name in PROFILES:
        rows, missing = inspect(folder/(name+'.tsv'), ids)
        if population is None:
            population = rows
        require(rows == population, 'different shader population for '+name)
        if previous:
            # Never silently regress a previously validated form or drop a
            # previously covered identity while expanding the test population.
            for line in (previous/(name+'.tsv')).read_text(encoding='utf8').splitlines():
                short, full, stage, form, result, *rest = line.split('\t')
                require(rows.get((short,form)) == (full,stage), 'lost prior coverage')
                if result == 'ok':
                    require(short not in missing, 'lost native support '+short)
        print(f'{name}: {len(ids)-len(missing)} validated, {len(missing)} need fallback')
        for short in missing:
            needs[short].append(name)
    for short in sorted(needs):
        stage = STAGES[population[(short,'base')][1]]
        # Only ray-structure bindings declare .views. Use the source sidecars
        # as the packaging contract; the Rust loader checks actual DXIL slots.
        source = Path(__file__).resolve().parents[1]/'upstream/shaders/replace'
        stem = f'{short}.{stage}.'
        require((source/(stem+'interface')).is_file(), 'no declared interface '+short)
        for extension in ('dxil','interface','views'):
            asset = replacements/f'{short}.{stage}.{extension}'
            declared = source/asset.name
            if extension == 'views' and not declared.is_file():
                require(not asset.exists(), 'unexpected view declaration '+asset.name)
                continue
            require(asset.is_file() and asset.stat().st_size > 0, 'missing fallback '+asset.name)
            if extension != 'dxil':
                require(asset.read_text(encoding='utf8') == declared.read_text(encoding='utf8'),
                        'changed binding '+asset.name)
        print(short, ' '.join(needs[short]))
    print('Validated on all five profiles:', len(ids)-len(needs))


if __name__ == '__main__':
    cli=ArgumentParser(description=__doc__)
    cli.add_argument('folder', type=Path)
    cli.add_argument('selection', type=Path)
    cli.add_argument('replacements', type=Path)
    cli.add_argument('--previous', type=Path)
    verify(**vars(cli.parse_args()))
