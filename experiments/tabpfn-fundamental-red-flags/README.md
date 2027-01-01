# TabPFN Fundamental Red Flags

Can a tabular foundation model spot which US companies' fundamentals are about to get
worse, better than the classic rule-of-thumb scores and ordinary machine learning models?
This experiment tests that honestly, on point-in-time SEC data, with the pass criterion
fixed before the results were seen.

> **This is a decision aid for screening stock ideas, never a buy or sell signal.** It
> predicts business deterioration from reported accounts. It says nothing about share
> prices, valuation or whether a stock is a good investment.

The findings are in [RESULTS.md](RESULTS.md).

---

## Why this question

Share price prediction from a few hundred companies is mostly noise, and free price data
leaves out companies that went bust or were taken over, which flatters any backtest. So
this experiment predicts something more stable and fully observable from filings alone:
does the next annual report show the business getting worse?

The practical use is a **red-flag column in a monthly stock idea screen**. Every idea
that reaches the screen gets a risk score from its latest 10-K. Ideas in the riskiest
tenth get a flag, so a human looks harder at them before they go to a full review. A
flag never blocks an idea and never triggers a trade.

## Pass criterion (fixed up front)

The primary model is TabPFN v2 trained on a 3,000-row sample of each training window.
It passes only if, on **precision in the riskiest 10% of companies**, it:

1. beats the best baseline (the non-TabPFN model with the highest mean top-decile
   precision across test years) in at least 8 of the 11 test years, and
2. has a mean advantage over that baseline whose 95% bootstrap confidence interval is
   above zero.

This is checked for both label variants described below. Top-decile precision is the
metric that matters for a red-flag column, because only the flagged companies get
attention.

## Data

