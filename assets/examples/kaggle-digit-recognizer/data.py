"""Read the separately downloaded Digit Recognizer competition CSV files."""
from __future__ import annotations

from collections import Counter
import hashlib
from pathlib import Path

import numpy as np
import pandas as pd

PIXEL_COLUMNS = [f"pixel{i}" for i in range(784)]
TRAIN_ROWS = 42_000
TEST_ROWS = 28_000


class DataContractError(ValueError):
    """An input does not match this competition's explicitly checked schema."""


def file_sha256(path):
    digest = hashlib.sha256()
    with Path(path).open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def _integers(frame, name, low, high):
    try:
        values = frame.to_numpy(dtype=np.float64, copy=False)
    except (TypeError, ValueError) as error:
        raise DataContractError(f"{name}: all values must be numeric") from error
    if not np.isfinite(values).all():
        raise DataContractError(f"{name}: missing or non-finite values are not accepted")
    if ((values < low) | (values > high)).any():
        raise DataContractError(f"{name}: values must be in [{low}, {high}]")
    if not np.equal(values, np.floor(values)).all():
        raise DataContractError(f"{name}: values must be integers")
    return values


def _validate_frames(train, test, sample, *, expected_train_rows=TRAIN_ROWS,
                     expected_test_rows=TEST_ROWS):
    """Shared validator; smaller row expectations are reserved for synthetic tests."""
    for name, frame, columns, rows in (
        ("train.csv", train, ["label"] + PIXEL_COLUMNS, expected_train_rows),
        ("test.csv", test, PIXEL_COLUMNS, expected_test_rows),
        ("sample_submission.csv", sample, ["ImageId", "Label"], expected_test_rows),
    ):
        if list(frame.columns) != columns:
            raise DataContractError(f"{name}: unexpected columns or column order")
        if len(frame) != rows or len(frame) == 0:
            raise DataContractError(f"{name}: expected {rows} rows, received {len(frame)}")
    labels = _integers(train[["label"]], "training labels", 0, 9).ravel().astype(np.int64)
    if set(np.unique(labels)) != set(range(10)):
        raise DataContractError("train.csv: this workshop requires all ten digit classes")
    train_pixels = _integers(train[PIXEL_COLUMNS], "training pixels", 0, 255).astype(np.uint8)
    test_pixels = _integers(test, "test pixels", 0, 255).astype(np.uint8)
    ids = _integers(sample[["ImageId"]], "sample ImageId", 1, expected_test_rows).ravel().astype(np.int64)
    if not np.array_equal(ids, np.arange(1, expected_test_rows + 1)):
        raise DataContractError("sample_submission.csv: ImageId must be 1..N in the original test row order")
    _integers(sample[["Label"]], "sample Label", 0, 9)
    hashes = np.array([hashlib.sha256(row.tobytes()).hexdigest() for row in train_pixels])
    test_hashes = np.array([hashlib.sha256(row.tobytes()).hexdigest() for row in test_pixels])
    counts = Counter(hashes.tolist())
    grouped_labels = {}
    for image_hash, label in zip(hashes, labels):
        if image_hash in grouped_labels and grouped_labels[image_hash] != int(label):
            raise DataContractError("Identical training images have conflicting labels; inspect the source")
        grouped_labels[image_hash] = int(label)
    # A fixed division by 255 learns no statistics from validation or test rows.
    images = train_pixels.astype(np.float32).reshape(-1, 1, 28, 28) / np.float32(255)
    test_images = test_pixels.astype(np.float32).reshape(-1, 1, 28, 28) / np.float32(255)
    return {
        "images": images, "labels": labels, "test_images": test_images,
        "X": images, "y": labels, "X_test": test_images,
        "sample_submission": sample.copy(deep=True), "image_hashes": hashes,
        "audit": {
            "train_rows": len(train), "test_rows": len(test), "pixel_columns": 784,
            "train_class_counts": {str(label): int((labels == label).sum()) for label in range(10)},
            "duplicate_extra_rows": int(sum(count - 1 for count in counts.values())),
            "duplicate_groups": int(sum(count > 1 for count in counts.values())),
            "train_test_identical_image_groups": len(set(hashes) & set(test_hashes)),
            "normalization": "float32 pixel / 255; fixed transformation, no fitted statistics",
            "image_shape": [1, 28, 28], "data_source": "user-supplied competition CSV files",
        },
    }


