import importlib.util
import json
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('coverage_summary', Path(__file__).parents[1] / 'scripts/coverage_summary.py')
coverage_summary = importlib.util.module_from_spec(spec)
spec.loader.exec_module(coverage_summary)


class CoverageSummaryTests(unittest.TestCase):
    def test_quick_build_retains_prior_measurement(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            earlier = coverage_summary.publish(self.report(root), root / 'old', 'a' * 40)
            source = root / 'old' / 'summary.json'
            self.assertEqual(coverage_summary.reuse(source, root / 'next'), earlier)
            source.write_text(json.dumps({**earlier, 'total': 0}), encoding='utf-8')
            with self.assertRaises(ValueError):
                coverage_summary.reuse(source, root / 'bad')

    def report(self, root, covered=11, total=30, package='RasConsole.Core'):
        path = root / 'coverage.xml'
        path.write_text(f'''<coverage lines-covered="{covered}" lines-valid="{total}" line-rate="0.999">
<sources><source>C:/Users/private/work</source></sources><packages><package name="{package}">
<classes><class filename="C:/Users/private/work/src/Core.cs"/></classes></package></packages></coverage>''', encoding='utf-8')
        return path

    def test_badge_uses_measured_line_counts_and_excludes_runner_paths(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            destination = root / 'public'
            result = coverage_summary.publish(self.report(root), destination, 'a' * 40)
            self.assertEqual(result['percent'], 36.7)
            self.assertEqual(json.loads((destination / 'badge.json').read_text())['message'], '36.7%')
            for output in destination.iterdir():
                text = output.read_text(encoding='utf-8')
                self.assertNotIn('private', text)
                self.assertNotIn('C:/Users', text)
            self.assertIn('36.7%', (destination / 'badge.svg').read_text())
            self.assertIn('a' * 12, (destination / 'index.html').read_text(encoding='utf-8'))

    def test_missing_or_invalid_counts_fail_instead_of_publishing_zero(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            for covered, total, package in [(0, 0, 'RasConsole.Core'), (31, 30, 'RasConsole.Core'),
                                             (-1, 30, 'RasConsole.Core'), (11, 30, 'RasConsole.Tests')]:
                with self.subTest(covered=covered, total=total, package=package):
                    with self.assertRaises(ValueError):
                        coverage_summary.summarize(self.report(root, covered, total, package))

    def test_invalid_commit_cannot_be_inserted_into_public_html(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            with self.assertRaises(ValueError):
                coverage_summary.publish(self.report(root), root / 'public', '<script>')


if __name__ == '__main__':
    unittest.main()
