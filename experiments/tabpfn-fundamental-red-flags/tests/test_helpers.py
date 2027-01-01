"""Tests for the quarter list and the top-decile precision metric."""

import numpy as np
import pytest

from download import quarters
from train_eval import metrics, top_precision


def test_quarters_span_years():
    assert quarters("2009q3", "2010q2") == ["2009q3", "2009q4", "2010q1", "2010q2"]


def test_top_precision_picks_highest_scores():
    y = np.array([1, 0, 1, 0, 0, 0, 0, 0, 0, 1] * 2)
    score = np.array([9, 0, 8, 0, 0, 0, 0, 0, 0, 1] * 2, dtype=float)
    # Top 10% of 20 rows is the 2 rows scored 9, both positive.
    assert top_precision(y, score) == 1.0


def test_metrics_lift_is_precision_over_base_rate():
    rng = np.random.default_rng(1)
    y = rng.integers(0, 2, 500)
    score = y + rng.normal(0, 1, 500)
    m = metrics(y, score)
    assert m["top10_lift"] == pytest.approx(m["top10_precision"] / m["base_rate"])
    assert 0.5 < m["roc_auc"] <= 1.0
