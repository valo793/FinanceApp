# Finance Sync na VM

**Só o leo executa.** Use dados sintéticos, banco separado, caixa dedicada e repo privado de staging. Registre PASS, FAIL ou NOT RUN para cada etapa. Só habilite em produção depois de validar o fluxo completo e aceitar o resultado.

## 1. Preparar staging

Abra uma sessão com sudo -i. Use o checkout do release que será ensaiado. Pegue os digests de API e Worker no artefato release-metadata. O Worker precisa vir de um release que inclua git e ssh.

~~~bash
sudo -i
umask 077
SHARED=/srv/apps/financeapp/shared
REL=$(readlink -f /srv/apps/financeapp/current)
FS=$SHARED/finance-sync-staging
ENV=$FS/deploy.env
APP_UID=1654
install -d -m 0700 "$FS" "$FS/secrets"
install -d -m 0700 -o "$APP_UID" -g "$APP_UID" "$FS/publisher"
install -d -m 0700 -o 10001 -g 10001 "$FS/pipeline"
docker run --rm --entrypoint id 'TROQUE_IMAGEM_WORKER@sha256:TROQUE'
~~~

Espere o UID do Worker. Se o release usar outro UID ou GID, ajuste os donos dos arquivos do Worker e de publisher antes de subir. Os segredos do pipeline pertencem a 10001:10001. O Compose monta file secrets com bind mount e usa as permissões do arquivo da VM.

Crie um deploy.env de staging com as variáveis exigidas pelo Compose base. Use o deploy.env existente como referência de nomes. Crie credenciais de banco e de JWT exclusivas de staging. Aponte os três caminhos de secrets da base para esses arquivos e use o usuário de teste. Acrescente:

~~~dotenv
FINANCE_SYNC_HOME=/srv/apps/financeapp/shared/finance-sync-staging
FINANCE_SYNC_PIPELINE_IMAGE=finance-sync-pipeline:TROQUE_SHA
FINANCE_SYNC_IMPORT_ENABLED=false
FINANCE_SYNC_PUBLISHER_ENABLED=false
~~~

Monte a imagem do pipeline na VM. Use Python 3.13 slim trixie, linux/amd64, pelo digest aprovado. O release atual publica API e Worker. O build separado abaixo é necessário para o pipeline. Guarde o ID da imagem e preserve a tag exclusiva do release até acabar a janela de retorno.

~~~bash
PIPELINE=finance-sync-pipeline:TROQUE_SHA
docker build --platform linux/amd64 \
  --build-arg PYTHON_IMAGE='python:3.13-slim-trixie@sha256:TROQUE' \
  -t "$PIPELINE" -f "$REL/tools/finance-sync/pipeline/Dockerfile" "$REL"
docker image inspect "$PIPELINE" --format '{{.Id}}'
docker run --rm --entrypoint java "$PIPELINE" -version
docker run --rm --entrypoint id "$PIPELINE"
~~~

Espere Java 21 e UID 10001. O limite inicial é 2 CPUs, 3 GiB de RAM e 256 PIDs. /tmp é limitado a 512 MiB. O Spark usa local[2], UI desligada, e grava o estado e o espaço de trabalho em /state. A JVM usa /tmp em tmpfs. A VM usa o Java da imagem.

Crie um override privado com as imagens do release e remova o bind de porta em staging. Use nome de projeto separado para isolar o volume PostgreSQL.

~~~bash
cat > "$FS/release.override.yml" <<'YAML'
services:
  api:
    image: TROQUE_IMAGEM_API@sha256:TROQUE
    ports: !reset []
  worker:
    image: TROQUE_IMAGEM_WORKER@sha256:TROQUE
YAML
COMPOSE_SYNC=(docker compose -p financeapp-sync-staging --env-file "$ENV"
  -f "$REL/deploy/docker-compose.yml" -f "$FS/release.override.yml"
  -f "$REL/deploy/finance-sync/finance-sync.override.yml")
dc() { "${COMPOSE_SYNC[@]}" "$@"; }
dc config --quiet
~~~

Espere saída vazia. Em produção, preserve o projeto financeapp, o deploy.env de shared e os overrides ativos do release antes de acrescentar o override de Finance Sync. Preserve também o bind loopback da API. Use FINANCE_SYNC_HOME=/srv/apps/financeapp/shared/finance-sync em produção. Refaça as etapas com o ambiente, as contas, o repo e o backup de produção após o aceite.

