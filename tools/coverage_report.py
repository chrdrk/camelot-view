#!/usr/bin/env python3
"""
Test coverage summary: how many executable lines of each file the tests have run at least
once.

First collect the coverage (from the solution folder; nothing else needs to be installed):

    dotnet test --collect "Code Coverage;Format=cobertura" --results-directory <folder>

then:

    python tools/coverage_report.py <folder or .cobertura.xml file> [minimum lines]

Only the application's sources count: tests, compiler-generated code and the sources of
dependencies are excluded.
The second argument hides from the list the files with fewer executable lines than that number.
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
        sys.exit('No .cobertura.xml file in ' + path)
    return max(reports, key=os.path.getmtime)


def main():
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    minimum = int(sys.argv[2]) if len(sys.argv) > 2 else 0
    root = ET.parse(find_report(sys.argv[1])).getroot()

    # file -> {line number: run?}; the same line can appear in more than one class
    lines = collections.defaultdict(dict)
    for cls in root.iter('class'):
        name = (cls.get('filename') or '').replace('\\', '/')
        if not name.endswith('.cs') or '/obj/' in name or name.endswith('.g.cs') or '.Tests/' in name:
            continue
        if name.startswith('/_/'):
            continue  # sources of a dependency (Source Link path), not of the application
        if 'CamelotView/CamelotView/' in name:
            name = name.split('CamelotView/CamelotView/', 1)[1]
        for line in cls.iter('line'):
            number = int(line.get('number') or 0)
            lines[name][number] = lines[name].get(number, False) or int(line.get('hits', '0')) > 0

    if not lines:
        sys.exit('The report contains no sources of the application.')

    zones = collections.defaultdict(lambda: [0, 0])
    rows = []
    for name, hit in lines.items():
        covered, total = sum(hit.values()), len(hit)
        zone = name.split('/')[0] if '/' in name else '(root)'
        zones[zone][0] += covered
        zones[zone][1] += total
        rows.append((covered / total, covered, total, name))

    print('By file (lines run / executable lines):')
    for rate, covered, total, name in sorted(rows, key=lambda r: (-r[0], r[3])):
        if total >= minimum:
            print('  %5.1f%%  %5d / %-5d  %s' % (100 * rate, covered, total, name))

    print()
    print('By folder:')
    all_covered = all_total = 0
    for zone, (covered, total) in sorted(zones.items()):
        all_covered += covered
        all_total += total
        print('  %5.1f%%  %5d / %-5d  %s' % (100 * covered / total, covered, total, zone))
    print('  %5.1f%%  %5d / %-5d  total' % (100 * all_covered / all_total, all_covered, all_total))


if __name__ == '__main__':
    main()
