#!/usr/bin/env bash
set -euo pipefail
umask 077

if (( $# != 2 )); then
    printf 'Uso: %s DIRETORIO_PRIVADO cipher|pseudonym\n' "$0" >&2
    exit 2
fi

python3 - "$@" <<'PY'
import base64
import os
from pathlib import Path
import secrets
import stat
import sys

directory = Path(sys.argv[1])
purpose = sys.argv[2]
if purpose not in {"cipher", "pseudonym"}:
    sys.exit("Tipo de chave inválido")
info = directory.lstat()
if not stat.S_ISDIR(info.st_mode) or stat.S_IMODE(info.st_mode) != 0o700:
    sys.exit("O diretório de chaves precisa ter modo 0700")
kid = f"{purpose}-{secrets.token_hex(8)}"
with (directory / f"{kid}.key").open("xb") as output:
    output.write(base64.urlsafe_b64encode(os.urandom(32)).rstrip(b"=") + b"\n")
print(kid)
PY