def load_data(data_dir):
    directory = Path(data_dir).resolve()
    paths = {name: directory / name for name in ("train.csv", "test.csv", "sample_submission.csv")}
    for path in paths.values():
        if not path.is_file():
            raise DataContractError(f"Missing competition input: {path.name}")
    try:
        # float64 preserves validation of fractional input; no values are imputed.
        frames = {name: pd.read_csv(path) for name, path in paths.items()}
    except (OSError, ValueError, pd.errors.ParserError) as error:
        raise DataContractError(f"Could not parse the competition CSV files: {error}") from error
    result = _validate_frames(frames["train.csv"], frames["test.csv"], frames["sample_submission.csv"])
    result["audit"]["files"] = {name: {"sha256": file_sha256(path), "bytes": path.stat().st_size}
                                    for name, path in paths.items()}
    return result


def make_split(labels, image_hashes, *, seed=42):
    """Use the same held-out indices for every model, keeping identical images together."""
    from sklearn.model_selection import StratifiedGroupKFold, train_test_split

    labels = np.asarray(labels, dtype=np.int64)
    image_hashes = np.asarray(image_hashes)
    if len(labels) != len(image_hashes) or len(labels) == 0:
        raise DataContractError("Split labels and image hashes must have the same nonzero length")
    indices = np.arange(len(labels))
    duplicates = len(np.unique(image_hashes)) < len(labels)
    if duplicates:
        groups_per_label = {label: len(np.unique(image_hashes[labels == label])) for label in range(10)}
        if min(groups_per_label.values()) < 5:
            raise DataContractError("Grouped 5-fold split requires at least five image groups per class")
        splitter = StratifiedGroupKFold(n_splits=5, shuffle=True, random_state=seed)
        train_indices, valid_indices = next(splitter.split(indices, labels, groups=image_hashes))
        strategy = "first fold of StratifiedGroupKFold(5), identical-image SHA256 groups"
    else:
        train_indices, valid_indices = train_test_split(indices, test_size=.2, random_state=seed,
                                                        stratify=labels)
        strategy = "stratified train_test_split(test_size=0.2)"
    overlap = set(image_hashes[train_indices]) & set(image_hashes[valid_indices])
    if overlap or set(train_indices) & set(valid_indices):
        raise DataContractError("Training and validation must not share rows or identical-image groups")
    if len(train_indices) + len(valid_indices) != len(labels):
        raise DataContractError("Split must cover every labeled row exactly once")
    if set(np.unique(labels[train_indices])) != set(range(10)) or set(np.unique(labels[valid_indices])) != set(range(10)):
        raise DataContractError("Both split partitions must contain all ten classes")
    return np.sort(train_indices), np.sort(valid_indices), {
        "strategy": strategy, "seed": seed, "train_rows": len(train_indices),
        "valid_rows": len(valid_indices), "valid_fraction": len(valid_indices) / len(labels),
        "shared_image_groups": len(overlap), "train_class_counts": np.bincount(labels[train_indices], minlength=10).tolist(),
        "valid_class_counts": np.bincount(labels[valid_indices], minlength=10).tolist(),
        "indices_sha256": hashlib.sha256(np.concatenate([np.sort(train_indices), [-1],
                                                         np.sort(valid_indices)]).astype("<i8").tobytes()).hexdigest(),
    }


def validate_submission(submission, sample):
    """Check output against the validated sample, requiring integer ID/label dtypes.

    Integer-valued floats such as ``0.0`` are intentionally rejected. This is the
    single implementation, also re-exported as ``train.validate_submission``.
    """
    if list(submission.columns) != ["ImageId", "Label"] or len(submission) != len(sample):
        raise DataContractError("Submission columns and row count must match sample_submission.csv")
    ids = submission["ImageId"].to_numpy()
    if not np.issubdtype(ids.dtype, np.integer) or not np.array_equal(ids, sample["ImageId"].to_numpy()):
        raise DataContractError("Submission integer IDs must preserve the sample/test row order")
    labels = submission["Label"].to_numpy()
    if not np.issubdtype(labels.dtype, np.integer) or not np.isin(labels, np.arange(10)).all():
        raise DataContractError("Submission Label must have an integer dtype and contain values 0..9")
    return {"valid": True, "rows": len(submission), "columns": ["ImageId", "Label"],
            "ids_match_sample_in_order": True, "integer_labels_in_range": True,
            "label_counts": np.bincount(labels, minlength=10).tolist(),
            "uploaded_to_kaggle": False, "kaggle_score": None}
