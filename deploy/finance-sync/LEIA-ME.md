# Finance Sync — migration `AddFinanceSync` (FS-02)

Só o usuário aplica em produção. Aditiva: cria `import_batches`, `import_entries`, `sync_state` e `sync_outbox`; não altera nenhuma coluna existente.

| Script | Uso |
|---|---|
| `migration.sql` | Idempotente (confere `__EFMigrationsHistory`); o mesmo que o serviço `migrate` aplica. |
| `rollback.sql` | Idempotente; remove só as quatro tabelas novas. Lançamentos importados continuam como lançamentos comuns (`OriginType = 'import'`). |

- Ordem: migration antes da nova imagem da API/worker. Com a imagem nova e o banco ainda sem `sync_state`, as escritas seguem sem revisão; depois de aplicar, a revisão começa a contar.
- Rollback: volte a imagem anterior **junto** com `rollback.sql`. Imagem nova em banco revertido falha nas escritas (o processo lembra que a tabela existia).
- A importação fica desligada até `FinanceSync__Import__Enabled=true` na API.
- Ensaio (21/12/2026, PostgreSQL local do `tools/devdb`): banco em `AddReferentialIntegrity` com dados → `migration.sql` 2× → 4 tabelas, dados intactos → `rollback.sql` 2× → 0 tabelas, dados intactos → `migration.sql` de novo. `has-pending-model-changes`: nenhuma.
- Regenerar: `dotnet ef migrations script 20261217003818_AddReferentialIntegrity 20261222000701_AddFinanceSync --idempotent` (e o inverso para o rollback), com `--project src/FinanceApp.Infrastructure --startup-project src/FinanceApp.Api`.
