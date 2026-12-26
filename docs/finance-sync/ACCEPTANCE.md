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
| FS-05 | Build do Worker | `dotnet build src/FinanceApp.Worker/FinanceApp.Worker.csproj -c Release` | PASS (0 erros) em `5efab79` |
| FS-05 | Unit sem regressão | `dotnet test tests/FinanceApp.UnitTests` | PASS 317/317 em `5efab79` |
| FS-05 | Pipeline sem regressão | pytest em `tools/finance-sync/pipeline` (venv do backend, mesmas versões fixadas) | PASS 20/20 em `5efab79` |
| FS-05 | Override parseável, sem porta nova, desligado por padrão | PyYAML em `deploy/docker-compose.yml` e `finance-sync.override.yml`; leitura do diff | PASS (nenhum serviço do override com `ports`; flags `false`; pipeline em profile) |
| FS-05 | Sintaxe dos scripts e fim de linha | `bash -n generate-key.sh run-pipeline.sh`; `file` (LF em `.sh`, units, YAML, Dockerfile) | PASS |
| FS-05 | Nenhum segredo, IP ou nome do repo privado no diff | grep por IPs, URLs `github.com/…`, tokens, chaves privadas e e-mails | PASS (só placeholders) |
| FS-05 | Auditoria Codex do checkpoint de deploy | 10 achados (4 altos, 6 médios) | PASS — 10 aplicados em `fb20eec`; depois dele: build do Worker 0 erros, unit 317/317, pytest 20/20, PyYAML sem `ports`, `ast.parse` de `gmail-job.py`, `bash -n` dos dois `.sh`, LF, `git diff --check`, grep de segredos/IPs/repo limpo |
| FS-05 | Status sanitizado do job | `summarize()` de `gmail-job.py` com resultados sintéticos | PASS 4/4 (ok → 0; sem Gold, quarentena, rejeição → 4; só contagens no texto) |
| FS-05 | `generate-key.sh` executado | precisa de Linux (`python3`, modo 0700) | NOT RUN (Windows) |
| FS-05 | Build das imagens e `docker compose config` | `docker build`; `dc config --quiet` | NOT RUN (sem Docker aqui) |
| FS-05 | Deploy em staging, migration, OAuth, import, publisher, timer | `deploy/finance-sync/RUNBOOK.md` §1–6 | NOT RUN (só o usuário, na VM) |
| FS-05 | Recursos medidos e logs sanitizados | RUNBOOK §6 (`docker stats`, `du`, `dc logs`) | NOT RUN |
| FS-05 | Retorno ao release anterior e restauração de banco, volume e segredos | RUNBOOK §7–8 | NOT RUN |
| FS-05 | Testes no iPhone (token read-only, Setup, três tamanhos ± `hide`, 5G com desktop desligado, offline, rotação) | RUNBOOK §10 | NOT RUN |
| FS-05 | Aceite do usuário para produção | — | NOT RUN |
