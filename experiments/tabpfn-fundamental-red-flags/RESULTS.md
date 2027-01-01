# Results

Run on 1 January 2027 on an 8-core CPU machine with no GPU. TabPFN v2 (package
`tabpfn` 10.5.0, default v2 classifier weights) was the only TabPFN version run. Every
number below comes from `results/`, produced by `src/train_eval.py` and `src/report.py`.

## Headline

**TabPFN failed the pass criterion.** On precision in the riskiest 10% of companies, the
best baseline was LightGBM trained on the full training window, and it beat TabPFN v2
(3,000-row sample) in **all 11 test years, for both label variants**.

TabPFN did show the thing it is known for. With the same 3,000 training rows it beat
LightGBM and logistic regression, by about 1 to 2 points of top-decile precision. But
on this problem there is plenty of data, and a plain tree model using all of it wins.

Every model beat the base rate, so the features do carry a real warning signal. Roughly
half to 60% of flagged companies deteriorated, against a base rate of 30% to 35%.

## Summary across test years 2015 to 2025

Means over the 11 test years. Subsampled models are averaged over 3 seeds. The interval
is a 95% bootstrap interval for mean top-decile precision.

### Label `all` (includes "no further 10-K"), base rate 35.3%, 25,147 test filings

| Model | Training rows (largest window) | Top-10% precision (95% CI) | Lift | ROC AUC | PR AUC |
|---|---|---|---|---|---|
| LightGBM, full window | 29,892 | **60.8%** (58.9 to 62.6) | 1.73 | **0.676** | **0.518** |
| TabPFN v2, 3,000-row sample | 3,000 | 57.1% (55.5 to 58.6) | 1.62 | 0.656 | 0.493 |
| LightGBM, 3,000-row sample | 3,000 | 55.4% (54.0 to 56.9) | 1.58 | 0.643 | 0.482 |
| TabPFN v2, 1,000-row sample | 1,000 | 53.3% (51.8 to 54.8) | 1.52 | 0.638 | 0.471 |
| LightGBM, 1,000-row sample | 1,000 | 53.1% (51.6 to 54.4) | 1.51 | 0.625 | 0.463 |
| Logistic regression, full window | 29,892 | 50.3% (48.4 to 52.4) | 1.44 | 0.619 | 0.453 |
| Logistic regression, 3,000-row sample | 3,000 | 49.4% (47.9 to 51.3) | 1.41 | 0.610 | 0.446 |
| Logistic regression, 1,000-row sample | 1,000 | 48.4% (47.1 to 50.1) | 1.38 | 0.597 | 0.436 |
| Altman Z'' | none | 47.9% (46.0 to 49.9) | 1.36 | 0.540 | 0.407 |
| Piotroski F-score | none | 45.6% (42.0 to 46.2) | 1.29 | 0.561 | 0.396 |

### Label `core` (companies with no next 10-K dropped), base rate 30.2%, 23,309 test filings

| Model | Training rows (largest window) | Top-10% precision (95% CI) | Lift | ROC AUC | PR AUC |
|---|---|---|---|---|---|
| LightGBM, full window | 27,669 | **56.0%** (53.8 to 57.9) | 1.88 | **0.677** | **0.466** |
| TabPFN v2, 3,000-row sample | 3,000 | 51.1% (49.5 to 52.8) | 1.70 | 0.657 | 0.439 |
| LightGBM, 3,000-row sample | 3,000 | 49.9% (48.2 to 51.6) | 1.67 | 0.641 | 0.426 |
| TabPFN v2, 1,000-row sample | 1,000 | 48.4% (46.6 to 50.1) | 1.62 | 0.636 | 0.417 |
| LightGBM, 1,000-row sample | 1,000 | 47.3% (45.7 to 48.8) | 1.58 | 0.623 | 0.408 |
| Logistic regression, full window | 27,669 | 45.4% (43.4 to 47.5) | 1.52 | 0.608 | 0.393 |
| Logistic regression, 3,000-row sample | 3,000 | 43.9% (42.2 to 45.6) | 1.47 | 0.599 | 0.386 |
| Logistic regression, 1,000-row sample | 1,000 | 43.3% (41.7 to 44.9) | 1.45 | 0.590 | 0.378 |
| Altman Z'' | none | 37.8% (35.7 to 39.7) | 1.26 | 0.517 | 0.332 |
| Piotroski F-score | none | 37.0% (34.4 to 38.3) | 1.22 | 0.555 | 0.336 |

