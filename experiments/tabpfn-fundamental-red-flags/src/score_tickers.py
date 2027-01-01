#!/usr/bin/env python3
"""Score US stocks for fundamental red flags with the full-data LightGBM model.

The model is the winning model from the TabPFN red-flags experiment: LightGBM with the
experiment's fixed settings, trained on every labelled filing on the "all" label
(deterioration in the next 10-K, counting no further 10-K as deterioration), using the
same 18 features.

Usage (from the experiment folder):
    python src/score_tickers.py --train                 # fit once and save models/lgbm_all_full.txt
    python src/score_tickers.py MRNA NET BKNG           # score tickers with the saved model
    python src/score_tickers.py --tickers-file list.txt  # one ticker per line

Monthly runs only score: the saved model is reused, and the feature table for recent
annual filings is cached in data/scoring_features.parquet and rebuilt only when the raw
data changes. Outputs go to results/scores/<date>/scores.csv and scores.md.

This is a screen for stock ideas, never a buy or sell signal.
"""

from __future__ import annotations

import argparse
import json
import sys
import time
from datetime import date
from pathlib import Path

import numpy as np
import pandas as pd

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))

from build_dataset import MIN_REVENUE, pick_values  # noqa: E402
from features import FEATURES, compute_features  # noqa: E402
from tags import ALL_TAGS  # noqa: E402

ROOT = HERE.parent
MODEL_PATH = ROOT / "models" / "lgbm_all_full.txt"
META_PATH = ROOT / "models" / "lgbm_all_full.json"
CACHE_PATH = ROOT / "data" / "scoring_features.parquet"
TICKER_MAP = ROOT / "models" / "ticker_cik.csv"
RAW = ROOT / "data" / "raw"

# Annual reports scored. 10-K is what the model was trained on. 20-F / 40-F are looked up
# only to explain why a foreign filer is not scored.
ANNUAL_FORMS = ["10-K", "20-F", "40-F"]
RECENT_QUARTERS = 8  # raw quarters scanned for latest annual filings (2 years)
NOT_SEC = {"AUTO": "Auto Trader (UK)", "WKL": "Wolters Kluwer (NL)"}

FEATURE_LABELS = {
    "rev_growth": "revenue growth",
    "gross_margin": "gross margin",
    "gross_margin_chg": "gross margin change",
    "op_margin": "operating margin",
    "op_margin_chg": "operating margin change",
    "fcf_margin": "free cash flow margin",
    "fcf_margin_chg": "free cash flow margin change",
    "roa": "return on assets",
    "roa_chg": "return on assets change",
    "accruals": "accruals (profit vs cash flow)",
    "leverage": "debt / assets",
    "liab_to_assets": "liabilities / assets",
    "current_ratio": "current ratio",
    "interest_cover": "interest cover",
    "share_chg": "diluted share count change",
    "asset_turnover": "asset turnover",
    "log_assets": "company size (assets)",
    "log_revenue": "company size (revenue)",
}


def lgbm():
    """Same fixed LightGBM settings as src/train_eval.py."""
    from lightgbm import LGBMClassifier

    return LGBMClassifier(
        n_estimators=300,
        learning_rate=0.03,
        num_leaves=31,
        min_child_samples=50,
        subsample=0.8,
        subsample_freq=1,
        colsample_bytree=0.8,
        n_jobs=4,
        verbose=-1,
        random_state=0,
    )


def train(data: Path) -> None:
    ds = pd.read_parquet(data)
    ds = ds[ds["label_all"].notna()]
    t = time.time()
    model = lgbm()
    model.fit(ds[FEATURES], ds["label_all"].astype(int))
    MODEL_PATH.parent.mkdir(parents=True, exist_ok=True)
    model.booster_.save_model(str(MODEL_PATH))
    meta = {
        "label": "label_all",
        "features": FEATURES,
        "n_train": int(len(ds)),
        "train_filed_min": str(ds["filed"].min().date()),
        "train_filed_max": str(ds["filed"].max().date()),
        "base_rate": round(float(ds["label_all"].mean()), 4),
        "trained_on": date.today().isoformat(),
        "train_seconds": round(time.time() - t, 1),
    }
    META_PATH.write_text(json.dumps(meta, indent=2) + "\n")
    print(f"trained on {len(ds)} filings in {meta['train_seconds']}s -> {MODEL_PATH.relative_to(ROOT)}")