## 2. Criar os segredos locais

Gere as chaves na VM. O script imprime apenas o kid. Use uma chave independente para pseudônimos e preserve-a nas rotações da chave de cifra.

~~~bash
S=$FS/secrets
KID=$(bash "$REL/deploy/finance-sync/generate-key.sh" "$S" cipher)
HMAC_KID=$(bash "$REL/deploy/finance-sync/generate-key.sh" "$S" pseudonym)
install -m 0600 -o "$APP_UID" -g "$APP_UID" "$S/$KID.key" "$S/cipher.key"
install -m 0600 -o "$APP_UID" -g "$APP_UID" "$S/$HMAC_KID.key" "$S/pseudonym.key"
printf 'FINANCE_SYNC_KID=%s\n' "$KID" >> "$ENV"
ssh-keygen -q -t ed25519 -N '' -C finance-sync -f "$S/deploy_ed25519"
chown "$APP_UID:$APP_UID" "$S/deploy_ed25519"
chmod 0600 "$S/deploy_ed25519"
~~~

Cadastre apenas deploy_ed25519.pub como deploy key com **Allow write access**, só no repo privado de staging. Essa permissão permite leitura e escrita nesse repo. Inicialize a branch padrão. Grave as chaves públicas de host publicadas pelo GitHub em $S/known_hosts e confira as fingerprints com a documentação oficial por um canal confiável antes de usar. Use a entrada do host oficial do GitHub, igual ao host da URL do repo. Ajuste o dono e o modo.

~~~bash
chown "$APP_UID:$APP_UID" "$S/known_hosts"
chmod 0600 "$S/known_hosts"
~~~

No env privado, use FINANCE_SYNC_REPOSITORY_URL=ssh://TROQUE_HOST_GITHUB/OWNER/SYNC_REPO.git e FINANCE_SYNC_BRANCH=main se main for a branch padrão. GIT_SSH_COMMAND define o usuário git, a chave e o pin. O publicador isola os arquivos de configuração do Git e preserva essa variável no subprocesso. A URL fica sem userinfo. Nunca use o repo público como destino.

## 3. Backup e migration

Puxe os digests e suba o banco. Em produção, confira o release anterior e guarde os seus digests, checkout e overrides antes da troca. Suspenda o timer e escritas durante o backup de corte.

~~~bash
dc pull api worker
dc up -d --wait postgres
BACKUP=$SHARED/backups/finance-sync/$(date -u +%Y%m%dT%H%M%SZ)
install -d -m 0700 "$BACKUP"
dc exec -T postgres sh -ec 'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "$BACKUP/db.dump"
test -s "$BACKUP/db.dump"
dc exec -T postgres pg_restore -l < "$BACKUP/db.dump" > "$BACKUP/db.toc"
tar --numeric-owner -C "$FS" -cpf "$BACKUP/private.tar" secrets pipeline publisher
~~~

Espere um TOC legível e um tar com os arquivos privados. Para backup consistente do SQLite, o job precisa estar parado. Pare também o Worker antes de arquivar publisher. Guarde os arquivos em armazenamento privado cifrado com retenção e acesso restrito. Proteja também a cópia do deploy.env e dos overrides privados.

O banco precisa estar no predecessor AddReferentialIntegrity. Num banco vazio, suba a base com o migrador do release anterior antes de aplicar este SQL. Confira o histórico antes de seguir.

~~~bash
dc exec -T postgres sh -ec 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' <<'SQL'
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId";
SQL
dc exec -T postgres sh -ec 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' \
  < "$REL/deploy/finance-sync/migration.sql"
~~~

Espere a migration AddFinanceSync registrada e quatro tabelas novas. Pare em caso de erro. A migration pode ser reaplicada. Inicie API e Worker com os dois flags em false.

~~~bash
dc up -d --no-build --wait --no-deps api worker
dc exec -T api curl -fsS http://127.0.0.1:8080/health
~~~

Espere health OK com nenhum bind de porta novo e sem publicação.

## 4. Primeiro login Gmail e ensaio do pipeline

Na conta dedicada de staging, habilite Gmail API. Configure um cliente OAuth **Desktop app** e a tela de consentimento para a conta autorizada. Faça o primeiro login na máquina com navegador, usando cópia local deste checkout e o JSON do cliente em diretório privado. O callback usa loopback apenas nessa máquina. O script pede somente gmail.readonly.

