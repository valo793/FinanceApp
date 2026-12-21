# Finance Sync — contrato v1 (congelado no FS-00)

Três documentos, cada um com JSON Schema (draft 2020-12) nesta pasta:

| Documento | Schema | Produz | Consome |
|---|---|---|---|
| Lote canônico de importação | `import-batch.v1.schema.json` | pipeline Python (Gold) | serviço de importação .NET |
| Snapshot móvel (texto claro, nunca publicado assim) | `mobile-snapshot.v1.schema.json` | publisher local | widget Scriptable (após decifrar) |
| Envelope cifrado (`latest.enc`) | `sync-envelope.v1.schema.json` | publisher local | widget Scriptable |

O schema garante forma; as regras abaixo garantem significado. `tools/finance-sync/contract/check_contract.py` verifica as duas coisas sobre todas as fixtures. Qualquer mudança aqui passa por `DECISIONS.md` e sobe `schema_version`/`envelope_version` se não for só adição opcional.

## 1. Valores, datas e moeda

- Valores são inteiros em unidade mínima (`*_minor`): centavos para BRL. Nunca float, nunca string decimal. Conversão para o domínio .NET: `decimal = minor / 10^minor_unit_exponent` (BRL: 2).
- `currency` é ISO 4217. v1 aceita só `BRL`; outra moeda é rejeitada, não convertida.
- Sinal é **sempre do ponto de vista da conta da linha**: `> 0` entra dinheiro na conta, `< 0` sai. Zero é inválido.
- Datas contábeis (`posted_date`) são `YYYY-MM-DD` no fuso `America/Sao_Paulo`. `value_date` (data efetiva) é opcional e distinta da data do extrato. Timestamps são RFC 3339 com offset. O período do extrato (`statement.period_*`) não é a data das movimentações.

## 2. Natureza (`kind`) e sinal obrigatório

| kind | sinal | entra em entradas/saídas? | observação |
|---|---|---|---|
| `income` | > 0 | entradas | salário, Pix recebido de terceiros |
| `expense` | < 0 | saídas | compra, boleto, Pix a terceiros |
| `refund` | > 0 | **reduz saídas** (não é entrada) | estorno; `reverses_entry_id` quando o original é conhecido |
| `transfer_internal` | ≠ 0 | não | entre contas do mesmo dono; exige `counterparty_account_id` |
| `card_payment` | < 0 na conta corrente; > 0 na conta do cartão | não | pagamento de fatura: liquida passivo, não é gasto |
| `investment_contribution` | < 0 | não | dinheiro do dono indo para posição |
| `investment_withdrawal` | > 0 | não | resgate |
| `investment_income` | > 0 | entradas | rendimento creditado em conta |
| `adjustment` | ≠ 0 | não | correção explícita de saldo; nunca gerado em silêncio |

Base financeira v1: **caixa por conta** para saldos; entradas/saídas consolidadas = `income` + `investment_income` menos (`expense` + `refund`). Gastos de cartão entram quando a fatura/compras do cartão forem registradas (manual ou importação futura); o pagamento da fatura nunca conta como gasto, para não contar a mesma compra duas vezes. Sem conta de cartão no snapshot, a cobertura das saídas é marcada parcial (`coverage.complete = false`).

## 3. Identidade, duplicidade e repetição legítima

- `external_id`: identificador do banco quando existe (Nubank: coluna `Identificador`). Chave de deduplicação preferida.
- Sem `external_id`: `fingerprint = sha256_hex("v1|" + account_id + "|" + posted_date + "|" + amount_minor + "|" + currency + "|" + description_normalized)` e `occurrence` = ordinal (1, 2, …) das linhas com o mesmo fingerprint **dentro do mesmo extrato**, na ordem do arquivo.
- `dedupe_key = "ext:" + external_id` ou `"fp:" + fingerprint + ":" + occurrence`. `entry_id = "ent_" + sha256_hex("v1|" + account_id + "|" + dedupe_key)[0:32]` (estável entre reenvios).
- Duas compras iguais no mesmo dia são duas linhas: IDs distintos, ou `occurrence` 1 e 2. Reimportar o mesmo extrato não cria nada. Um extrato sobreposto que mostre **mais** ocorrências do mesmo fingerprint no mesmo dia importa só as que faltam; um que mostre menos não apaga nada.
- Mesmo `dedupe_key` com conteúdo diferente (valor, data, kind) é **conflito**: lote vai para `pending_review`; nada é sobrescrito em silêncio. Correção é um fato explícito (edição revisada ou `adjustment`).
- `description_normalized`: NFKD, remover marcas combinantes, minúsculas, espaços colapsados, trim. Usada para fingerprint e regras; o texto original fica só na Bronze/Gold (LAN), nunca no snapshot.

## 4. Lote (Gold → .NET)