def quarter_files(table: str) -> list[Path]:
    return sorted((RAW / table).glob("*.parquet"))


def raw_fingerprint() -> str:
    files = quarter_files("sub") + quarter_files("num")
    return f"{len(files)}:{sum(f.stat().st_size for f in files)}:{max(f.stat().st_mtime_ns for f in files)}"


def build_scoring_features(rebuild: bool = False) -> pd.DataFrame:
    """One row per original annual filing in the last RECENT_QUARTERS raw quarters, with features."""
    fp = raw_fingerprint()
    if CACHE_PATH.exists() and not rebuild:
        cached = pd.read_parquet(CACHE_PATH)
        if cached.attrs.get("fingerprint") == fp or cached.get("_fingerprint", pd.Series([None])).iloc[0] == fp:
            return cached

    subs = pd.concat([pd.read_parquet(f).assign(_q=f.stem) for f in quarter_files("sub")], ignore_index=True)
    data_end = pd.to_datetime(subs["filed"], format="%Y%m%d", errors="coerce").max()
    recent_q = sorted(subs["_q"].unique())[-RECENT_QUARTERS:]
    subs = subs[subs["_q"].isin(recent_q) & subs["form"].isin(ANNUAL_FORMS)].copy()
    subs["filed"] = pd.to_datetime(subs["filed"], format="%Y%m%d", errors="coerce")
    subs["period"] = pd.to_datetime(subs["period"], format="%Y%m%d", errors="coerce")
    subs["sic"] = pd.to_numeric(subs["sic"], errors="coerce")
    subs["cik"] = pd.to_numeric(subs["cik"], errors="coerce").astype("Int64")
    subs = subs.dropna(subset=["filed", "period", "cik"]).drop_duplicates("adsh")

    periods = subs.set_index("adsh")["period"]
    keep = set(subs["adsh"])
    tagset = set(ALL_TAGS)
    parts, units = [], []
    for q in recent_q:
        num = pd.read_parquet(RAW / "num" / f"{q}.parquet")
        blank = ["", "nan", "None"]
        coreg_blank = num["coreg"].isna() | num["coreg"].isin(blank)
        if "segments" in num:
            coreg_blank &= num["segments"].isna() | num["segments"].isin(blank)
        num = num[coreg_blank & num["adsh"].isin(keep) & num["tag"].isin(tagset)]
        units.append(num[num["uom"] != "shares"].groupby("adsh")["uom"].agg(lambda s: s.mode().iloc[0]))
        num = num[num["uom"].isin(["USD", "shares"])]
        num = num[num["qtrs"].astype(str).isin(["0", "4"])]
        if len(num):
            parts.append(pick_values(num[["adsh", "tag", "ddate", "qtrs", "value"]], periods))
    wide = pd.concat(parts)
    wide = wide[~wide.index.duplicated()]
    df = subs.merge(wide, left_on="adsh", right_index=True, how="left")
    df["currency"] = df["adsh"].map(pd.concat(units))
    df = pd.concat([df, compute_features(df)], axis=1)
    df["data_end"] = data_end
    df["_fingerprint"] = fp
    keep_cols = ["adsh", "cik", "name", "sic", "countryba", "form", "filed", "period", "fy",
                 "revenue_cur", "currency", "data_end", "_fingerprint"] + FEATURES
    df = df[keep_cols].reset_index(drop=True)
    CACHE_PATH.parent.mkdir(parents=True, exist_ok=True)
    df.to_parquet(CACHE_PATH, index=False)
    return df


def load_ticker_map() -> dict[str, tuple[int, str]]:
    """Ticker -> (CIK, name), from models/ticker_cik.csv (built from the SEC submissions data)."""
    if not TICKER_MAP.exists():
        raise SystemExit(f"No ticker map at {TICKER_MAP}.")
    m = pd.read_csv(TICKER_MAP)
    return {str(t).upper(): (int(c), str(n)) for t, c, n in zip(m["ticker"], m["cik"], m["name"])}


