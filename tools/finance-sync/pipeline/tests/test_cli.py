"""CLI over a folder of synthetic .eml files (no mailbox, no network)."""

import json
from email.message import EmailMessage
from pathlib import Path

from finsync.__main__ import main

REPO = Path(__file__).resolve().parents[4]
NUBANK = REPO / "docs" / "finance-sync" / "contracts" / "fixtures" / "nubank"


def test_cli_run_from_eml_folder_then_status(tmp_path, capsys):
    mails = tmp_path / "mails"
    mails.mkdir()
    for index, name in enumerate(["extrato-conta-2026-12.csv", "malformado.csv"]):
        msg = EmailMessage()
        msg["From"], msg["To"] = "Extratos <extratos@example.test>", "caixa@example.test"
        msg["Message-ID"], msg["Date"] = f"<cli{index}@example.test>", "Mon, 21 Dec 2026 10:00:00 -0300"
        msg.set_content("synthetic")
        msg.add_attachment((NUBANK / name).read_bytes(), maintype="text", subtype="csv", filename=f"nubank-conta-a-{name}")
        (mails / f"{index}.eml").write_bytes(msg.as_bytes())
    config = tmp_path / "config.json"
    config.write_text(json.dumps({
        "root": "state", "bindings_file": str(NUBANK / "bindings.json"),
        "routes": [{"binding_id": "nubank-conta-a", "senders": ["extratos@example.test"], "filename_pattern": r"nubank-conta-a-.*\.csv"}],
    }), encoding="utf-8")
    assert main(["--config", str(config), "run", "--eml-dir", str(mails)]) == 0
    run = json.loads(capsys.readouterr().out)
    assert sorted(p["status"] for p in run["processed"]) == ["gold", "quarantined"]
    gold = next(p for p in run["processed"] if p["status"] == "gold")
    assert gold["entries"] == 10 and gold["proposed_status"] == "ready"
    assert main(["--config", str(config), "status"]) == 0
    status = json.loads(capsys.readouterr().out)
    assert status["files"] == {"gold": 1, "quarantined": 1}
    assert main(["--config", str(config), "run", "--eml-dir", str(mails)]) == 0
    assert json.loads(capsys.readouterr().out) == {"fetched": [], "processed": []}
