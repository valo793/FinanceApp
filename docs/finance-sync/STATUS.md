# Finance Sync — status

Para retomar: leia `SCOPE.md`, `DECISIONS.md`, este arquivo, `contracts/CONVENTIONS.md` e o diff ativo.

## FS-00 | PASS (com 2 itens NOT RUN abaixo)
- Owner / branch / SHA: Claude / `claude/finance-sync-contract-1e3344` / base `f6337c5`; **contrato e vetores congelados em `bf8e1fb`** (schemas, fixtures, vetores, checker); docs de gate depois.
- Escopo entregue: baseline e mapa de integração (`BASELINE.md`); contrato v1 (lote canônico, snapshot móvel, envelope AES-256-GCM) com convenções de sinal/kind/dedupe/reconciliação; fixtures sintéticas Nubank (base, reenvio renomeado, sobreposto, correção de mesmo id, sem id com repetição legítima, malformado, cabeçalho desconhecido), lotes de um segundo banco fictício (reconciliado e não reconciliado), 12 casos de importação e KPIs de snapshot em centavos, 16 snapshots inválidos; vetores cripto com 14 casos (12 de adulteração/rejeição).
- Arquivos/contratos alterados: `docs/finance-sync/**`, `tools/finance-sync/**`, `tests/FinanceApp.UnitTests/FinanceSync/EnvelopeVectorTests.cs`, `.gitattributes` (fixtures `-text`: sha256 dos bytes faz parte do contrato). Nada em `src/`, WinUI, deploy ou CI.
- Como executar testes:
  - `python -I tools/finance-sync/contract/check_contract.py`
  - `python -I tools/finance-sync/contract/make_vectors.py`
  - `cd tools/finance-sync/crypto-proof; npm ci; npm test`
  - `dotnet test tests/FinanceApp.UnitTests`
- Evidências e resultados (21/12/2026):
  - build Api e Worker: 0 erros; unit tests 292/292 (290 do baseline + 2 novos).
  - checker: 7/7 PASS; alterar uma expectativa (transfers 1→2, net worth +1 centavo) faz reprovar.
  - Python vectors PASS; JS 18/18 PASS com `crypto`, `TextEncoder/Decoder`, `atob/btoa` e `Buffer` removidos; JS cifra os mesmos bytes do servidor; sem o AAD no decrypt, 3 testes reprovam; .NET `AesGcm` 2/2.
- Pendências ou riscos:
  - NOT RUN: auditoria `/codex:adversarial-review`. O plugin Codex 1.0.6 está instalado, mas o comando tem `disable-model-invocation` e não carregou nesta sessão; só o usuário pode rodá-lo. Review Gate não foi ligado nem alterado (padrão `stopReviewGate: false`).
  - NOT RUN, bloqueio do FS-04: decifrar os vetores no Scriptable do iPhone. `@noble/ciphers` é só ESM; o widget precisa de bundle compatível com `importModule`.
  - NOT RUN: testes de integração (sem PostgreSQL no gate).
  - Formato Nubank presumido (D-07): validar com amostra autorizada no FS-01.
  - Mapeamento para o domínio de `refund`, `card_payment` sem conta de cartão e aplicação/resgate do extrato: aberto para o FS-02 (`BASELINE.md`), sem mudar o contrato.
- Próxima ação (única): usuário roda `/codex:adversarial-review --base f6337c5 contrato, sinais/dupla contagem e criptografia` neste branch; correções procedentes entram uma vez, antes de abrir FS-01/FS-04 a partir do SHA resultante.
