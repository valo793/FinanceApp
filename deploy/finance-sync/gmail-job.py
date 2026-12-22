"""Deployment entry point for the existing Gmail source and pipeline."""
import argparse
import os
from pathlib import Path
import sys

SCOPE = "https://www.googleapis.com/auth/gmail.readonly"
CONFIG = "/run/secrets/finance_sync_pipeline_config"
TOKEN = "/run/secrets/finance_sync_gmail"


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
    credential = Credentials.from_authorized_user_file(TOKEN, [SCOPE])
    try:
        credential.refresh(Request())
        with build("gmail", "v1", credentials=credential, cache_discovery=False) as service:
            pipeline = Pipeline(config, mail=GmailMailSource(service, query))
            pipeline.run()
    except (RefreshError, MailAuthError):
        return 3
    return 0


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
            code = run()
        except Exception:
            code = 1
        message = {0: "concluído", 1: "falha no pipeline", 3: "Gmail exige nova autorização"}
        print(f"finance-sync: {message[code]}", file=status)
    return code


if __name__ == "__main__":
    sys.exit(main())
