"""Deployment entry point for the existing Gmail source and pipeline."""
import argparse
import os
from pathlib import Path
import sys
import time

SCOPE = "https://www.googleapis.com/auth/gmail.readonly"
CONFIG = "/run/secrets/finance_sync_pipeline_config"
TOKEN = "/run/secrets/finance_sync_gmail"
WARNING = 4


def login(client_file, output):
    from google_auth_oauthlib.flow import InstalledAppFlow

    if output.exists():
        raise FileExistsError
    os.umask(0o077)
    flow = InstalledAppFlow.from_client_secrets_file(client_file, [SCOPE])
    credential = flow.run_local_server(host="127.0.0.1", port=0, prompt="consent")
    if not credential.refresh_token:
        raise ValueError
    with output.open("x", encoding="utf-8") as stream:
        stream.write(credential.to_json())
    print("finance-sync: autorização gravada")


def summarize(result, gold_dir, max_age_hours):
    gold = sum(item["status"] == "gold" for item in result["processed"])
    quarantines = sum(item["status"] == "quarantined" for item in result["processed"])
    rejections = sum(item["outcome"] == "quarantined" for item in result["fetched"])
    newest_gold = max(
        (batch.stat().st_mtime for batch in gold_dir.glob("*.json")
         if not batch.name.endswith(".report.json") and batch.is_file()),
        default=None,
    )
    stale = newest_gold is None or time.time() - newest_gold > max_age_hours * 3600
    counts = (f"lotes_gold={gold} quarentenas={quarantines} "
              f"rejeicoes={rejections} gold_atrasado={int(stale)}")
    return (WARNING if quarantines or rejections or stale else 0), counts


def run():
    from finsync.mail import GmailMailSource, MailAuthError
    from finsync.pipeline import Pipeline, load_config
    from google.auth.exceptions import RefreshError
    from google.auth.transport.requests import Request
    from google.oauth2.credentials import Credentials
    from googleapiclient.discovery import build

    config = load_config(Path(CONFIG))
    query = config["mail"]["query"].strip()
    if not query or Path(config["root"]) != Path("/state"):
        raise ValueError
    max_age_hours = int(os.environ.get("FINANCE_SYNC_GOLD_MAX_AGE_HOURS", "840"))
    if max_age_hours <= 0:
        raise ValueError
    try:
        credential = Credentials.from_authorized_user_file(TOKEN, [SCOPE])
        credential.refresh(Request())
        with build("gmail", "v1", credentials=credential, cache_discovery=False) as service:
            pipeline = Pipeline(config, mail=GmailMailSource(service, query))
            result = pipeline.run()
    except (RefreshError, MailAuthError):
        return 3, ""
    return summarize(result, Path(config["root"]) / "gold", max_age_hours)


def failure_site(error):
    """Exception class and the last frame in our own code: no message, no values."""
    import traceback
    ours = [f for f in traceback.extract_tb(error.__traceback__)
            if "/finsync/" in f.filename or f.filename.endswith("gmail-job.py")]
    site = f"@{Path(ours[-1].filename).name}:{ours[-1].lineno}" if ours else ""
    return f"erro={type(error).__name__}{site}"


def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("run")
    authorize = commands.add_parser("login")
    authorize.add_argument("client", type=Path)
    authorize.add_argument("output", type=Path)
    args = parser.parse_args()
    if args.command == "login":
        try:
            login(args.client, args.output)
        except Exception:
            print("finance-sync: falha na autorização local", file=sys.stderr)
            return 1
        return 0

    # Spark, provider exceptions and pipeline results may contain private data.
    # Silence both inherited descriptors and emit only a fixed job status.
    with os.fdopen(os.dup(2), "w", encoding="utf-8") as status:
        with open(os.devnull, "wb") as sink:
            os.dup2(sink.fileno(), 1)
            os.dup2(sink.fileno(), 2)
        try:
            code, counts = run()
        except Exception as error:
            code, counts = 1, failure_site(error)
        message = {
            0: "concluído",
            1: "falha no pipeline",
            3: "Gmail exige nova autorização",
            WARNING: "aviso no pipeline",
        }
        fields = f" {counts}" if counts else ""
        print(f"finance-sync: {message[code]}{fields}", file=status)
        status.flush()
    # Spark threads can keep the interpreter alive after a failure; leave without waiting for them.
    os._exit(code)


if __name__ == "__main__":
    sys.exit(main())