[SEC Financial Statement Data Sets](https://www.sec.gov/data-research/sec-markets-data/financial-statement-data-sets):
the numbers from every XBRL filing, exactly as filed, with the filing date. Quarters
2009q2 to 2026q3 are used (`sub` and `num` tables only).

`src/download.py` tries the SEC first with a descriptive User-Agent and one request per
second. When the SEC refuses the request (during this run the SEC answered every request
from the machine with HTTP 403 and its "Request Rate Threshold Exceeded" page), it falls
back to an unchanged Parquet re-host of the same tables on Hugging Face,
[`syncster-data/economic-data`](https://huggingface.co/datasets/syncster-data/economic-data)
(`sec/financial_statements/`), pinned to commit `10990903244941e14a354db9882057f32968a2a7`.
The re-host states that it converts the SEC's TSV files to Parquet without other changes.
This run used the re-host for every quarter.

SequelSEC's normalised fundamentals were not used. Normalised or restated data can
quietly include numbers that were not known on the filing date, which would leak the
future into the test.

Raw data (about 3.3 GB) and the built dataset stay in `data/`, which git ignores.

## Dataset

One row per company per annual 10-K (original filings only, no amendments), dated by the
SEC `filed` date. Every feature comes from that filing alone: the reported fiscal year
and the prior-year comparative printed in the same 10-K. Only whole-company facts are
used (no segment or co-registrant facts).

Universe filters, applied in this order:

| Step | Rows |
|---|---|
| Original 10-K filings with usable numbers | 93,894 |
| Business address in the US | 86,693 |
| Not a financial company (SIC 6000 to 6999 excluded, as are filings with no SIC code) | 64,038 |
| Revenue of at least $50m in the reported year | 36,622 |
| Label window fully elapsed before the data ends (filed by 31 March 2025) | 34,094 |

Features (18): revenue growth, gross margin and its change, operating margin and its
change, free cash flow margin (operating cash flow minus capex) and its change, return on
assets and its change, accruals ratio ((net income minus operating cash flow) / assets),
debt / assets, liabilities / assets, current ratio, interest cover, change in diluted
share count, asset turnover, log assets and log revenue. Ratios are clipped to -10 to 10.
Missing values stay missing. `src/tags.py` lists which XBRL tags feed each item.

## Label: does the business deteriorate?

Compared with the company's **next** 10-K (filed within about 18 months):

- free cash flow turns negative from positive, or
- operating margin falls by more than 5 percentage points, or
- revenue falls by more than 10%, or
- the company files no further 10-K within 18 months.

The last component catches failures, but it also catches takeovers, mergers and
going private, which are often good outcomes for shareholders. So every result is
reported twice:

- **`all`**: all four components. A company with no next 10-K counts as a bad event.
- **`core`**: the first three only. Companies with no next 10-K are dropped.

About a third of filings get a positive label each year, higher in 2015 (oil price
collapse) and 2020 (COVID). See `results/dataset_summary.csv`.

## Models

| Model | Trained on |
|---|---|
| Piotroski F-score (lower = riskier) | no training |
| Altman Z'' (book-equity version, no share price needed; lower = riskier) | no training |
| Logistic regression (median imputation, scaling) | full training window, and the same subsamples as TabPFN |
| LightGBM (fixed, untuned settings) | full training window, and the same subsamples as TabPFN |
| **TabPFN v2** | stratified subsamples of 1,000 and 3,000 rows, 3 seeds each |

TabPFN is subsampled because this machine has no GPU. The `tabpfn` package refuses more
than 1,000 training rows on CPU by default as a speed guard. TabPFN v2 was pretrained on
tables of up to 10,000 rows, so the 3,000-row run lifts that guard with
`ignore_pretraining_limits=True`. LightGBM and logistic regression are run on the same
subsamples so the comparison is fair, and on the full data to show what plain models do
with everything available.

TabPFN 2.5, 2.6, 3 and 3.5 were not run. Their weights are gated behind a licence that
must be accepted in a browser, and they are licensed for non-commercial use only.

## Evaluation

Walk-forward by filing year. To score filings from year Y, models train on filings from
years up to Y-2. The one-year gap is deliberate: a filing from year Y-1 only gets its
label when the next 10-K arrives, up to 18 months later, so it would not have been
usable on the day the year-Y filings came out. Test years are 2015 to 2025 (2025 only
has filings up to 31 March, because later labels are not complete yet).

Metrics per test year: ROC AUC, PR AUC, precision in the riskiest 10% and the lift over
the base rate. Subsampled models are averaged over their 3 seeds. Confidence intervals
come from 500 bootstrap resamples of the test filings within each year.

## Reproduce

Python 3.12, CPU only. The full run took about 66 minutes on 8 CPU cores, 62 of them in `train_eval.py`.

```bash
cd experiments/tabpfn-fundamental-red-flags
python -m venv .venv && . .venv/bin/activate
pip install -r requirements.txt
python src/download.py --mirror-revision 10990903244941e14a354db9882057f32968a2a7   # about 3.3 GB
python src/build_dataset.py      # data/dataset.parquet and results/dataset_summary.csv
python src/train_eval.py         # walk-forward run; the TabPFN v2 weights download on first use
python src/report.py             # summary tables, pass check and chart
python -m pytest -q tests        # unit tests on tiny fixture data
```

Use `--source sec` on `download.py` to insist on the SEC's own ZIPs. For a quick look,
`python src/train_eval.py --subsample 1000 --seeds 1 --variants core` runs in a few
minutes.

## Monthly red-flag scoring

`src/score_tickers.py` turns the winning model (full-data LightGBM on the `all` label)
into a reusable screen. It trains once, saves the model, and afterwards only scores.

```bash
cd experiments/tabpfn-fundamental-red-flags
. /workspace/tabpfn-redflags/.venv/bin/activate   # or your own venv with requirements.txt

# Once: fit LightGBM on every labelled filing and save models/lgbm_all_full.txt (about 2 seconds)
python src/score_tickers.py --train

# Every month: score a list of tickers with the saved model (a few seconds)
python src/score_tickers.py MRNA RKLB NET AVGO KNSA BKNG AUTO WKL MDT TBBB JKHY INTU VEEV ADSK PAYX
# or: python src/score_tickers.py --tickers-file tickers.txt
```

For each ticker the script:

1. maps the ticker to its SEC CIK with `models/ticker_cik.csv` (built from the SEC
   submissions data in the same Hugging Face re-host, commit `1099090`);
2. finds the company's latest original 10-K in the raw data and computes the same 18
   features as the experiment (checked: identical on the 1,964 filings shared with
   `data/dataset.parquet`);
3. outputs the red-flag probability, its percentile against each company's latest 10-K
   filed in the 12 months up to the end of the data (US business address, non-financial,
   revenue at least $50m), a flag (red = top 10%, amber = top 30%, else green), the
   filing period and filed date, and the two or three features pushing the score up
   most, from LightGBM's built-in SHAP values (`pred_contrib`).

Results are written to `results/scores/<date>/scores.csv` and `scores.md`. The feature
table for recent annual filings is cached in `data/scoring_features.parquet` and rebuilt
automatically when the raw data changes (`--rebuild-features` forces it).

To refresh the data, run `python src/download.py` (it skips quarters already present;
delete the quarters you want to re-download). Retrain with `--train` only when you want
the model to learn from newly labelled years; monthly scoring does not need it.

Not scored: companies that do not file with the SEC (UK and EU listings such as AUTO and
WKL), and foreign filers whose latest annual report is a 20-F or 40-F, such as TBBB
(BBB Foods, 20-F in Mexican pesos, IFRS). Medtronic and Kiniksa file 10-Ks in USD but
have non-US business addresses, so they are scored with a note that they sit outside
the US-address universe the model was trained on.

As of 1 January 2027 the data runs to filings made on **30 September 2026** (2026q3).
The SEC still answers this machine with HTTP 403, and `1099090` is still the latest
commit of the Hugging Face re-host, so no newer quarter was available.

## Files

| Path | What it is |
|---|---|
| `src/download.py` | Downloads the SEC tables (SEC first, pinned re-host as fallback) |
| `src/tags.py` | XBRL tags behind each line item |
| `src/features.py` | Features, Piotroski F, Altman Z'' and the deterioration label (pure functions) |
| `src/build_dataset.py` | One row per 10-K, universe filters, labels from the next 10-K |
| `src/train_eval.py` | Walk-forward training and scoring |
| `src/report.py` | Summary, bootstrap intervals, pass check and chart |
| `tests/` | pytest unit tests on tiny fixture data |
| `results/` | Small derived outputs committed with this PR (no raw data, no per-company predictions) |
| `src/score_tickers.py` | Monthly red-flag scoring of a ticker list with the saved LightGBM model |
| `models/` | Saved LightGBM model, its metadata and the ticker-to-CIK map |
| `results/scores/` | Scores written by `score_tickers.py` |

The workflow `.github/workflows/tabpfn-red-flags.yml` runs only the unit tests on pull
requests that touch this folder, with read-only permissions and actions pinned to full
commit SHAs. It never downloads data.

## Licences

- **TabPFN code**: the `tabpfn` package (version 10.5.0 here) is licensed under Apache 2.0.
- **TabPFN v2 weights** (used here): the Prior Labs License, which is Apache 2.0 with an
  attribution requirement. This project is *Built
  with TabPFN* ([Prior Labs](https://priorlabs.ai); Hollmann et al., "Accurate
  predictions on small data with a tabular foundation model", *Nature*, 2025).
- **TabPFN 2.5 and later weights**: non-commercial licences, gated on Hugging Face. Not
  used.
- **SEC data**: public US government data. The Hugging Face re-host is labelled
  public-domain US government source data.

## Limitations

- US filers only. UK and European companies do not file with the SEC, so this cannot
  score most of a UK investor's universe.
- XBRL tagging is messy. Companies tag the same concept differently, and some items
  (debt, interest, gross profit) are missing for many filings. The tag priority list is
  pragmatic, not exhaustive.
- The label is one reasonable definition of "getting worse", not the only one, and the
  `all` variant treats takeovers as bad events.
- TabPFN sees at most 3,000 training rows per fold on this CPU-only machine. A GPU or
  Prior Labs' hosted API could use the full windows, and newer TabPFN versions might do
  better. Those were out of scope here.
- There is no view of prices, valuation or trading costs. Deterioration that the market
  already expects may already be in the share price.
