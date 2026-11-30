"""New, offline teaching adapter; this is not a portfolio accounting engine.

Trade statistics cover supplied, completed long trades only. Unit values are
preserved for inspection, never interpreted as shares or an equity multiplier.
Costs are explicit teaching assumptions, not a statement of current tax law.
"""

from pathlib import Path
from types import ModuleType
import json
import warnings

import numpy as np
import pandas as pd

TRADE_FIELDS = (
    "product", "bs", "order_time", "order_price", "cover_time", "cover_price", "order_unit"
)
BUY_COMMISSION = 0.001425
SELL_COMMISSION = 0.001425
TEACHING_SELL_TAX = {"ETF": 0.001, "Stock": 0.003}
BREAK_EVEN_TOLERANCE = 1e-12
MAX_CHART_BARS = 240


def _trade_frame(trade):
    """Keep original columns and add the book's named aliases, without new rows."""
    frame = pd.DataFrame() if trade is None else trade.copy(deep=True)
    if not isinstance(frame, pd.DataFrame):
        raise TypeError("trade must be a pandas DataFrame")
    if not all(field in frame.columns for field in TRADE_FIELDS):
        if len(frame.columns) == 7:
            for position, field in enumerate(TRADE_FIELDS):
                frame[field] = frame.iloc[:, position]
        elif frame.empty:
            for field in TRADE_FIELDS:
                frame[field] = pd.Series(index=frame.index, dtype="object")
        else:
            raise ValueError("Expected seven trade columns or the named trade schema")
    if frame.empty:
        return frame
    for field in ("order_time", "cover_time"):
        frame[field] = pd.to_datetime(frame[field], errors="raise")
        if frame[field].isna().any():
            raise ValueError("Trade timestamps cannot be missing")
    for field in ("order_price", "cover_price"):
        frame[field] = pd.to_numeric(frame[field], errors="raise")
        if not np.isfinite(frame[field].to_numpy(dtype=float)).all() or (frame[field] <= 0).any():
            raise ValueError("Trade prices must be finite and positive")
    if (frame["cover_time"] < frame["order_time"]).any():
        raise ValueError("An exit cannot precede its entry")
    if not frame["bs"].astype(str).str.lower().isin({"buy", "long"}).all():
        raise ValueError("This teaching adapter supports completed long trades only")
    return frame.sort_values("cover_time", kind="stable").reset_index(drop=True)


def _aligned_indicator(values, original_index, visible_index):
    if isinstance(values, pd.DataFrame):
        return [
            (str(column), _aligned_indicator(values[column], original_index, visible_index)[0][1])
            for column in values.columns
        ]
    if isinstance(values, pd.Series) and isinstance(values.index, pd.DatetimeIndex):
        if values.index.has_duplicates:
            raise ValueError("Indicator date index must be unique")
        series = pd.to_numeric(values, errors="coerce").reindex(visible_index)
    else:
        array = np.asarray(values)
        if array.ndim != 1:
            raise ValueError("An indicator must be one-dimensional")
        if len(array) == len(original_index):
            series = pd.Series(pd.to_numeric(array, errors="coerce"), index=original_index).reindex(visible_index)
        elif len(array) == len(visible_index):
            series = pd.Series(pd.to_numeric(array, errors="coerce"), index=visible_index)
        else:
            raise ValueError("Indicator length does not match chart data")
    return [(getattr(values, "name", None), series)]


