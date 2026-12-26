"""Writes the Gold batch of every CSV step of the contract import cases for the .NET integration tests.

    python -I tools/finance-sync/pipeline/export_case_batches.py [--check]

Uses the contract oracle's reference reading, which the pipeline's Gold reproduces (tests/test_pipeline.py).
Files that quarantine produce no batch. --check fails when a committed file differs.
"""

import json
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[3]
sys.path.insert(0, str(REPO / "tools" / "finance-sync" / "contract"))
import check_contract as oracle  # noqa: E402

OUT = REPO / "tests" / "FinanceApp.IntegrationTests" / "FinanceSync" / "batches"


def main() -> int:
    cfg = oracle.load(oracle.FIXTURES / "nubank" / "bindings.json")
    wanted = {}
    for case in oracle.load(oracle.FIXTURES / "cases" / "import-cases.json")["cases"]:
        for step in case["steps"]:
            if "csv" not in step:
                continue
            try:
                batch = oracle.parse_nubank(oracle.FIXTURES / step["csv"], step["binding"], cfg)
            except oracle.Quarantine:
                continue
            name = f"{Path(step['csv']).stem}__{step['binding']}.json"
            wanted[name] = json.dumps(batch, ensure_ascii=False, indent=2) + "\n"
    if "--check" in sys.argv:
        stale = [n for n, text in wanted.items() if not (OUT / n).exists() or (OUT / n).read_text(encoding="utf-8") != text]
        print("PASS" if not stale else f"FAIL {stale}")
        return 1 if stale else 0
    OUT.mkdir(parents=True, exist_ok=True)
    for name, text in wanted.items():
        (OUT / name).write_text(text, encoding="utf-8", newline="\n")
    print(f"wrote {len(wanted)} batches to {OUT.relative_to(REPO)}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
