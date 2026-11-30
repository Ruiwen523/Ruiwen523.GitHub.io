"""Synthetic regression tests for the newly written offline teaching adapter."""

from contextlib import redirect_stdout
from pathlib import Path
import atexit
import ast
import io
import json
import os
import sys
import tempfile
import unittest

sys.dont_write_bytecode = True
WORKSHOP_ROOT = Path(__file__).resolve().parents[1]
_mpl_config = tempfile.TemporaryDirectory(prefix="quant-test-mplconfig-")
atexit.register(_mpl_config.cleanup)
os.environ.setdefault("MPLCONFIGDIR", _mpl_config.name)
sys.path.insert(0, str(WORKSHOP_ROOT))

import numpy as np
import pandas as pd

from lab_backtest import (
    BUY_COMMISSION, SELL_COMMISSION, TEACHING_SELL_TAX,
    build_backtest_module,
)


def trade_rows(prices, units=None):
    units = [1] * len(prices) if units is None else units
    return pd.DataFrame([
        ["synthetic", "Buy", pd.Timestamp("2024-01-02") + pd.Timedelta(days=i * 3),
         entry, pd.Timestamp("2024-01-03") + pd.Timedelta(days=i * 3), exit_, units[i]]
        for i, (entry, exit_) in enumerate(prices)
    ], columns=range(7))


def price_data(size=10):
    return pd.DataFrame({
        "open": np.full(size, 100.0), "high": np.full(size, 102.0),
        "low": np.full(size, 98.0), "close": np.full(size, 100.2),
        "volume": np.full(size, 1000.0),
    }, index=pd.date_range("2024-01-01", periods=size))


