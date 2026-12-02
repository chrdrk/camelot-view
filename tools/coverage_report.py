#!/usr/bin/env python3
"""
Riassunto della copertura dei test: quante righe eseguibili di ogni file sono state eseguite
almeno una volta dai test.

Prima si raccoglie la copertura (dalla cartella della soluzione; non serve installare altro):

    dotnet test --collect "Code Coverage;Format=cobertura" --results-directory <cartella>

poi:

    python tools/coverage_report.py <cartella o file .cobertura.xml> [righe minime]

Conta solo i sorgenti dell'applicazione: esclusi i test, il codice generato dal compilatore e
i sorgenti delle dipendenze.
Il secondo argomento nasconde dall'elenco i file con meno righe eseguibili di quel numero.
"""
import collections
import glob
import os
import sys
import xml.etree.ElementTree as ET


def find_report(path):
    if os.path.isfile(path):
        return path
    reports = glob.glob(os.path.join(path, '**', '*.cobertura.xml'), recursive=True)
    if not reports:
        sys.exit('Nessun file .cobertura.xml in ' + path)
    return max(reports, key=os.path.getmtime)


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    minimum = int(sys.argv[2]) if len(sys.argv) > 2 else 0
    root = ET.parse(find_report(sys.argv[1])).getroot()

    # file -> {numero di riga: eseguita?}; la stessa riga può comparire in più classi
    lines = collections.defaultdict(dict)
    for cls in root.iter('class'):
        name = (cls.get('filename') or '').replace('\\', '/')
        if not name.endswith('.cs') or '/obj/' in name or name.endswith('.g.cs') or '.Tests/' in name:
            continue
        if name.startswith('/_/'):
            continue  # sorgenti di una dipendenza (percorso di Source Link), non dell'applicazione
        if 'CamelotView/CamelotView/' in name:
            name = name.split('CamelotView/CamelotView/', 1)[1]
        for line in cls.iter('line'):
            number = int(line.get('number') or 0)
            lines[name][number] = lines[name].get(number, False) or int(line.get('hits', '0')) > 0

    if not lines:
        sys.exit('Nel rapporto non ci sono sorgenti dell\'applicazione.')

    zones = collections.defaultdict(lambda: [0, 0])
    rows = []
    for name, hit in lines.items():
        covered, total = sum(hit.values()), len(hit)
        zone = name.split('/')[0] if '/' in name else '(radice)'
        zones[zone][0] += covered
        zones[zone][1] += total
        rows.append((covered / total, covered, total, name))

    print('Per file (righe eseguite / righe eseguibili):')
    for rate, covered, total, name in sorted(rows, key=lambda r: (-r[0], r[3])):
        if total >= minimum:
            print('  %5.1f%%  %5d / %-5d  %s' % (100 * rate, covered, total, name))

    print()
    print('Per cartella:')
    all_covered = all_total = 0
    for zone, (covered, total) in sorted(zones.items()):
        all_covered += covered
        all_total += total
        print('  %5.1f%%  %5d / %-5d  %s' % (100 * covered / total, covered, total, zone))
    print('  %5.1f%%  %5d / %-5d  in tutto' % (100 * all_covered / all_total, all_covered, all_total))


if __name__ == '__main__':
    main()