class _LabBacktest:
    def __init__(self, output_dir, events):
        self.output_dir = Path(output_dir).resolve()
        self.output_dir.mkdir(parents=True, exist_ok=True)
        self.events = events
        self.chart_number = 0
        self.performance_number = 0

    def event(self, kind, **details):
        self.events.append({"kind": kind, "type": kind, **details})

    def save_figure(self, figure, filename):
        import matplotlib.pyplot as plt

        destination = self.output_dir / filename
        try:
            with warnings.catch_warnings(record=True) as caught:
                warnings.simplefilter("always")
                figure.savefig(destination, dpi=140, bbox_inches="tight")
            for message in sorted({str(item.message) for item in caught}):
                self.event("plot_warning", file=filename, message=message)
        finally:
            plt.close(figure)
        return destination

    def chart_trade(self, data, trade=None, addp=None, v_enable=True):
        import matplotlib.pyplot as plt
        from matplotlib.patches import Rectangle

        if not isinstance(data, pd.DataFrame):
            raise TypeError("Chart data must be a pandas DataFrame")
        if data.empty:
            self.event("chart_skipped", reason="empty_data")
            return None
        original_index = data.index
        if original_index.has_duplicates:
            raise ValueError("Chart date index must be unique")
        full = data.copy(deep=True).sort_index()
        frame = full.tail(MAX_CHART_BARS)
        columns = {str(column).lower(): column for column in frame.columns}
        is_price = all(field in columns for field in ("open", "high", "low", "close"))
        styles = [] if addp is None else ([addp] if isinstance(addp, dict) else list(addp))
        indicators = []
        for number, style in enumerate(styles, start=1):
            if not isinstance(style, dict) or "data" not in style:
                self.event("skipped_indicator", indicator=number, reason="unsupported_addplot")
                continue
            try:
                aligned = _aligned_indicator(style["data"], original_index, frame.index)
            except (TypeError, ValueError) as error:
                self.event("skipped_indicator", indicator=number, reason=str(error))
                continue
            for name, values in aligned:
                finite = np.isfinite(values.to_numpy(dtype=float))
                if not finite.any():
                    self.event("skipped_indicator", indicator=number, name=None if name is None else str(name),
                               reason="no_finite_values_in_visible_window")
                    continue
                indicators.append((number, style, values))

        volume_enabled = bool(v_enable and is_price and "volume" in columns)
        panel_ids = {0} | {int(style.get("panel", 0)) for _, style, _ in indicators}
        if volume_enabled:
            panel_ids.add(1)
        panel_ids = sorted(panel_ids)
        figure, axes_array = plt.subplots(len(panel_ids), 1, sharex=True, squeeze=False,
            figsize=(12, 4 + 1.8 * (len(panel_ids) - 1)),
            gridspec_kw={"height_ratios": [3] + [1] * (len(panel_ids) - 1)})
        axes = {panel: axes_array[position, 0] for position, panel in enumerate(panel_ids)}
        axis = axes[0]
        x = np.arange(len(frame))
        base_series_plotted = 0
        if is_price:
            skipped = 0
            prices = frame[[columns[name] for name in ("open", "high", "low", "close")]]
            for position, row in enumerate(prices.itertuples(index=False, name=None)):
                opened, high, low, closed = (float(value) for value in row)
                if not np.isfinite([opened, high, low, closed]).all() or min(row) <= 0:
                    skipped += 1
                    continue
                base_series_plotted += 1
                color = "#b63242" if closed >= opened else "#15836d"
                axis.vlines(position, low, high, color=color, linewidth=0.8)
                if closed == opened:
                    axis.hlines(opened, position - .3, position + .3, color=color)
                else:
                    axis.add_patch(Rectangle((position - .3, min(opened, closed)), .6,
                                             abs(closed - opened), facecolor=color, edgecolor=color))
            if skipped:
                self.event("chart_warning", reason="non_finite_or_nonpositive_price_bars", count=skipped)
            axis.set_ylabel("Price")
        else:
            numeric = frame.select_dtypes(include="number")
            for number, column in enumerate(numeric.columns[:3], start=1):
                series = pd.to_numeric(numeric[column], errors="coerce").to_numpy(dtype=float)
                if np.isfinite(series).any():
                    axis.plot(x, series, label=f"Data {number}")
                    base_series_plotted += 1
                else:
                    self.event("skipped_indicator", name=str(column), reason="all_nan_base_series")
            self.event("chart_notice", reason="non_ohlc_data_line_chart", base_series_plotted=base_series_plotted)
            axis.set_ylabel("Value")
        if not base_series_plotted and not indicators:
            plt.close(figure)
            self.event("chart_skipped", reason="no_finite_plot_data")
            return None
        if volume_enabled:
            volume = pd.to_numeric(frame[columns["volume"]], errors="coerce").to_numpy(dtype=float)
            finite = np.isfinite(volume)
            axes[1].bar(x[finite], volume[finite], color="#859bb0", width=.7)
            axes[1].set_ylabel("Volume")
        for number, style, values in indicators:
            target = axes[int(style.get("panel", 0))]
            if style.get("secondary_y") is True:
                target = target.twinx()
            array = values.to_numpy(dtype=float)
            finite = np.isfinite(array)
            color = style.get("color") if isinstance(style.get("color"), str) else None
            kind = style.get("type", "line")
            if kind == "bar":
                target.bar(x[finite], array[finite], width=.7, color=color, label=f"Indicator {number}")
            elif kind == "scatter":
                target.scatter(x[finite], array[finite], marker=style.get("marker") or "o",
                               color=color, s=18, label=f"Indicator {number}")
            else:
                target.plot(x, array, color=color, linewidth=1, label=f"Indicator {number}")

        trades = _trade_frame(trade)
        markers = {"entries": [], "exits": []}
        for time_field, price_field, key, marker, color in (
            ("order_time", "order_price", "entries", "^", "#db7820"),
            ("cover_time", "cover_price", "exits", "v", "#3268a8"),
        ):
            for _, row in trades.iterrows():
                timestamp = row[time_field]
                if timestamp not in frame.index:
                    continue
                position = int(frame.index.get_loc(timestamp))
                price = float(row[price_field])
                axis.scatter(position, price, marker=marker, color=color, s=42, zorder=5)
                markers[key].append({"time": timestamp.isoformat(), "price": price})
        for target in axes.values():
            target.grid(alpha=.18)
            handles, labels = target.get_legend_handles_labels()
            if handles:
                target.legend(handles, labels, loc="best", fontsize=8)
        ticks = np.unique(np.linspace(0, len(frame) - 1, min(7, len(frame)), dtype=int))
        labels = [value.strftime("%Y-%m-%d") if hasattr(value, "strftime") else str(value)
                  for value in frame.index[ticks]]
        axes_array[-1, 0].set_xticks(ticks, labels, rotation=20)
        axis.set_xlim(-1, len(frame))
        axis.set_title(f"Data preview: latest {len(frame)} of {len(full)} bars")
        figure.tight_layout()
        self.chart_number += 1
        filename = f"chart-{self.chart_number:03d}.png"
        destination = self.save_figure(figure, filename)
        self.event("chart", chart_type="price" if is_price else "non_price", file=filename,
                   path=str(destination), total_bars=len(full), plotted_bars=len(frame),
                   visible_start=str(frame.index[0]), visible_end=str(frame.index[-1]),
                   closed_trade_count=len(trades), visible_entry_points=markers["entries"],
                   visible_exit_points=markers["exits"], scope="preview_only_not_a_fulfilled_order_ledger")
        return destination

    def chart_candle(self, data, addp=None):
        return self.chart_trade(data, addp=addp)

    def performance(self, trade=None, prodtype="ETF"):
        import matplotlib.pyplot as plt

        if prodtype not in TEACHING_SELL_TAX:
            raise ValueError("Supported teaching product types are ETF and Stock")
        frame = _trade_frame(trade)
        sell_tax = TEACHING_SELL_TAX[prodtype]
        if frame.empty:
            frame["gross_return"] = pd.Series(index=frame.index, dtype="float64")
            frame["ret"] = pd.Series(index=frame.index, dtype="float64")
        else:
            frame["gross_return"] = frame["cover_price"] / frame["order_price"] - 1
            frame["ret"] = (
                frame["cover_price"] * (1 - SELL_COMMISSION - sell_tax)
                / (frame["order_price"] * (1 + BUY_COMMISSION)) - 1
            )
            frame.loc[frame["ret"].abs() <= BREAK_EVEN_TOLERANCE, "ret"] = 0.0
        count = len(frame)
        gains = frame.loc[frame["ret"] > 0, "ret"]
        losses = frame.loc[frame["ret"] < 0, "ret"]
        break_even = int((frame["ret"] == 0).sum())
        loss_total = float(-losses.sum())
        if count == 0:
            factor_status = "undefined_no_trades"
        elif loss_total == 0 and len(gains) == 0:
            factor_status = "undefined_only_break_even"
        elif loss_total == 0:
            factor_status = "undefined_no_losses"
        else:
            factor_status = "defined"
        stats = {
            "scope": "closed_trades_only", "trades": count, "trade_count": count,
            "wins": len(gains), "losses": len(losses), "break_even": break_even,
            "win_rate": float(len(gains) / count) if count else None,
            "mean_net_return": float(frame["ret"].mean()) if count else None,
            "average_net_return": float(frame["ret"].mean()) if count else None,
            "profit_factor": float(gains.sum() / loss_total) if loss_total else None,
            "profit_factor_status": factor_status,
            "profit_factor_basis": "sum_of_trade_return_rates_not_cash_pnl",
            "order_unit_used_as_capital_multiplier": False,
            "buy_commission": BUY_COMMISSION, "sell_commission": SELL_COMMISSION,
            "sell_tax": sell_tax, "cost_assumption": "teaching_only_not_current_tax_advice",
            "break_even_tolerance": BREAK_EVEN_TOLERANCE,
        }
        frame.attrs["closed_trade_stats"] = stats
        self.performance_number += 1
        filename = f"closed-trades-{self.performance_number:03d}.csv"
        destination = self.output_dir / filename
        frame[list(TRADE_FIELDS) + ["gross_return", "ret"]].to_csv(destination, index=False)
        self.event("performance", product_type=prodtype, closed_trade_stats=stats,
                   file=filename, path=str(destination), final_position_policy="not_inferred_or_closed")
        print("Closed-trade statistics (teaching costs): " + json.dumps(stats, allow_nan=False))
        if count:
            figure, axis = plt.subplots(figsize=(10, 4))
            returns = frame["ret"].to_numpy(dtype=float)
            axis.bar(np.arange(1, count + 1), returns * 100,
                     color=["#15836d" if value > 0 else "#b63242" for value in returns])
            axis.axhline(0, color="#555555", linewidth=.7)
            axis.set(xlabel="Completed trade number", ylabel="Net return per trade (%)",
                     title="Completed trades only - not account equity or drawdown")
            figure.tight_layout()
            plot_name = f"closed-returns-{self.performance_number:03d}.png"
            plot = self.save_figure(figure, plot_name)
            self.event("chart", chart_type="closed_trade_return_bars", file=plot_name,
                       path=str(plot), trade_count=count, scope="not_account_equity_or_drawdown")
        return frame

    def line_print(self, msg):
        message = str(msg)
        self.event("notification", message=message, external_send=False)
        print("[offline notification] " + message)


def build_backtest_module(output_dir, events):
    """Return the legacy import surface, with all outputs confined to output_dir.

    ``events`` is a caller-owned list of JSON-serializable dictionaries. No
    notification library, network connection, GUI, account ledger or liquidation
    is created. A figure's ``file`` is relative to output_dir; ``path`` is absolute.
    """
    import matplotlib

    matplotlib.use("Agg", force=True)
    lab = _LabBacktest(output_dir, events)
    module = ModuleType("BackTest")
    module.ChartCandle = lab.chart_candle
    module.ChartTrade = lab.chart_trade
    module.Performance = lab.performance
    module.line_print = lab.line_print
    module.__file__ = __file__
    return module
