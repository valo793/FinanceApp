# Migração do schema e ensaio de release

## `--migrate-schema-only`

A imagem da API aplica só as migrações pendentes do EF Core e termina:

```bash
docker run --rm \
  -e ConnectionStrings__DefaultConnectionFile=/run/secrets/db \
  -v /caminho/dos/secrets:/run/secrets:ro \
  ghcr.io/valo793/financeapp-api@sha256:<digest> --migrate-schema-only
```

- Código 0 quando aplicou (ou quando não havia nada pendente); 1 em qualquer falha, com o motivo no log.
- A conexão vem da configuração (`ConnectionStrings__DefaultConnection`) ou de um arquivo de secret
  (`ConnectionStrings__DefaultConnectionFile`, caminho absoluto).
- Não sobe HTTP, não inicia workers, não roda o backfill analítico e não precisa da chave JWT.
- `--migrate` continua como antes: migra, roda o backfill analítico e precisa da configuração completa da API.

## Ensaio (`rehearse-migrations.sh`)

Roda no CI a cada push e no workflow de release, em PostgreSQL descartável:

1. A API do release ativo cria o schema dela (`--migrate`) e cadastra uma pessoa.
2. A API nova aplica as migrações pendentes com `--migrate-schema-only`, sem chave JWT e com a conexão por
   arquivo de secret. Roda de novo e nada muda. Com conexão inválida ou secret ausente, falha com código 1.
3. A API anterior continua funcionando no schema migrado (login, cadastro, leitura autenticada). A API nova
   faz login das duas pessoas.
4. `--migrate` e `--backfill-analytics --dry-run` da API nova funcionam num banco vazio.

O relatório fica no resumo do job e no artefato `release-rehearsal`, com os IDs das migrações.

Depois de cada deploy, atualize a imagem do release ativo em `ACTIVE_API_IMAGE` (`release.yml`) e em
`OLD_APP` (`ci.yml`).

### `PasswordHashVersion`

A migração `HardenAuthentication` troca o rótulo `argon2id` por `pbkdf2-v3`, que é o que o hash sempre foi.
Nenhuma das duas versões da API lê esse campo no login, e as duas usam o mesmo PBKDF2, então a API anterior
continua funcionando. A diferença: quem a API anterior cadastrar depois da migração fica com o rótulo antigo
`argon2id`. Se a API anterior ficar no ar depois da migração, rode de novo, depois do deploy das imagens
novas, o mesmo `UPDATE` da migração (ele só mexe em hashes PBKDF2):

```sql
UPDATE users SET "PasswordHashVersion" = 'pbkdf2-v3' WHERE "PasswordHashVersion" = 'argon2id' AND "PasswordHash" LIKE 'AQAAAA%';
```

## Chaves estrangeiras (FI14)

A migração `AddReferentialIntegrity` cria 14 chaves estrangeiras como `NOT VALID`. Daqui em diante, o banco recusa lançamento, ativo ou regra que aponte para conta, ativo ou regra que não existe. As linhas antigas não são conferidas, então o deploy não falha se houver órfãos.

Contas, ativos, lançamentos e regras só são apagados logicamente, por isso `RESTRICT` nunca bloqueia o app. Categorias são apagadas de verdade: o lançamento fica sem categoria (`SET NULL`), como as telas já mostram hoje.

Depois do deploy:

1. Rode o inventário, que só lê e termina com `ROLLBACK`:
   ```bash
   docker exec -i -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -f - < deploy/release/inventario-orfaos.sql
   ```
2. Se todas as linhas mostrarem 0, valide as chaves:
   ```bash
   docker exec -i -u postgres financeapp-postgres-1 psql -U financeapp -d financeapp -f - < deploy/release/validar-chaves.sql
   ```
   A última consulta deve voltar vazia. Se algum órfão sobrar, o script para no primeiro e não muda nada.
3. Se houver órfãos, me mande só a contagem. Eu escrevo o saneamento para você revisar antes.

Os dados fictícios do cadastro antigo têm script próprio, que por padrão só simula: `deploy/analytics/demo-cleanup.sql`.
