# Finance Sync — status

Para retomar: leia `SCOPE.md`, `DECISIONS.md`, este arquivo, `contracts/CONVENTIONS.md` e o diff ativo.

## FS-02 | PASS
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / código em `a2f357a` (sobre `27bafbf`).
- Escopo entregue: `ImportBatchService` (D-15) — revalida o lote v1 (hashes de identidade, sinais, contadores, status derivado), escopo pelo JWT (owner, conta e contrapartidas do mesmo usuário), plano idêntico ao oráculo (skip, `duplicate_conflict`, `ambiguous_overlap`, `ambiguous_transfer`, pareamento ≤ 3 dias) e aplicação atômica em `InUserTransactionAsync`; modos `dry_run`/`import`/`replay` + status por idempotency key; endpoint `api/v1/sync/import-batches` desligado por padrão (`FinanceSync:Import:Enabled`). Outbox (D-16): `SaveChanges` avança `sync_state.revision` e grava `sync_outbox` na mesma transação, uma revisão por usuário por transação. Migration aditiva `AddFinanceSync` + `deploy/finance-sync/{migration,rollback}.sql` idempotentes e `LEIA-ME.md`. Só endpoint novo: nenhum contrato existente mudou.
- Arquivos/contratos alterados: `src/FinanceApp.{Api,Application,Contracts,Domain,Infrastructure}` (nada no Desktop), `deploy/finance-sync/**`, `tests/**/FinanceSync*`, `tools/finance-sync/pipeline/export_case_batches.py`, `DECISIONS.md` (D-15, D-16). Contrato e fixtures intactos.
- Como executar testes:
  - `pwsh tools/devdb/devdb.ps1 start`; `$env:FINANCEAPP_TEST_PG='Host=127.0.0.1;Port=55432;Username=postgres'; dotnet test tests/FinanceApp.IntegrationTests`
  - `dotnet test tests/FinanceApp.UnitTests`
  - `python -I tools/finance-sync/pipeline/export_case_batches.py --check` (lotes dos CSV para os testes .NET)
- Evidências e resultados (21/12/2026, em `a2f357a`):
  - Integração **75/75 PASS** (51 anteriores + 24 novos). Os 16 casos de `import-cases.json` dão os passos e totais esperados no PostgreSQL. Desligar a regra `ambiguous_overlap` reprova C05 (mutação desfeita).
  - Isolamento: outro usuário não importa para o dono, não lê status nem faz replay; lote próprio com contrapartida em conta alheia → `rejected`. Rollback: falha no 2º save não deixa lançamento, lote, entrada, outbox nem revisão; reenvio importa uma vez e o terceiro é replay. Dry run não grava nem gera revisão. Lote adulterado → `rejected` sem gravar. Exclusão e correção pelo desktop sobrevivem à reimportação sobreposta (3 inseridos, 3 ignorados). Revisões 1..8 consecutivas com 8 escritas concorrentes; edição de conta fora de `InUserTransactionAsync` gera revisão; escrita que falha e auditoria não geram. Desktop: estorno, fatura e RDB viram `adjustment`; entradas 5.000, saídas 331,70.
  - Migration: dados antigos intactos depois de subir e depois de descer. Ensaio dos scripts no devdb: `migration.sql` 2×, `rollback.sql` 2×, `migration.sql` de novo, dados preservados; `has-pending-model-changes`: nenhuma.
  - Unit **314/314 PASS** (24 novos: lotes válidos/inválidos do contrato, normalização, mapeamento de kind).
- Pendências ou riscos:
  - Lote `pending_review` fica gravado; não há fluxo de revisão/liberação ainda (reenviar o mesmo arquivo devolve o mesmo resultado). Precisa de desenho próprio.
  - Pareamento de transferência só com transferências criadas por importação; uma transferência lançada à mão no desktop e depois importada vira duplicata. Idem despesa manual + importada.
  - Mudança de preço de mercado (global) não gera revisão: patrimônio do snapshot só atualiza na próxima mudança do usuário.
  - Imagem nova em banco revertido falha nas escritas: rollback = imagem anterior + `rollback.sql` (LEIA-ME).
  - Endpoint sem restrição de rede própria: depende de JWT e do flag; FS-05 decide LAN/loopback.
- Próxima ação (única): FS-03.

