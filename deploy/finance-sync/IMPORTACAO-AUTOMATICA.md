# Importação automática dos lotes Gold

Defina `FINANCE_SYNC_USER_ID` para o titular dos lotes e
`FINANCE_SYNC_ALLOWED_ACCOUNT_IDS` como uma lista de UUIDs separados por vírgula.
Depois de preparar os diretórios, habilite `FINANCE_SYNC_AUTO_IMPORT_ENABLED=true`.
O importador usa o serviço em processo. O `SyncPublishWorker` continua publicando
as novas revisões quando habilitado para o mesmo usuário.

Cada instância aceita um usuário. Para outro titular, configure outra instância
com usuário, allowlist e volumes próprios. Mantenha uma instância gravando em cada
diretório de estado.

## Acesso aos volumes

Prepare `${FINANCE_SYNC_HOME}/pipeline/gold` antes de iniciar o Worker.
O pipeline grava com UID 10001 e o Worker lê com UID 1654. No host Linux,
conceda ao UID 1654 acesso ao diretório e leitura aos arquivos Gold existentes e
futuros por ACL. Confirme o suporte a ACL no sistema de arquivos do bind mount.
Com o pipeline parado, execute no host com privilégios para ajustar as ACLs.

```sh
gold="${FINANCE_SYNC_HOME}/pipeline/gold"
install -d -m 0700 -o 10001 "$gold"
setfacl -m u:1654:r-x,o::--- "$gold"
setfacl -m d:u::rwx,d:u:1654:r--,d:g::---,d:m::r--,d:o::--- "$gold"
find "$gold" -maxdepth 1 -type f -name '*.json' -exec setfacl -m u:1654:r--,o::--- {} +
install -d -m 0700 -o 1654 -g 1654 "${FINANCE_SYNC_HOME}/publisher/import"
```

A ACL padrão é herdada pelos arquivos temporários criados no Gold antes da
renomeação atômica do pipeline. Verifique um lote novo com `getfacl` e confirme
leitura efetiva para 1654. O bind mount do Gold é somente leitura no Worker.

## Estado e reprocessamento

O Worker examina arquivos de até 16 MiB por ordem de mtime. A configuração
`FinanceSync:Import:Auto` usa 30 segundos entre ciclos e até 5 tentativas por lote.
A espera começa em 30 segundos e dobra até 900 segundos. Ajuste
`IntervalSeconds`, `MaxAttempts`, `InitialBackoffSeconds` e `MaxBackoffSeconds`
na mesma seção. O ciclo seguinte processa os retries cuja espera já venceu.

Cada resultado fica em `/var/lib/finance-sync/import/<usuário sem hífens>/<chave>.json`.
A revisão registrada é a revisão atual do usuário observada após o import ou
replay. Se houver escritas concorrentes, ela pode incluir mudanças posteriores
ao lote. Um lote já registrado no banco volta como replay se o estado local
ainda estiver ausente.

Para reprocessar um lote em `failed`, pare o importador e verifique o
`LastReason` no estado. Corrija a causa e arquive apenas o JSON de estado
correspondente fora desse diretório. Ao reativar o importador, o Gold original
será examinado novamente e a consulta ao banco preservará a idempotência.
Lotes `pending_review` ou `rejected` exigem tratamento da causa antes de
qualquer nova tentativa. Preserve os arquivos Gold originais.
