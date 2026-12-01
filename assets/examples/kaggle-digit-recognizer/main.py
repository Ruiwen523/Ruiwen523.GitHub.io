"""Train the local learning project and serve its measured report."""
from __future__ import annotations

import argparse
from functools import partial
import http.server
import math
from pathlib import Path


def positive(value: str) -> int:
    result = int(value)
    if result < 1:
        raise argparse.ArgumentTypeError('must be at least 1')
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description='Digit Recognizer: local training, validation and submission file')
    parser.add_argument('--data-dir', type=Path, required=True)
    parser.add_argument('--output-dir', type=Path, default=Path('output'))
    parser.add_argument('--epochs', type=positive, default=8)
    parser.add_argument('--batch-size', type=positive, default=128)
    parser.add_argument('--threads', type=positive, default=2)
    parser.add_argument('--learning-rate', type=float, default=0.001)
    parser.add_argument('--seed', type=int, default=42)
    parser.add_argument('--report-only', action='store_true', help='Recreate plots and HTML from an existing run')
    parser.add_argument('--serve', action='store_true', help='Serve the measured report after training')
    parser.add_argument('--serve-only', action='store_true', help='Serve an existing report without training')
    parser.add_argument('--port', type=int, default=4008)
    args = parser.parse_args()
    data_dir, output_dir = args.data_dir.resolve(), args.output_dir.resolve()
    if output_dir == data_dir or data_dir in output_dir.parents:
        parser.error('Output must be outside the original competition data directory')
    if not math.isfinite(args.learning_rate) or args.learning_rate <= 0:
        parser.error('--learning-rate must be positive')
    if not 1 <= args.port <= 65535:
        parser.error('--port must be between 1 and 65535')
    if args.report_only and args.serve_only:
        parser.error('Choose --report-only or --serve-only')
    output_dir.mkdir(parents=True, exist_ok=True)
    if not args.serve_only:
        if not args.report_only:
            from train import ExperimentConfig, run_experiment
            run_experiment(ExperimentConfig(
                data_dir=data_dir, output_dir=output_dir,
                epochs=args.epochs, batch_size=args.batch_size,
                learning_rate=args.learning_rate, seed=args.seed, threads=args.threads,
            ))
        from reporting import render_report
        render_report(data_dir, output_dir)
        print(f'Report: {output_dir / "index.html"}', flush=True)
    if args.serve or args.serve_only:
        if not (output_dir / 'index.html').is_file():
            parser.error('Report not found; train or use --report-only first')
        handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(output_dir))
        with http.server.ThreadingHTTPServer(('127.0.0.1', args.port), handler) as server:
            print(f'Preview: http://127.0.0.1:{args.port}/ (Ctrl+C to stop)', flush=True)
            try:
                server.serve_forever()
            except KeyboardInterrupt:
                pass


if __name__ == '__main__':
    main()
