"""Plots and HTML generated only from an actual local experiment."""
from __future__ import annotations

import html
import json
from pathlib import Path

import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd


def _save(fig, output_dir: Path, name: str) -> None:
    fig.savefig(output_dir / name, dpi=150, bbox_inches='tight')
    plt.close(fig)


def require_matching_source(data: dict, metrics: dict) -> None:
    expected = metrics.get('data', {}).get('files')
    if not expected or data.get('audit', {}).get('files') != expected:
        raise ValueError('Report data SHA256/bytes do not match metrics.json; use the original three CSV files')


def make_figures(data_dir: Path, output_dir: Path, metrics: dict) -> None:
    from data import load_data
    data = load_data(data_dir)
    require_matching_source(data, metrics)
    images = data['X'].reshape(-1, 28, 28)
    assignments = pd.read_csv(output_dir / 'split_assignments.csv')
    train_ids = assignments.loc[assignments['split'] == 'train', 'row_id'].to_numpy(dtype=int)
    if len(train_ids) == 0:
        raise ValueError('No training assignments available')
    fig, axes = plt.subplots(2, 5, figsize=(11, 5))
    for label, ax in enumerate(axes.flat):
        candidates = train_ids[data['y'][train_ids] == label]
        if len(candidates):
            row_id = int(candidates[0])
            ax.imshow(images[row_id], cmap='gray', vmin=0, vmax=1)
            ax.set_title(f'Label {label} | row {row_id}', fontsize=10)
        ax.axis('off')
    fig.suptitle('One training example per digit (zero-based source row IDs)')
    _save(fig, output_dir, 'training-samples.png')

    fig, ax = plt.subplots(figsize=(10, 4))
    for split, offset, color in [('train', -0.2, '#227b79'), ('valid', 0.2, '#e8ac45')]:
        counts = assignments.loc[assignments['split'] == split, 'label'].value_counts().reindex(range(10), fill_value=0)
        ax.bar(np.arange(10) + offset, counts, width=0.4, label=split, color=color)
    ax.set(xticks=range(10), xlabel='Digit label', ylabel='Rows', title='Class distribution in the fixed split')
    ax.legend()
    _save(fig, output_dir, 'class-distribution.png')

    history = pd.read_csv(output_dir / 'history.csv')
    fig, axes = plt.subplots(1, 2, figsize=(12, 4))
    for prefix, title, ax in [('loss', 'Cross-entropy loss', axes[0]), ('accuracy', 'Accuracy', axes[1])]:
        for split, color in [('train', '#227b79'), ('valid', '#d58d27')]:
            ax.plot(history['epoch'], history[f'{split}_{prefix}'], marker='o', label=split, color=color)
        ax.axvline(metrics['best_epoch'], linestyle='--', color='#536774', alpha=0.7, label='chosen checkpoint')
        ax.set(xlabel='Epoch', ylabel=title, title=title, xticks=history['epoch'])
        ax.grid(alpha=0.2)
        ax.legend()
    axes[1].set_ylim(0, 1)
    fig.suptitle('Learning curves from this run')
    fig.tight_layout()
    _save(fig, output_dir, 'learning-curves.png')

    matrix = np.asarray(metrics['cnn']['confusion_matrix'], dtype=int)
    fig, ax = plt.subplots(figsize=(8, 7))
    display = ax.imshow(matrix, cmap='Blues')
    fig.colorbar(display, ax=ax, label='Count')
    for row in range(10):
        for col in range(10):
            ax.text(col, row, str(matrix[row, col]), ha='center', va='center', fontsize=9,
                    color='white' if matrix[row, col] > matrix.max() / 2 else '#18333d')
    ax.set(xticks=range(10), yticks=range(10), xlabel='Predicted digit', ylabel='True digit', title='CNN confusion matrix: held-out validation')
    _save(fig, output_dir, 'confusion-matrix.png')

    predictions = pd.read_csv(output_dir / 'validation_predictions.csv')
    wrong = predictions.loc[predictions['true'] != predictions['pred']].sort_values('row_id').head(12)
    fig, axes = plt.subplots(3, 4, figsize=(10, 7))
    for ax in axes.flat:
        ax.axis('off')
    for (_, row), ax in zip(wrong.iterrows(), axes.flat):
        ax.imshow(images[int(row['row_id'])], cmap='gray', vmin=0, vmax=1)
        ax.set_title(f"True {int(row['true'])} -> pred {int(row['pred'])}\nconfidence {row['confidence']:.3f}", fontsize=10)
    fig.suptitle('First validation mistakes by source row order' if len(wrong) else 'No validation mistakes in this run')
    fig.tight_layout()
    _save(fig, output_dir, 'validation-mistakes.png')