~~~bash
umask 077
python3 -m venv TROQUE_DIRETORIO_PRIVADO/venv
PY=TROQUE_DIRETORIO_PRIVADO/venv/bin/python
"$PY" -m pip install 'google-auth-oauthlib==1.2.2'
"$PY" deploy/finance-sync/gmail-job.py login \
  TROQUE_DIRETORIO_PRIVADO/client.json TROQUE_DIRETORIO_PRIVADO/gmail.novo.json
~~~

No navegador, confirme conta e escopo. Espere “autorização gravada”. Em Windows, use o Python em venv/Scripts. Transfira gmail.novo.json por canal administrativo privado para o diretório de segredos na VM. Instale sem imprimir o conteúdo. Mantenha client.json e o refresh token em armazenamento privado. Confirme o status do app e a validade do refresh token no console OAuth. Em caso de falha de autorização, renove com este fluxo.

~~~bash
install -m 0600 -o 10001 -g 10001 "$S/gmail.novo.json" "$S/gmail.json"
rm -- "$S/gmail.novo.json"
~~~

Crie $S/pipeline.json. Use os UUIDs da conta e do usuário de staging no banco. Para o ensaio, importe apenas a fixture sintética e ajuste a rota para a mensagem e o nome do CSV selecionado. A busca Gmail deve filtrar label dedicada e anexo. Use JSON válido.

~~~json
{
  "root": "/state",
  "bindings": [
    {
      "binding_id": "nubank-conta-a",
      "institution": "nubank",
      "adapter": "nubank_account_csv",
      "owner_user_id": "TROQUE",
      "account_id": "TROQUE",
      "account_type": "checking"
    }
  ],
  "own_counterparties": [],
  "routes": [
    {
      "binding_id": "nubank-conta-a",
      "senders": ["TROQUE"],
      "filename_pattern": "extrato-conta-2026-12[.]csv"
    }
  ],
  "mail": {"query": "label:TROQUE has:attachment", "recovery_window_hours": 72},
  "spark": {"master": "local[2]", "driver_memory": "1g", "shuffle_partitions": 2}
}
~~~

Envie extrato-conta-2026-12.csv das fixtures sintéticas para a caixa dedicada e aplique a label configurada. Use dados sintéticos também no mês corrente para validar os KPIs no iPhone.

~~~bash
chown 10001:10001 "$S/pipeline.json"
chmod 0600 "$S/pipeline.json"
time dc run --rm -T --no-deps finance-sync-pipeline
find "$FS/pipeline/gold" -maxdepth 1 -name '*.json' ! -name '*.report.json' -printf '.' | wc -c
~~~

Espere “finance-sync: concluído” e um lote Gold. A fonte Gmail existente só lê partes de anexo com attachmentId. Um CSV entregue apenas no corpo da mensagem pode ficar ausente do Bronze. Repita o job. O total de lotes deve permanecer igual. Uma execução concluída pode ter quarentena. Inspecione status localmente, em sessão privada, se o total for zero. O adaptador Gmail usa o pipeline existente. O job termina na geração de Gold.

## 5. Habilitar import e publisher

Edite FINANCE_SYNC_IMPORT_ENABLED=true. Confirme que a API de produção segue acessível apenas pelo caminho privado existente. Recrie a API. Use JWT do usuário dono do binding de staging. Crie o header via entrada silenciosa e remova cópias temporárias ao concluir.

~~~bash
dc up -d --no-build --no-deps --wait api
read -rs -p 'JWT do usuário de teste: ' JWT; echo
printf 'Authorization: Bearer %s\n' "$JWT" |
  dc exec -T api sh -ec 'umask 077; cat > /tmp/finsync-auth'
unset JWT
BATCH="$FS/pipeline/gold/TROQUE.json"
mode=dry_run
dc exec -T api curl -fsS -H @/tmp/finsync-auth -H 'Content-Type: application/json' \
    --data-binary @- -o "/tmp/finsync-$mode.json" -w '%{http_code}\n' \
    "http://127.0.0.1:8080/api/v1/sync/import-batches?mode=$mode" < "$BATCH"
~~~

O bloco roda dry_run. Abra seu resultado em sessão privada antes de autorizar import. Depois, repita o comando primeiro com mode=import e depois com mode=replay. Espere um plano válido, uma importação e o mesmo resultado em replay. Se der timeout, consulte ou repita replay pela mesma chave antes de tomar outra ação. Remova os arquivos de /tmp após conferir.