## FS-01 | PASS (teste real de e-mail NOT RUN, por escopo)
- Owner / branch / SHA: Claude / `claude/finance-sync-backend-ef12a3` / base `658134f`; código em `51c9b59`.
- Escopo entregue: pipeline `tools/finance-sync/pipeline/` (D-13, D-14). Bronze: bytes imutáveis por sha256 + manifesto SQLite (mensagens, anexos, arquivos, cursor), janela de recuperação de 72 h, lock contra execução sobreposta, backoff em erro transitório, parada em erro de autenticação; limites de tamanho/extensão/MIME. Roteamento por binding configurado. Silver: PySpark `local[2]` (UI desligada, temp no estado, Spark só sobe quando há arquivo e para em seguida), tudo-ou-nada por arquivo. Gold: lote v1 validado no schema + relatório de qualidade, gravado uma vez por idempotency key. CLI `run --eml-dir`, `drop`, `reprocess`, `status`. `GmailMailSource` mapeia a API sobre um serviço já autorizado; OAuth fica para o FS-05.
- Arquivos/contratos alterados: `tools/finance-sync/pipeline/**`, `DECISIONS.md` (D-13, D-14). Contrato, schemas e fixtures intactos.
- Como executar testes: `cd tools/finance-sync/pipeline; python -m venv .venv; .venv\Scripts\python -m pip install -r requirements.txt; .venv\Scripts\python -m pytest -q` (Java 17+).
- Evidências e resultados (21/12/2026, em `51c9b59`): pytest **16/16 PASS**. Gold do `extrato-conta-2026-12.csv` é igual ao `batches/nubank-conta-a-2026-12.json` e passa `batch_errors` do oráculo. Cenários: mesma mensagem duas vezes → nada novo, Gold intacto; mesmo arquivo renomeado em outro e-mail → `duplicate_file`; `malformado.csv` → quarentena `row 1: invalid date`; cabeçalho desconhecido, `.pdf`, remetente sem rota e anexo grande (bytes não guardados) → quarentena; reprocessamento após adicionar a rota → Gold, os demais continuam em quarentena, rodar de novo não muda nada; repetição legítima sem id → ocorrências 1, 2 e 1 com 3 `entry_id` distintos; mensagem atrasada dentro da janela entra, fora dela não. `check_contract.py`: PASS.
- Pendências ou riscos: e-mail real e Gmail OAuth NOT RUN (sem configuração autorizada). Formato Nubank segue presumido (D-07). Na VM o Spark precisa de Java 17+ e de N/memória medidos (FS-05).
- Próxima ação (única): FS-02.

## FS-00 | PASS (com 2 itens NOT RUN abaixo)
- Owner / branch / SHA: Claude / `claude/finance-sync-contract-1e3344` / base `f6337c5`; **contrato e vetores congelados em `176845f`** (após a auditoria Codex; o congelamento anterior `bf8e1fb` está superado). FS-01 e FS-04 partem daqui.
- Escopo entregue: baseline e mapa de integração (`BASELINE.md`); contrato v1 (lote canônico, snapshot móvel, envelope AES-256-GCM) com convenções de sinal, kind, dedupe, reconciliação, cobertura e anti-rollback; fixtures sintéticas Nubank e de um banco/cartão fictícios; 16 casos de importação e KPIs de snapshot em centavos; 3 lotes e 22 snapshots inválidos; 17 vetores cripto e 6 sequências de cache.
- Arquivos/contratos alterados: `docs/finance-sync/**`, `tools/finance-sync/**`, `tests/FinanceApp.UnitTests/FinanceSync/EnvelopeVectorTests.cs`, `.gitattributes` (fixtures `-text`). Nada em `src/`, WinUI, deploy ou CI.
- Como executar testes:
  - `python -I tools/finance-sync/contract/check_contract.py`
  - `python -I tools/finance-sync/contract/make_vectors.py`
  - `cd tools/finance-sync/crypto-proof; npm ci; npm test`
  - `dotnet test tests/FinanceApp.UnitTests`
- Evidências e resultados (21/12/2026, em `176845f`):
  - build Api e Worker: 0 erros; unit tests 292/292.
  - checker: 15/15 PASS. Simular as regressões dos achados 2 e 7 reprova C05 e C15; alterar uma expectativa reprova.
  - Python vectors PASS (17 casos + 6 sequências, rebuild byte a byte); JS 28/28 PASS sem `crypto`, `TextEncoder/Decoder`, `atob/btoa`, `Buffer`; o validador JS rejeita os 22 snapshots inválidos; .NET `AesGcm` 2/2.
- Auditoria Codex (`/codex:adversarial-review`, uma passada, sem nova rodada): 10 achados, **10 aplicados, 0 recusados** (D-09 a D-12):
  1. pernas de transferência reservadas; duas pernas para uma pendente → revisão (C13).
  2. multiplicidade sem id só em dia integral; sobreposição parcial → `ambiguous_overlap` (C05 alterado, C14).
  3. `rows_rejected > 0` → `needs_review`; contadores conferidos (lotes inválidos).
  4. `coverage.complete` exige fonte por conta, reconciliada, até `data_as_of`, e cartão presente (3 snapshots inválidos).
  5. fórmula única de saídas no §2/§5 de `CONVENTIONS.md`.
  6. corte em `data_as_of`: fixture válida movida para 22/12 (saldos iguais); linhas posteriores inválidas.
  7. conflito inclui contrapartida e vínculo de estorno (C15).
  8. `account_type` no lote; perna positiva na conta-cartão válida (C16) e positiva em conta corrente rejeitada.
  9. anti-rollback com sequências S01–S06, inclusive após rotação de `kid`.
  10. validação pós-decifragem (`invalid_payload`, V16) com snapshot completo na rotação (V02).
- Pendências ou riscos:
  - NOT RUN, bloqueio do FS-04: decifrar os vetores no Scriptable do iPhone. `@noble/ciphers` é só ESM; o widget precisa de bundle compatível com `importModule`.
  - NOT RUN: testes de integração (sem PostgreSQL no gate).
  - Formato Nubank presumido (D-07): validar com amostra autorizada no FS-01. Extrato Nubank sem id e sem período declarado cai em `ambiguous_overlap` nos dias de borda.
  - Mapeamento para o domínio de `refund`, `card_payment` sem conta de cartão e aplicação/resgate: aberto para o FS-02 (`BASELINE.md`).
  - Review Gate do Codex não foi ligado (`reviewGateEnabled: false` conferido); a revisão duplicada que esta sessão iniciou foi cancelada.
- Próxima ação (única): abrir FS-01 (Claude) e o preparo do FS-04 (Codex) a partir de `176845f`.
