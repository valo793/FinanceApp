# Finance Sync na VM

**Só o leo executa.** Use dados sintéticos, banco separado, caixa dedicada e repo privado de staging. Registre PASS, FAIL ou NOT RUN para cada etapa. Só habilite em produção depois de validar o fluxo completo e aceitar o resultado.

## 1. Preparar staging

Para staging, `staging-setup.sh` faz as seções 1 a 3 em duas fases, com o `release.json` do artefato release-metadata: `preparar RELEASE_JSON OWNER/REPO` e, depois de cadastrar a deploy key, `subir RELEASE_JSON`. Ele imprime só as conferências, nunca segredos, e não mexe no projeto de produção. Os comandos abaixo continuam valendo para produção e para conferir o que o script faz.

Abra uma sessão com sudo -i. Use o checkout do release que será ensaiado. Pegue os digests de API e Worker no artefato release-metadata. O Worker precisa vir de um release que inclua git e ssh. Ajuste o caminho do checkout candidato se o layout local for diferente. Confirme o SHA completo antes de seguir. Guarde o alvo anterior de current em cada corte, antes de qualquer troca.

~~~bash
sudo -i
umask 077
SHARED=/srv/apps/financeapp/shared
APP=/srv/apps/financeapp
SHA=TROQUE_SHA_COMPLETO_DO_RELEASE
REL="$APP/releases/$SHA"
CURRENT_ANTERIOR=$(readlink -e "$APP/current") || exit 1
test "$(git -C "$REL" rev-parse HEAD)" = "$SHA" || exit 1
FS=$SHARED/finance-sync-staging
ENV=$FS/deploy.env
APP_UID=1654
install -d -m 0700 "$FS" "$FS/secrets"
printf '%s\n' "$CURRENT_ANTERIOR" > "$FS/current.anterior"
install -d -m 0700 -o "$APP_UID" -g "$APP_UID" "$FS/publisher"
install -d -m 0700 -o 10001 -g 10001 "$FS/pipeline"
docker run --rm --entrypoint id 'TROQUE_IMAGEM_WORKER@sha256:TROQUE'
~~~

Espere o UID do Worker. Se o release usar outro UID ou GID, ajuste os donos dos arquivos do Worker e de publisher antes de subir. Os segredos do pipeline pertencem a 10001:10001. O Compose monta file secrets com bind mount e usa as permissões do arquivo da VM.

Crie um deploy.env de staging com as variáveis exigidas pelo Compose base. Use o deploy.env existente como referência de nomes. Crie credenciais de banco e de JWT exclusivas de staging. Aponte os três caminhos de secrets da base para esses arquivos e use o usuário de teste. Acrescente:

~~~dotenv
FINANCE_SYNC_HOME=/srv/apps/financeapp/shared/finance-sync-staging
FINANCE_SYNC_PIPELINE_IMAGE=finance-sync-pipeline:TROQUE_SHA
FINANCE_SYNC_GOLD_MAX_AGE_HOURS=840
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
# Registre o resultado do ensaio e o ID aprovado para este build em registro privado.
APPROVED_ID='sha256:TROQUE_ID_APROVADO'
[[ "$APPROVED_ID" =~ ^sha256:[0-9a-f]{64}$ ]] || exit 1
test "$(docker image inspect "$PIPELINE" --format '{{.Id}}')" = "$APPROVED_ID" || exit 1
printf '%s\n' "$APPROVED_ID" > "$FS/pipeline-image.id"
chmod 0600 "$FS/pipeline-image.id"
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

Espere um TOC legível e um tar com os arquivos privados. Esta cópia é de corte, antes da configuração do Gmail. Faça o backup completo da seção 6 após o provisionamento. Para backup consistente do SQLite, o job precisa estar parado. Pare também o Worker antes de arquivar publisher. Guarde os arquivos em armazenamento privado cifrado com retenção e acesso restrito. Proteja também a cópia do deploy.env e dos overrides privados.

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

No navegador, confirme conta e escopo. Espere “autorização gravada”. Em Windows, use o Python em venv/Scripts. Transfira gmail.novo.json por canal administrativo privado para o diretório de segredos na VM. Instale sem imprimir o conteúdo. Mantenha client.json e o refresh token em armazenamento privado. Confirme o status do app no console OAuth (veja a validade logo abaixo). Em caso de falha de autorização, renove com este fluxo.

