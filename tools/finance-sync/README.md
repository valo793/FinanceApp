# Finance Sync tools (FS-00)

Synthetic data only. Nothing here reads e-mail, a database, a real key or the private sync repository.

| Command | What it proves |
|---|---|
| `python -I tools/finance-sync/contract/check_contract.py` | Fixtures match the v1 schemas and `CONVENTIONS.md`; the Nubank CSV reads into the expected batch; import cases and snapshot KPIs give the expected cents. |
| `python -I tools/finance-sync/contract/make_vectors.py` | The committed AES-256-GCM vectors rebuild byte for byte, every tampered or invalid case is rejected and the cache sequences refuse rollbacks (Python `cryptography`). |
| `cd tools/finance-sync/crypto-proof; npm ci; npm test` | The same vectors open in pure JavaScript with `@noble/ciphers` 2.5.0, with WebCrypto, TextDecoder, atob and Buffer removed; JS encryption reproduces the server bytes; `snapshot.mjs` validates the payload after decryption and rejects every invalid snapshot fixture. |
| `dotnet test tests/FinanceApp.UnitTests --filter FullyQualifiedName~FinanceSync` | .NET `AesGcm` opens and reproduces the same vectors. |

Python needs `jsonschema` and `cryptography`. `check_contract.py --write` / `make_vectors.py --write` regenerate the derived fixtures; a change to them is a contract change (`docs/finance-sync/DECISIONS.md`).

`crypto-proof/envelope.mjs` is a reference reader, not the widget: `@noble/ciphers` ships ES modules only, and Scriptable loads scripts through `importModule`, so FS-04 must bundle it and run these vectors on the iPhone.