## Pass check

From `results/comparison.csv`. Differences are in top-decile precision, TabPFN minus the
other model, with a 95% bootstrap interval.

| Label | TabPFN v2 | Versus | Mean difference (95% CI) | Years TabPFN won | Pass |
|---|---|---|---|---|---|
| all | 3,000 rows | LightGBM, full window (best baseline) | -3.7 points (-5.1 to -2.1) | 0 of 11 | **No** |
| all | 3,000 rows | LightGBM, same 3,000 rows | +1.7 points (+0.5 to +2.8) | 9 of 11 | |
| all | 3,000 rows | Logistic regression, same 3,000 rows | +7.7 points (+6.0 to +9.1) | 11 of 11 | |
| all | 1,000 rows | LightGBM, full window | -7.5 points (-9.1 to -5.9) | 0 of 11 | |
| all | 1,000 rows | LightGBM, same 1,000 rows | +0.2 points (-1.0 to +1.4) | 5 of 11 | |
| core | 3,000 rows | LightGBM, full window (best baseline) | -4.9 points (-6.5 to -3.3) | 0 of 11 | **No** |
| core | 3,000 rows | LightGBM, same 3,000 rows | +1.2 points (0.0 to +2.5) | 6 of 11 | |
| core | 3,000 rows | Logistic regression, same 3,000 rows | +7.2 points (+5.5 to +9.1) | 9 of 11 | |
| core | 1,000 rows | LightGBM, full window | -7.6 points (-9.6 to -5.8) | 0 of 11 | |
| core | 1,000 rows | LightGBM, same 1,000 rows | +1.2 points (-0.1 to +2.4) | 8 of 11 | |

## Per year: precision in the riskiest 10%

![Top-decile precision by year](results/top10_precision_by_year.png)

### Label `all`

| Year | Test filings | Base rate | TabPFN v2, 3,000 | TabPFN v2, 1,000 | LightGBM, 3,000 | LightGBM, full | Logistic, full | Piotroski F | Altman Z'' |
|---|---|---|---|---|---|---|---|---|---|
| 2015 | 2,457 | 41.3% | 65.4% | 57.9% | 62.6% | **67.1%** | 53.2% | 51.2% | 55.3% |
| 2016 | 2,338 | 35.5% | 63.0% | 58.1% | 57.7% | **64.1%** | 53.0% | 49.2% | 50.8% |
| 2017 | 2,271 | 30.2% | 49.8% | 48.6% | 49.3% | **52.4%** | 46.3% | 41.0% | 44.5% |
| 2018 | 2,221 | 29.3% | 53.4% | 50.3% | 51.6% | **57.2%** | 46.4% | 40.5% | 46.8% |
| 2019 | 2,310 | 37.6% | 62.2% | 57.9% | 60.0% | **65.4%** | 49.8% | 43.7% | 47.2% |
| 2020 | 2,248 | 45.2% | 68.0% | 66.2% | 65.0% | **70.2%** | 62.7% | 58.2% | 57.3% |
| 2021 | 2,262 | 29.4% | 43.5% | 39.5% | 45.6% | **50.4%** | 49.1% | 24.3% | 36.3% |
| 2022 | 2,467 | 37.0% | 53.3% | 48.7% | 54.4% | 55.5% | **55.9%** | 54.2% | 48.2% |
| 2023 | 2,438 | 38.2% | 60.7% | 55.5% | 58.3% | **68.8%** | 48.8% | 46.7% | 48.0% |
| 2024 | 2,356 | 33.3% | 55.5% | 53.1% | 52.5% | **62.7%** | 47.5% | 53.0% | 52.5% |
| 2025 | 1,779 | 31.4% | 53.4% | 50.4% | 52.4% | **55.1%** | 41.0% | 39.3% | 39.9% |

### Label `core`

