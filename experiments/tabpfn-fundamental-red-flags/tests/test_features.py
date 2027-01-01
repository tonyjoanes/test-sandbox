"""Unit tests for the feature, score and label calculations on tiny fixture data."""

from pathlib import Path

import numpy as np
import pandas as pd
import pytest

from features import altman_z2, compute_features, deterioration_labels, piotroski_f

FIXTURE = Path(__file__).parent / "fixtures" / "filings.csv"


@pytest.fixture()
def filings() -> pd.DataFrame:
    return pd.read_csv(FIXTURE).set_index("name")


def test_growth_and_margins(filings):
    f = compute_features(filings).loc["steady"]
    assert f["rev_growth"] == pytest.approx(1000 / 900 - 1)
    assert f["op_margin"] == pytest.approx(0.15)
    assert f["op_margin_chg"] == pytest.approx(0.15 - 126 / 900)
    assert f["fcf_margin"] == pytest.approx((180 - 40) / 1000)
    assert f["gross_margin"] == pytest.approx(0.40)  # derived from revenue minus cost of revenue
    assert f["accruals"] == pytest.approx((100 - 180) / 2000)
    assert f["leverage"] == pytest.approx(350 / 2000)
    assert f["current_ratio"] == pytest.approx(2.0)
    assert f["interest_cover"] == pytest.approx(10.0)  # 150 / 10 = 15, clipped to 10
    assert f["share_chg"] == pytest.approx(100 / 102 - 1)
    assert f["log_assets"] == pytest.approx(np.log10(2000))


def test_reported_gross_profit_wins_and_missing_stays_missing(filings):
    f = compute_features(filings)
    assert f.loc["reported_gp", "gross_margin"] == pytest.approx(0.40)
    assert np.isnan(f.loc["reported_gp", "fcf_margin"])
    assert np.isnan(f.loc["reported_gp", "current_ratio"])


def test_zero_denominator_is_missing_and_ratios_are_clipped(filings):
    f = compute_features(filings)
    # Interest expense of 0 must not produce an infinite interest cover.
    assert np.isnan(f.loc["derived_gp", "interest_cover"])
    ratios = f.drop(columns=["log_assets", "log_revenue"])
    assert ratios.abs().max().max() <= 10


def test_missing_capex_counts_as_zero(filings):
    f = compute_features(filings).loc["derived_gp"]
    assert f["fcf_margin"] == pytest.approx(-5 / 200)


def test_piotroski_steady_company(filings):
    score = piotroski_f(filings).loc["steady"]
    # ROA>0, OCF>0, ROA up (0.05 vs 0.0474), OCF>NI, leverage down, current ratio up,
    # shares down, gross margin flat (not up), asset turnover up (0.5 vs 0.4737).
    assert score == 8


def test_piotroski_missing_inputs_score_zero(filings):
    # Only revenue, gross profit and current assets are tagged, so the only computable
    # signal is the gross margin rise (40% vs 37.5%). Every other signal scores 0.
    assert piotroski_f(filings).loc["reported_gp"] == 1


def test_altman_z2(filings):
    z = altman_z2(filings).loc["steady"]
    expected = 6.56 * 400 / 2000 + 3.26 * 500 / 2000 + 6.72 * 150 / 2000 + 1.05 * 1000 / 1000
    assert z == pytest.approx(expected)


def _items(rows):
    return pd.DataFrame(rows, columns=["revenue_cur", "operating_income_cur", "ocf_cur", "capex_cur"])


def test_labels_each_component():
    cur = _items([[100, 20, 30, 10], [100, 20, 30, 10], [100, 20, 30, 10], [100, 20, 30, 10], [100, 20, 30, 10]])
    nxt = _items([
        [105, 21, 31, 10],  # fine
        [100, 20, 5, 10],  # FCF turns negative
        [100, 14, 30, 10],  # margin 20% -> 14%: drop of 6 points
        [85, 17, 30, 10],  # revenue -15%, margin unchanged
        [np.nan] * 4,  # no next 10-K
    ])
    has_next = pd.Series([True, True, True, True, False])
    lab = deterioration_labels(cur, nxt, has_next)
    assert lab["label_core"].iloc[:4].tolist() == [0.0, 1.0, 1.0, 1.0]
    assert lab["fcf_turns_negative"].tolist()[:4] == [False, True, False, False]
    assert lab["op_margin_drop"].tolist()[:4] == [False, False, True, False]
    assert lab["revenue_drop"].tolist()[:4] == [False, False, False, True]
    assert np.isnan(lab["label_core"].iloc[4])
    assert lab["label_all"].tolist() == [0.0, 1.0, 1.0, 1.0, 1.0]


def test_label_thresholds_are_strict():
    cur = _items([[100, 20, 30, 10], [100, 20, 30, 10]])
    nxt = _items([[100, 15.5, 30, 10], [91, 18.2, 30, 10]])  # 4.5 point drop; revenue -9%
    lab = deterioration_labels(cur, nxt, pd.Series([True, True]))
    assert lab["label_core"].tolist() == [0.0, 0.0]


def test_fcf_already_negative_is_not_a_new_red_flag():
    cur = _items([[100, 20, 5, 10]])
    nxt = _items([[100, 20, 4, 10]])
    lab = deterioration_labels(cur, nxt, pd.Series([True]))
    assert lab["fcf_turns_negative"].iloc[0] == np.False_
    assert lab["label_core"].iloc[0] == 0.0


def test_uncomputable_next_filing_is_missing_not_negative():
    cur = _items([[100, 20, 30, 10]])
    nxt = _items([[np.nan] * 4])
    lab = deterioration_labels(cur, nxt, pd.Series([True]))
    assert np.isnan(lab["label_core"].iloc[0])
    assert np.isnan(lab["label_all"].iloc[0])
