"""Small local-only adapter checks; no original exercise or HTTP is executed."""
import importlib.util
import json
import os
from pathlib import Path
import shutil
import socket
import sys
import tempfile
import unittest
from unittest.mock import patch

import pandas as pd

sys.dont_write_bytecode = True
WORKSHOP_ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('lab_data', WORKSHOP_ROOT / 'lab_data.py')
lab = importlib.util.module_from_spec(spec)
spec.loader.exec_module(lab)
book_setting = os.environ.get('QUANT_BOOK_DIR', '').strip()
BOOK = Path(book_setting).expanduser().resolve() if book_setting else None


@unittest.skipUnless(
    BOOK is not None and (BOOK / 'Data.py').is_file(),
    'Data tests skipped: set QUANT_BOOK_DIR to your trusted book directory containing Data.py',
)
class AdapterTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='quant-adapter-test-')
        self.addCleanup(self.temp.cleanup)
        self.book = Path(self.temp.name)
        self.cache = self.book / 'data'
        self.cache.mkdir()
        shutil.copyfile(BOOK / 'Data.py', self.book / 'Data.py')
        self.events = []
        self.net = patch.object(socket.socket, 'connect', side_effect=AssertionError('No HTTP allowed in adapter tests'))
        self.net.start()
        self.addCleanup(self.net.stop)
        self.module = lab.build_data_module(self.book, self.events)

    def price(self, start='2024-01-01', end='2024-01-05', **changes):
        data = pd.DataFrame({'Date': ['2024-01-02', '2024-01-03', '2024-01-04'],
                             'open': [10., 11., 12.], 'high': [12., 13., 14.],
                             'low': [9., 10., 11.], 'close': [11., 12., 13.],
                             'adj close': [5., 6., 7.], 'volume': [100, 200, 300]})
        for key, value in changes.items():
            data[key] = value
        path = self.cache / f'YF_0050_{start}_{end}_stock_daily_adj.csv'
        data.to_csv(path, index=False)
        return path

    def last_price_event(self):
        return [x for x in self.events if x['kind'] == 'price_snapshot'][-1]

    def test_exact_and_half_open_interval_keep_raw_price(self):
        self.price(end='2024-01-04')
        data = self.module.getData('0050', '2024-01-01', '2024-01-04')
        self.assertEqual(list(data.close), [11., 12.])
        self.assertEqual(self.last_price_event()['selection'], 'exact')
        self.assertIn('adjustment provenance unknown', self.last_price_event()['price_basis'])

    def test_covering_file_is_cropped_without_stitching(self):
        self.price()
        data = self.module.getData('0050', '2024-01-03', '2024-01-05')
        self.assertEqual(len(data), 2)
        self.assertIn('one covering', self.last_price_event()['selection'])

    def test_exact_has_priority_over_other_vintage(self):
        self.price()
        self.price(start='2023-01-01', end='2025-01-01', close=[10., 11., 12.])
        data = self.module.getData('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(data.close.iloc[0], 11.)

    def test_two_partial_files_never_become_one_history(self):
        self.price(start='2024-01-01', end='2024-01-03')
        self.price(start='2024-01-03', end='2024-01-05')
        with self.assertRaises(lab.MissingSnapshot):
            self.module.getData('0050', '2024-01-01', '2024-01-05')

    def test_missing_cache_is_error_without_finmind_download(self):
        with self.assertRaises(lab.MissingSnapshot):
            self.module.getFMMonthRevenue('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(list(self.cache.iterdir()), [])

    def test_zero_open_and_zero_volume_excluded_without_cache_write(self):
        path = self.price(open=[0., 11., 12.], volume=[100, 0, 300])
        before = path.read_bytes()
        data = self.module.getData('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(len(data), 1)
        event = self.last_price_event()
        self.assertEqual((event['raw_rows'], event['dropped_invalid_ohlc'], event['dropped_zero_volume']), (3, 1, 1))
        self.assertEqual(event['excluded_dates'], ['2024-01-02', '2024-01-03'])
        self.assertEqual(before, path.read_bytes())
        json.dumps(self.events, allow_nan=False)

    def test_nonfinite_and_bad_ohlc_are_explicitly_excluded(self):
        self.price(high=[float('inf'), 10., 14.])
        data = self.module.getData('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(len(data), 1)
        self.assertEqual(self.last_price_event()['dropped_invalid_ohlc'], 2)

    def test_missing_volume_is_schema_error_not_invented(self):
        path = self.price()
        data = pd.read_csv(path).drop(columns='volume')
        data.to_csv(path, index=False)
        with self.assertRaisesRegex(lab.InvalidSnapshot, 'volume'):
            self.module.getData('0050', '2024-01-01', '2024-01-05')

    def test_duplicate_dates_fail_without_choosing_a_row(self):
        self.price(Date=['2024-01-02', '2024-01-02', '2024-01-04'])
        with self.assertRaisesRegex(lab.InvalidSnapshot, 'duplicate dates'):
            self.module.getData('0050', '2024-01-01', '2024-01-05')

    def test_unsorted_dates_fail_without_silent_sort(self):
        self.price(Date=['2024-01-03', '2024-01-02', '2024-01-04'])
        with self.assertRaisesRegex(lab.InvalidSnapshot, 'sorted'):
            self.module.getData('0050', '2024-01-01', '2024-01-05')

    def test_all_invalid_rows_fail_with_provenance(self):
        self.price(volume=[0, 0, 0])
        with self.assertRaisesRegex(lab.InvalidSnapshot, 'all requested rows'):
            self.module.getData('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(self.last_price_event()['output_rows'], 0)

    def test_missing_observations_after_crop_fail(self):
        self.price()
        with self.assertRaisesRegex(lab.InvalidSnapshot, 'no observations'):
            self.module.getData('0050', '2024-01-01', '2024-01-02')

    def test_revenue_overrun_is_retained_and_exposed_not_faked(self):
        path = self.cache / '0050_2024-01-01_2024-01-05_taiwan_stock_month_revenue.csv'
        pd.DataFrame({'date': ['2024-01-01', '2024-02-01'], 'revenue': [10, 20],
                      'revenue_month': [12, 1], 'revenue_year': [2023, 2024]}).to_csv(path, index=False)
        data = self.module.getFMMonthRevenue('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(len(data), 2)
        self.assertNotIn('available_at', data.columns)
        self.assertTrue(self.events[-1]['legacy_range_not_clipped'])
        self.assertIsNone(self.events[-1]['available_at'])

    def test_original_aggregation_uses_adapter_and_keeps_frequency_warning(self):
        self.price()
        path = self.cache / '0050_2024-01-01_2024-01-05_taiwan_stock_month_revenue.csv'
        pd.DataFrame({'date': ['2024-01-01', '2024-01-04'], 'revenue': [10, 20],
                      'revenue_month': [12, 1], 'revenue_year': [2023, 2024]}).to_csv(path, index=False)
        data = self.module.getFMPriceAndRevenue('0050', '2024-01-01', '2024-01-05')
        self.assertEqual(len(data), 1)
        self.assertEqual(data.open.iloc[0], 10.)
        self.assertEqual(data.index[0], pd.Timestamp('2024-01-04'))
        self.assertEqual(self.events[-1]['kind'], 'legacy_aggregation')
        self.assertIn('not daily', self.events[-1]['row_frequency'])


if __name__ == '__main__':
    unittest.main(verbosity=2)
