# Finance Sync — migration `AddFinanceSync` (FS-02)

Para implantação e operação, veja o [runbook do Finance Sync](RUNBOOK.md).

Só o usuário aplica em produção. Aditiva: cria `import_batches`, `import_entries`, `sync_state` e `sync_outbox`; não altera nenhuma coluna existente.

| Script | Uso |
|---|---|
| `migration.sql` | Idempotente (confere `__EFMigrationsHistory`); o mesmo que o serviço `migrate` aplica. Reaplicar não muda nada. |
| `purge.sql` | **Não é rollback.** Apaga de vez as quatro tabelas: histórico de deduplicação e contador de revisão. Recusa rodar sem `SET financesync.purge = 'yes';` na mesma sessão. |

- Ordem: migration antes da nova imagem da API/worker. Com a imagem nova e o banco ainda sem `sync_state`, as escritas seguem sem revisão; depois de aplicar, a revisão começa a contar.
- Rollback: volte só a imagem anterior; **não rode SQL**. A imagem anterior não lê as tabelas novas, e lançamentos são excluídos só logicamente, então as chaves estrangeiras não atrapalham. Ao voltar para a imagem nova, os registros de importação e a revisão por usuário continuam de onde estavam: reenviar um lote antigo é replay e a próxima revisão fica à frente da publicada. Mudanças feitas durante a imagem anterior ficam sem revisão e o publisher pode retornar `no_change`. Mantenha a publicação desligada no retorno. Reconcilie essas escritas, faça uma alteração legítima pela API nova e confirme uma revisão estritamente acima da remota, da última aceita no iPhone e de `PublishedRevision`. Então habilite o publisher e confirme `published` e os dados do snapshot completo no iPhone, conforme a seção 8 do runbook.
- `purge.sql` só para abandonar o Finance Sync. Depois dele, reaplicar a migration recomeça a revisão em 1: antes de publicar de novo, troque o repositório de sync e a chave (`kid`) do telefone, ou ele recusa tudo como rollback; e lotes já importados voltariam a ser inseridos.
- A importação fica desligada até `FinanceSync__Import__Enabled=true` na API.
- Ensaio automático: `FinanceSyncImportTests.Rollback_keeps_the_import_history_and_the_revision` (banco em `AddReferentialIntegrity` → `migration.sql` → importação → `migration.sql` de novo → replay e revisão seguinte; `purge.sql` sem opt-in falha e não apaga nada; com opt-in apaga e é idempotente).
- Regenerar `migration.sql`: `dotnet ef migrations script 20261217003818_AddReferentialIntegrity 20261222000701_AddFinanceSync --idempotent --project src/FinanceApp.Infrastructure --startup-project src/FinanceApp.Api`. O `purge.sql` é o script inverso do EF com a guarda acima.
