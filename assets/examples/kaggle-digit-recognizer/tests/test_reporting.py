"""A report must never pair an old prediction with a different source image."""
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from reporting import make_figures, require_matching_source


class ReportProvenanceTests(unittest.TestCase):
    def test_different_source_stops_before_any_plot_is_created(self):
        expected = {'train.csv': {'sha256':'original', 'bytes':100}}
        changed = {'train.csv': {'sha256':'reordered', 'bytes':100}}
        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary)
            with patch('data.load_data', return_value={'audit': {'files':changed}}):
                with self.assertRaisesRegex(ValueError, 'SHA256'):
                    make_figures(output/'input', output, {'data': {'files':expected}})
            self.assertEqual(list(output.iterdir()), [])

    def test_missing_provenance_is_rejected_and_matching_manifest_is_accepted(self):
        with self.assertRaisesRegex(ValueError, 'SHA256'):
            require_matching_source({'audit': {}}, {'data': {}})
        files = {'train.csv': {'sha256':'verified', 'bytes':100}}
        require_matching_source({'audit': {'files':files}}, {'data': {'files':files}})


if __name__ == '__main__':
    unittest.main()
