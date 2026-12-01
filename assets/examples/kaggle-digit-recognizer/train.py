"""CPU-only competition training; no download, account access, or submission upload."""
from __future__ import annotations

from dataclasses import dataclass
import importlib.metadata
import json
from pathlib import Path
import platform
import random
import time
import warnings

import numpy as np
import pandas as pd
from sklearn.dummy import DummyClassifier
from sklearn.exceptions import ConvergenceWarning
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import accuracy_score, confusion_matrix, log_loss
from threadpoolctl import threadpool_limits
import torch
from torch import nn
from torch.utils.data import DataLoader, TensorDataset

# Public re-export keeps the article's train.validate_submission(submission, sample) API.
from data import file_sha256, load_data, make_split, validate_submission
from model import DigitCNN, load_best_model


@dataclass(frozen=True)
class ExperimentConfig:
    data_dir: Path | str
    output_dir: Path | str
    epochs: int = 8
    batch_size: int = 128
    learning_rate: float = .001
    seed: int = 42
    threads: int = 2
    logistic_max_iter: int = 200


def _write_json(path, value):
    Path(path).write_text(json.dumps(value, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")


def _prediction_summary(labels, probabilities, expected_rows):
    labels = np.asarray(labels)
    probabilities = np.asarray(probabilities)
    valid = (labels.shape == (expected_rows,) and probabilities.shape == (expected_rows, 10)
             and np.issubdtype(labels.dtype, np.integer)
             and np.isfinite(probabilities).all() and np.isin(labels, np.arange(10)).all()
             and (probabilities >= 0).all() and (probabilities <= 1).all()
             and np.allclose(probabilities.sum(axis=1), 1, atol=1e-5)
             and np.array_equal(labels, probabilities.argmax(axis=1)))
    if not valid:
        raise ValueError("Model predictions violate the ten-class prediction contract")
    return {"valid": True, "rows": expected_rows, "classes": 10,
            "finite_probabilities": True, "probability_rows_sum_to_one": True,
            "labels_match_probability_argmax": True}


def _baselines(images, labels, train_indices, valid_indices, config):
    features = images.reshape(len(images), -1)
    truth = labels[valid_indices]
    estimators = {
        "dummy": DummyClassifier(strategy="most_frequent"),
        "logistic_regression": LogisticRegression(solver="lbfgs", max_iter=config.logistic_max_iter,
                                                   tol=.001, random_state=config.seed),
    }
    results = {}
    for name, estimator in estimators.items():
        started = time.perf_counter()
        with warnings.catch_warnings(record=True) as caught:
            warnings.simplefilter("always")
            estimator.fit(features[train_indices], labels[train_indices])
        probability = estimator.predict_proba(features[valid_indices])
        predicted = estimator.classes_[probability.argmax(axis=1)]
        summary = _prediction_summary(predicted, probability, len(valid_indices))
        results[name] = {
            "accuracy": float(accuracy_score(truth, predicted)),
            "log_loss": float(log_loss(truth, probability, labels=list(range(10)))),
            "confusion_matrix": confusion_matrix(truth, predicted, labels=list(range(10))).tolist(),
            "seconds": round(time.perf_counter() - started, 3),
            "train_rows": len(train_indices), "valid_rows": len(valid_indices),
            "prediction_validation": summary,
            "warnings": [{"category": item.category.__name__, "message": str(item.message)} for item in caught],
            "converged": not any(issubclass(item.category, ConvergenceWarning) for item in caught),
        }
        if name == "dummy":
            results[name]["strategy"] = "most_frequent"
        else:
            results[name].update(solver="lbfgs", max_iter=config.logistic_max_iter, tol=.001,
                                 n_iter=estimator.n_iter_.tolist())
        print(json.dumps({"baseline": name, **results[name]}, allow_nan=False), flush=True)
    return results


def _evaluate(model, loader, criterion):
    model.eval()
    total_loss = 0.0
    correct = 0
    count = 0
    probabilities = []
    with torch.inference_mode():
        for images, labels in loader:
            logits = model(images)
            loss = criterion(logits, labels)
            if not torch.isfinite(loss):
                raise ValueError("Non-finite validation loss")
            total_loss += float(loss.item()) * len(labels)
            correct += int((logits.argmax(dim=1) == labels).sum().item())
            count += len(labels)
            probabilities.append(torch.softmax(logits, dim=1).numpy())
    if count == 0:
        raise ValueError("Validation dataset is empty")
    return total_loss / count, correct / count, np.concatenate(probabilities)


def _predict(model, images, batch_size):
    model.eval()
    pieces = []
    loader = DataLoader(TensorDataset(torch.from_numpy(images)), batch_size=batch_size,
                        shuffle=False, num_workers=0)
    with torch.inference_mode():
        for (batch,) in loader:
            pieces.append(torch.softmax(model(batch), dim=1).numpy())
    return np.concatenate(pieces)


def run_experiment(config):
    """Run all comparisons on one immutable split and return the saved metrics dict."""
    if isinstance(config, dict):
        config = ExperimentConfig(**config)
    if not isinstance(config, ExperimentConfig):
        raise TypeError("config must be ExperimentConfig or a mapping with the same fields")
    for field in ("epochs", "batch_size", "threads", "logistic_max_iter"):
        value = getattr(config, field)
        if isinstance(value, bool) or not isinstance(value, int) or value < 1:
            raise ValueError(f"{field} must be a positive integer")
    if not np.isfinite(config.learning_rate) or config.learning_rate <= 0:
        raise ValueError("learning_rate must be finite and positive")
    if isinstance(config.seed, bool) or not isinstance(config.seed, int) or not 0 <= config.seed < 2**32:
        raise ValueError("seed must be an integer in [0, 2**32)")
    directory = Path(config.data_dir).resolve()
    output = Path(config.output_dir).resolve()
    if output == directory or output.is_relative_to(directory):
        raise ValueError("Output must be outside the original data directory")
    output.mkdir(parents=True, exist_ok=True)
    started = time.perf_counter()
    random.seed(config.seed)
    np.random.seed(config.seed)
    torch.manual_seed(config.seed)
    torch.set_num_threads(config.threads)
    torch.use_deterministic_algorithms(True)
    loaded = load_data(directory)
    images, labels = loaded["images"], loaded["labels"]
    train_indices, valid_indices, split = make_split(labels, loaded["image_hashes"], seed=config.seed)
    assignments = np.full(len(labels), "train", dtype="<U10")
    assignments[valid_indices] = "valid"
    pd.DataFrame({"row_id": np.arange(len(labels)), "split": assignments, "label": labels}).to_csv(
        output / "split_assignments.csv", index=False)
    split["assignments_sha256"] = file_sha256(output / "split_assignments.csv")
    with threadpool_limits(limits=config.threads):
        baselines = _baselines(images, labels, train_indices, valid_indices, config)
        _write_json(output / "baseline_metrics.json", baselines)
        generator = torch.Generator().manual_seed(config.seed)
        train_loader = DataLoader(TensorDataset(torch.from_numpy(images[train_indices]),
                                                torch.from_numpy(labels[train_indices])),
                                  batch_size=config.batch_size, shuffle=True, generator=generator,
                                  num_workers=0)
        valid_loader = DataLoader(TensorDataset(torch.from_numpy(images[valid_indices]),
                                                torch.from_numpy(labels[valid_indices])),
                                  batch_size=config.batch_size, shuffle=False, num_workers=0)
        model = DigitCNN()
        model_parameters = sum(parameter.numel() for parameter in model.parameters())
        optimizer = torch.optim.Adam(model.parameters(), lr=config.learning_rate)
        criterion = nn.CrossEntropyLoss()
        history = []
        best_loss = float("inf")
        best_epoch = None
        for epoch in range(1, config.epochs + 1):
            epoch_started = time.perf_counter()
            model.train()
            running_loss = 0.0
            correct = 0
            count = 0
            for batch, targets in train_loader:
                optimizer.zero_grad(set_to_none=True)
                logits = model(batch)
                loss = criterion(logits, targets)
                if not torch.isfinite(loss):
                    raise ValueError("Non-finite training loss")
                loss.backward()
                optimizer.step()
                running_loss += float(loss.item()) * len(targets)
                correct += int((logits.argmax(dim=1) == targets).sum().item())
                count += len(targets)
            valid_loss, valid_accuracy, _ = _evaluate(model, valid_loader, criterion)
            row = {"epoch": epoch, "train_loss": running_loss / count,
                   "train_accuracy": correct / count, "valid_loss": valid_loss,
                   "valid_accuracy": valid_accuracy, "seconds": round(time.perf_counter() - epoch_started, 3)}
            history.append(row)
            pd.DataFrame(history).to_csv(output / "history.csv", index=False)
            if valid_loss < best_loss:
                best_loss = valid_loss
                best_epoch = epoch
                torch.save(model.state_dict(), output / "best.pt")
            print(json.dumps(row, allow_nan=False), flush=True)
        # Reload the exact saved checkpoint; final-epoch weights are not used by accident.
        best_model = load_best_model(output / "best.pt")
        valid_loss, valid_accuracy, valid_probability = _evaluate(best_model, valid_loader, criterion)
        predicted = valid_probability.argmax(axis=1)
        valid_summary = _prediction_summary(predicted, valid_probability, len(valid_indices))
        pd.DataFrame({"row_id": valid_indices, "true": labels[valid_indices], "pred": predicted,
                      "confidence": valid_probability.max(axis=1)}).to_csv(output / "validation_predictions.csv", index=False)
        test_probability = _predict(best_model, loaded["test_images"], config.batch_size)
        test_predicted = test_probability.argmax(axis=1).astype(np.int64)
        test_summary = _prediction_summary(test_predicted, test_probability, len(test_predicted))
    submission = loaded["sample_submission"].copy(deep=True)
    submission["Label"] = test_predicted
    submission_summary = validate_submission(submission, loaded["sample_submission"])
    submission.to_csv(output / "submission.csv", index=False)
    submission_summary["sha256"] = file_sha256(output / "submission.csv")
    submission_summary["prediction_validation"] = test_summary
    checkpoint = {"architecture": "DigitCNN", "model_parameters": model_parameters,
                  "best_epoch": best_epoch, "best_valid_loss": best_loss,
                  "selection": "strictly smaller validation loss; earliest epoch wins exact ties",
                  "state_dict_sha256": file_sha256(output / "best.pt"),
                  "reloaded_for_evaluation_and_submission": True, "weights_only": True}
    _write_json(output / "checkpoint.json", checkpoint)
    versions = {"python": platform.python_version()}
    for package in ("numpy", "pandas", "scikit-learn", "torch", "threadpoolctl"):
        versions[package] = importlib.metadata.version(package)
    metrics = {
        "data": loaded["audit"], "split": split, "seed": config.seed,
        "threads": config.threads, "device": "cpu", "environment": versions,
        "epochs_requested": config.epochs, "epochs_completed": len(history),
        "batch_size": config.batch_size, "learning_rate": config.learning_rate,
        "model_parameters": model_parameters, "best_epoch": best_epoch,
        "best_valid_loss": best_loss, "checkpoint": checkpoint,
        "cnn": {"accuracy": float(valid_accuracy), "loss": float(valid_loss),
                "confusion_matrix": confusion_matrix(labels[valid_indices], predicted, labels=list(range(10))).tolist(),
                "prediction_validation": valid_summary},
        "baselines": baselines, "submission": submission_summary,
        "total_seconds": round(time.perf_counter() - started, 3),
        "notes": ["Local validation score; no Kaggle upload or leaderboard score.",
                  "Validation influences checkpoint selection and is not an untouched final test set.",
                  "Seed and deterministic CPU operations do not guarantee bit-identical results across environments.",
                  "The saved model uses only the training split, not a later refit on all labeled data."],
        "paths": {name: str(output / name) for name in (
            "metrics.json", "history.csv", "best.pt", "checkpoint.json", "baseline_metrics.json",
            "split_assignments.csv", "validation_predictions.csv", "submission.csv")},
    }
    _write_json(output / "metrics.json", metrics)
    return metrics