class BacktestAdapterTests(unittest.TestCase):
    def setUp(self):
        self.events = []
        self.temp = tempfile.TemporaryDirectory(prefix="quant-backtest-test-")
        self.addCleanup(self.temp.cleanup)
        self.output = Path(self.temp.name)
        self.module = build_backtest_module(self.output, self.events)

    def performance(self, trade, prodtype="ETF"):
        with redirect_stdout(io.StringIO()):
            return self.module.Performance(trade, prodtype)

    def tearDown(self):
        # Every recorded event must remain report-serializable, including zero trades.
        json.dumps(self.events, allow_nan=False)

    def test_source_parses_without_creating_bytecode(self):
        source = WORKSHOP_ROOT / "lab_backtest.py"
        ast.parse(source.read_text(encoding="utf-8"))

    def test_etf_cashflows_and_units_are_not_capital_multipliers(self):
        result = self.performance(trade_rows([(100, 110), (100, 110)], [1, 3]))
        expected = 109.73325 / 100.1425 - 1
        np.testing.assert_allclose(result["ret"], [expected, expected], rtol=1e-12)
        self.assertEqual(result["order_unit"].tolist(), [1, 3])
        stats = result.attrs["closed_trade_stats"]
        self.assertEqual(stats["trades"], 2)
        self.assertAlmostEqual(stats["mean_net_return"], expected)
        self.assertFalse(stats["order_unit_used_as_capital_multiplier"])

    def test_stock_sell_tax_changes_only_explicit_assumption(self):
        result = self.performance(trade_rows([(100, 110)]), "Stock")
        expected = 109.51325 / 100.1425 - 1
        self.assertAlmostEqual(result.loc[0, "ret"], expected, places=12)
        self.assertEqual(result.attrs["closed_trade_stats"]["sell_tax"], .003)

    def test_zero_trades_still_returns_schema_and_csv(self):
        result = self.performance(pd.DataFrame())
        self.assertTrue(result.empty)
        self.assertIn("ret", result.columns)
        stats = result.attrs["closed_trade_stats"]
        self.assertEqual(stats["trades"], 0)
        self.assertIsNone(stats["win_rate"])
        self.assertIsNone(stats["mean_net_return"])
        self.assertIsNone(stats["profit_factor"])
        self.assertEqual(stats["profit_factor_status"], "undefined_no_trades")
        event = next(e for e in self.events if e["kind"] == "performance")
        self.assertTrue(Path(event["path"]).is_file())
        self.assertEqual(len(pd.read_csv(event["path"])), 0)

    def test_all_wins_has_undefined_profit_factor_without_infinity(self):
        result = self.performance(trade_rows([(100, 110), (100, 120)]))
        stats = result.attrs["closed_trade_stats"]
        self.assertEqual((stats["wins"], stats["losses"], stats["win_rate"]), (2, 0, 1.0))
        self.assertIsNone(stats["profit_factor"])
        self.assertEqual(stats["profit_factor_status"], "undefined_no_losses")

    def test_all_losses_includes_flat_gross_trade_after_costs(self):
        result = self.performance(trade_rows([(100, 90), (100, 100)]))
        stats = result.attrs["closed_trade_stats"]
        self.assertEqual((stats["wins"], stats["losses"], stats["break_even"]), (0, 2, 0))
        self.assertEqual(stats["profit_factor"], 0.0)
        self.assertEqual(stats["profit_factor_status"], "defined")

    def test_exact_net_break_even_is_neither_win_nor_loss(self):
        exit_price = 100 * (1 + BUY_COMMISSION) / (1 - SELL_COMMISSION - TEACHING_SELL_TAX["ETF"])
        result = self.performance(trade_rows([(100, exit_price)]))
        stats = result.attrs["closed_trade_stats"]
        self.assertEqual((stats["wins"], stats["losses"], stats["break_even"]), (0, 0, 1))
        self.assertEqual(result.loc[0, "ret"], 0.0)
        self.assertEqual(stats["profit_factor_status"], "undefined_only_break_even")

    def test_mixed_profit_factor_uses_return_rates_not_cash_pnl(self):
        result = self.performance(trade_rows([(100, 110), (200, 180)]))
        expected = result.loc[result.ret > 0, "ret"].sum() / -result.loc[result.ret < 0, "ret"].sum()
        self.assertAlmostEqual(result.attrs["closed_trade_stats"]["profit_factor"], expected)
        self.assertEqual(result.attrs["closed_trade_stats"]["profit_factor_basis"],
                         "sum_of_trade_return_rates_not_cash_pnl")

    def test_preserves_input_and_legacy_columns_without_inventing_equity(self):
        original = trade_rows([(100, 110)])
        saved = original.copy(deep=True)
        result = self.performance(original)
        pd.testing.assert_frame_equal(original, saved)
        self.assertTrue(set(range(7)).issubset(result.columns))
        self.assertNotIn("acc_ret", result.columns)
        self.assertNotIn("MDD", result.columns)

    def test_rejects_nonpositive_prices_and_short_trade(self):
        with self.assertRaises(ValueError):
            self.performance(trade_rows([(0, 110)]))
        short = trade_rows([(100, 110)])
        short.loc[0, 1] = "Sell"
        with self.assertRaises(ValueError):
            self.performance(short)

    def test_same_price_trades_on_different_dates_keep_all_markers(self):
        data = price_data()
        trade = pd.DataFrame([
            ["fixture", "Buy", data.index[1], 100, data.index[3], 100.5, 1],
            ["fixture", "Buy", data.index[5], 100, data.index[7], 100.5, 1],
        ])
        destination = self.module.ChartTrade(data, trade)
        self.assertTrue(destination.is_file())
        event = next(e for e in self.events if e["kind"] == "chart")
        self.assertEqual(len(event["visible_entry_points"]), 2)
        self.assertEqual(len(event["visible_exit_points"]), 2)
        self.assertNotEqual(event["visible_entry_points"][0]["time"], event["visible_entry_points"][1]["time"])

    def test_chart_crop_does_not_crop_performance_history(self):
        data = price_data(300)
        trade = pd.DataFrame([
            ["fixture", "Buy", data.index[1], 100, data.index[3], 110, 1],
            ["fixture", "Buy", data.index[295], 100, data.index[298], 110, 1],
        ])
        self.module.ChartTrade(data, trade)
        result = self.performance(trade)
        event = next(e for e in self.events if e["kind"] == "chart" and e["chart_type"] == "price")
        self.assertEqual(event["plotted_bars"], 240)
        self.assertEqual(len(event["visible_entry_points"]), 1)
        self.assertEqual(event["closed_trade_count"], 2)
        self.assertEqual(result.attrs["closed_trade_stats"]["trades"], 2)

    def test_nan_nonprice_data_is_explicitly_skipped(self):
        data = pd.DataFrame({"indicator": [np.nan] * 10}, index=price_data().index)
        destination = self.module.ChartCandle(data, addp=[{"data": data["indicator"]}])
        self.assertIsNone(destination)
        self.assertTrue(any(e["kind"] == "skipped_indicator" for e in self.events))
        self.assertTrue(any(e["kind"] == "chart_skipped" and e["reason"] == "no_finite_plot_data" for e in self.events))

    def test_partial_nan_indicator_stays_aligned_and_line_print_is_offline(self):
        data = price_data()
        indicator = pd.Series([np.nan] * 3 + [100.0] * 7, index=data.index)
        destination = self.module.ChartCandle(data, addp=[{"data": indicator, "panel": 2}])
        self.assertTrue(destination.is_file())
        with redirect_stdout(io.StringIO()):
            self.module.line_print("synthetic result")
        event = next(e for e in self.events if e["kind"] == "notification")
        self.assertEqual(event["message"], "synthetic result")
        self.assertFalse(event["external_send"])


if __name__ == "__main__":
    unittest.main(verbosity=2)
