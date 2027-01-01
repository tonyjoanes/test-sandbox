"""Summarise the walk-forward run, apply the pass criterion and draw the chart.

Pass criterion (fixed before the full run): the primary model, TabPFN v2 on a 3,000-row
training subsample, passes only if, on top-decile precision, it
  1. beats the best baseline (the non-TabPFN model with the highest mean top-decile
     precision across test years) in at least 8 of the 11 test years, and
  2. has a mean advantage whose 95% bootstrap confidence interval is above zero.
This is checked separately for both label variants.

Reads results/metrics_by_year_seed.csv and results/predictions.parquet.
Writes results/summary.csv, results/comparison.csv and results/top10_precision_by_year.png.
"""

from __future__ import annotations

import argparse
from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt  # noqa: E402
import numpy as np  # noqa: E402
import pandas as pd  # noqa: E402

PRIMARY = "tabpfn_v2_sub3000"
MIN_YEARS_WON = 8
N_BOOT = 500


def top_k_mean(y_sorted: np.ndarray, frac: float = 0.10) -> float:
    k = max(1, int(round(len(y_sorted) * frac)))
    return float(y_sorted[:k].mean())


def boot_top10(pred: pd.DataFrame, models: list[str], rng: np.random.Generator) -> dict[str, np.ndarray]:
    """Bootstrap the across-year mean top-decile precision of each model.

    Rows are resampled within each test year (the same resample for every model), the
    metric is computed per seed and averaged over seeds, then averaged over years.
    """
    out = {m: np.zeros(N_BOOT) for m in models}
    years = sorted(pred["year"].unique())
    for year in years:
        py = pred[pred["year"] == year]
        base = py[(py["model"] == models[0]) & (py["seed"] == py[py["model"] == models[0]]["seed"].min())]
        adsh = base["adsh"].to_numpy()
        n = len(adsh)
        draws = rng.integers(0, n, size=(N_BOOT, n))
        for m in models:
            pm = py[py["model"] == m]
            per_seed = []
            for _, g in pm.groupby("seed"):
                g = g.set_index("adsh").loc[adsh]
                y, s = g["y"].to_numpy(), g["score"].to_numpy()
                jitter = np.random.default_rng(0).random(n) * 1e-9  # random tie break
                vals = np.empty(N_BOOT)
                for b in range(N_BOOT):
                    idx = draws[b]
                    order = np.argsort(-(s[idx] + jitter[idx]), kind="stable")
                    vals[b] = top_k_mean(y[idx][order])
                per_seed.append(vals)
            out[m] += np.mean(per_seed, axis=0) / len(years)
    return out


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--results", default="results")
    args = ap.parse_args()
    res = Path(args.results)
    m = pd.read_csv(res / "metrics_by_year_seed.csv")
    pred = pd.read_parquet(res / "predictions.parquet")

    by_year = m.groupby(["variant", "model", "year"]).mean(numeric_only=True).reset_index()
    summary = by_year.groupby(["variant", "model"]).agg(
        years=("year", "nunique"), n_train_max=("n_train", "max"), n_test_total=("n_test", "sum"),
        roc_auc=("roc_auc", "mean"), pr_auc=("pr_auc", "mean"),
        top10_precision=("top10_precision", "mean"), base_rate=("base_rate", "mean"),
        top10_lift=("top10_lift", "mean"),
    ).reset_index()

    rng = np.random.default_rng(42)
    comp_rows, ci_rows = [], []
    for variant, sv in summary.groupby("variant"):
        baselines = sv[~sv["model"].str.startswith("tabpfn")].sort_values("top10_precision", ascending=False)
        best = baselines["model"].iloc[0]
        models = sorted(sv["model"].unique())
        boots = boot_top10(pred[pred["variant"] == variant], models, rng)
        for mod in models:
            lo, hi = np.percentile(boots[mod], [2.5, 97.5])
            ci_rows.append({"variant": variant, "model": mod, "top10_ci_low": lo, "top10_ci_high": hi})
        bv = by_year[by_year["variant"] == variant].pivot(index="year", columns="model", values="top10_precision")
        for tab in [c for c in models if c.startswith("tabpfn")]:
            for other in dict.fromkeys([best, tab.replace("tabpfn_v2", "lgbm"), tab.replace("tabpfn_v2", "logreg")]):
                if other not in bv:
                    continue
                diff = boots[tab] - boots[other]
                lo, hi = np.percentile(diff, [2.5, 97.5])
                won = int((bv[tab] > bv[other]).sum())
                comp_rows.append({
                    "variant": variant, "tabpfn": tab, "versus": other, "versus_is_best_baseline": other == best,
                    "mean_diff_top10": (bv[tab] - bv[other]).mean(), "diff_ci_low": lo, "diff_ci_high": hi,
                    "years_won": won, "years": len(bv),
                    "passes": bool(other == best and tab == PRIMARY and won >= MIN_YEARS_WON and lo > 0),
                })

    summary = summary.merge(pd.DataFrame(ci_rows), on=["variant", "model"])
    summary.round(4).to_csv(res / "summary.csv", index=False)
    comp = pd.DataFrame(comp_rows)
    comp.round(4).to_csv(res / "comparison.csv", index=False)
    pd.set_option("display.width", 200)
    print(summary.round(3).to_string(index=False))
    print(comp.round(3).to_string(index=False))

    fig, axes = plt.subplots(1, 2, figsize=(13, 5.4), sharey=True)
    titles = {"all": "Label includes 'no further 10-K'", "core": "Label without 'no further 10-K'"}
    for ax, variant in zip(axes, ["all", "core"]):
        bv = by_year[by_year["variant"] == variant].pivot(index="year", columns="model", values="top10_precision")
        base = by_year[by_year["variant"] == variant].groupby("year")["base_rate"].first()
        best = comp[(comp["variant"] == variant) & comp["versus_is_best_baseline"]]["versus"].iloc[0]
        lines = [(PRIMARY, "TabPFN v2, 3,000-row sample", "tab:red", "-"),
                 ("tabpfn_v2_sub1000", "TabPFN v2, 1,000-row sample", "tab:red", ":"),
                 ("lgbm_sub3000", "LightGBM, same 3,000 rows", "tab:blue", ":"),
                 (best, f"Best baseline ({best})", "tab:blue", "-"),
                 ("piotroski_f", "Piotroski F-score", "tab:green", "--"),
                 ("altman_z2", "Altman Z''", "tab:olive", "--")]
        for col, lab, colour, style in dict((l[0], l) for l in lines).values():
            if col in bv:
                ax.plot(bv.index, bv[col], style, color=colour, marker="o", ms=3, label=lab)
        ax.plot(base.index, base, color="grey", lw=2, alpha=0.6, label="Base rate")
        ax.set_title(titles[variant])
        ax.set_xlabel("Test year (filing year)")
        ax.grid(alpha=0.3)
    axes[0].set_ylabel("Precision in the riskiest 10%")
    handles, labels = axes[0].get_legend_handles_labels()
    fig.legend(handles, labels, loc="lower center", ncol=4, fontsize=8, frameon=False)
    fig.suptitle("Share of flagged companies whose fundamentals deteriorated the next year")
    fig.tight_layout(rect=(0, 0.1, 1, 1))
    fig.savefig(res / "top10_precision_by_year.png", dpi=120)


if __name__ == "__main__":
    main()
