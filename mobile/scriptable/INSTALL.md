# Finance Sync no Scriptable

## Instalação no iPhone

1. Instale o Scriptable. No app Arquivos, abra **iCloud Drive → Scriptable**. Se a pasta ainda não aparecer, crie um script vazio no Scriptable e aguarde a sincronização.
2. Copie `FinanceSync.js`, `FinanceSyncModule.js`, `FinanceSync-Setup.js` e `FinanceSync-SelfTest.js` para essa pasta. Mantenha os nomes dos arquivos. Os arquivos em `lib/` e `test/` são usados somente no desenvolvimento.
3. Abra `FinanceSync-SelfTest` no Scriptable e toque em executar. No console, procure **PASS 23 / FAIL 0**. O autoteste usa 17 vetores e 6 sequências de cache sintéticos, em memória e sem rede.
4. Abra `FinanceSync-Setup` e execute. No diálogo, preencha os campos abaixo com a configuração do publicador. O diálogo usa campos protegidos para o token e a chave. O script grava os valores no Keychain e exibe somente o resultado da configuração.

| Campo | Entrada no Keychain | O que informar |
| --- | --- | --- |
| kid | Parte final de `finance-sync.key.<kid>` | Identificador do publicador, por exemplo `CHAVE_ID` |
| Chave | `finance-sync.key.<kid>` | Chave de 32 bytes em base64url sem padding, fornecida pelo publicador por um canal seguro |
| Token | `finance-sync.token` | Token fine-grained com acesso ao repositório privado selecionado e permissão **Contents: Read-only** |
| Repositório | `finance-sync.repo` | `SEU_OWNER/SEU_REPO_PRIVADO` |
| Caminho | `finance-sync.path` | Caminho do envelope da branch padrão, por exemplo `latest.enc` |

Insira os segredos somente no diálogo do iPhone. Os scripts sincronizados pelo iCloud contêm código e vetores sintéticos. O cache guarda o envelope cifrado em uma pasta local do Scriptable.

## Adicionar e atualizar o widget

1. Execute `FinanceSync` dentro do Scriptable. Ele tenta atualizar imediatamente e abre uma prévia Medium.
2. Mantenha pressionada a Tela de Início, adicione um widget do **Scriptable** e escolha Small, Medium ou Large.
3. Abra **Editar Widget** e selecione o script **FinanceSync**. Em **Parameter**, use `hide` para mascarar os valores ou deixe vazio para exibi-los. No app, o parâmetro de prévia aceita `small`, `medium` ou `large` junto de `hide`, separados por vírgula. Tocar no widget abre o script e preserva o tamanho e a opção de privacidade.
4. Execute o script no app para forçar uma tentativa de atualização. O widget solicita nova execução após 30 minutos. O iOS decide quando executar.

**Dados** indica até quando os dados do snapshot vão e **Gerado** mostra quando o publicador produziu o arquivo, ambos no horário de São Paulo. **Cobertura parcial** indica que o saldo exibido é o último conhecido com a cobertura disponível. Se uma atualização falhar, o widget marca o cache como **Desatualizado**. Sem cache legível, ele mostra **Sem dados disponíveis**.

## Rotação de chave

1. Antes de o publicador mudar para o novo `kid`, execute `FinanceSync-Setup` e informe o novo identificador e a nova chave. Deixe token, repositório e caminho vazios para manter as entradas existentes.
2. Mantenha a chave antiga disponível até o iPhone baixar e confirmar uma revisão maior cifrada com a nova chave. O cache ainda pode precisar da chave anterior durante a transição.
3. Após confirmar a nova revisão, remova a entrada antiga com um script local que chame `Keychain.remove("finance-sync.key.<kid-antigo>")`, conforme a política de retenção. Para trocar o token, execute a configuração com o `kid` e a chave atuais e informe o novo token.

## Diagnóstico

- **Sem dados no primeiro uso.** Confirme a configuração do Keychain, a permissão de leitura do token, a branch padrão, o caminho e o `kid` publicado. Execute o autoteste e depois abra `FinanceSync` no app.
- **Desatualizado.** Verifique a rede e a validade do token. Se houve rotação, confirme que o novo `kid` foi provisionado e que o publicador avançou a revisão. O widget mantém a revisão anterior diante de arquivo adulterado, incompatível ou antigo.
- **Cache ilegível após remover uma chave.** Reponha a chave do `kid` em cache ou aguarde uma revisão superior com chave disponível. O número da revisão persistida continua valendo como piso.
- **Autoteste com falhas.** Confira se o módulo e o autoteste são do mesmo build, recopie os dois arquivos e execute novamente. O console lista somente os identificadores dos cenários sintéticos.
- **Validação em um iPhone.** Execute os três tamanhos com e sem `hide`. Em staging, use 5G com o desktop desligado e confirme uma publicação nova. Em seguida, teste modo avião, rotação de chave, credencial indisponível e reabertura do app.

## Desenvolvimento

Em `mobile/scriptable`, use Node.js 22.13 ou superior. Execute `npm ci`, `npm run build` e `npm test`. O build gera o módulo CommonJS e o autoteste instalável. A suíte usa o bundle gerado, os contratos congelados e implementações em memória.
