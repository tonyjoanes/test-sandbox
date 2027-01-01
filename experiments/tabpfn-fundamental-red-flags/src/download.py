"""Download the SEC Financial Statement Data Sets (sub and num tables).

Primary source: the SEC's quarterly ZIPs at
https://www.sec.gov/files/dera/data/financial-statement-data-sets/<quarter>.zip
(https://www.sec.gov/data-research/sec-markets-data/financial-statement-data-sets).

Fallback source: an unchanged Parquet re-host of the same tables on Hugging Face
(syncster-data/economic-data, sec/financial_statements/). It is used when the SEC
refuses the request, for example when your IP address has hit the SEC fair access
limit. Both sources hold the same as-filed sub.txt and num.txt rows.

Each quarter is saved as data/raw/<table>/<quarter>.parquet with only the columns
this experiment needs. Nothing here is committed to git.
"""

from __future__ import annotations

import argparse
import io
import sys
import time
import zipfile
from pathlib import Path

import pandas as pd
import requests

SEC_URL = "https://www.sec.gov/files/dera/data/financial-statement-data-sets/{q}.zip"
MIRROR_REPO = "syncster-data/economic-data"
MIRROR_URL = "https://huggingface.co/datasets/{repo}/resolve/{rev}/sec/financial_statements/{table}/{q}.parquet"
USER_AGENT = "test-sandbox research tonyjoanes@users.noreply.github.com"

SUB_COLS = ["adsh", "cik", "name", "sic", "countryba", "form", "period", "fy", "fp", "filed", "fye"]
# segments is blank for whole-company facts and holds the dimension (for example a business
# segment) otherwise. Older releases of the data sets do not have the column.
NUM_COLS = ["adsh", "tag", "version", "ddate", "qtrs", "uom", "segments", "coreg", "value"]


def quarters(first: str, last: str) -> list[str]:
    """Return quarter labels like 2009q2 from first to last inclusive."""
    y, q = int(first[:4]), int(first[5])
    ly, lq = int(last[:4]), int(last[5])
    out = []
    while (y, q) <= (ly, lq):
        out.append(f"{y}q{q}")
        q += 1
        if q == 5:
            y, q = y + 1, 1
    return out


def _from_sec(session: requests.Session, q: str) -> dict[str, pd.DataFrame] | None:
    r = session.get(SEC_URL.format(q=q), timeout=300)
    if r.status_code != 200:
        print(f"  SEC returned {r.status_code} for {q}", file=sys.stderr)
        return None
    z = zipfile.ZipFile(io.BytesIO(r.content))
    out = {}
    for table, cols in (("sub", SUB_COLS), ("num", NUM_COLS)):
        with z.open(f"{table}.txt") as fh:
            out[table] = pd.read_csv(fh, sep="\t", dtype=str, usecols=lambda c, cols=cols: c in cols, quoting=3, encoding="latin-1")
    return out


def _from_mirror(session: requests.Session, q: str, rev: str) -> dict[str, pd.DataFrame]:
    out = {}
    for table, cols in (("sub", SUB_COLS), ("num", NUM_COLS)):
        r = session.get(MIRROR_URL.format(repo=MIRROR_REPO, rev=rev, table=table, q=q), timeout=600)
        r.raise_for_status()
        df = pd.read_parquet(io.BytesIO(r.content))
        out[table] = df[[c for c in cols if c in df.columns]].astype(str)
    return out


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--first", default="2009q2")
    ap.add_argument("--last", default="2026q3")
    ap.add_argument("--out", default="data/raw")
    ap.add_argument("--source", choices=["auto", "sec", "mirror"], default="auto")
    ap.add_argument("--mirror-revision", default="main", help="Hugging Face commit to pin the mirror to")
    args = ap.parse_args()

    out = Path(args.out)
    session = requests.Session()
    session.headers.update({"User-Agent": USER_AGENT, "Accept-Encoding": "gzip, deflate"})
    use_sec = args.source in ("auto", "sec")
    log = []
    for q in quarters(args.first, args.last):
        if all((out / t / f"{q}.parquet").exists() for t in ("sub", "num")):
            continue
        tables, source = None, None
        if use_sec:
            tables = _from_sec(session, q)
            time.sleep(1.0)  # well under the SEC limit of 10 requests per second
            if tables is not None:
                source = "sec"
            elif args.source == "auto":
                print("  falling back to the Hugging Face mirror for the rest of the run", file=sys.stderr)
                use_sec = False
            else:
                raise SystemExit(f"SEC download failed for {q}")
        if tables is None:
            tables, source = _from_mirror(session, q, args.mirror_revision), "mirror"
        for t, df in tables.items():
            (out / t).mkdir(parents=True, exist_ok=True)
            df.to_parquet(out / t / f"{q}.parquet", index=False)
        log.append(f"{q}\t{source}\t{len(tables['sub'])}\t{len(tables['num'])}")
        print(f"{q}: {source}, {len(tables['sub'])} filings, {len(tables['num'])} facts")
    if log:
        with open(out / "download_log.tsv", "a") as fh:
            fh.write("\n".join(log) + "\n")


if __name__ == "__main__":
    main()