- `idempotency_key = sha256_hex("v1|" + source.file_sha256 + "|" + source.adapter + "|" + source.adapter_version + "|" + account_id)`. O servidor responde ao mesmo key com o resultado já gravado (replay), inclusive após timeout.
- Escopo: `owner_user_id` + `account_id` vêm do **binding configurado** (não do texto do e-mail). O servidor rejeita se a conta não pertence ao usuário ou o principal não pode importar para ele.
- Transferência interna aparece nos dois extratos. O servidor cria **uma** `Transaction` `transfer` (origem = perna negativa, destino = positiva). Pareamento: contas trocadas, sinais opostos, mesmo `|amount_minor|`, `posted_date` a até 3 dias. Perna sem par vira transferência com uma ponta confirmada; dois candidatos → `pending_review`.
- Reconciliação (`reconciliation.status`): `reconciled` (abertura + Σ = fechamento), `mismatch` (diferença explícita em `difference_minor = expected_closing - computed_closing`; bloqueia confirmação automática), `not_available` (extrato sem saldo, ex. CSV Nubank: importa, mas cobertura do snapshot fica parcial até haver saldo de referência). Nunca inventar saldo.
- `proposed_status`: `ready` ou `needs_review` (com `review_reasons`). Estados do servidor: `received`, `validated`, `imported`, `rejected`, `pending_review`. Modos: `dry_run`, `import`, `replay`, `status`.

## 5. Snapshot móvel

- Completo e limitado (substitui o anterior). `revision` inteiro ≥ 1, persistido no servidor, estritamente crescente entre publicações. O telefone rejeita `revision` menor que a do cache; igual com bytes diferentes também é rejeitado.
- IDs pseudônimos: `acc_` / `tx_` / `pos_` + HMAC-SHA256(chave de pseudônimo do servidor, UUID) truncado. A chave de pseudônimo não é a chave de cifra e nunca sai do servidor.
- **Campos proibidos** (o schema fecha todos os objetos com `additionalProperties: false`; o checker também procura estes nomes em qualquer nível): `description`, `description_raw`, `description_normalized`, `merchant`, `counterparty_name`, `name`, `notes`, `cpf`, `cnpj`, `email`, `account_number`, `agency`, `iban`, `external_id`, `fingerprint`, `token`, `key`, `secret`, `password`.
- Cada perna de `transfer_internal`/`card_payment` presente no snapshot é uma linha; pernas com o mesmo `transfer_id` somam zero.
- Saldo de uma conta em `data_as_of` = `opening_balance_minor` (saldo no início de `opening_date`) + Σ `amount_minor` das linhas da conta. Linha com `date < opening_date` é inválida.
- KPIs do período `[period.start, period.end]` (funções puras, centavos):
  - `income_minor` = Σ (`income`, `investment_income`)
  - `expenses_minor` = −Σ `expense` − Σ `refund` (número positivo de saídas líquidas; pode ficar negativo se estornos superarem compras)
  - `result_minor` = `income_minor − expenses_minor`
  - `cash_balance_minor` = Σ saldos das contas com `include_in_net_worth`
  - `net_worth_minor` = `cash_balance_minor` + Σ `positions[].value_minor`; `null` quando `positions_complete = false` (posições ausentes ou defasadas: não deduzir patrimônio só de conta corrente). Posição `stale = true` torna `positions_complete` falso.
- `coverage.complete = false` sempre que alguma conta tiver `reconciled = false` ou alguma fonte não estiver coberta até `data_as_of`; o widget mostra parcialidade e último saldo conhecido.

## 6. Envelope cifrado

- `alg = "A256GCM"` (AES-256-GCM, nonce de 12 bytes, tag de 16 bytes). Nonce aleatório (CSPRNG) por arquivo; nunca reutilizar com a mesma chave. Chave de 32 bytes por fonte CSPRNG, fora do Git e dos prompts; `kid` a identifica e muda na rotação (o telefone guarda um chaveiro `kid → chave`).
- AAD = bytes UTF-8 de `financeapp.sync-envelope|v1|A256GCM|<kid>|<schema_version>|<revision>`. Mudar qualquer campo do cabeçalho invalida a tag.
- Texto claro = JSON UTF-8 do snapshot, sem compressão. Depois de decifrar, `schema_version` e `revision` do payload têm de ser iguais aos do cabeçalho.
- Binário em base64url sem padding. Limite: ciphertext ≤ 1 MiB; maior é rejeitado antes de decifrar.
- Rejeitar sem tentar: `envelope_version`/`alg` desconhecido (sem downgrade para texto claro), `kid` desconhecido, nonce ≠ 12 bytes, tag ≠ 16 bytes.
- Vetores: `crypto/vectors.v1.json` (chave de teste sintética, publicada de propósito, nunca usada fora dos testes).
