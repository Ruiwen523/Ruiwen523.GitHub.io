"""Offline learning runner for the user's separately supplied book examples."""
from __future__ import annotations

import argparse
import contextlib
import hashlib
import http.server
import importlib.metadata
import io
import json
import os
from pathlib import Path
import re
import socket
import subprocess
import sys
import time
import traceback


NETWORK_EXERCISES = {
    'module_3_2.py': '此題需要網站 HTML；現有資料未包含該頁快照，未把網站失敗誤判為零檔股票。',
    'module_7_1.py': '原 Selenium 爬蟲未啟動；舊 executable_path 介面與日期操作需要另行驗證。後續題使用現有股權快照。',
    'module_8_1.py': '跨月法人資料爬蟲未重跑；後續題直接驗證現有法人 CSV，不冒充此次取得的官方即時資料。',
    'module_9_1.py': '融資融券爬蟲未重跑；後續題使用現有 CSV 快照。',
    'module_9_2.py': '借券賣出爬蟲未重跑；後續題使用現有 CSV 快照。',
    'module_10_1.py': '營收爬蟲未重跑；原造日期邏輯不代表實際公告日。後續快照也不能補造公告時點。',
}
AS_OF = '2024-02-06'


def write_json(path: Path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2, default=str, allow_nan=False), encoding='utf-8')


def disable_network():
    def blocked(*args, **kwargs):
        raise RuntimeError('Offline workshop: network access is disabled in exercise workers')
    socket.socket.connect = blocked
    socket.create_connection = blocked
    import requests
    requests.sessions.Session.request = blocked


def run_worker(book: Path, output: Path, filename: str):
    result = {'id': Path(filename).stem, 'file': filename, 'status': 'failed', 'patches': [], 'events': []}
    start = time.perf_counter()
    log = io.StringIO()
    source_path = book / filename
    original = source_path.read_text(encoding='utf-8-sig')
    result['source_sha256'] = hashlib.sha256(source_path.read_bytes()).hexdigest()
    compile(original, str(source_path), 'exec')
    if filename in NETWORK_EXERCISES:
        result.update(status='external_required', explanation=NETWORK_EXERCISES[filename], syntax='passed')
        write_json(output / 'result.json', result)
        return
    try:
        os.environ['MPLBACKEND'] = 'Agg'
        import matplotlib
        matplotlib.use('Agg')
        import pandas as pd
        from lab_data import build_data_module
        from lab_backtest import build_backtest_module
        disable_network()
        os.chdir(output)
        events = result['events']
        sys.modules['Data'] = build_data_module(book, events)
        sys.modules['BackTest'] = build_backtest_module(output, events)
        source = original
        if filename == 'module_6_3.py':
            source = 'from talib.abstract import SMA\n' + source
            result['patches'].append('補上原檔缺少的 SMA 匯入；策略參數不變。')
        if filename == 'module_6_8.py':
            source, count = re.subn(r',\s*columns=trade\.columns', '', source)
            if count != 1:
                raise ValueError('MACD patch expected exactly one empty-column constructor')
            result['patches'].append('移除首次交易 DataFrame 的空 columns，保留七欄紀錄。')
        if filename == 'module_11_2.py':
            source, count = re.subn(r'en\s*=\s*datetime\.datetime\.now\(\)\.strftime\([^\n]+', f'en = "{AS_OF}"', source)
            if count != 1:
                raise ValueError('Signal replay patch did not match source')
            result['patches'].append(f'將今日查詢改為固定歷史截止 {AS_OF}；訊號只印出，不傳送通知。')
        namespace = {'__name__': '__main__', '__file__': str(source_path)}
        with contextlib.redirect_stdout(log), contextlib.redirect_stderr(log):
            exec(compile(source, str(source_path), 'exec'), namespace)
            if filename == 'module_4_1.py':
                result['patches'].append('原檔只有類別定義；明確呼叫 test4_1().main()。')
                namespace['test4_1']().main()
        trade = namespace.get('trade')
        if isinstance(trade, pd.DataFrame):
            result['closed_trade_count_from_table'] = len(trade)
            if trade.shape[1] in (0, 7):
                saved = trade.copy()
                names = ['product','bs','order_time','order_price','cover_time','cover_price','order_unit']
                saved = pd.DataFrame(columns=names) if saved.empty else saved.set_axis(names, axis=1)
                saved.to_csv(output/'raw-trades.csv',index=False,encoding='utf-8')
                if not saved.empty:
                    result['first_closed_trade'] = saved.iloc[0].to_dict()
        if filename == 'module_4_1.py':
            result['entry_messages'] = log.getvalue().count('觸發進場訊號')
            result['exit_messages'] = log.getvalue().count('觸發出場訊號')
        data = namespace.get('data')
        if isinstance(data, pd.DataFrame) and not data.empty:
            result['output_rows'] = len(data)
            result['output_columns'] = list(map(str, data.columns))
            result['output_start'] = str(data.index.min())
            result['output_end'] = str(data.index.max())
            numeric = data.select_dtypes(include='number')
            result['last_values'] = {str(k): (None if pd.isna(v) or not __import__('math').isfinite(float(v)) else round(float(v), 6)) for k, v in numeric.iloc[-1].items()}
        if 'position' in namespace:
            result['final_position'] = int(namespace['position'])
            result['open_position_not_in_closed_trades'] = bool(namespace['position'])
        if 'signal' in namespace:
            result['signal'] = int(namespace['signal'])
        if filename == 'module_11_1.py':
            result['universe_candidates'] = len(namespace.get('stocks', []))
            result['symbols_with_completed_replay'] = len([e for e in events if e.get('kind') == 'performance'])
            result['symbols_missing_snapshot'] = len([e for e in events if e.get('kind') == 'missing_snapshot'])
        result['status'] = 'passed'
    except Exception as error:
        result['error'] = f'{type(error).__name__}: {error}'
        result['traceback'] = traceback.format_exc()
        if type(error).__name__ in {'MissingSnapshot', 'MissingDataSnapshot'}:
            result['status'] = 'missing_snapshot'
    finally:
        result['seconds'] = round(time.perf_counter() - start, 3)
        result['stdout'] = log.getvalue()
        (output / 'stdout.txt').write_text(result['stdout'], encoding='utf-8')
        write_json(output / 'result.json', result)


