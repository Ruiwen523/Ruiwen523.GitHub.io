"""Render measured offline results; no trading or notification integration."""
from __future__ import annotations
from collections import Counter
from html import escape
import json
import csv
from pathlib import Path


def _metrics(events, legacy_timing):
    parts=[]
    for event in events:
        stats=event['closed_trade_stats']
        symbol=''
        path=Path(event.get('path',''))
        if path.is_file():
            with path.open(encoding='utf-8',newline='') as stream:
                first=next(csv.DictReader(stream),None)
                symbol=first.get('product','') if first else ''
        if legacy_timing:
            parts.append(f'<p>形成 {stats["trades"]} 筆紀錄；原彙整時點未驗證，以下計算值不作可交易績效結論。</p>')
        else:
            rate='N/A' if stats['win_rate'] is None else f'{stats["win_rate"]*100:.2f}%'
            mean='N/A' if stats['mean_net_return'] is None else f'{stats["mean_net_return"]*100:.2f}%'
            parts.append(f'<p><b>{escape(str(symbol))}</b>　已平倉 <b>{stats["trades"]}</b> 筆　｜　單筆勝率 <b>{rate}</b>　｜　平均單筆淨報酬 <b>{mean}</b></p><p class="detail">僅為明示成本下的已平倉統計；不是帳戶總報酬或每日淨值。</p>')
        parts.append('<details><summary>完整統計定義與數值</summary><pre>'+escape(json.dumps(stats,ensure_ascii=False,indent=2))+'</pre></details>')
    return ''.join(parts)