~~~bash
install -m 0600 -o 10001 -g 10001 "$S/gmail.novo.json" "$S/gmail.json"
rm -- "$S/gmail.novo.json"
~~~

### Validade e renovação do refresh token

Política do Google (Cloud Console, “Público-alvo” do app OAuth):

- **App externo em “Teste”:** o refresh token expira em **7 dias**, porque gmail.readonly não é um escopo básico de identidade. Serve só para o ensaio de staging. O job começa a falhar na autorização no 8º dia.
- **App em “Em produção”:** o token não expira por prazo. Ele deixa de valer se ficar **6 meses sem uso**, se a concessão for revogada, se a senha da conta dedicada mudar (o token tem escopo Gmail) ou se o mesmo cliente passar do limite de tokens vivos por conta. O job roda a cada 30 minutos, então o prazo de inatividade só vence com o timer parado.
- Tokens emitidos enquanto o app estava em “Teste” continuam com 7 dias depois da publicação. Publique o app e **refaça o login** antes de ligar o timer de produção.
- Para uso pessoal de uma única conta, publicar não exige verificação: a tela de consentimento mostra o aviso de app não verificado e a própria conta dedicada o aceita. Não adicione outras contas.

Renovação: quando o job registrar falha de autorização (código diferente de 0 e 4 no `systemctl status`), pare o timer, refaça o login desta seção, instale o `gmail.json` novo e só então religue o timer. Os e-mails recebidos enquanto ele estava parado entram no ciclo seguinte, dentro de `recovery_window_hours`. Se a parada passou dessa janela, aumente-a só para um ciclo e volte ao valor anterior. Registre em lugar privado a data do último login. Em produção, revise o app OAuth a cada troca de senha da conta dedicada.

### Encaminhamento seletivo dos extratos

A conta dedicada recebe só os extratos. Na conta pessoal que recebe os e-mails do banco:

1. Em **Configurações → Encaminhamento e POP/IMAP**, adicione o endereço da conta dedicada. O Gmail manda um link de confirmação para ela: abra-o na conta dedicada. Deixe o encaminhamento geral **desativado**.
2. Pesquise com o remetente exato do banco e o anexo, por exemplo `from:(TROQUE_REMETENTE) has:attachment filename:csv`; para a fatura do cartão, `from:(TROQUE_REMETENTE_FATURA) has:attachment filename:pdf`. Confira que cada busca só traz extratos ou faturas. Em **Criar filtro**, marque apenas **Encaminhar para** a conta dedicada. Filtros só valem para mensagens novas: um extrato antigo exige reenvio manual ou backfill deliberado.
3. Na conta dedicada, crie o mesmo filtro (um para o CSV, outro para o PDF da fatura) com **Aplicar o marcador** igual ao `label:` de `mail.query`, **Pular a Caixa de entrada** e **Nunca enviar para spam**. Não crie outros filtros nem encaminhamentos a partir dela.
4. No primeiro extrato encaminhado, confira na conta dedicada (Mostrar original) que o cabeçalho `From` continua o do banco. O `senders` de `routes` precisa bater com ele, e o `filename_pattern` com o nome real do anexo. Se o banco mudar de remetente ou de nome de arquivo, o lote vai para quarentena e o job sai com código 4: ajuste os dois filtros e a rota juntos.
5. A fonte Gmail lê anexos CSV ou PDF conforme o binding. Extratos no corpo da mensagem ou em links ficam fora do pipeline.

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
  "mail": {"query": "label:TROQUE has:attachment after:TROQUE_AAAA/MM/DD", "recovery_window_hours": 72},
  "spark": {"master": "local[2]", "driver_memory": "1g", "shuffle_partitions": 2}
}
~~~

Troque TROQUE_AAAA/MM/DD pela data inicial aprovada (por exemplo, sete dias antes do primeiro ciclo). Confira a consulta com a label dedicada antes de rodar. Em estado novo, o cursor começa em zero e o filtro after limita a busca inicial. Mantenha a consulta estável: alterá-la cria outro cursor. Para backfill deliberado, aprove o intervalo, faça backup e ensaie em staging com limites after e before. Pause o job regular durante o backfill, restaure a consulta original ao terminar e confira deduplicação.

Envie extrato-conta-2026-12.csv das fixtures sintéticas para a caixa dedicada e aplique a label configurada. Use dados sintéticos também no mês corrente para validar os KPIs no iPhone.