def html_exercise(book: Path, output: Path):
    from bs4 import BeautifulSoup
    path = book / '3-1.html'
    soup = BeautifulSoup(path.read_text(encoding='utf-8'), 'html.parser')
    result = {'id': 'html_3_1', 'file': '3-1.html', 'status': 'passed', 'patches': [], 'events': [],
              'source_sha256': hashlib.sha256(path.read_bytes()).hexdigest(),
              'result': {'title': soup.title.get_text(), 'paragraphs': [p.get_text() for p in soup.find_all('p')],
                         'links': [a['id'] for a in soup.find_all('a')],
                         'cells': [int(td.get_text()) for td in soup.find_all('td')]}}
    assert result['result']['cells'] == [100, 200, 300, 400, 500, 600]
    write_json(output / 'html_3_1.json', result)
    return result


def main():
    parser = argparse.ArgumentParser(description='Book examples, offline replay and evidence report')
    parser.add_argument('--book-dir', type=Path, required=True)
    parser.add_argument('--output-dir', type=Path, help='Default: output; a single module uses output/<module>')
    parser.add_argument('--module', help='Run one module filename, e.g. module_6_3.py')
    parser.add_argument('--worker', action='store_true', help=argparse.SUPPRESS)
    parser.add_argument('--serve', action='store_true', help='Run exercises, then serve the local report')
    parser.add_argument('--serve-only', action='store_true', help='Open existing results without rerunning exercises')
    parser.add_argument('--port', type=int, default=4006)
    args = parser.parse_args()
    book = args.book_dir.resolve()
    selected_output = args.output_dir or (Path('output') / Path(args.module).stem if args.module and not args.worker else Path('output'))
    output = selected_output.resolve()
    if not (book / 'Data.py').is_file():
        parser.error('--book-dir must contain the supplied Data.py and module files')
    if output == book or book in output.parents:
        parser.error('Output must be outside the original book directory')
    output.mkdir(parents=True, exist_ok=True)
    if args.worker:
        if not args.module or not re.fullmatch(r'module_\d+_\d+\.py', args.module):
            parser.error('Invalid worker module')
        run_worker(book, output, args.module)
        return
    if not args.serve_only:
        batch_start = time.perf_counter()
        modules = sorted(book.glob('module_*_*.py'), key=lambda p: tuple(map(int, re.findall(r'\d+', p.stem))))
        if args.module:
            modules = [p for p in modules if p.name == args.module]
            if not modules:
                parser.error('Requested module was not found')
        results = [html_exercise(book, output)] if not args.module else []
        for source in modules:
            case_output = output / source.stem
            case_output.mkdir(exist_ok=True)
            command = [sys.executable, str(Path(__file__).resolve()), '--book-dir', str(book), '--output-dir', str(case_output), '--module', source.name, '--worker']
            try:
                completed = subprocess.run(command, capture_output=True, timeout=90, env={**os.environ, 'PYTHONUTF8':'1', 'MPLBACKEND':'Agg'}, cwd=case_output)
                result_path = case_output / 'result.json'
                if completed.returncode or not result_path.exists():
                    result = {'id': source.stem, 'file': source.name, 'status':'failed', 'error':completed.stderr.decode('utf-8', errors='replace')[-3000:]}
                else:
                    result = json.loads(result_path.read_text(encoding='utf-8'))
            except subprocess.TimeoutExpired:
                result = {'id': source.stem, 'file':source.name, 'status':'failed', 'error':'Worker exceeded 90 seconds'}
            results.append(result)
            print(f"{source.stem}: {result['status']}", flush=True)
        versions = {}
        for package in ['pandas','numpy','matplotlib','mplfinance','TA-Lib','FinMind','yfinance','beautifulsoup4']:
            try:
                versions[package] = importlib.metadata.version(package)
            except importlib.metadata.PackageNotFoundError:
                versions[package] = 'not installed'
        report = {'python':sys.version.split()[0], 'versions':versions, 'as_of':AS_OF,
                  'batch_seconds':round(time.perf_counter()-batch_start,3),
                  'signal_replay_end':AS_OF, 'environment':{'python':sys.version.split()[0], 'packages':versions},
                  'data_mode':'User supplied historical CSV snapshots; no live network or notifications',
                  'results':results, 'counts':{s:sum(r['status']==s for r in results) for s in sorted({r['status'] for r in results})}}
        write_json(output / 'results.json', report)
        from lab_report import render_report
        render_report(report, output)
        print(json.dumps(report['counts'], ensure_ascii=False), flush=True)
        print(f'Report: {output / "index.html"}', flush=True)
    if args.serve or args.serve_only:
        from functools import partial
        handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(output))
        with http.server.ThreadingHTTPServer(('127.0.0.1', args.port), handler) as server:
            print(f'Local report: http://127.0.0.1:{args.port}/', flush=True)
            server.serve_forever()


if __name__ == '__main__':
    main()
