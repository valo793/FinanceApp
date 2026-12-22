# Finance Sync — matriz de aceite

NOT RUN não é PASS. Resultados FS-00 medidos em `176845f`. Cada linha aponta o comando que a prova.

| Gate | Item | Comando / evidência | Resultado |
|---|---|---|---|
| FS-00 | Baseline build | `dotnet build` Api e Worker | PASS (0 erros) |
| FS-00 | Baseline testes | `dotnet test tests/FinanceApp.UnitTests` | PASS 292/292 (290 anteriores + 2 de vetores) |
| FS-00 | Testes de integração | `tests/FinanceApp.IntegrationTests` com `FINANCEAPP_TEST_PG` | NOT RUN (sem PostgreSQL no gate; não muda código de backend) |
| FS-00 | Contrato v1: schemas + fixtures + leitura do CSV + casos em centavos + KPIs | `python -I tools/finance-sync/contract/check_contract.py` | PASS (15 verificações, 16 casos de importação, 3 lotes e 22 snapshots inválidos) |
| FS-00 | Vetores AEAD (Python) | `python -I tools/finance-sync/contract/make_vectors.py` | PASS (17 casos + 6 sequências anti-rollback, rebuild byte a byte) |
| FS-00 | Vetores em JS puro sem WebCrypto | `cd tools/finance-sync/crypto-proof; npm ci; npm test` | PASS 28/28 (inclui validação pós-decifragem e sequências) |
| FS-00 | Vetores em .NET `AesGcm` | `dotnet test … --filter FullyQualifiedName~FinanceSync` | PASS 2/2 |
| FS-00 | Decifrar no Scriptable do iPhone | rodar os vetores no aparelho | PASS 22/12/2026 — `FinanceSync-SelfTest` no iPhone do usuário: 23 pass, 0 fail (relatado pelo usuário) |
| FS-00 | Auditoria Codex (contrato, sinais, cripto) | `/codex:adversarial-review` | PASS — 10 achados, 10 aplicados em `176845f` (DECISIONS D-09…D-12) |
| FS-01 | E-mail → Bronze → Silver/Gold com fixtures | pytest em `tools/finance-sync/pipeline` | PASS sintético 20/20 em `34d6e17`; Gmail/OAuth real NOT RUN |
| FS-02 | Importação atômica + outbox | `dotnet test tests/FinanceApp.IntegrationTests` (devdb) | PASS 88/88 em `34d6e17` |
| FS-03 | Publisher → repo privado de staging | `dotnet test tests/FinanceApp.IntegrationTests --filter FinanceSyncPublisher` | PASS em repo bare local; repo privado real NOT RUN |
| FS-04 | Scriptable + ponta a ponta | `mobile/scriptable`: `npm test`; `FINANCESYNC_E2E_DIR=<dir> node --test mobile/scriptable/test/e2e-staging.test.mjs` | PASS sintético (59/59; ponta a ponta 38/38 em `933f68b`); self-test no iPhone PASS 23/23; download real, Keychain, widget na tela, 5G, offline e rotação NOT RUN |
| FS-05 | Deploy na VM + operação | — | NOT RUN |