~~~bash
chown 10001:10001 "$S/pipeline.json"
chmod 0600 "$S/pipeline.json"
declare -p COMPOSE_SYNC > "$FS/compose.sh"
chmod 0600 "$FS/compose.sh"
time bash "$REL/deploy/finance-sync/run-pipeline.sh" finance-sync-staging
find "$FS/pipeline/gold" -maxdepth 1 -name '*.json' ! -name '*.report.json' -printf '.' | wc -c
~~~

Espere “finance-sync: concluído” e um lote Gold. A fonte Gmail existente só lê partes de anexo com attachmentId. Um CSV entregue apenas no corpo da mensagem pode ficar ausente do Bronze. Repita o job. O total de lotes deve permanecer igual. O resumo mostra lotes Gold do ciclo, quarentenas durante o processamento e rejeições de anexos na entrada. O código 4 marca aviso se alguma dessas duas últimas contagens for positiva ou se não houver Gold recente. A idade usa a data de modificação do lote mais novo em /state/gold, excluindo relatórios. Ajuste FINANCE_SYNC_GOLD_MAX_AGE_HOURS (inteiro positivo, padrão 840) à cadência dos extratos. Inspecione status localmente, em sessão privada, se o total for zero. O adaptador Gmail usa o pipeline existente. O job termina na geração de Gold.

### Binding de fatura de cartão

Configure um binding separado com `institution: nubank`, `adapter: nubank_card_invoice_pdf`,
`account_type: credit_card`, `binding_id` próprio e os IDs de titular e conta do cartão.
A rota deve apontar para esse binding e casar com o remetente e o nome do anexo `.pdf`
(`application/pdf`). Se houver `limits.extensions` ou `limits.mime_types` personalizados,
inclua também os valores de PDF.

Para faturas cifradas, configure `password_file` no binding com o caminho para um
arquivo de segredo em UTF-8, modo `0600` e legível pelo usuário do pipeline.
O caminho pode ser absoluto dentro do contêiner ou relativo ao arquivo de configuração
principal. Guarde o segredo fora do Git e do diretório de estado e monte-o somente
para leitura. O pipeline tenta a senha vazia primeiro e lê o arquivo quando necessário.

## 5. Habilitar import e publisher

O job agendado para no Gold; a importação segue em uma de duas formas. A **automática** (padrão para operação) roda dentro do Worker, sem JWT nem HTTP: lê `pipeline/gold` só-leitura, aceita apenas lotes do `FINANCE_SYNC_USER_ID` e de contas listadas em `FINANCE_SYNC_ALLOWED_ACCOUNT_IDS`, faz `dry_run` e só importa lote validado; `pending_review` e rejeitados ficam registrados sem reenvio. O `SyncPublishWorker` publica a revisão nova em seguida. A **manual** pela API, abaixo, serve para o primeiro ensaio e para diagnóstico.

### 5.1 Importação automática

Siga `deploy/finance-sync/IMPORTACAO-AUTOMATICA.md` para as ACLs do Gold (UID 1654 lê o que o 10001 grava) e o diretório `publisher/import`. No env privado de staging, defina `FINANCE_SYNC_USER_ID`, `FINANCE_SYNC_ALLOWED_ACCOUNT_IDS` (UUIDs das contas de staging, separados por vírgula), `FINANCE_SYNC_AUTO_IMPORT_ENABLED=true` e, para publicar, `FINANCE_SYNC_PUBLISHER_ENABLED=true`. O Worker recusa iniciar se a allowlist estiver vazia ou se import e publisher apontarem usuários diferentes.

