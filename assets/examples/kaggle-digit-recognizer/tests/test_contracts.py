"""Small synthetic checks; none of these numbers are Kaggle competition results."""
from contextlib import redirect_stdout
import importlib.util
import io
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.dont_write_bytecode = True
SOURCE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SOURCE))

import numpy as np
import pandas as pd

from data import (DataContractError, PIXEL_COLUMNS, _validate_frames, load_data,
                  make_split, validate_submission)

HAS_SKLEARN = importlib.util.find_spec("sklearn") is not None
HAS_TORCH = importlib.util.find_spec("torch") is not None


def fixture_frames():
    pixels = np.zeros((100, 784), dtype=np.int16)
    pixels[:, 0] = np.arange(100)
    pixels[:, 31] = 255
    train = pd.DataFrame(pixels, columns=PIXEL_COLUMNS)
    train.insert(0, "label", np.arange(100) % 10)
    test = pd.DataFrame(np.zeros((20, 784), dtype=np.int16), columns=PIXEL_COLUMNS)
    test["pixel0"] = np.arange(200, 220)
    sample = pd.DataFrame({"ImageId": np.arange(1, 21), "Label": np.zeros(20, dtype=np.int64)})
    return train, test, sample


def synthetic_payload():
    payload = _validate_frames(*fixture_frames(), expected_train_rows=100, expected_test_rows=20)
    payload["audit"]["data_source"] = "synthetic contract fixture; not competition data"
    return payload


class DataContractTests(unittest.TestCase):
    def validate(self, *frames):
        return _validate_frames(*frames, expected_train_rows=100, expected_test_rows=20)

    def test_pixel_position_dtype_and_normalization(self):
        result = self.validate(*fixture_frames())
        self.assertEqual(result["X"].shape, (100, 1, 28, 28))
        self.assertEqual(result["X_test"].shape, (20, 1, 28, 28))
        self.assertEqual(result["X"].dtype, np.float32)
        self.assertEqual(result["y"].dtype, np.int64)
        self.assertEqual(result["X"][0, 0, 1, 3], 1.0)  # pixel31 is row 1, column 3.
        self.assertAlmostEqual(float(result["X_test"][0, 0, 0, 0]), 200 / 255, places=6)
        self.assertIs(result["X"], result["images"])

    def test_rejects_reordered_or_extra_feature_columns(self):
        for changed in (list(reversed(PIXEL_COLUMNS)), ["label"] + PIXEL_COLUMNS):
            train, test, sample = fixture_frames()
            if changed[0] == "label":
                test.insert(0, "label", 0)
            else:
                test = test[changed]
            with self.subTest(columns=changed[:2]), self.assertRaises(DataContractError):
                self.validate(train, test, sample)

    def test_rejects_missing_feature(self):
        train, test, sample = fixture_frames()
        with self.assertRaises(DataContractError):
            self.validate(train.drop(columns="pixel783"), test, sample)

    def test_rejects_out_of_range_fractional_and_nonfinite_pixels(self):
        for value in (-1, 256, .5, np.nan, np.inf):
            train, test, sample = fixture_frames()
            test = test.astype(float)
            test.loc[0, "pixel2"] = value
            with self.subTest(value=value), self.assertRaises(DataContractError):
                self.validate(train, test, sample)

    def test_rejects_invalid_or_missing_labels(self):
        for value in (-1, 10, .5, np.nan):
            train, test, sample = fixture_frames()
            train = train.astype(float)
            train.loc[0, "label"] = value
            with self.subTest(value=value), self.assertRaises(DataContractError):
                self.validate(train, test, sample)

    def test_requires_all_ten_training_classes(self):
        train, test, sample = fixture_frames()
        train.loc[train["label"] == 9, "label"] = 8
        with self.assertRaises(DataContractError):
            self.validate(train, test, sample)

    def test_sample_id_order_and_duplicate_ids_are_rejected(self):
        for ids in (np.arange(20, 0, -1), np.ones(20, dtype=int)):
            train, test, sample = fixture_frames()
            sample["ImageId"] = ids
            with self.assertRaises(DataContractError):
                self.validate(train, test, sample)

    def test_public_loader_does_not_accept_tiny_data_as_competition_data(self):
        with tempfile.TemporaryDirectory() as temporary:
            for name, frame in zip(("train.csv", "test.csv", "sample_submission.csv"), fixture_frames()):
                frame.to_csv(Path(temporary) / name, index=False)
            with self.assertRaisesRegex(DataContractError, "42000"):
                load_data(temporary)

    def test_missing_csv_is_not_replaced_with_another_dataset(self):
        with tempfile.TemporaryDirectory() as temporary:
            with self.assertRaisesRegex(DataContractError, "Missing competition input"):
                load_data(temporary)

    def test_identical_images_with_conflicting_labels_fail(self):
        train, test, sample = fixture_frames()
        train.loc[1, PIXEL_COLUMNS] = train.loc[0, PIXEL_COLUMNS].to_numpy()
        with self.assertRaisesRegex(DataContractError, "conflicting"):
            self.validate(train, test, sample)

    def test_identical_images_with_same_label_are_counted_without_deleting(self):
        train, test, sample = fixture_frames()
        train.loc[10, PIXEL_COLUMNS] = train.loc[0, PIXEL_COLUMNS].to_numpy()
        result = self.validate(train, test, sample)
        self.assertEqual(result["audit"]["duplicate_extra_rows"], 1)
        self.assertEqual(result["audit"]["duplicate_groups"], 1)
        self.assertEqual(len(result["y"]), 100)

    def test_shared_submission_validator_checks_integer_dtypes_and_row_order(self):
        _, _, sample = fixture_frames()
        self.assertEqual(validate_submission(sample, sample)["rows"], 20)
        for bad in (sample.iloc[::-1], sample.assign(Label=.5), sample.assign(Label=0.0),
                    sample.assign(ImageId=sample["ImageId"].astype(float)), sample.iloc[:19]):
            with self.subTest(rows=len(bad)), self.assertRaises(DataContractError):
                validate_submission(bad, sample)