def previous_country(ciks: pd.Series) -> pd.Series:
    """Most recent non-blank business country for each CIK (recent SEC rows sometimes leave it blank)."""
    subs = pd.concat(
        [pd.read_parquet(f, columns=["cik", "countryba", "filed"]) for f in quarter_files("sub")[-12:]],
        ignore_index=True,
    )
    subs["cik"] = pd.to_numeric(subs["cik"], errors="coerce").astype("Int64")
    subs = subs[subs["cik"].isin(set(ciks)) & subs["countryba"].notna() & (subs["countryba"] != "")]
    return subs.sort_values("filed").drop_duplicates("cik", keep="last").set_index("cik")["countryba"]


def flag_for(pct: float) -> str:
    if pct >= 90:
        return "red"
    if pct >= 70:
        return "amber"
    return "green"


def drivers(contrib: np.ndarray, values: pd.Series, n: int = 3) -> str:
    """Top n features pushing the score up (towards deterioration), from LightGBM SHAP values."""
    order = np.argsort(-contrib[:-1])  # last column is the base value
    out = []
    for i in order[:n]:
        if contrib[i] < 0.005:
            break
        f = FEATURES[i]
        v = values[f]
        vs = "missing" if pd.isna(v) else (f"{v:.2f}" if abs(v) >= 0.1 or v == 0 else f"{v:.3f}")
        out.append(f"{FEATURE_LABELS[f]} ({vs}, +{contrib[i]:.2f})")
    return "; ".join(out)


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("tickers", nargs="*", help="ticker symbols, e.g. MRNA NET")
    ap.add_argument("--tickers-file", help="file with one ticker per line")
    ap.add_argument("--train", action="store_true", help="(re)train and save the model, then exit unless tickers are given")
    ap.add_argument("--rebuild-features", action="store_true", help="rebuild the cached feature table")
    ap.add_argument("--out", default=None, help="output folder (default results/scores/<today>)")
    args = ap.parse_args()
    t0 = time.time()

    if args.train or not MODEL_PATH.exists():
        train(ROOT / "data" / "dataset.parquet")
        if not args.tickers and not args.tickers_file:
            return

    tickers = [t.upper() for t in args.tickers]
    if args.tickers_file:
        tickers += [ln.strip().upper() for ln in Path(args.tickers_file).read_text().splitlines() if ln.strip()]
    if not tickers:
        raise SystemExit("Give at least one ticker.")

    import lightgbm as lgb

    booster = lgb.Booster(model_file=str(MODEL_PATH))
    meta = json.loads(META_PATH.read_text())
    feats = build_scoring_features(args.rebuild_features)
    data_end = pd.Timestamp(feats["data_end"].iloc[0])
    tmap = load_ticker_map()

    # Latest original annual filing per company.
    tenk = feats[feats["form"] == "10-K"].sort_values(["cik", "period", "filed"])
    tenk = tenk.drop_duplicates(["cik", "period"], keep="first")
    latest = tenk.sort_values(["cik", "filed"]).drop_duplicates("cik", keep="last").copy()
    latest["prob"] = booster.predict(latest[FEATURES])

    # Reference: each company's latest 10-K filed in the 12 months up to the data end,
    # in the experiment's universe (US business address, non-financial, revenue >= $50m).
    ref = latest[
        (latest["filed"] > data_end - pd.DateOffset(years=1))
        & (latest["countryba"] == "US")
        & latest["sic"].notna()
        & ~latest["sic"].between(6000, 6999)
        & (latest["revenue_cur"] >= MIN_REVENUE)
    ]
    ref_scores = np.sort(ref["prob"].to_numpy())
    red_cut = float(np.quantile(ref_scores, 0.90))
    amber_cut = float(np.quantile(ref_scores, 0.70))

    prev_country = previous_country(latest["cik"])
    rows = []
    for t in tickers:
        row = {"ticker": t, "company": "", "cik": "", "form": "", "filing_period": "", "filed": "",
               "probability": np.nan, "percentile": np.nan, "flag": "", "drivers": "", "note": ""}
        if t in NOT_SEC:
            row["company"] = NOT_SEC[t]
            row["flag"] = "not scored"
            row["note"] = "UK/EU - not scored yet (does not file with the SEC)"
            rows.append(row)
            continue
        if t not in tmap:
            row["flag"] = "not scored"
            row["note"] = "ticker not found in the SEC ticker map"
            rows.append(row)
            continue
        cik, name = tmap[t]
        row["company"], row["cik"] = name, cik
        hit = latest[latest["cik"] == cik]
        if hit.empty:
            other = feats[(feats["cik"] == cik) & (feats["form"] != "10-K")].sort_values("filed")
            row["flag"] = "not scored"
            if len(other):
                o = other.iloc[-1]
                row["form"], row["filing_period"], row["filed"] = o["form"], o["period"].date().isoformat(), o["filed"].date().isoformat()
                cur = o["currency"] if isinstance(o["currency"], str) else "unknown"
                row["note"] = (f"latest annual report is a {o['form']} (period {row['filing_period']}, "
                               f"reported in {cur}); the model was trained on US 10-K filings in USD")
            else:
                row["note"] = f"no annual filing in the last {RECENT_QUARTERS} quarters of the data"
            rows.append(row)
            continue
        r = hit.iloc[0]
        p = float(r["prob"])
        pct = float(100.0 * np.searchsorted(ref_scores, p, side="right") / len(ref_scores))
        contrib = booster.predict(pd.DataFrame([r[FEATURES]]), pred_contrib=True)[0]
        notes = []
        country = r["countryba"] if isinstance(r["countryba"], str) and r["countryba"] else prev_country.get(cik, "")
        if country != "US":
            notes.append(f"business address {country or 'unknown'}: outside the US-address universe the model was trained on")
        if pd.notna(r["sic"]) and 6000 <= r["sic"] <= 6999:
            notes.append("financial company (SIC 6000-6999): outside the training universe")
        if pd.notna(r["revenue_cur"]) and r["revenue_cur"] < MIN_REVENUE:
            notes.append("revenue under $50m: outside the training universe")
        if r["filed"] <= data_end - pd.DateOffset(months=15):
            notes.append("latest 10-K is over 15 months old")
        missing = int(r[FEATURES].isna().sum())
        if missing:
            notes.append(f"{missing} of {len(FEATURES)} features missing")
        row.update({
            "form": "10-K",
            "filing_period": r["period"].date().isoformat(),
            "filed": r["filed"].date().isoformat(),
            "probability": round(p, 4),
            "percentile": round(pct, 1),
            "flag": flag_for(pct),
            "drivers": drivers(contrib, r),
            "note": "; ".join(notes),
        })
        rows.append(row)

    out = pd.DataFrame(rows)
    out_dir = Path(args.out) if args.out else ROOT / "results" / "scores" / date.today().isoformat()
    out_dir.mkdir(parents=True, exist_ok=True)
    out.to_csv(out_dir / "scores.csv", index=False)

    ref_start = (data_end - pd.DateOffset(years=1) + pd.Timedelta(days=1)).date()
    lines = [
        "# Red-flag scores",
        "",
        f"Data as of **{data_end.date()}** (latest filing date in the SEC data). "
        f"Percentiles compare against {len(ref_scores)} companies' latest 10-K filed from {ref_start} to {data_end.date()} "
        f"(US business address, non-financial, revenue at least $50m). "
        f"Red = top 10% (probability at least {red_cut:.3f}), amber = top 30% (at least {amber_cut:.3f}), else green.",
        "",
        f"Model: full-data LightGBM on the \"all\" label, trained on {meta['n_train']} labelled filings "
        f"filed {meta['train_filed_min']} to {meta['train_filed_max']}.",
        "",
        "Screen only: a red flag means look harder, not sell. It says nothing about valuation or share price.",
        "",
        "| Ticker | Company | Flag | Probability | Percentile | Filing period | Filed | Main drivers (value, SHAP) | Note |",
        "|---|---|---|---|---|---|---|---|---|",
    ]
    for r in out.itertuples():
        prob = "" if pd.isna(r.probability) else f"{r.probability:.3f}"
        pct = "" if pd.isna(r.percentile) else f"{r.percentile:.0f}"
        period = f"{r.form} {r.filing_period}".strip()
        lines.append(f"| {r.ticker} | {r.company} | {r.flag} | {prob} | {pct} | {period} | {r.filed} | {r.drivers} | {r.note} |")
    (out_dir / "scores.md").write_text("\n".join(lines) + "\n")
    print("\n".join(lines))
    print(f"\nwrote {out_dir / 'scores.csv'} and scores.md in {time.time() - t0:.1f}s")


if __name__ == "__main__":
    main()