def render_report(data_dir: Path, output_dir: Path) -> None:
    metrics = json.loads((output_dir / 'metrics.json').read_text(encoding='utf-8'))
    make_figures(data_dir, output_dir, metrics)
    assignments = pd.read_csv(output_dir / 'split_assignments.csv')
    submission = pd.read_csv(output_dir / 'submission.csv')
    counts = assignments['split'].value_counts()
    escape = html.escape
    rows = []
    for key, label in [('dummy', 'DummyClassifier'), ('logistic_regression', 'Logistic Regression')]:
        item = metrics['baselines'][key]
        status = '已完成' if item.get('converged', True) else '達到迭代上限，需連同警告閱讀'
        rows.append(f'<tr><td>{label}</td><td>{item["accuracy"]:.4%}</td><td>{item["seconds"]:.2f} s</td><td>{status}</td></tr>')
    rows.append(f'<tr><td>PyTorch CNN</td><td>{metrics["cnn"]["accuracy"]:.4%}</td><td>見完整執行紀錄</td><td>epoch {metrics["best_epoch"]}，依驗證 loss 選取</td></tr>')
    preview = submission.head().to_html(index=False, border=0)
    metrics_json = escape(json.dumps(metrics, ensure_ascii=False, indent=2))
    files = ['submission.csv', 'metrics.json', 'history.csv', 'validation_predictions.csv', 'split_assignments.csv', 'checkpoint.json']
    downloads = ' · '.join(f'<a href="{name}">{name}</a>' for name in files if (output_dir / name).is_file())
    gallery = ''.join(f'<figure><img src="{filename}" alt="{escape(caption)}"><figcaption>{caption}</figcaption></figure>' for filename, caption in [
        ('training-samples.png', '訓練集各類影像：先確認像素還原與標籤。'),
        ('class-distribution.png', '固定切分後的類別筆數；驗證集不參與權重學習。'),
        ('learning-curves.png', '本次訓練曲線；虛線標示驗證 loss 最低的 checkpoint。'),
        ('confusion-matrix.png', '同一份保留驗證資料上的混淆矩陣。'),
        ('validation-mistakes.png', '錯分類影像供誤差分析；高信心也可能判錯。'),
    ])
    body = f'''<!doctype html><html lang="zh-Hant"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Digit Recognizer · PyTorch 學習成果</title>
<style>*{{box-sizing:border-box}}body{{margin:0;background:#f3f6f7;color:#18333d;font:16px/1.8 system-ui,sans-serif}}main{{max-width:1160px;margin:auto;padding:36px 24px 80px}}header{{background:#163e48;color:#fff;border-radius:20px;padding:36px}}h1{{font-size:36px;line-height:1.35;margin:12px 0}}h2{{font-size:25px}}.eyebrow{{font-size:12px;letter-spacing:.12em;color:#9bd3cc}}.stats{{display:grid;grid-template-columns:repeat(4,1fr);gap:14px;margin:24px 0}}.stat,section{{background:white;border:1px solid #d5e2e4;border-radius:14px;padding:24px}}.number{{display:block;font-size:30px;font-weight:700;color:#19746e}}section{{margin:20px 0}}.notice{{border-left:5px solid #cb963c;background:#fff6e6;padding:18px 24px}}.table{{overflow-x:auto}}table{{border-collapse:collapse;width:100%}}th,td{{text-align:left;border-bottom:1px solid #dce6e8;padding:12px}}figure{{margin:28px 0}}img{{max-width:100%;height:auto;border:1px solid #dce6e8;border-radius:9px}}figcaption{{color:#536b73}}a{{color:#176b80;overflow-wrap:anywhere}}pre{{white-space:pre-wrap;overflow-wrap:anywhere;background:#edf3f4;border-radius:8px;padding:20px;font:13px/1.6 ui-monospace,monospace}}summary{{cursor:pointer;color:#176b80}}@media(max-width:700px){{main{{padding:16px 12px}}header,section{{padding:22px}}.stats{{grid-template-columns:repeat(2,1fr)}}h1{{font-size:28px}}.number{{font-size:24px}}}}</style>
<main><header><div class="eyebrow">KAGGLE · DIGIT RECOGNIZER · PYTORCH</div><h1>從影像資料到 submission.csv</h1><p>同一份資料切分，先建立基準，再訓練小型 CNN。這份報告呈現實際本機驗證與輸出檔，讓每個結果都能回到設定與紀錄核對。</p></header>
<div class="stats"><div class="stat">訓練資料<span class="number">{int(counts.get('train',0)):,}</span></div><div class="stat">保留驗證資料<span class="number">{int(counts.get('valid',0)):,}</span></div><div class="stat">CNN 本機驗證 accuracy<span class="number">{metrics['cnn']['accuracy']:.4%}</span></div><div class="stat">提交檔預測列數<span class="number">{len(submission):,}</span></div></div>
<p class="notice"><b>結果範圍：</b>accuracy 來自有標籤資料中保留的驗證部分，曾用於選擇 checkpoint。競賽 test.csv 沒有公開標籤；本次僅產生提交檔，尚未上傳 Kaggle，也沒有平台分數。</p>
<section id="comparison"><h2>基準與 CNN 的比較</h2><div class="table"><table><thead><tr><th>模型</th><th>本機驗證 accuracy</th><th>基準訓練與評估時間</th><th>解讀</th></tr></thead><tbody>{''.join(rows)}</tbody></table></div><p>最佳 checkpoint：epoch {metrics['best_epoch']}；驗證 loss {metrics['best_valid_loss']:.6f}。所有模型共用固定驗證列，沒有用競賽 test 標籤選模。</p></section>
<section id="submission"><h2>提交檔已產生</h2><p><a href="submission.csv" download>下載 submission.csv</a> · 欄位為 ImageId,Label；ID 與原測試列序對應，預測是 0–9 的整數。</p><div class="table">{preview}</div><p>{downloads}</p></section>
<section id="figures"><h2>資料、學習曲線與錯誤分析</h2>{gallery}</section>
<section id="evidence"><h2>可追查的實驗紀錄</h2><p>資料來源：<a href="https://www.kaggle.com/competitions/digit-recognizer">Kaggle Digit Recognizer</a>。完整來源、雜湊、切分、版本、參數與成本時間保存在 metrics.json。</p><details><summary>展開完整執行結果與設定</summary><pre>{metrics_json}</pre></details></section></main></html>'''
    (output_dir / 'index.html').write_text(body, encoding='utf-8')
