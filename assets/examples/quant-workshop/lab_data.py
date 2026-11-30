"""Read-only adapters for separately supplied book CSV snapshots.

This keeps the book's aggregation/strategy logic, including its unresolved
publication-time risks. It is a cleaned teaching replay, not a point-in-time
dataset or a reproduction of the unmodified book's numerical results.
"""
from __future__ import annotations

import builtins
import functools
import hashlib
from pathlib import Path
import re
from types import ModuleType
import warnings

import numpy as np
import pandas as pd


PRICE_BASIS = 'supplied CSV OHLC; adjustment provenance unknown; dividends/splits not modeled'
ROW_POLICY = 'exclude invalid OHLC/non-finite/negative-volume and zero-volume rows; never impute prices'
TIMING_RISK = 'legacy date labels are not verified published_at/available_at; lookahead risk remains'


class MissingSnapshot(FileNotFoundError):
    """No permitted local snapshot exists; downloading is never a fallback."""


class InvalidSnapshot(ValueError):
    """A snapshot cannot be interpreted without guessing its schema or identity."""


class _OfflineClient:
    def __getattr__(self, name):
        raise MissingSnapshot(f'Offline replay: live data method {name!r} is disabled')


def _offline_import(name, globals=None, locals=None, fromlist=(), level=0):
    # Only the imported legacy module sees these inert dependencies. Its source
    # remains unchanged; no FinMind client or Yahoo downloader is initialized.
    if name == 'FinMind.data':
        dependency = ModuleType(name)
        dependency.DataLoader = _OfflineClient
        return dependency
    if name == 'yfinance':
        dependency = ModuleType(name)
        dependency.download = _OfflineClient().__getattr__
        return dependency
    return builtins.__import__(name, globals, locals, fromlist, level)


def _sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def _date(value):
    value = str(value)
    if not re.fullmatch(r'\d{4}-\d{2}-\d{2}', value):
        raise ValueError(f'Expected YYYY-MM-DD, got {value!r}')
    stamp = pd.Timestamp(value)
    return stamp


def _product(prod):
    prod = str(prod)
    if not re.fullmatch(r'[A-Za-z0-9]+', prod):
        raise ValueError(f'Invalid stock identifier: {prod!r}')
    return prod


def _range_info(frame):
    return {'start': frame.index.min().isoformat(), 'end': frame.index.max().isoformat()}


def _dates(frame, column, path, unique):
    if frame.empty:
        raise InvalidSnapshot(f'{path.name}: snapshot is empty')
    if column not in frame:
        raise InvalidSnapshot(f'{path.name}: missing date column {column!r}')
    try:
        dates = pd.to_datetime(frame[column], errors='raise')
    except (ValueError, TypeError) as error:
        raise InvalidSnapshot(f'{path.name}: invalid date values') from error
    if dates.isna().any() or dates.dt.tz is not None:
        raise InvalidSnapshot(f'{path.name}: null or timezone-aware dates are unsupported')
    if not dates.is_monotonic_increasing:
        raise InvalidSnapshot(f'{path.name}: dates must already be sorted; no automatic reordering')
    if unique and dates.duplicated().any():
        raise InvalidSnapshot(f'{path.name}: duplicate dates; cannot choose a correct row')
    return pd.DatetimeIndex(dates, name=column)