~~~bash
dc up -d --no-build --no-deps worker
dc logs --since 10m --tail 100 worker | grep -E 'Sync (import|publish)'
ls -l "$FS/publisher/import"/*/
~~~

Espere, para o lote da fixture, `imported` com inserted maior que zero e, em até cinco minutos, `published` com a revisão nova. Rode o job do pipeline mais uma vez: o lote não deve ser reimportado (nenhuma linha nova de `imported`). O estado por lote fica em `publisher/import/<usuário>/<chave>.json`; `failed` exige ação manual conforme o guia. Os logs mostram só chave abreviada, status e contagens.

### 5.2 Importação manual (ensaio e diagnóstico)

Com a automática ligada, não envie o mesmo lote pela API ao mesmo tempo; a idempotência evita duplicata, mas o estado local ficaria como replay. Edite FINANCE_SYNC_IMPORT_ENABLED=true. Confirme que a API de produção segue acessível apenas pelo caminho privado existente. Recrie a API. Use JWT do usuário dono do binding de staging. Crie o header via entrada silenciosa e remova cópias temporárias ao concluir.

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

Espere o próximo disparo em até 31 minutos. O lock cobre as execuções pelo wrapper. Use o wrapper para disparos manuais agendados. Pare o timer e espere a execução terminar antes de comandos diretos no mesmo volume. Timeout em 15 minutos encerra o job e remove o contêiner. Falha num ciclo fica visível no journal. O código 4 deixa a unit em failed e a linha sanitizada informa a causa operacional. O próximo ciclo do timer continua agendado. O código 5 bloqueia a execução se o ID efetivo da imagem divergir do registro privado. Em cada troca, preserve juntos a imagem anterior, os arrays do Compose, os envs e overrides associados e os IDs aprovados.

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

### Backup recorrente após o provisionamento

Faça a primeira cópia completa após validar Gmail, Gold, importação e publicação. Repita diariamente e antes de rotação de chaves ou troca de release. Use armazenamento privado cifrado com retenção. Em cada cópia, suspenda também escritas externas no banco. Use FS, ENV, REL e COMPOSE_SYNC do ambiente ativo, com caminhos absolutos. No array, liste cada arquivo Compose com `-f CAMINHO`, na ordem usada no deploy.

~~~bash
(
set -euo pipefail
umask 077
if [[ "$FS" == "$SHARED/finance-sync" ]]; then
  systemctl disable --now finance-sync.timer
  while :; do
    state=$(systemctl show -p ActiveState --value finance-sync.service)
    case "$state" in
      activating|deactivating|active|reloading) sleep 5 ;;
      inactive|failed) break ;;
      *) exit 1 ;;
    esac
  done
fi
exec 9>"$FS/job.lock"
flock 9
"${COMPOSE_SYNC[@]}" stop api worker

BACKUP="$SHARED/backups/finance-sync/$(basename "$FS")/$(date -u +%Y%m%dT%H%M%SZ)"
install -d -m 0700 "$(dirname "$BACKUP")"
mkdir -m 0700 "$BACKUP"
bundle=$(mktemp -d)
trap 'rm -rf -- "$bundle"' EXIT
install -d -m 0700 "$bundle/base-secrets" "$bundle/compose-files"
cp -pL -- "$ENV" "$bundle/deploy.env"
cp -p -- "$FS/pipeline-image.id" "$FS/current.anterior" "$bundle/"
declare -p COMPOSE_SYNC > "$bundle/compose.sh"
git -C "$REL" rev-parse HEAD > "$bundle/release.sha"
for ((i=0, n=0; i<${#COMPOSE_SYNC[@]}; i++)); do
  if [[ "${COMPOSE_SYNC[i]}" == -f ]]; then
    file=${COMPOSE_SYNC[i+1]}
    printf '%s\n' "$file" >> "$bundle/compose-files/origens.txt"
    printf -v number '%03d' "$((++n))"
    cp -pL -- "$file" "$bundle/compose-files/$number.yml"
  fi
done
test -s "$bundle/compose-files/origens.txt"

"${COMPOSE_SYNC[@]}" config --format json |
  python3 -c 'import json, sys; secrets = json.load(sys.stdin)["secrets"]
for name in ("db_connection", "jwt_signing_key", "postgres_password"):
    print(secrets[name]["file"])' > "$bundle/base-secrets/origens.txt"
mapfile -t base_paths < "$bundle/base-secrets/origens.txt"
test "${#base_paths[@]}" -eq 3
base_names=(db_connection jwt_signing_key postgres_password)
for i in "${!base_names[@]}"; do
  cp -pL -- "${base_paths[i]}" "$bundle/base-secrets/${base_names[i]}"
done

# O env guarda o kid ativo e secrets guarda as chaves histórica e ativa.
kid=$(sed -n 's/^FINANCE_SYNC_KID=//p' "$bundle/deploy.env")
[[ "$kid" =~ ^cipher-[0-9a-f]{16}$ ]]
cmp -s "$FS/secrets/$kid.key" "$FS/secrets/cipher.key"
for secret in pipeline.json gmail.json pseudonym.key deploy_ed25519 known_hosts; do
  test -s "$FS/secrets/$secret"
done
test -s "$FS/pipeline/state.sqlite"
"${COMPOSE_SYNC[@]}" exec -T postgres sh -ec \
  'pg_dump -Fc -U "$POSTGRES_USER" "$POSTGRES_DB"' > "$BACKUP/db.dump"
test -s "$BACKUP/db.dump"
"${COMPOSE_SYNC[@]}" exec -T postgres pg_restore -l < "$BACKUP/db.dump" > "$BACKUP/db.toc"
"${COMPOSE_SYNC[@]}" exec -T postgres sh -ec \
  'psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' \
  > "$BACKUP/db.check" <<'SQL'
SELECT count(*) FROM import_batches;
SELECT count(*) FROM import_entries;
SELECT "UserId", "Revision", "PublishedRevision" FROM sync_state ORDER BY "UserId";
SQL
tar --numeric-owner -cpf "$BACKUP/private.tar" \
  -C "$bundle" . -C "$FS" secrets pipeline publisher
(cd "$BACKUP" && sha256sum db.dump db.check private.tar > SHA256SUMS)
printf 'Backup completo em %s\n' "$BACKUP"
)
~~~

Espere o manifesto SHA256SUMS e o TOC do dump. Preserve os modos, donos e todos os pares kid↔chave em cada rotação. Guarde as cópias exigidas para leitura de envelopes antigos pelo mesmo prazo de retenção. Se a cópia falhar, descarte o conjunto incompleto após investigar. Fora de uma recuperação, volte a subir API e Worker com `dc up -d --no-build --no-deps --wait api worker`, libere escritas e, em produção, use `systemctl enable --now finance-sync.timer`. Faça o ensaio da seção 8 com a primeira cópia e repita após mudanças no procedimento.

## 7. Voltar para o release anterior

Antes do corte, preserve compose.anterior.sh, o env, os overrides e o alvo atual de current em current.anterior. Preserve os arquivos anteriores com caminhos que continuem válidos após o corte. O array anterior deve usar o mesmo projeto de produção e o mesmo volume PostgreSQL. Pause importação e outras escritas durante a troca. Mantenha o publisher desligado.

~~~bash
(
set -euo pipefail
fs=/srv/apps/financeapp/shared/finance-sync
systemctl disable --now finance-sync.timer
while :; do
  state=$(systemctl show -p ActiveState --value finance-sync.service)
  case "$state" in
    activating|deactivating|active|reloading) sleep 5 ;;
    inactive|failed) break ;;
    *) exit 1 ;;
  esac
done
exec 9>"$fs/job.lock"
flock 9
source "$fs/compose.anterior.sh"
export FINANCE_SYNC_IMPORT_ENABLED=false FINANCE_SYNC_AUTO_IMPORT_ENABLED=false FINANCE_SYNC_PUBLISHER_ENABLED=false
"${COMPOSE_SYNC[@]}" config --quiet
"${COMPOSE_SYNC[@]}" pull api worker
"${COMPOSE_SYNC[@]}" up -d --no-build --no-deps --wait api worker
"${COMPOSE_SYNC[@]}" exec -T api curl -fsS http://127.0.0.1:8080/health
"${COMPOSE_SYNC[@]}" ps
)
~~~

Espere health OK e confirme os digests anteriores. Se o corte moveu current, restaure o link para o checkout registrado em current.anterior pelo mecanismo do deploy e confirme com readlink -e. Para voltar só o pipeline, preserve juntos o Compose anterior, a tag e o ID anteriormente aprovado. Valide a compatibilidade de /state em staging e atualize compose.sh e pipeline-image.id com o timer parado.

Mantenha as tabelas da migration. O retorno normal troca imagens. Use purge.sql para descarte deliberado e autorizado, com backup verificado e o opt-in da mesma sessão descrito em LEIA-ME.md.

### Voltar à imagem com Finance Sync

Suba as imagens com Finance Sync e com importação e publisher desligados. Levante as escritas feitas durante o rollback e confira os dados na API. A imagem anterior gravava sem incrementar sync_state. Faça a republicação controlada da seção 8. Gere pelo menos uma alteração legítima, pela API nova, depois de reconciliar as escritas. Confirme uma revisão acima dos limites da seção 8. Só então habilite o publisher. Confirme a publicação e os dados no iPhone antes de retomar importação e agendamento.

## 8. Restaurar e ensaiar o backup

Use um projeto Compose novo, um banco vazio e um diretório descartável. Desabilite importação e publisher. Mantenha o timer desse destino desligado. Use uma cópia de staging com dados sintéticos no ensaio. Em produção, pause o timer, espere a unit como na seção 7 e mantenha o lock job.lock durante a restauração. Pare API e Worker e bloqueie escritas externas. Preserve o estado atual antes de substituí-lo.

~~~bash
umask 077
BACKUP=TROQUE_CAMINHO_ABSOLUTO_DO_BACKUP_COMPLETO
RESTORE=$(mktemp -d /srv/apps/financeapp/shared/finance-sync-restore.XXXXXXXX)
(cd "$BACKUP" && sha256sum -c SHA256SUMS) || exit 1
tar -tf "$BACKUP/private.tar" > "$RESTORE/private.toc"
# Antes de extrair, confira o TOC em sessão privada.
~~~

Confira que a cópia tem deploy.env, compose.sh, release.sha, os overrides em ordem, os três segredos base, secrets, pipeline e publisher. Confira que as entradas pertencem à raiz do arquivo. Use somente a cópia verificada e sob sua custódia.

~~~bash
tar --numeric-owner -C "$RESTORE" -xpf "$BACKUP/private.tar" || exit 1
tar --numeric-owner -C "$RESTORE" -dpf "$BACKUP/private.tar" || exit 1
kid=$(sed -n 's/^FINANCE_SYNC_KID=//p' "$RESTORE/deploy.env")
[[ "$kid" =~ ^cipher-[0-9a-f]{16}$ ]] || exit 1
cmp -s "$RESTORE/secrets/$kid.key" "$RESTORE/secrets/cipher.key" || exit 1
python3 - "$RESTORE/pipeline/state.sqlite" <<'PY' || exit 1
import sqlite3
import sys
from pathlib import Path

with sqlite3.connect(Path(sys.argv[1]).as_uri() + "?mode=ro", uri=True) as db:
    if db.execute("PRAGMA integrity_check").fetchall() != [("ok",)]:
        sys.exit(1)
PY
~~~

Espere arquivos idênticos no compare do tar, donos e permissões preservados, o par ativo íntegro e SQLite legível. Confira também os pares históricos pelo kid e o conteúdo restaurado de publisher, inclusive o repo local e seu gitconfig. Preserve a data dos lotes Gold e confira as contagens do manifesto. Mantenha os dados do ensaio restritos ao host.

Monte o Compose de restauração. Confirme o checkout de release.sha e use o Compose base daquele checkout. Compare suas definições com a cópia numerada. Reconstrua a mesma pilha de overrides na ordem de origens.txt, com caminhos de volumes e secrets apontando para o destino isolado. Use o deploy.env restaurado. Confira, em sessão privada, o isolamento dos volumes, a conexão do app com o postgres deste projeto, a ausência de portas publicadas e os flags desabilitados. Para ensaiar com outro usuário do app, recrie esse usuário localmente e ajuste somente a cópia da conexão. O ensaio usa os próprios segredos base restaurados para PostgreSQL e para validar a API.

~~~bash
REL=TROQUE_CHECKOUT_DO_SHA_DO_BACKUP
test "$(git -C "$REL" rev-parse HEAD)" = "$(cat "$RESTORE/release.sha")" || exit 1
export FINANCE_SYNC_HOME="$RESTORE"
export FINANCE_SYNC_IMPORT_ENABLED=false FINANCE_SYNC_AUTO_IMPORT_ENABLED=false FINANCE_SYNC_PUBLISHER_ENABLED=false
export DB_CONNECTION_SECRET_FILE="$RESTORE/base-secrets/db_connection"
export JWT_SIGNING_KEY_SECRET_FILE="$RESTORE/base-secrets/jwt_signing_key"
export POSTGRES_PASSWORD_SECRET_FILE="$RESTORE/base-secrets/postgres_password"
cat > "$RESTORE/isolamento.override.yml" <<'YAML'
services:
  api:
    ports: !reset []
  postgres:
    ports: !reset []
YAML
RESTORE_COMPOSE=(docker compose -p "$(basename "$RESTORE" | tr '[:upper:].' '[:lower:]-')" \
  --env-file "$RESTORE/deploy.env" -f "$REL/deploy/docker-compose.yml" \
  -f TROQUE_OVERRIDE_RESTAURADO -f "$RESTORE/isolamento.override.yml")
# Troque o placeholder por todos os -f restaurados, na ordem original.
rc() { "${RESTORE_COMPOSE[@]}" "$@"; }
rc config --quiet || exit 1
# Só prossiga após conferir os volumes, mounts, flags e portas efetivos.
~~~

~~~bash
(
set -euo pipefail
rc up -d --wait postgres
rc exec -T postgres sh -ec \
  'pg_restore --exit-on-error --single-transaction --no-owner --no-acl -U "$POSTGRES_USER" -d "$POSTGRES_DB"' \
  < "$BACKUP/db.dump"
rc exec -T postgres sh -ec \
  'psql -XAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" "$POSTGRES_DB"' \
  > "$RESTORE/db.check" <<'SQL'
SELECT count(*) FROM import_batches;
SELECT count(*) FROM import_entries;
SELECT "UserId", "Revision", "PublishedRevision" FROM sync_state ORDER BY "UserId";
SQL
cmp -s "$BACKUP/db.check" "$RESTORE/db.check"
)
~~~

Espere migration, totais e revisões da cópia. A restauração ignora donos e ACLs da origem. O papel POSTGRES_USER será dono dos objetos restaurados. Se o app se conecta com esse papel, já tem acesso aos objetos. Se a conexão usa outro papel, conceda a ele CONNECT no banco, USAGE no schema public, SELECT, INSERT, UPDATE e DELETE nas tabelas usadas pelo app e USAGE nas sequências aplicáveis. Reaplique grants específicos exigidos no ambiente. Confira leitura e uma escrita legítima pelo app de ensaio após a comparação do backup. Suba a API com `rc up -d --no-build --no-deps --wait api` e valide health e uma leitura autenticada. Antes de testar Gmail ou publicação, use a conta, as credenciais e o destino isolados de staging.

Na recuperação real, coloque deploy.env, overrides e segredos base nos caminhos do destino de produção, com donos e modos preservados. Restaure os diretórios secrets, pipeline e publisher completos com o job e o Worker parados. Confira o kid contra cipher.key e confira o ID aprovado antes de usar o pipeline. Reconstitua compose.sh com o projeto e os caminhos efetivos de produção. Use as mesmas verificações do banco e do estado local. Mantenha flags desligados e o timer parado até concluir a etapa a seguir.

### Reconciliar e publicar uma revisão nova

Use esta etapa após restaurar o banco e ao voltar da imagem anterior. Com publisher desligado e sem outros publicadores, obtenha latest.enc **da ponta atual da branch remota** por canal autorizado. Valide o envelope com a chave do kid correspondente. Leia revision do cabeçalho JSON e registre a maior revisão aceita pelo iPhone, a partir do cache ou do último aceite registrado. Se faltar um limite, investigue antes de religar. Um latest.enc ausente confirmado num destino novo não estabelece limite remoto.

Consulte a revisão do usuário em sync_state. Execute com a função Compose do destino, dc em produção ou rc no ensaio.

~~~bash
SYNC_USER=TROQUE_UUID_DO_USUARIO_SYNC
dc exec -T postgres sh -ec \
  'psql -X -v ON_ERROR_STOP=1 -v sync_user="$1" -U "$POSTGRES_USER" "$POSTGRES_DB"' sh "$SYNC_USER" <<'SQL'
SELECT "Revision", "PublishedRevision" FROM sync_state WHERE "UserId" = :'sync_user'::uuid;
SQL
~~~

Reconcilie os dados com as escritas legítimas posteriores ao backup ou feitas durante o rollback. Confira o snapshot esperado e identifique lotes já aplicados antes de reaplicar dados. Revisões iguais podem conter dados diferentes; o publisher retorna already_published nesse caso.

Com a API que incrementa revisões, faça alterações legítimas para o usuário até Revision ficar **estritamente acima** da revisão remota, da última aceita no iPhone e de PublishedRevision. Releia os limites e confira o snapshot antes de habilitar o publisher. Se a revisão necessária não puder ser alcançada com alterações legítimas, mantenha a publicação desligada. Preserve latest.enc e o cache.

Habilite FINANCE_SYNC_PUBLISHER_ENABLED no env efetivo e recrie o Worker. Se a sessão exportou o flag com valor false, remova essa exportação antes de usar o deploy.env atualizado. Espere published para a revisão nova. Confira a revisão e o kid do novo latest.enc e valide os dados no iPhone. Trate already_published, no_change ou conflito como falha deste ensaio. Só então reative a importação, libere o lock de manutenção e religue o timer.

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
