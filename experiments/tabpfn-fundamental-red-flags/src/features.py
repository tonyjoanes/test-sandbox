"""Feature, baseline-score and label calculations.

Everything here is a pure function of a DataFrame whose columns are raw line items
with a suffix: _cur for the fiscal year the 10-K reports and _pri for the prior-year
comparative printed in the same 10-K. So each row only uses numbers that were public
on the filing date.
"""

from __future__ import annotations

import numpy as np
import pandas as pd

FEATURES = [
    "rev_growth",
    "gross_margin",
    "gross_margin_chg",
    "op_margin",
    "op_margin_chg",
    "fcf_margin",
    "fcf_margin_chg",
    "roa",
    "roa_chg",
    "accruals",
    "leverage",
    "liab_to_assets",
    "current_ratio",
    "interest_cover",
    "share_chg",
    "asset_turnover",
    "log_assets",
    "log_revenue",
]

CLIP = 10.0  # ratios are clipped to [-10, 10] so a near-zero denominator cannot dominate


def _div(a: pd.Series, b: pd.Series) -> pd.Series:
    """Safe ratio: NaN when the denominator is missing or zero, then clipped."""
    with np.errstate(divide="ignore", invalid="ignore"):
        out = a / b.where(b != 0)
    return out.clip(-CLIP, CLIP)


def _col(df: pd.DataFrame, name: str) -> pd.Series:
    return df[name] if name in df else pd.Series(np.nan, index=df.index)


def gross_profit(df: pd.DataFrame, sfx: str) -> pd.Series:
    """Reported gross profit, or revenue minus cost of revenue when only that is tagged."""
    gp = _col(df, f"gross_profit{sfx}")
    derived = _col(df, f"revenue{sfx}") - _col(df, f"cost_of_revenue{sfx}")
    return gp.fillna(derived)


def fcf(df: pd.DataFrame, sfx: str) -> pd.Series:
    """Free cash flow = operating cash flow minus capex (capex treated as 0 if untagged)."""
    return _col(df, f"ocf{sfx}") - _col(df, f"capex{sfx}").fillna(0.0)


def debt(df: pd.DataFrame, sfx: str) -> pd.Series:
    """Long-term plus current debt. Missing parts count as 0 unless both are missing."""
    lt, cur = _col(df, f"debt_long{sfx}"), _col(df, f"debt_current{sfx}")
    total = lt.fillna(0.0) + cur.fillna(0.0)
    return total.where(lt.notna() | cur.notna())


def compute_features(df: pd.DataFrame) -> pd.DataFrame:
    """Return the model features for each filing row."""
    c = lambda n: _col(df, f"{n}_cur")  # noqa: E731
    p = lambda n: _col(df, f"{n}_pri")  # noqa: E731
    rev_c, rev_p = c("revenue"), p("revenue")
    gm_c, gm_p = _div(gross_profit(df, "_cur"), rev_c), _div(gross_profit(df, "_pri"), rev_p)
    om_c, om_p = _div(c("operating_income"), rev_c), _div(p("operating_income"), rev_p)
    fm_c, fm_p = _div(fcf(df, "_cur"), rev_c), _div(fcf(df, "_pri"), rev_p)
    roa_c, roa_p = _div(c("net_income"), c("assets")), _div(p("net_income"), p("assets"))
    out = pd.DataFrame(index=df.index)
    out["rev_growth"] = _div(rev_c, rev_p) - 1
    out["gross_margin"] = gm_c
    out["gross_margin_chg"] = gm_c - gm_p
    out["op_margin"] = om_c
    out["op_margin_chg"] = om_c - om_p
    out["fcf_margin"] = fm_c
    out["fcf_margin_chg"] = fm_c - fm_p
    out["roa"] = roa_c
    out["roa_chg"] = roa_c - roa_p
    out["accruals"] = _div(c("net_income") - c("ocf"), c("assets"))
    out["leverage"] = _div(debt(df, "_cur"), c("assets"))
    out["liab_to_assets"] = _div(c("liabilities"), c("assets"))
    out["current_ratio"] = _div(c("assets_current"), c("liabilities_current"))
    out["interest_cover"] = _div(c("operating_income"), c("interest_expense").abs())
    out["share_chg"] = _div(c("shares_diluted"), p("shares_diluted")) - 1
    out["asset_turnover"] = _div(rev_c, c("assets"))
    out["log_assets"] = np.log10(c("assets").where(c("assets") > 0))
    out["log_revenue"] = np.log10(rev_c.where(rev_c > 0))
    return out


