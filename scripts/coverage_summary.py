"""Publish the measured Core line coverage without exposing runner paths."""

import argparse
import json
import os
from pathlib import Path
import re
import xml.etree.ElementTree as ET


def summarize(report):
    coverage = ET.parse(report).getroot()
    packages = coverage.findall('./packages/package')
    if not packages or any(p.get('name') != 'RasConsole.Core' for p in packages):
        raise ValueError('Expected coverage for RasConsole.Core only')
    covered = int(coverage.attrib['lines-covered'])
    total = int(coverage.attrib['lines-valid'])
    if total <= 0 or not 0 <= covered <= total:
        raise ValueError('Missing or inconsistent executable line counts')
    return covered, total


def publish(report, destination, commit):
    return render(destination, commit, *summarize(report))


def reuse(report, destination):
    previous = json.loads(report.read_text(encoding="utf-8"))
    if previous.get('module') != 'RasConsole.Core' or previous.get('metric') != 'lines':
        raise ValueError('Expected line coverage of RasConsole.Core')
    return render(destination, previous['commit'], previous['covered'], previous['total'])


def render(destination, commit, covered, total):
    if not re.fullmatch(r'[0-9a-f]{40}', commit):
        raise ValueError('Expected a full Git commit SHA')
    if type(covered) is not int or type(total) is not int or not 0 <= covered <= total or total == 0:
        raise ValueError('Missing or inconsistent executable line counts')
    percent = 100 * covered / total
    message = f'{percent:.1f}%'
    color = '#4c1' if percent >= 80 else '#dfb317' if percent >= 60 else '#e05d44'
    destination.mkdir(parents=True, exist_ok=True)
    label = 'покрытие ядра'
    badge = {'schemaVersion': 1, 'label': label, 'message': message, 'color': color}
    summary = {'commit': commit, 'module': 'RasConsole.Core', 'metric': 'lines',
               'covered': covered, 'total': total, 'percent': round(percent, 1)}
    (destination / 'badge.json').write_text(json.dumps(badge) + '\n', encoding='utf-8')
    (destination / 'summary.json').write_text(json.dumps(summary) + '\n', encoding='utf-8')
    (destination / 'badge.svg').write_text(f'''<svg xmlns="http://www.w3.org/2000/svg" width="174" height="20" role="img" lang="ru" aria-label="{label}: {message}">
<title>{label}: {message}</title><path fill="#555" d="M0 0h112v20H0z"/><path fill="{color}" d="M112 0h62v20H112z"/>
<g fill="#fff" text-anchor="middle" font-family="Verdana,Arial,sans-serif" font-size="11"><text x="56" y="14">{label}</text><text x="143" y="14">{message}</text></g></svg>\n''', encoding='utf-8')
    commit_url = f'https://github.com/andrei-karpov/kRASka/commit/{commit}'
    (destination / 'index.html').write_text(f'''<!doctype html>
<html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="robots" content="noindex"><title>Покрытие ядра — kRASka</title>
<style>:root{{color-scheme:light dark}}body{{font:17px/1.6 system-ui,sans-serif;max-width:760px;margin:6vh auto;padding:0 24px}}a{{color:#a8501f}}h1{{line-height:1.2}}.value{{font-size:3rem;font-weight:650;margin:24px 0}}table{{border-collapse:collapse;width:100%}}td,th{{padding:10px;text-align:left;border-bottom:1px solid #8886}}@media(prefers-color-scheme:dark){{a{{color:#efa371}}}}</style>
</head><body><a href="../">Документация kRASka</a>
<h1>Покрытие ядра kRASka</h1><p class="value">{message}</p>
<p>Доля исполняемых строк <code>RasConsole.Core</code>, выполненных консольными тестами в Windows. Интерфейсы Windows и Linux в этот показатель не входят.</p>
<table><tr><th>Строки</th><th>Количество</th></tr><tr><td>Выполнены</td><td>{covered}</td></tr><tr><td>Всего исполняемых</td><td>{total}</td></tr></table>
<p>Коммит: <a href="{commit_url}"><code>{commit[:12]}</code></a>.</p>
<p><a href="https://github.com/andrei-karpov/kRASka/actions/workflows/docs.yml">Запуски тестов и отчёты Cobertura</a> · <a href="summary.json">Данные JSON</a></p>
</body></html>\n''', encoding='utf-8')
    return summary


if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('report', type=Path)
    parser.add_argument('destination', type=Path)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument('--commit')
    mode.add_argument('--reuse', action='store_true')
    args = parser.parse_args()
    if args.reuse:
        reuse(args.report, args.destination)
        raise SystemExit(0)
    result = publish(args.report, args.destination, args.commit)
    text = f"Core line coverage: **{result['percent']:.1f}%** ({result['covered']}/{result['total']}), commit `{args.commit}`.\n"
    print(text)
    if path := os.environ.get('GITHUB_STEP_SUMMARY'):
        with open(path, 'a', encoding='utf-8') as output:
            output.write(text)
