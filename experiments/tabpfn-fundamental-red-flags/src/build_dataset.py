"""Turn the raw SEC tables into one row per company per 10-K, with features and labels.

Output: data/dataset.parquet (not committed) and results/dataset_summary.csv.
"""

from __future__ import annotations

import argparse
from pathlib import Path

import numpy as np
import pandas as pd

from features import FEATURES, altman_z2, compute_features, deterioration_labels, piotroski_f
from tags import FLOW_TAGS, ITEMS, STOCK_TAGS, ALL_TAGS

NEXT_WINDOW_DAYS = 548  # about 18 months
MIN_REVENUE = 50e6
PRIOR_MIN_DAYS, PRIOR_MAX_DAYS = 330, 400


def load_subs(raw: Path) -> pd.DataFrame:
    subs = pd.concat([pd.read_parquet(f) for f in sorted((raw / "sub").glob("*.parquet"))], ignore_index=True)
    subs = subs[subs["form"] == "10-K"].copy()
    subs["filed"] = pd.to_datetime(subs["filed"], format="%Y%m%d", errors="coerce")
    subs["period"] = pd.to_datetime(subs["period"], format="%Y%m%d", errors="coerce")
    subs["sic"] = pd.to_numeric(subs["sic"], errors="coerce")
    subs["cik"] = pd.to_numeric(subs["cik"], errors="coerce").astype("Int64")
    return subs.dropna(subset=["filed", "period", "cik"]).drop_duplicates("adsh")


def pick_values(num: pd.DataFrame, periods: pd.Series) -> pd.DataFrame:
    """Return one row per adsh with item_cur and item_pri columns."""
    num = num.copy()
    num["value"] = pd.to_numeric(num["value"], errors="coerce")
    num["qtrs"] = pd.to_numeric(num["qtrs"], errors="coerce")
    num["ddate"] = pd.to_datetime(num["ddate"], format="%Y%m%d", errors="coerce")
    num = num.dropna(subset=["value", "ddate"])
    num["period"] = num["adsh"].map(periods)
    gap = (num["period"] - num["ddate"]).dt.days
    num["which"] = np.select([gap.abs() <= 7, gap.between(PRIOR_MIN_DAYS, PRIOR_MAX_DAYS)], ["cur", "pri"], "")
    num = num[num["which"] != ""]

    frames = []
    for specs, qtrs in ((FLOW_TAGS, 4), (STOCK_TAGS, 0)):
        part = num[num["qtrs"] == qtrs]
        for item, tags in specs.items():
            sel = part[part["tag"].isin(tags)].copy()
            sel["rank"] = sel["tag"].map({t: i for i, t in enumerate(tags)})
            # For each filing and year keep the highest-priority tag, then its first value.
            sel = sel.sort_values(["adsh", "which", "rank"]).drop_duplicates(["adsh", "which"])
            sel["col"] = item + "_" + sel["which"]
            frames.append(sel[["adsh", "col", "value"]])
    long = pd.concat(frames, ignore_index=True)
    wide = long.pivot_table(index="adsh", columns="col", values="value", aggfunc="first")
    for item in ITEMS:
        for sfx in ("_cur", "_pri"):
            if item + sfx not in wide:
                wide[item + sfx] = np.nan
    return wide


def load_values(raw: Path, subs: pd.DataFrame) -> pd.DataFrame:
    periods = subs.set_index("adsh")["period"]
    keep_adsh = set(subs["adsh"])
    tagset = set(ALL_TAGS)
    parts = []
    for f in sorted((raw / "num").glob("*.parquet")):
        num = pd.read_parquet(f)
        blank = ["", "nan", "None"]
        coreg_blank = num["coreg"].isna() | num["coreg"].isin(blank)
        if "segments" in num:
            # Keep whole-company facts only; segment and other dimensional facts are dropped.
            coreg_blank &= num["segments"].isna() | num["segments"].isin(blank)
        num = num[coreg_blank & num["adsh"].isin(keep_adsh) & num["tag"].isin(tagset) & num["uom"].isin(["USD", "shares"])]
        num = num[num["qtrs"].astype(str).isin(["0", "4"])]
        if len(num):
            parts.append(pick_values(num[["adsh", "tag", "ddate", "qtrs", "value"]], periods))
        print(f"{f.stem}: {len(num)} facts kept")
    return pd.concat(parts)