def piotroski_f(df: pd.DataFrame) -> pd.Series:
    """Piotroski F-score (0 to 9) from one 10-K and its prior-year comparatives.

    Uses year-end assets instead of averages. A signal whose inputs are missing scores 0,
    which is the usual convention and slightly penalises sparse tagging.
    """
    c = lambda n: _col(df, f"{n}_cur")  # noqa: E731
    p = lambda n: _col(df, f"{n}_pri")  # noqa: E731
    roa_c, roa_p = _div(c("net_income"), c("assets")), _div(p("net_income"), p("assets"))
    lev_c, lev_p = _div(debt(df, "_cur"), c("assets")), _div(debt(df, "_pri"), p("assets"))
    cr_c = _div(c("assets_current"), c("liabilities_current"))
    cr_p = _div(p("assets_current"), p("liabilities_current"))
    gm_c, gm_p = _div(gross_profit(df, "_cur"), c("revenue")), _div(gross_profit(df, "_pri"), p("revenue"))
    at_c, at_p = _div(c("revenue"), c("assets")), _div(p("revenue"), p("assets"))
    signals = [
        roa_c > 0,
        c("ocf") > 0,
        roa_c > roa_p,
        c("ocf") > c("net_income"),
        lev_c < lev_p,
        cr_c > cr_p,
        c("shares_diluted") <= p("shares_diluted"),
        gm_c > gm_p,
        at_c > at_p,
    ]
    return sum(s.fillna(False).astype(int) for s in signals)


def altman_z2(df: pd.DataFrame) -> pd.Series:
    """Altman Z'' (the non-manufacturer, book-equity version), so no share price is needed.

    Z'' = 6.56 x working capital / assets + 3.26 x retained earnings / assets
          + 6.72 x EBIT / assets + 1.05 x book equity / total liabilities.
    EBIT is proxied by operating income. Lower means more distress.
    """
    c = lambda n: _col(df, f"{n}_cur")  # noqa: E731
    a = c("assets")
    wc = c("assets_current") - c("liabilities_current")
    liab = c("liabilities").fillna(a - c("equity"))
    return (
        6.56 * _div(wc, a)
        + 3.26 * _div(c("retained_earnings"), a)
        + 6.72 * _div(c("operating_income"), a)
        + 1.05 * _div(c("equity"), liab)
    )


def deterioration_labels(cur: pd.DataFrame, nxt: pd.DataFrame, has_next: pd.Series) -> pd.DataFrame:
    """Label each filing by what the company's next 10-K shows.

    cur and nxt hold the _cur line items of this 10-K and of the next one (aligned rows,
    nxt is all NaN when there is no next 10-K). Components:
      fcf_turns_negative:  FCF > 0 now and < 0 next year
      op_margin_drop:      operating margin falls by more than 5 percentage points
      revenue_drop:        revenue falls by more than 10%
      no_next_10k:         no further 10-K within the window (set by the caller)
    label_core is any of the first three; label_all adds no_next_10k. label_core is NaN
    when there is no next 10-K or none of its three components can be computed.
    """
    f_now, f_next = fcf(cur, "_cur"), fcf(nxt, "_cur")
    om_now = _div(_col(cur, "operating_income_cur"), _col(cur, "revenue_cur"))
    om_next = _div(_col(nxt, "operating_income_cur"), _col(nxt, "revenue_cur"))
    rev_ratio = _div(_col(nxt, "revenue_cur"), _col(cur, "revenue_cur"))

    comp = pd.DataFrame(index=cur.index)
    comp["fcf_turns_negative"] = (f_now > 0) & (f_next < 0)
    comp["op_margin_drop"] = (om_next - om_now) < -0.05
    comp["revenue_drop"] = (rev_ratio - 1) < -0.10
    computable = pd.concat(
        [f_now.notna() & f_next.notna(), om_now.notna() & om_next.notna(), rev_ratio.notna()], axis=1
    ).any(axis=1)
    core = comp[["fcf_turns_negative", "op_margin_drop", "revenue_drop"]].any(axis=1).astype(float)
    comp["no_next_10k"] = ~has_next
    comp["label_core"] = core.where(has_next & computable)
    comp["label_all"] = np.where(~has_next, 1.0, comp["label_core"])
    return comp