| Year | Test filings | Base rate | TabPFN v2, 3,000 | TabPFN v2, 1,000 | LightGBM, 3,000 | LightGBM, full | Logistic, full | Piotroski F | Altman Z'' |
|---|---|---|---|---|---|---|---|---|---|
| 2015 | 2,191 | 34.2% | 56.9% | 51.9% | 55.4% | **60.7%** | 45.2% | 40.2% | 43.4% |
| 2016 | 2,107 | 28.4% | 54.8% | 53.1% | 52.4% | **56.9%** | 47.9% | 38.9% | 38.4% |
| 2017 | 2,100 | 24.5% | 41.9% | 41.1% | 42.5% | **48.6%** | 44.8% | 34.8% | 35.2% |
| 2018 | 2,065 | 23.9% | 44.3% | 43.5% | 45.0% | **48.5%** | 36.4% | 28.2% | 35.0% |
| 2019 | 2,150 | 32.9% | 57.5% | 51.9% | 54.6% | **58.6%** | 49.3% | 36.3% | 40.5% |
| 2020 | 2,101 | 41.4% | 62.5% | 59.4% | 61.0% | **63.8%** | 55.7% | 53.3% | 48.1% |
| 2021 | 2,140 | 25.4% | 43.3% | 37.2% | 43.9% | **48.1%** | 40.2% | 21.5% | 28.0% |
| 2022 | 2,321 | 33.0% | 46.4% | 43.1% | 48.0% | 51.7% | **57.3%** | 46.1% | 40.1% |
| 2023 | 2,269 | 33.6% | 56.5% | 56.1% | 52.9% | **64.3%** | 43.6% | 33.9% | 32.2% |
| 2024 | 2,203 | 28.7% | 51.8% | 50.3% | 47.4% | **57.3%** | 41.8% | 41.8% | 40.9% |
| 2025 | 1,662 | 26.6% | 46.0% | 45.0% | 46.0% | **57.8%** | 37.4% | 32.5% | 33.7% |

Training windows grow from 6,430 filings (2015 test year, label `all`) to 29,892 (2025).
2025 only covers filings made from January to 31 March, because later labels are not
complete yet.

## What this means for the stock idea screen

- A red-flag column is worth having. The best model's riskiest tenth deteriorated about
  56% to 61% of the time, against 30% to 35% for an average company.
- TabPFN is not the tool for it here. A LightGBM model trained on all available SEC
  history is better, cheaper and faster (about 1 second per year of training on CPU,
  against about 40 seconds per TabPFN fit on a 3,000-row sample).
- The classic Piotroski F-score and Altman Z'' are the weakest options. Both sit only
  7 to 13 points above the base rate, and in 2021 the F-score's flagged group did worse
  than picking at random (24.3% against a 29.4% base rate for `all`).
- Treat any flag as a prompt to look harder, not as a verdict. Even the best model is
  wrong about 4 times in 10 within its flagged group.

## Caveats

- **Data source.** The SEC returned HTTP 403 with its "Request Rate Threshold Exceeded"
  page to every request from this machine, so every quarter came from the unchanged
  Parquet re-host on Hugging Face (`syncster-data/economic-data`, commit
  `10990903244941e14a354db9882057f32968a2a7`). It was not cross-checked row by row
  against the SEC's own ZIPs.
- **TabPFN was handicapped by hardware.** It saw at most 3,000 training rows per fold on
  CPU, while full-window LightGBM saw up to about 30,000. Going from 1,000 to 3,000 rows
  helped TabPFN by 2.7 to 3.8 points, so a GPU run on the full windows (v2 supports up to
  10,000 rows) might narrow the gap. The result here is "TabPFN on a CPU-sized sample
  loses", not "TabPFN can never win".
- **Only TabPFN v2 ran.** Versions 2.5 to 3.5 need a licence accepted in a browser and
  are non-commercial only, so they were not tried.
- **No tuning for anyone.** LightGBM used fixed settings and TabPFN used its defaults.
  Tuning could move either.
- **US filers only**, with messy XBRL tagging. About 11% of feature values are missing.
- **The label is one definition of deterioration.** The `all` variant counts takeovers
  as bad events. Results point the same way with and without that component.
- **Ties in the F-score.** The F-score only takes 10 values, so its riskiest tenth is
  partly chosen by random tie-breaking. That is why its bootstrap interval sits slightly
  off-centre from its point estimate.
- **No price view.** This predicts weaker accounts, not weaker share prices. The market
  may already expect the deterioration.

## Runtime

| Step | Time |
|---|---|
| Download (70 quarters, about 3.3 GB) | about 2 minutes |
| Build dataset | about 80 seconds |
| Walk-forward run, both labels, 11 years | 62 minutes |
| of which TabPFN v2, 1,000 rows (66 fits) | 17 minutes, about 16 seconds per fit |
| of which TabPFN v2, 3,000 rows (66 fits) | 44 minutes, about 40 seconds per fit |
| Full-window logistic regression and LightGBM (22 fits each) | 25 seconds in total |
| Report with bootstrap | about 25 seconds |