def build_data_module(book_dir, events):
    """Return a module suitable for ``sys.modules['Data']``.

    ``book_dir`` is a separately supplied, trusted original book directory. All
    reads stay in its data directory. No source, cache, or metadata is written.
    ``events`` receives JSON-serializable provenance and explicit risk labels.
    """
    book = Path(book_dir).expanduser().resolve()
    source = book / 'Data.py'
    cache = book / 'data'
    if not source.is_file() or not cache.is_dir():
        raise MissingSnapshot(f'Expected original Data.py and data/ in {book}')

    legacy = ModuleType('Data')
    legacy.__file__ = str(source)
    legacy.__builtins__ = dict(vars(builtins), __import__=_offline_import)
    # The book globally ignores warnings. Confine that side effect to loading.
    with warnings.catch_warnings():
        exec(compile(source.read_text(encoding='utf-8-sig'), str(source), 'exec'), legacy.__dict__)
    legacy.datapath = str(cache)
    legacy.FM = _OfflineClient()
    legacy.MissingSnapshot = MissingSnapshot
    legacy.InvalidSnapshot = InvalidSnapshot
    events.append({'kind': 'data_adapter', 'source_file': str(source), 'source_sha256': _sha(source),
                   'cache_dir': str(cache), 'mode': 'local snapshots only',
                   'timing_risk': TIMING_RISK, 'row_policy': ROW_POLICY, 'price_basis': PRICE_BASIS})

    def get_data(prod, st, en):
        prod = _product(prod)
        start, end = _date(st), _date(en)
        if start >= end:
            raise ValueError('Price range must have start < end; end is exclusive')
        exact = cache / f'YF_{prod}_{st}_{en}_stock_daily_adj.csv'
        selected = exact if exact.is_file() else None
        declared_start, declared_end = start, end
        if selected is None:
            candidates = []
            pattern = re.compile(rf'YF_{re.escape(prod)}_(\d{{4}}-\d{{2}}-\d{{2}})_(\d{{4}}-\d{{2}}-\d{{2}})_stock_daily_adj\.csv')
            for path in cache.glob(f'YF_{prod}_*_stock_daily_adj.csv'):
                match = pattern.fullmatch(path.name)
                if match:
                    a, b = map(_date, match.groups())
                    if a <= start and b >= end:
                        candidates.append(((b - a).days, path.name, path, a, b))
            if candidates:
                _, _, selected, declared_start, declared_end = min(candidates)
        if selected is None:
            events.append({'kind': 'missing_snapshot', 'prod': prod, 'start': str(st),
                           'end_exclusive': str(en), 'expected_file': exact.name,
                           'reason': 'no single covering local price snapshot'})
            raise MissingSnapshot(f'No single YF snapshot covers {prod} [{st}, {en}); expected {exact.name}. Network fallback disabled.')

        frame = pd.read_csv(selected)
        missing = set(['Date', 'open', 'high', 'low', 'close', 'volume']) - set(frame.columns)
        if missing:
            raise InvalidSnapshot(f'{selected.name}: missing required columns {sorted(missing)}')
        frame.index = _dates(frame, 'Date', selected, unique=True)
        raw_range = _range_info(frame)
        raw_rows = len(frame)
        frame = frame.loc[(frame.index >= start) & (frame.index < end)].drop(columns='Date').copy()
        if frame.empty:
            raise InvalidSnapshot(f'{selected.name}: no observations in requested [{st}, {en})')
        requested_rows = len(frame)
        columns = ['open', 'high', 'low', 'close', 'volume']
        numeric = frame[columns].apply(pd.to_numeric, errors='coerce')
        price = numeric[['open', 'high', 'low', 'close']]
        invalid_price = (~np.isfinite(price)).any(axis=1) | (price <= 0).any(axis=1)
        invalid_price |= (price.low > price[['open', 'close']].min(axis=1)) | (price.high < price[['open', 'close']].max(axis=1))
        invalid_price |= price.low > price.high
        invalid_volume = ~np.isfinite(numeric.volume) | (numeric.volume < 0)
        zero_volume = numeric.volume.eq(0)
        rejected = invalid_price | invalid_volume | zero_volume
        excluded_dates = [date.date().isoformat() for date in frame.index[rejected]]
        frame[columns] = numeric
        frame = frame.loc[~rejected].copy()
        event = {'kind': 'price_snapshot', 'prod': prod, 'file': selected.name, 'path': str(selected),
                 'sha256': _sha(selected), 'requested_range': {'start': str(st), 'end_exclusive': str(en)},
                 'declared_cache_range': {'start': declared_start.date().isoformat(), 'end_exclusive': declared_end.date().isoformat()},
                 'coverage_basis': 'filename request bounds, not proof of complete trading history',
                 'selection': 'exact' if selected == exact else 'one covering snapshot; never stitched',
                 'raw_rows': raw_rows, 'raw_range': raw_range, 'requested_rows_before_cleaning': requested_rows,
                 'dropped_invalid_ohlc': int(invalid_price.sum()), 'dropped_invalid_volume': int(invalid_volume.sum()),
                 'dropped_zero_volume': int(zero_volume.sum()), 'dropped_rows_total': int(rejected.sum()),
                 'excluded_dates': excluded_dates, 'output_rows': len(frame),
                 'actual_range': _range_info(frame) if not frame.empty else None,
                 'row_policy': ROW_POLICY, 'price_basis': PRICE_BASIS,
                 'available_at': None, 'timing_risk': TIMING_RISK}
        events.append(event)
        if frame.empty:
            raise InvalidSnapshot(f'{selected.name}: all requested rows fail the documented replay row policy')
        return frame

    legacy.getData = get_data

    # Keep the original cached loader semantics: FinMind retains the date column
    # as well as its index. In particular, revenue is NOT silently clipped to en;
    # its overrun is exposed so the legacy helper's behaviour remains auditable.
    loaders = {
        'getFMShareHolder': ('stock_holding_shares_per', 'date', ['HoldingSharesLevel', 'people', 'percent', 'unit'], 'HoldingSharesLevel'),
        'getFMInstitutionalInvestors': ('TaiwanStockInstitutionalInvestorsBuySell', 'date', ['buy', 'name', 'sell'], 'name'),
        'getFMMarginTrading': ('taiwan_stock_margin_purchase_short_sale', 'date', ['MarginPurchaseTodayBalance', 'ShortSaleTodayBalance'], None),
        'getFMShortSales': ('taiwan_daily_short_sale_balances', 'date', ['MarginShortSalesCurrentDayBalance', 'SBLShortSalesCurrentDayBalance'], None),
        'getFMMonthRevenue': ('taiwan_stock_month_revenue', 'date', ['revenue', 'revenue_month', 'revenue_year'], None),
        'getTSEInstitutionalInvestors': ('TSE_InstitutionalInvestorsBuySell', '日期', [], None),
        'getTSEMarginTrading': ('TSE_MarginTrading', '日期', [], None),
        'getTSEShortSales': ('TSE_ShortSales', '日期', [], None),
        'getTSEMonthRevenue': ('TSE_MonthRevenue', '日期', [], None),
    }

    def make_loader(name, suffix, date_column, required, identity):
        def cached_loader(prod, st, en):
            prod = _product(prod)
            # Prevent path traversal even for the original TSE YYYYMMDD inputs.
            for bound in (st, en):
                if not re.fullmatch(r'(?:\d{4}-\d{2}-\d{2}|\d{8})', str(bound)):
                    raise ValueError(f'Invalid cache date bound {bound!r}')
            path = cache / f'{prod}_{st}_{en}_{suffix}.csv'
            if not path.is_file():
                raise MissingSnapshot(f'{name}: missing exact local snapshot {path.name}; downloading and cache writes disabled')
            frame = pd.read_csv(path)
            missing = set([date_column] + required) - set(frame.columns)
            if missing:
                raise InvalidSnapshot(f'{path.name}: missing columns {sorted(missing)}')
            frame.index = _dates(frame, date_column, path, unique=identity is None)
            if identity and frame.duplicated([date_column, identity]).any():
                raise InvalidSnapshot(f'{path.name}: duplicate date/{identity} rows')
            if date_column == 'date':
                frame[date_column] = frame.index
            else:
                frame = frame.drop(columns=date_column)
            if name == 'getTSEMonthRevenue':
                frame = frame.drop_duplicates()
            events.append({'kind': 'auxiliary_snapshot', 'loader': name, 'file': path.name,
                           'sha256': _sha(path), 'rows': len(frame), 'actual_range': _range_info(frame),
                           'requested_start': str(st), 'requested_end': str(en),
                           'legacy_range_not_clipped': True, 'available_at': None,
                           'timing_risk': TIMING_RISK})
            return frame
        cached_loader.__name__ = name
        return cached_loader

    for name, config in loaders.items():
        setattr(legacy, name, make_loader(name, *config))

    def stock_list():
        path = cache / 'TSE_StockList.csv'
        if not path.is_file():
            raise MissingSnapshot(f'Missing {path}; live ISIN requests disabled')
        frame = pd.read_csv(path)
        required = {'有價證券代號及名稱', '市場別', '產業別'}
        if frame.empty or not required.issubset(frame.columns):
            raise InvalidSnapshot(f'{path.name}: empty or missing stock-list schema')
        events.append({'kind': 'universe_snapshot', 'file': path.name, 'sha256': _sha(path),
                       'rows': len(frame), 'available_at': None,
                       'risk': 'snapshot universe, not historical point-in-time membership; survivorship risk'})
        return frame
    legacy.getStockList = stock_list

    def wrap_helper(name, frequency):
        original = getattr(legacy, name, None)
        if original is None:
            return
        @functools.wraps(original)
        def annotated(*args, **kwargs):
            frame = original(*args, **kwargs)
            events.append({'kind': 'legacy_aggregation', 'helper': name, 'row_frequency': frequency,
                           'rows': len(frame), 'timing_risk': TIMING_RISK,
                           'warning': 'interval first open can predate index label; not a verified executable timeline'})
            return frame
        setattr(legacy, name, annotated)

    wrap_helper('getPriceAndShareHolder', 'between ownership report dates; approximately weekly, not daily')
    for name in ('getFMPriceAndRevenue', 'getTSEPriceAndRevenue'):
        wrap_helper(name, 'between revenue date labels; approximately monthly, not daily')
    return legacy
