# FinanceApp Desktop em staging

O cliente visual existente fica em `src/FinanceApp.Desktop` e usa WinUI 3 com .NET 10. Ele e publicado como aplicativo Windows nao empacotado e usa o Windows App Runtime 1.8 x64 oficial ja registrado no Windows. A publicacao inclui explicitamente os recursos XAML compilados (`.xbf`) da aplicacao.

## Conectividade

O launcher configura `Api__BaseUrl=http://127.0.0.1:5000/`. Esse valor e consumido como `Api:BaseUrl` pelo host .NET. O cliente rejeita HTTP para destinos que nao sejam loopback.

Se `http://127.0.0.1:5000/health` ainda nao estiver `Healthy`, o launcher abre este encaminhamento usando o alias `dataplataform` do OpenSSH:

```text
127.0.0.1:5000 -> 127.0.0.1:18081 na VM
```

O SSH usa autenticacao ja configurada, modo nao interativo e `ExitOnForwardFailure`; nenhuma senha ou chave e copiada para o projeto. Nem a API nem o banco ganham exposicao externa.

## Publicar

Na raiz do repositorio:

```powershell
dotnet publish .\src\FinanceApp.Desktop\FinanceApp.Desktop.csproj -c Release -r win-x64 --self-contained false -o .\artifacts\desktop-staging\win-x64
```

Depois execute `tools\desktop\Install-FinanceAppStagingShortcut.ps1`. O atalho `FinanceApp Staging` usa o launcher `tools\desktop\Start-FinanceAppStaging.ps1` e grava um log rotacionado em `%LOCALAPPDATA%\FinanceApp\Logs\staging-launcher.log`. O atalho ignora a politica de execucao somente no processo isolado do launcher; ele nao altera a politica do Windows.

Este fluxo e exclusivo de staging e deve usar apenas dados ficticios.

## Estabilidade do cliente

- As paginas principais usam cache de navegacao para evitar recriacao de bindings e assinaturas ao alternar rapidamente entre telas.
- A navegacao para a pagina atual e ignorada e o historico e limpo nas transicoes de login e logout.
- `ContentDialog` e serializado em toda a aplicacao; dialogos pendentes de paginas descarregadas sao cancelados sem derrubar o processo.
- O toggle de ativacao de contas ignora eventos disparados pela inicializacao do binding e impede alteracoes concorrentes da mesma conta.
- Respostas `problem+json` da API sao exibidas ao usuario; cadastro duplicado apresenta `E-mail ja cadastrado`.
- Ao abrir o executavel diretamente, a URL padrao continua restrita ao loopback (`http://127.0.0.1:5000/`). O launcher pode sobrescreve-la por `Api__BaseUrl`; nenhuma URL externa e assumida implicitamente.