def render_report(report, output: Path):
    catalog_path = Path(__file__).with_name('catalog.json')
    catalog = json.loads(catalog_path.read_text(encoding='utf-8')) if catalog_path.exists() else {}
    counts = Counter(r['status'] for r in report['results'])
    status_names = {'passed': '回放完成', 'external_required': '需外部來源另驗證', 'missing_snapshot': '缺少快照', 'failed': '執行錯誤'}
    cards = []
    for result in report['results']:
        key = result['id']
        meta = catalog.get(result['file'], {})
        title = meta.get('title', result['file'])
        events = result.get('events', [])
        performance = [e for e in events if e.get('kind', e.get('type')) == 'performance']
        photos = sorted((output / key).glob('*.png'))
        legacy_timing = result['file'] in {'module_7_2.py','module_7_3.py','module_7_4.py','module_10_2.py','module_10_3.py'}
        metrics = _metrics(performance,legacy_timing)
        images = ''.join('<a href="'+escape(p.relative_to(output).as_posix(), quote=True)+'"><img loading="lazy" alt="'+escape(title, quote=True)+' 圖表" src="'+escape(p.relative_to(output).as_posix(), quote=True)+'"></a>' for p in photos)
        evidence_files = sorted((output / key).glob('*.csv')) + sorted((output / key).glob('result.json'))
        downloads = '<p>產出檔：'+' · '.join('<a href="'+escape(p.relative_to(output).as_posix(), quote=True)+'">'+escape(p.name)+'</a>' for p in evidence_files)+'</p>' if evidence_files else ''
        detail = result.get('explanation', result.get('error', ''))
        if result['file']=='3-1.html':
            detail += f'讀到 {len(result["result"]["paragraphs"])} 個段落、{len(result["result"]["links"])} 個連結，表格數值為 '+str(result['result']['cells'])+'。'
        if result['file']=='module_4_1.py':
            detail += f'文字輸出：進場 {result.get("entry_messages",0)} 次、出場 {result.get("exit_messages",0)} 次；本題沒有交易表。'
        if result['file'] in {'module_4_2.py','module_4_3.py'}:
            detail += f'保存 {result.get("closed_trade_count_from_table",0)} 筆七欄平倉紀錄；本題尚未呼叫共用績效分析。'
        if result['file']=='module_11_2.py':
            signal_name = {1:'維持空手', 2:'維持進場', 3:'進場訊號', 4:'出場訊號'}.get(result.get('signal'),'無有效狀態')
            detail += f'歷史狀態：{signal_name}（signal={result.get("signal")}）；最後資料日 {result.get("output_end","")[:10]}，查詢截止 {report["as_of"]}。僅本機預覽，沒有通知或下單。'
        if result['file'] in {'module_7_2.py','module_7_3.py','module_7_4.py','module_10_2.py','module_10_3.py'}:
            detail += ' 原彙整列的日期標籤不等於開盤價的實際日期，歷史公告時點亦未驗證。以下僅呈現計算輸出，不當作可交易績效。'
            if metrics:
                metrics = '<details><summary>檢視原彙整邏輯的統計（時間未驗證）</summary>'+metrics+'</details>'
        if result['file'] == 'module_11_1.py':
            completed_symbols = len([e for e in result.get('events',[]) if e.get('kind') == 'performance'])
            missing_symbols = len([e for e in result.get('events',[]) if e.get('kind') == 'missing_snapshot'])
            detail += f' 候選 {result.get("universe_candidates", "未記錄")} 檔；有快取完成 {completed_symbols} 檔、缺快取跳過 {missing_symbols} 檔。逐股統計分開列示，不是投資組合。頂層最後資料與 raw-trades.csv 僅屬最後完成的一檔。'
        if result.get('output_rows'):
            detail += f" 資料 {result['output_rows']} 列，{result['output_start'][:10]} 至 {result['output_end'][:10]}。"
        if result.get('open_position_not_in_closed_trades'):
            detail += ' 期末仍有部位：已平倉統計不包含這筆浮動損益。'
        patches = ''.join('<li>'+escape(p)+'</li>' for p in result.get('patches', []))
        evidence = {'events': events, 'last_values': result.get('last_values'), 'signal': result.get('signal'), 'result': result.get('result')}
        stdout = result.get('stdout', '')
        cards.append(f'''<article id="{escape(key, quote=True)}"><div class="card-head"><span class="file">{escape(result['file'])}</span><span class="badge {escape(result['status'], quote=True)}">{escape(status_names.get(result['status'], result['status']))}</span></div><h2>{escape(title)}</h2><p>{escape(meta.get('goal', '閱讀程式、檢查輸入、再解讀實際輸出。'))}</p><p class="detail">{escape(detail)}</p>{'<ul>'+patches+'</ul>' if patches else ''}{metrics}{images}{downloads}<details><summary>資料來源、執行證據與最後指標值</summary><pre>{escape(json.dumps(evidence, ensure_ascii=False, indent=2, default=str))}</pre></details>{'<details><summary>程式輸出</summary><pre>'+escape(stdout)+'</pre></details>' if stdout else ''}</article>''')
    navigation = ''.join('<a href="#'+escape(r['id'], quote=True)+'">'+escape(r['file'])+'</a>' for r in report['results'])
    body = '''<!doctype html><html lang="zh-Hant"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Python 歷史資料量化學習工作台</title>
<style>:root{color-scheme:light}*{box-sizing:border-box}body{margin:0;background:#f3f6f7;color:#18333d;font:16px/1.75 system-ui,sans-serif}main{max-width:1220px;margin:auto;padding:45px 30px 90px}header{background:#143c43;color:#fff;border-radius:22px;padding:40px}h1{font-size:38px;line-height:1.3;margin:8px 0 20px}h2{font-size:24px;margin:12px 0}.eyebrow{letter-spacing:.1em;font-size:13px;color:#b6e1d5;font-weight:700}.lead{max-width:900px;color:#e5f0f1}.stats{display:grid;grid-template-columns:repeat(4,1fr);gap:15px;margin:24px 0}.stat{background:white;border:1px solid #d8e3e5;border-radius:14px;padding:20px}.number{display:block;font-size:34px;color:#176c63;font-weight:700}.notice{border-left:5px solid #bc7c26;background:#fff8ec;padding:20px 25px;margin:24px 0}.nav{display:flex;flex-wrap:wrap;gap:8px;margin:24px 0}.nav a{background:#e2ecec;border-radius:6px;padding:4px 9px;text-decoration:none;color:#23505a;font-size:13px}article{background:#fff;border:1px solid #d7e2e5;border-radius:18px;padding:28px;margin:22px 0;scroll-margin-top:20px}.card-head{display:flex;justify-content:space-between;gap:16px}.file{font:14px/1.6 ui-monospace,monospace;color:#60747b}.badge{border-radius:20px;font-size:13px;padding:3px 12px;background:#fbe6df;color:#8b3f2c}.passed{background:#e0f2e9;color:#13694e}.external_required,.missing_snapshot{background:#fff0d3;color:#83591c}.detail{color:#5a6d73}pre{white-space:pre-wrap;overflow-wrap:anywhere;background:#f0f5f6;padding:18px;border-radius:10px;font:13px/1.65 ui-monospace,monospace}img{max-width:100%;height:auto;border:1px solid #e0e8e8;border-radius:10px;margin-top:18px}summary{cursor:pointer;color:#236a70;padding:10px 0}li{margin:5px 0}@media(max-width:700px){main{padding:18px 12px}.stats{grid-template-columns:repeat(2,1fr)}header,article{padding:22px}h1{font-size:29px}.card-head{display:block}.badge{display:inline-block;margin-top:8px}}</style><main><header><div class="eyebrow">PYTHON · HISTORICAL DATA · OFFLINE WORKSHOP</div><h1>把書籍範例串成可驗證的學習作品</h1><p class="lead">由 HTML 與資料讀取開始，逐題觀察指標、進出場、已平倉統計與歷史訊號。本工作台讀取使用者另備的書籍程式與 CSV 快照；不下單、不傳送通知，也不把歷史結果當作未來勝率。</p></header>'''
    body += '<div class="stats">'+''.join('<div class="stat">'+escape(label)+'<span class="number">'+str(value)+'</span></div>' for label, value in [('練習總數',len(report['results'])),('回放完成',counts['passed']),('需外部來源',counts['external_required']+counts['missing_snapshot']),('待修正錯誤',counts['failed'])])+'</div>'
    body += '<div class="notice"><strong>先看懂結果的範圍</strong><br>只使用現有快照，價格採 CSV 的 OHLC 欄位，調整來源資訊仍待核對；無成交量的列不作可成交 K 棒。股權與營收題保留原彙整邏輯，但未補造歷史公告時點，不能拿來宣稱無前視績效。單筆淨報酬統計不等於每日帳戶淨值；仍持倉的損益另列。每日訊號固定回放至 '+escape(report['signal_replay_end'])+'，以實際最後 K 棒日期為準。</div>'
    for correction in report.get('metadata_corrections', []):
        body += '<p class="detail">資料標籤說明：'+escape(correction['clarification'])+'</p>'
    body += '<details><summary>實際執行環境</summary><pre>'+escape(json.dumps(report['environment'],ensure_ascii=False,indent=2))+'</pre></details><nav class="nav">'+navigation+'</nav>'+''.join(cards)+'</main></html>'
    (output/'index.html').write_text(body,encoding='utf-8')
