# Finance Sync — status

Para retomar: leia `SCOPE.md`, `DECISIONS.md`, este arquivo, `contracts/CONVENTIONS.md` e o diff ativo.

## FS-04 | PASS sintético em Node; tudo que exige iPhone está NOT RUN
- Owner / branch / SHA: Codex implementou (plugin oficial, `codex:rescue` em modo escrita, uma tarefa, sem Review Gate e sem revisão Codex); Claude conduziu, verificou e commitou. Branch `claude/finance-sync-ios-761c01`, base `658134f` (contrato `176845f`). SHA testado: o commit que adiciona esta seção.
- Escopo entregue (`mobile/scriptable/`): `FinanceSync.js` (widget Small/Medium/Large, refresh manual ao executar no app, parâmetro `hide`), `FinanceSync-Setup.js` (Keychain: `finance-sync.key.<kid>`, `.token`, `.repo`, `.path`; não imprime segredos), `FinanceSync-SelfTest.js` (17 vetores + S01–S06 no aparelho), `FinanceSyncModule.js` (bundle CommonJS para `importModule`, `@noble/ciphers` 2.5.0, gerado por esbuild 0.28.2), `lib/` (envelope, anti-rollback, validação pós-decifragem, cache atômico cifrado, cliente GitHub atrás de interface, KPIs em centavos BigInt, view-model), `test/`, `INSTALL.md` (pt-BR).
- Arquivos/contratos alterados: só `mobile/scriptable/**` e esta seção. Nenhuma proposta em `DECISIONS.md`; contrato, fixtures, vetores, `tools/finance-sync/**` e `src/` intactos.
- Como executar testes: `cd mobile/scriptable; npm ci; npm run build; npm test`.
- Evidências (21/12/2026, Node 26.15.0, conferidas pelo condutor):
  - `npm ci` limpo: OK, 0 vulnerabilidades (a tentativa offline do Codex falhou com `ENOTCACHED`; refeita com rede).
  - `npm run build`: os dois bundles saem byte a byte iguais aos commitados (sha256 conferido).
  - `npm test`: 59/59 PASS, sem rede: 17 vetores pelo bundle, S01–S06 com cache persistido, 22 snapshots inválidos rejeitados, 2 válidos com KPIs exatos de `expected-kpis.json`, promoção interrompida, offline/arquivo corrompido mantém o último estado, chave rotacionada ausente mantém o piso de revisão, respostas fora de ordem, adaptador GitHub com transporte fake, layouts e modo oculto, setup de rotação, self-test do aparelho 23/23 no harness Node.
  - Cores do tema iguais a `Themes/Tokens.xaml` (`FaInk`, `FaPink`, `FaAmber`); o bundle não usa WebCrypto, `TextEncoder/Decoder`, `atob/btoa` nem `Buffer`.
- NOT RUN (exige iPhone real): execução no Scriptable e `importModule` do bundle; self-test no aparelho; setup e leitura do Keychain; download privado real do GitHub com token; widget na tela inicial nos três tamanhos e com `hide`; atualização via 5G com o desktop desligado; modo avião/offline com cache; troca de chave (rotação de `kid`); renderização das fontes/cores no iOS.
- Pendências ou riscos:
  - O título do widget é o texto `FinanceApp` com as cores dos tokens; a marca "finance." (memória do projeto: integrada sem commit no checkout principal) não está neste branch.
  - `esbuild` tem script de postinstall que o npm não executou (`allowScripts`); o build funcionou assim mesmo neste Windows.
  - O cliente lê o arquivo da branch padrão; o caminho e o repositório vêm do publicador (FS-03).
- Próxima ação (única): o usuário roda os testes no iPhone (`mobile/scriptable/INSTALL.md`) depois que o FS-03 publicar um envelope de staging; até lá, só o self-test sintético.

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