def build(raw: Path, data_end: pd.Timestamp) -> pd.DataFrame:
    subs = load_subs(raw)
    wide = load_values(raw, subs)
    df = subs.merge(wide, left_on="adsh", right_index=True, how="inner")
    # One 10-K per company per fiscal year: keep the first one filed.
    df = df.sort_values(["cik", "period", "filed"]).drop_duplicates(["cik", "period"], keep="first")
    df = df.sort_values(["cik", "filed"]).reset_index(drop=True)

    # The next 10-K (any size, any industry) of the same company.
    cur_cols = [f"{i}_cur" for i in ITEMS]
    nxt = df.groupby("cik")[cur_cols + ["filed", "period"]].shift(-1)
    in_window = (nxt["filed"] - df["filed"]).dt.days <= NEXT_WINDOW_DAYS
    has_next = nxt["filed"].notna() & in_window & (nxt["period"] > df["period"])
    nxt_vals = nxt[cur_cols].where(has_next, np.nan)
    labels = deterioration_labels(df[cur_cols], nxt_vals, has_next)

    feats = compute_features(df)
    out = pd.concat(
        [
            df[["adsh", "cik", "name", "sic", "countryba", "filed", "period", "fy", "revenue_cur", "assets_cur"]],
            feats,
            labels,
        ],
        axis=1,
    )
    out["piotroski_f"] = piotroski_f(df)
    out["altman_z2"] = altman_z2(df)
    out["filed_year"] = out["filed"].dt.year

    # Universe: US business address, non-financial, revenue of at least $50m.
    n0 = len(out)
    out = out[out["countryba"] == "US"]
    n1 = len(out)
    out = out[out["sic"].notna() & ~out["sic"].between(6000, 6999)]
    n2 = len(out)
    out = out[out["revenue_cur"] >= MIN_REVENUE]
    n3 = len(out)
    # The label window must have fully elapsed before the data ends.
    out = out[out["filed"] + pd.Timedelta(days=NEXT_WINDOW_DAYS) <= data_end]
    n4 = len(out)
    print(f"10-K rows {n0} -> US {n1} -> non-financial {n2} -> revenue >= $50m {n3} -> window complete {n4}")
    return out.reset_index(drop=True)


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--raw", default="data/raw")
    ap.add_argument("--out", default="data/dataset.parquet")
    ap.add_argument("--data-end", default="2026-09-30", help="last filing date covered by the raw data")
    args = ap.parse_args()
    ds = build(Path(args.raw), pd.Timestamp(args.data_end))
    Path(args.out).parent.mkdir(parents=True, exist_ok=True)
    ds.to_parquet(args.out, index=False)

    summary = ds.groupby("filed_year").agg(
        filings=("adsh", "size"),
        companies=("cik", "nunique"),
        label_all_known=("label_all", lambda s: int(s.notna().sum())),
        base_rate_all=("label_all", "mean"),
        label_core_known=("label_core", lambda s: int(s.notna().sum())),
        base_rate_core=("label_core", "mean"),
        no_next_10k=("no_next_10k", "mean"),
        fcf_turns_negative=("fcf_turns_negative", "mean"),
        op_margin_drop=("op_margin_drop", "mean"),
        revenue_drop=("revenue_drop", "mean"),
        feature_missing_share=("rev_growth", lambda s: 0.0),
    )
    summary["feature_missing_share"] = ds.groupby("filed_year")[FEATURES].apply(lambda g: g.isna().mean().mean())
    Path("results").mkdir(exist_ok=True)
    summary.round(4).to_csv("results/dataset_summary.csv")
    print(summary.round(3).to_string())


if __name__ == "__main__":
    main()