~~~bash
dc exec -T api rm -f /tmp/finsync-auth /tmp/finsync-{dry_run,import,replay}.json
~~~

No env privado, defina FINANCE_SYNC_USER_ID com o UUID do usuário do lote e FINANCE_SYNC_PUBLISHER_ENABLED=true. Confira repo, branch, kid e posse dos secrets. Recrie o Worker.

~~~bash
dc up -d --no-build --no-deps worker
dc logs --since 10m --tail 100 worker
~~~

Espere published e a revisão do lote em até cinco minutos. Confirme latest.enc no repo privado e a ausência de outras alterações do publicador. O restante do histórico do repo continua existindo.

## 6. Agendar e medir

Em produção, depois do aceite, grave o mesmo array COMPOSE_SYNC validado, com caminhos absolutos para o release e overrides ativos. Regrave o arquivo em cada troca de release. Preserve o array anterior em compose.anterior.sh com modo 0600. O nome de contêiner finance-sync-scheduled fica reservado para o job.

~~~bash
(
set -e
test "$FS" = "$SHARED/finance-sync"
declare -p COMPOSE_SYNC > "$FS/compose.sh"
chmod 0600 "$FS/compose.sh"
install -m 0700 "$REL/deploy/finance-sync/run-pipeline.sh" "$FS/run-pipeline.sh"
install -m 0644 "$REL/deploy/finance-sync/systemd/"finance-sync.{service,timer} /etc/systemd/system/
systemctl daemon-reload
systemctl start finance-sync.service
systemctl enable --now finance-sync.timer
systemctl list-timers finance-sync.timer
journalctl -u finance-sync.service -n 30 --no-pager
)
~~~

Espere o próximo disparo em até 31 minutos. O lock cobre as execuções pelo wrapper. Use o wrapper para disparos manuais agendados. Pare o timer e espere a execução terminar antes de comandos diretos no mesmo volume. Timeout em 15 minutos encerra o job e remove o contêiner. Falha num ciclo fica visível no journal.

~~~bash
# Em um terminal, enquanto o job roda.
docker stats --format '{{.Name}} {{.CPUPerc}} {{.MemUsage}} {{.PIDs}}'
# Depois do job.
du -sh "$FS/pipeline" "$FS/publisher"
df -h "$FS"
dc ps
dc logs --since 30m --tail 200 api worker
journalctl -u finance-sync.service --since '-30 min' --no-pager
~~~

Registre duração, pico aproximado de CPU e RAM, PIDs, aumento de disco e totais de lotes. Meça uma execução com Spark e outra sem novos anexos. Teste falha de Gmail e de git com credenciais sintéticas em staging. Examine localmente os logs. Procure nomes, e-mails, valores, linhas de CSV, payloads, JWT, URLs com credenciais, tokens OAuth e chaves. Use marcadores sintéticos conhecidos. Se aparecer dado privado, interrompa a ativação. Registre só resultado e métricas agregadas.

## 7. Voltar para o release anterior

Pare o timer e espere o serviço ficar inativo. Desligue os flags no env. Volte para checkout, overrides e digests anteriores preservados. Use o mesmo projeto de produção e o mesmo volume PostgreSQL. Use um compose.anterior.sh privado com o array do deploy anterior.

~~~bash
systemctl disable --now finance-sync.timer
while systemctl is-active --quiet finance-sync.service; do sleep 5; done
source "$FS/compose.anterior.sh"
dc config --quiet
dc pull api worker
dc up -d --no-build --no-deps --wait api worker
dc exec -T api curl -fsS http://127.0.0.1:8080/health
dc ps
~~~

Espere health OK e confirme os digests anteriores. Para voltar só o pipeline, fixe a tag antiga preservada, valide a compatibilidade do volume em staging e atualize compose.sh antes de religar o timer.

Mantenha as tabelas da migration. O retorno normal troca imagens. Use purge.sql apenas para descarte deliberado e autorizado, com backup verificado, seguindo o opt-in da mesma sessão descrito em LEIA-ME.md. O purge elimina o histórico de deduplicação e revisões.

## 8. Restaurar e ensaiar o backup

Separe um novo projeto e banco vazio para o ensaio. Desabilite import, publisher e timer. Com API e Worker parados, restaure no banco vazio. Use o diretório do ambiente de destino, sem dados, para a extração. Confira o conteúdo da cópia antes de extrair.

~~~bash
dc exec -T postgres sh -ec \
  'pg_restore --exit-on-error --single-transaction -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
  < "$BACKUP/db.dump"
