# Red-flag scores

Data as of **2026-09-30** (latest filing date in the SEC data). Percentiles compare against 2207 companies' latest 10-K filed from 2025-10-01 to 2026-09-30 (US business address, non-financial, revenue at least $50m). Red = top 10% (probability at least 0.561), amber = top 30% (at least 0.422), else green.

Model: full-data LightGBM on the "all" label, trained on 34027 labelled filings filed 2009-05-29 to 2025-03-31.

Screen only: a red flag means look harder, not sell. It says nothing about valuation or share price.

| Ticker | Company | Flag | Probability | Percentile | Filing period | Filed | Main drivers (value, SHAP) | Note |
|---|---|---|---|---|---|---|---|---|
| MRNA | Moderna, Inc. | green | 0.324 | 53 | 10-K 2025-12-31 | 2026-02-20 | revenue growth (-0.40, +0.31); free cash flow margin change (0.19, +0.13); operating margin change (-0.36, +0.12) | 1 of 18 features missing |
| RKLB | Rocket Lab Corp | amber | 0.451 | 76 | 10-K 2025-12-31 | 2026-02-26 | free cash flow margin change (-0.27, +0.26); debt / assets (0.001, +0.09); liabilities / assets (0.26, +0.09) |  |
| NET | Cloudflare, Inc. | green | 0.201 | 25 | 10-K 2025-12-31 | 2026-02-26 | return on assets (-0.017, +0.14); asset turnover (0.36, +0.09); gross margin change (-0.028, +0.08) | 1 of 18 features missing |
| AVGO | Broadcom Inc. | green | 0.335 | 55 | 10-K 2025-10-31 | 2025-12-18 | operating margin change (0.14, +0.52); operating margin (0.40, +0.31); asset turnover (0.37, +0.07) |  |
| KNSA | Kiniksa Pharmaceuticals International, plc | green | 0.246 | 35 | 10-K 2025-12-31 | 2026-02-24 | operating margin change (0.22, +0.20); free cash flow margin change (0.14, +0.14); return on assets change (0.15, +0.03) | business address GB: outside the US-address universe the model was trained on; 2 of 18 features missing |
| BKNG | Booking Holdings Inc. | green | 0.154 | 13 | 10-K 2025-12-31 | 2026-02-18 | operating margin (0.33, +0.20); accruals (profit vs cash flow) (-0.14, +0.15); interest cover (5.46, +0.10) | 2 of 18 features missing |
| AUTO | Auto Trader (UK) | not scored |  |  |  |  |  | UK/EU - not scored yet (does not file with the SEC) |
| WKL | Wolters Kluwer (NL) | not scored |  |  |  |  |  | UK/EU - not scored yet (does not file with the SEC) |
| MDT | Medtronic plc | green | 0.099 | 1 | 10-K 2026-04-30 | 2026-06-18 | asset turnover (0.39, +0.13); operating margin (0.18, +0.01); liabilities / assets (0.46, +0.01) | business address IE: outside the US-address universe the model was trained on |
| TBBB | BBB FOODS INC | not scored |  |  | 20-F 2025-12-31 | 2026-04-02 |  | latest annual report is a 20-F (period 2025-12-31, reported in MXN); the model was trained on US 10-K filings in USD |
| JKHY | JACK HENRY & ASSOCIATES INC | green | 0.106 | 2 | 10-K 2026-06-30 | 2026-08-28 | operating margin (0.25, +0.11); liabilities / assets (0.35, +0.04) | 1 of 18 features missing |
| INTU | INTUIT INC. | green | 0.209 | 27 | 10-K 2026-07-31 | 2026-09-09 | operating margin (0.27, +0.18); gross margin change (missing, +0.14); asset turnover (0.58, +0.07) | 2 of 18 features missing |
| VEEV | VEEVA SYSTEMS INC | green | 0.282 | 44 | 10-K 2026-01-31 | 2026-03-20 | operating margin (0.29, +0.17); asset turnover (0.36, +0.15); current ratio (4.89, +0.14) | 2 of 18 features missing |
| ADSK | Autodesk, Inc. | green | 0.099 | 1 | 10-K 2026-01-31 | 2026-03-03 | operating margin (0.22, +0.11); asset turnover (0.58, +0.08); free cash flow margin change (0.079, +0.04) | 3 of 18 features missing |
| PAYX | PAYCHEX INC | green | 0.116 | 4 | 10-K 2026-05-31 | 2026-07-17 | operating margin (0.39, +0.18); asset turnover (0.40, +0.12) |  |
