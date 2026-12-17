# Backup diário

`backup-diario.sh` faz um `pg_dump` por dia na VM e guarda 14 dias. `ensaio-restauracao.sh` restaura um backup num banco à parte e compara as tabelas com a base atual. Os dois só leem a base atual.

Os dois scripts foram ensaiados no banco descartável (devdb): backup, retenção apagando um arquivo de 20 dias e restauração com contagem igual em todas as 24 tabelas. O banco de ensaio é apagado no fim, mesmo com falha.

## Agendar (você faz, uma vez)

```bash
sudo install -d -m 700 /srv/backups/financeapp/daily
sudo install -m 755 deploy/backup/backup-diario.sh deploy/backup/ensaio-restauracao.sh /usr/local/bin/
sudo crontab -e
```

Linha do cron (3h15 de Brasília; a VM está em UTC):

```
15 6 * * * /usr/local/bin/backup-diario.sh >> /var/log/financeapp-backup.log 2>&1
```

Se o backup falhar ou sair com menos de 10 tabelas, o script termina com erro e o backup anterior fica.

## Ensaiar a restauração (uma vez por mês)

```bash
sudo /usr/local/bin/ensaio-restauracao.sh
```

Ele restaura o backup mais novo em `financeapp_restore_check`, mostra as linhas por tabela e apaga o banco de ensaio. Um aviso de diferença é normal quando o worker gravou algo depois do backup.

## Fora da VM

Um backup que só existe na VM some junto com o disco. Copie a pasta para outro lugar, por exemplo com `rclone` ou `rsync` agendado logo depois do backup.

## Variáveis

| Variável | Padrão |
| --- | --- |
| `CONTAINER` | `financeapp-postgres-1` |
| `DB_USER` / `DB_NAME` | `financeapp` |
| `BACKUP_DIR` | `/srv/backups/financeapp/daily` |
| `KEEP_DAYS` | `14` |