tar -tf "$BACKUP/private.tar" > "$BACKUP/private.toc"
tar --numeric-owner -C "$FS" -xpf "$BACKUP/private.tar"
stat -c '%a %u:%g %n' "$FS/secrets" "$FS/secrets/"* "$FS/pipeline" "$FS/publisher"
~~~

Espere migration e histórico presentes, permissões 0700/0600 e os mesmos donos. Compare totais e revisões com o backup. Valide health com flags desligados. Use credenciais de staging antes de qualquer acesso externo nesse projeto. Para recuperação de produção, mantenha a publicação desabilitada até comparar o banco restaurado com a revisão remota. Um banco restaurado pode estar atrás do repo e do cache do iPhone.

## 9. Conflito, vínculo e rotações

- **conflict ou remote_ahead.** Desligue o publisher e recrie o Worker. Confirme o destino, kid e revisão do banco. Preserve uma cópia privada do envelope e da ponta da branch. Se o remoto estiver à frente, recupere a origem e reconcilie o contador antes de publicar. Se o arquivo for inválido, e após confirmar titularidade e receber autorização, retire apenas latest.enc em um commit normal de avanço. Nunca faça force push nem reduza a revisão publicada para forçar sincronização. Gere uma revisão nova por uma alteração legítima antes de reativar. Espere published.
- **binding_mismatch.** Desligue o publisher e recrie o Worker. Confirme URL, usuário e branch com o ambiente esperado. Com o Worker desse publisher parado, mova $FS/publisher para $FS/publisher.anterior-TROQUE e recrie publisher vazio em 0700 com o UID/GID do Worker. Isso preserva o bare repo e o gitconfig vizinho. Reative só após confirmar o destino. Espere fetch e o próximo status de publicação.
- **Chave de cifra.** Desligue o publisher. Gere novo kid com generate-key.sh e faça backup. Cadastre o par novo no Setup do iPhone via canal privado e mantenha o antigo temporariamente. O publisher tem chave única para ler latest.enc. Com o publicador parado, preserve e confira o envelope antigo e retire latest.enc com um commit normal na branch privada. Faça uma alteração legítima que produza revisão maior que a vista pelo iPhone. Instale a chave nova como cipher.key em 0600 com o dono do Worker, ajuste FINANCE_SYNC_KID e recrie o Worker. Valide a nova revisão no iPhone antes de retirar a chave antiga do Keychain. Se precisar voltar durante a transição, preserve a monotonicidade e confira a chave que abre o envelope remoto.
- **Deploy key.** Gere outro par ed25519 em um caminho privado novo. Cadastre o novo público com escrita só no repo selecionado. Desligue o publisher, instale o novo privado no caminho de deploy_ed25519 com modo 0600 e recrie o Worker após habilitar. Confirme fetch e publicação de uma revisão de teste. Revogue a chave anterior. Em comprometimento, revogue primeiro.
- **Tokens.** Para Gmail, pare o timer, refaça o login e instale o arquivo novo antes de iniciar o serviço. Revogar o consentimento do mesmo cliente pode invalidar a credencial nova também. Se precisar revogar a concessão antiga, revogue antes de autorizar de novo. Para o iPhone, gere outro token somente leitura, troque pelo Setup, valide em 5G e revogue o anterior. Em vazamento, revogue de imediato.
- **Pin de host.** Valide a nova fingerprint em fonte oficial, instale known_hosts com as mesmas permissões e recrie o Worker. Falha de verificação deve bloquear a conexão.

## 10. Aceite no iPhone

- Siga [a instalação do Scriptable](../../mobile/scriptable/INSTALL.md). Rode o SelfTest. Espere PASS 23 / FAIL 0.
- Crie token fine-grained só para o repo privado de staging, com Contents somente leitura. Use o FinanceSync-Setup para salvar token, OWNER/SYNC_REPO, latest.enc, kid e chave no Keychain.
- Confira Small, Medium e Large, cada um com parâmetro vazio e com hide. Compare KPIs, cobertura e datas com os dados sintéticos.
- Desligue o desktop e o Wi-Fi do iPhone. Em 5G, confirme uma revisão nova e os mesmos KPIs esperados.
- Ative modo avião e reabra. O widget usa o último cache válido e marca desatualizado.
- No ensaio de rotação, confirme que o novo kid abre uma revisão maior. Confira o cache durante a transição e retire a chave antiga só após o sucesso.