@unittest.skipUnless(HAS_SKLEARN, "Install the pinned scikit-learn dependency for split checks")
class SplitTests(unittest.TestCase):
    def test_stratified_split_is_reproducible_disjoint_and_complete(self):
        payload = synthetic_payload()
        train, valid, meta = make_split(payload["y"], payload["image_hashes"], seed=42)
        again = make_split(payload["y"], payload["image_hashes"], seed=42)
        np.testing.assert_array_equal(train, again[0])
        np.testing.assert_array_equal(valid, again[1])
        self.assertFalse(set(train) & set(valid))
        self.assertEqual(set(train) | set(valid), set(range(100)))
        self.assertEqual((len(train), len(valid)), (80, 20))
        self.assertEqual(meta["valid_class_counts"], [2] * 10)

    def test_identical_image_groups_do_not_cross_the_split(self):
        labels = np.repeat(np.arange(10), 20)
        hashes = np.array([f"class-{label}-group-{within // 2}"
                           for label in range(10) for within in range(20)])
        train, valid, meta = make_split(labels, hashes, seed=42)
        self.assertFalse(set(hashes[train]) & set(hashes[valid]))
        self.assertEqual(len(train) + len(valid), 200)
        self.assertEqual(meta["shared_image_groups"], 0)
        self.assertIn("StratifiedGroupKFold", meta["strategy"])


