"""python -m finsync --config <file> run [--eml-dir DIR] | drop FILE BINDING | reprocess [--sha SHA] | status"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from .mail import EmlDirMailSource
from .pipeline import Pipeline, load_config


def main(argv=None) -> int:
    parser = argparse.ArgumentParser(prog="finsync")
    parser.add_argument("--config", required=True, type=Path)
    sub = parser.add_subparsers(dest="command", required=True)
    run = sub.add_parser("run", help="fetch new messages, then Bronze -> Silver -> Gold")
    run.add_argument("--eml-dir", type=Path, help="read .eml files from a folder instead of the mailbox")
    drop = sub.add_parser("drop", help="ingest one statement file for a named binding")
    drop.add_argument("file", type=Path)
    drop.add_argument("binding")
    again = sub.add_parser("reprocess", help="run quarantined files (or one sha256) again with the current config")
    again.add_argument("--sha")
    sub.add_parser("status")
    args = parser.parse_args(argv)

    cfg = load_config(args.config)
    if args.command == "run":
        if args.eml_dir is None:
            print("no mailbox configured: the Gmail service is wired in FS-05; use --eml-dir", file=sys.stderr)
            return 2
        result = Pipeline(cfg, mail=EmlDirMailSource(args.eml_dir)).run()
    elif args.command == "drop":
        result = Pipeline(cfg).drop(args.file, args.binding)
    elif args.command == "reprocess":
        result = Pipeline(cfg).reprocess(args.sha)
    else:
        result = Pipeline(cfg).status()
    print(json.dumps(result, ensure_ascii=False, indent=2, default=str))
    return 0


if __name__ == "__main__":
    sys.exit(main())
