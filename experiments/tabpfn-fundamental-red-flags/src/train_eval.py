"""Walk-forward evaluation of TabPFN against simple baselines.

For each test year Y, models train on filings from years up to Y-2 and score filings
from year Y. The one-year gap is an embargo: a label for a filing made in year Y-1 is
only known once the next 10-K arrives (up to 18 months later), so using Y-1 filings to
train would leak outcomes that were not yet known when the year-Y filings came out.

Writes results/metrics_by_year.csv (committed) and results/predictions.parquet (not).
"""

from __future__ import annotations

import argparse
import time
import warnings
from pathlib import Path

import numpy as np
import pandas as pd
from lightgbm import LGBMClassifier
from sklearn.impute import SimpleImputer
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import average_precision_score, roc_auc_score
from sklearn.model_selection import train_test_split
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

from features import FEATURES

warnings.filterwarnings("ignore")

LABELS = {"all": "label_all", "core": "label_core"}
TOP_FRACTION = 0.10


def top_precision(y: np.ndarray, score: np.ndarray, frac: float = TOP_FRACTION, seed: int = 0) -> float:
    """Share of true positives among the riskiest frac of rows. Ties are broken at random."""
    rng = np.random.default_rng(seed)
    k = max(1, int(round(len(y) * frac)))
    order = np.lexsort((rng.random(len(y)), -score))
    return float(np.mean(y[order[:k]]))


def metrics(y: np.ndarray, score: np.ndarray) -> dict[str, float]:
    base = float(np.mean(y))
    p10 = top_precision(y, score)
    return {
        "roc_auc": roc_auc_score(y, score),
        "pr_auc": average_precision_score(y, score),
        "top10_precision": p10,
        "base_rate": base,
        "top10_lift": p10 / base if base > 0 else np.nan,
    }


def logreg() -> object:
    return make_pipeline(
        SimpleImputer(strategy="median", add_indicator=True),
        StandardScaler(),
        LogisticRegression(C=1.0, max_iter=5000),
    )


def lgbm() -> LGBMClassifier:
    # Ordinary, untuned settings chosen before looking at test results.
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


def tabpfn_v2(n_train: int):
    from tabpfn import TabPFNClassifier
    from tabpfn.constants import ModelVersion

    # TabPFN v2 was pretrained on tables of up to 10,000 rows. The package refuses more than
    # 1,000 rows on CPU by default as a speed guard; ignore_pretraining_limits lifts that guard.
    return TabPFNClassifier.create_default_for_version(
        ModelVersion.V2, device="cpu", ignore_pretraining_limits=n_train > 1000, random_state=0
    )


def fit_score(model, Xtr, ytr, Xte) -> np.ndarray:
    model.fit(Xtr, ytr)
    return model.predict_proba(Xte)[:, 1]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--data", default="data/dataset.parquet")
    ap.add_argument("--first-test-year", type=int, default=2015)
    ap.add_argument("--last-test-year", type=int, default=2025)
    ap.add_argument("--subsample", type=int, nargs="+", default=[1000, 3000])
    ap.add_argument("--seeds", type=int, default=3)
    ap.add_argument("--variants", nargs="+", default=["all", "core"])
    ap.add_argument("--skip-tabpfn", action="store_true")
    ap.add_argument("--out", default="results")
    args = ap.parse_args()

    ds = pd.read_parquet(args.data)
    out = Path(args.out)
    out.mkdir(exist_ok=True)
    rows, preds, timings = [], [], []

    for variant in args.variants:
        label = LABELS[variant]
        d = ds[ds[label].notna()].reset_index(drop=True)
        for year in range(args.first_test_year, args.last_test_year + 1):
            tr, te = d[d["filed_year"] <= year - 2], d[d["filed_year"] == year]
            if len(te) == 0:
                continue
            Xtr, ytr = tr[FEATURES].to_numpy(float), tr[label].to_numpy(int)
            Xte, yte = te[FEATURES].to_numpy(float), te[label].to_numpy(int)
            scores: dict[tuple[str, int], np.ndarray] = {}
            n_train = {}

            # Rule-based scores: no training. Higher score = riskier.
            scores[("piotroski_f", 0)] = -te["piotroski_f"].to_numpy(float)
            z = te["altman_z2"].to_numpy(float)
            scores[("altman_z2", 0)] = -np.where(np.isnan(z), np.nanmedian(z), z)
            n_train["piotroski_f"] = n_train["altman_z2"] = 0

            t = time.time()
            scores[("logreg_full", 0)] = fit_score(logreg(), Xtr, ytr, Xte)
            scores[("lgbm_full", 0)] = fit_score(lgbm(), Xtr, ytr, Xte)
            n_train["logreg_full"] = n_train["lgbm_full"] = len(tr)
            timings.append((variant, year, "baselines_full", time.time() - t))

            for n in args.subsample:
                n_eff = min(n, len(tr))
                for seed in range(args.seeds):
                    idx = np.arange(len(tr))
                    if n_eff < len(tr):
                        idx, _ = train_test_split(idx, train_size=n_eff, stratify=ytr, random_state=seed)
                    Xs, ys = Xtr[idx], ytr[idx]
                    scores[(f"logreg_sub{n}", seed)] = fit_score(logreg(), Xs, ys, Xte)
                    scores[(f"lgbm_sub{n}", seed)] = fit_score(lgbm(), Xs, ys, Xte)
                    n_train[f"logreg_sub{n}"] = n_train[f"lgbm_sub{n}"] = n_eff
                    if not args.skip_tabpfn:
                        t = time.time()
                        scores[(f"tabpfn_v2_sub{n}", seed)] = fit_score(tabpfn_v2(n_eff), Xs, ys, Xte)
                        timings.append((variant, year, f"tabpfn_v2_sub{n}", time.time() - t))
                        n_train[f"tabpfn_v2_sub{n}"] = n_eff

            for (model, seed), s in scores.items():
                rows.append({"variant": variant, "year": year, "model": model, "seed": seed,
                             "n_train": n_train[model], "n_test": len(te), **metrics(yte, s)})
                preds.append(pd.DataFrame({"variant": variant, "year": year, "model": model, "seed": seed,
                                           "adsh": te["adsh"].to_numpy(), "y": yte, "score": s}))
            last = pd.DataFrame(rows)
            last = last[(last.variant == variant) & (last.year == year)].groupby("model")["top10_precision"].mean()
            print(f"{variant} {year}: train {len(tr)} test {len(te)} base {yte.mean():.3f} | "
                  + " ".join(f"{m}={v:.3f}" for m, v in last.items()), flush=True)
            # Save as we go so a long run can be inspected part way.
            pd.DataFrame(rows).to_csv(out / "metrics_by_year_seed.csv", index=False)
            pd.concat(preds).to_parquet(out / "predictions.parquet", index=False)
            pd.DataFrame(timings, columns=["variant", "year", "step", "seconds"]).to_csv(out / "timings.csv", index=False)

    m = pd.DataFrame(rows)
    by_year = m.groupby(["variant", "model", "year"]).agg(
        n_train=("n_train", "first"), n_test=("n_test", "first"), seeds=("seed", "nunique"),
        roc_auc=("roc_auc", "mean"), pr_auc=("pr_auc", "mean"),
        top10_precision=("top10_precision", "mean"), base_rate=("base_rate", "first"),
        top10_lift=("top10_lift", "mean"),
    ).reset_index()
    by_year.round(4).to_csv(out / "metrics_by_year.csv", index=False)


if __name__ == "__main__":
    main()
