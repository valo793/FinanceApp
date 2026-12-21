# Finance Sync — decisões

Só decisões que mudam contrato ou arquitetura. Mudar um arquivo compartilhado (`contracts/`, `STATUS.md`, `ACCEPTANCE.md`, CI, `.gitattributes`) exige uma entrada aqui antes.

| ID | Data | Decisão | Por quê |
|---|---|---|---|
| D-01 | 21/12/2026 | Contrato v1 congelado em `contracts/` (lote, snapshot, envelope + `CONVENTIONS.md`). Mudança não aditiva sobe `schema_version`/`envelope_version`. | Gate FS-00: as frentes partem do mesmo SHA. |
| D-02 | 21/12/2026 | Valores em centavos inteiros com sinal do ponto de vista da conta; `kind` com sinal obrigatório; base `cash_v1`. Estorno reduz saídas; transferência interna, pagamento de fatura e aplicação/resgate não são entrada nem saída. | Evitar float e dupla contagem (escopo 4.3 e 6.1). |
| D-03 | 21/12/2026 | Dedupe: `external_id` do banco; sem ele, fingerprint (conta, data, valor, moeda, descrição normalizada) + ordinal no extrato. Mesmo key com conteúdo diferente → `pending_review`. | Distingue reenvio de compra repetida legítima. |
| D-04 | 21/12/2026 | Transferência interna: uma `Transaction` de domínio; a perna do outro extrato é vinculada (mesmo valor, sinais opostos, ≤ 3 dias). | As duas pontas aparecem em dois extratos. |
| D-05 | 21/12/2026 | Envelope AES-256-GCM, nonce aleatório de 12 bytes, AAD textual com kid/schema/revision, base64url, ≤ 1 MiB, sem compressão. | Biblioteca madura nos dois lados (`cryptography`/`AesGcm` e `@noble/ciphers`), provado com vetores cruzados. |
| D-06 | 21/12/2026 | JS de leitura: `@noble/ciphers` 2.5.0 fixado (lockfile com integrity), sem WebCrypto. Validação no Scriptable pendente (bloqueio do FS-04). | Scriptable não garante WebCrypto. |
| D-07 | 21/12/2026 | Formato Nubank assumido: CSV UTF-8 `Data,Valor,Identificador,Descrição`, data `DD/MM/AAAA`, valor com ponto decimal. Arquivo com qualquer linha inválida vai inteiro para quarentena. | Sem arquivo real no FS-00; confirmar com uma amostra autorizada no FS-01 (pode gerar `adapter_version` 1.1). |
| D-09 | 21/12/2026 | Auditoria Codex do FS-00 (10 achados, todos aplicados): lote ganha `account_type` obrigatório (do binding; decide o sinal de `card_payment`) e o motivo `rejected_rows`; linhas rejeitadas bloqueiam confirmação automática; contadores de `quality` têm de bater com as entradas. | Sinal da perna do cartão e saldo que fecha com linhas perdidas (achados 3 e 8). Lote v1 ainda não tem produtor nem consumidor, então a mudança fica em v1. |
| D-10 | 21/12/2026 | Importador: conflito compara também `counterparty_account_id` e `reverses_entry_id`; multiplicidade sem id só em dia integralmente coberto pelos dois arquivos, senão `ambiguous_overlap`; cada transferência pendente é reclamada por no máximo uma perna, senão `ambiguous_transfer`. | Achados 1, 2 e 7. |
| D-11 | 21/12/2026 | Snapshot: fórmula única de saídas (§5); nenhuma linha depois da data local de `data_as_of`; `generated_at ≥ data_as_of`; `coverage.complete` exige fonte reconciliada por conta até `data_as_of` e perna de cartão no snapshot para todo `card_payment`. Data local = America/Sao_Paulo; o leitor JS usa UTC−3 fixo (sem horário de verão desde 2019) até isso mudar. | Achados 4, 5 e 6. A fixture válida passou a `data_as_of` 22/12; os saldos esperados não mudam. |
| D-12 | 21/12/2026 | O consumidor valida o payload inteiro depois de decifrar, antes de exibir ou salvar (`invalid_payload`), e aplica anti-rollback: só `revision` maior; mesma revisão com payload diferente é rejeitada, também depois de trocar `kid`. Vetores e sequências S01–S06 cobrem isso em Python e JS. | Achados 9 e 10. |
| D-08 | 21/12/2026 | Outbox por interceptor de `SaveChanges` em `FinanceDbContext` + `sync_state.revision` por usuário (proposta; FS-02 confirma). | Mesma transação para todas as escritas, sem editar cada serviço. |
| D-13 | 21/12/2026 | Pipeline FS-01 em `tools/finance-sync/pipeline/` (pacote `finsync`, venv local). PySpark **4.3.0** fixado (4.0.1 derruba o worker Python neste Windows). Spark lê os bytes, parseia e calcula identidade; o Parquet da Silver é gravado com pyarrow a partir de `toArrow()`, porque o writer do Spark exige `winutils` no Windows. Estado do Bronze em SQLite (`state.sqlite`) + arquivos por sha256. | Sem binário Hadoop baixado; mesmo caminho no Windows e na VM; volume pequeno (um extrato por arquivo). |
| D-14 | 21/12/2026 | Roteamento anexo → binding por configuração (`routes`: remetente + padrão do nome do arquivo); zero ou mais de uma regra → quarentena. O remetente só roteia, não autentica; o conteúdo é sempre não confiável. | Escopo 4.1/4.3: conta vem do binding, nunca do texto do e-mail. |

## Ownership das frentes

| Área | Dono | Branch |
|---|---|---|
| `src/FinanceApp.*`, `tests/FinanceApp.*`, pipeline Python (FS-01), publisher (FS-03), `tools/finance-sync/contract/` | Claude | `feat/finance-sync-backend` |
| `mobile/scriptable/` e testes JS do widget (FS-04), `tools/finance-sync/crypto-proof/` (após FS-00) | Codex | `feat/finance-sync-ios` |
| Integração, deploy e runbook (FS-05) | Codex, com aceite do usuário | a definir |
| `docs/finance-sync/contracts/`, `STATUS.md`, `ACCEPTANCE.md`, `DECISIONS.md`, CI, `.gitattributes` | compartilhados: só via entrada aqui + PR curta | — |