@unittest.skipUnless(HAS_SKLEARN and HAS_TORCH, "Install the pinned CPU PyTorch and scikit-learn dependencies")
class ModelAndOutputTests(unittest.TestCase):
    def test_model_has_ten_logits_and_expected_parameter_count(self):
        import torch
        from model import DigitCNN
        model = DigitCNN()
        self.assertEqual(tuple(model(torch.zeros(3, 1, 28, 28)).shape), (3, 10))
        self.assertEqual(sum(p.numel() for p in model.parameters()), 20490)
        with self.assertRaises(ValueError):
            model(torch.zeros(3, 28, 28, 1))

    def test_best_model_loader_restores_saved_weights_in_eval_mode(self):
        import torch
        from model import DigitCNN, load_best_model
        with tempfile.TemporaryDirectory() as temporary:
            model = DigitCNN()
            initial = {key: value.clone() for key, value in model.state_dict().items()}
            path = Path(temporary) / "best.pt"
            torch.save(model.state_dict(), path)
            with torch.no_grad():
                for parameter in model.parameters():
                    parameter.add_(100)
            restored = load_best_model(path)
            self.assertFalse(restored.training)
            for key, value in restored.state_dict().items():
                self.assertTrue(torch.equal(value, initial[key]))

    def test_output_submission_never_reorders_ids_or_accepts_fractional_labels(self):
        from train import _prediction_summary, validate_submission as training_validator
        self.assertIs(training_validator, validate_submission)
        _, _, sample = fixture_frames()
        self.assertTrue(training_validator(sample, sample)["valid"])
        for changed in (sample.iloc[::-1], sample.assign(Label=.5), sample.assign(Label=0.0), sample.iloc[:-1]):
            with self.subTest(rows=len(changed)), self.assertRaises(DataContractError):
                training_validator(changed, sample)
        probability = np.zeros((2, 10))
        probability[:, 0] = 1
        self.assertTrue(_prediction_summary(np.array([0, 0]), probability, 2)["labels_match_probability_argmax"])
        with self.assertRaises(ValueError):
            _prediction_summary(np.array([0, 1]), probability, 2)

    def test_two_epoch_synthetic_smoke_writes_consistent_artifacts(self):
        from train import run_experiment
        payload = synthetic_payload()
        with tempfile.TemporaryDirectory() as temporary:
            output = Path(temporary) / "run"
            with patch("train.load_data", return_value=payload), redirect_stdout(io.StringIO()):
                metrics = run_experiment({"data_dir": Path(temporary) / "input", "output_dir": output,
                                          "epochs": 2, "batch_size": 40, "threads": 1,
                                          "logistic_max_iter": 2})
            history = pd.read_csv(output / "history.csv")
            self.assertEqual(metrics["epochs_completed"], 2)
            self.assertEqual(metrics["best_epoch"], int(history.loc[history["valid_loss"].idxmin(), "epoch"]))
            self.assertAlmostEqual(metrics["cnn"]["loss"], metrics["best_valid_loss"], places=6)
            self.assertEqual(metrics["model_parameters"], 20490)
            self.assertIn("synthetic", metrics["data"]["data_source"])
            self.assertTrue(metrics["checkpoint"]["reloaded_for_evaluation_and_submission"])
            self.assertFalse(metrics["submission"]["uploaded_to_kaggle"])
            self.assertIsNone(metrics["submission"]["kaggle_score"])
            assignments = pd.read_csv(output / "split_assignments.csv")
            self.assertEqual(set(assignments["split"]), {"train", "valid"})
            valid = pd.read_csv(output / "validation_predictions.csv")
            np.testing.assert_array_equal(valid["row_id"], assignments.loc[assignments["split"] == "valid", "row_id"])
            self.assertEqual(metrics["baselines"]["dummy"]["valid_rows"], len(valid))
            self.assertEqual(metrics["baselines"]["logistic_regression"]["valid_rows"], len(valid))
            self.assertFalse(metrics["baselines"]["logistic_regression"]["converged"])
            self.assertTrue(metrics["baselines"]["logistic_regression"]["warnings"])
            with (output / "metrics.json").open(encoding="utf-8") as stream:
                json.load(stream)
            for name, path in metrics["paths"].items():
                self.assertTrue(Path(path).is_file(), name)


if __name__ == "__main__":
    unittest.main(verbosity=2)
