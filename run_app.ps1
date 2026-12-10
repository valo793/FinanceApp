# FinanceApp - atalho de inicializacao (staging).
#
# Delega para tools\desktop\Start-FinanceAppStaging.ps1, que:
#   - abre o tunel SSH para a API remota de staging (127.0.0.1:5000) se ela ainda nao estiver Healthy;
#   - inicia o build publicado em artifacts\desktop-staging\win-x64 com Api__BaseUrl=http://127.0.0.1:5000/.
#
# Nao inicia API local e nao encerra processos existentes. Para atualizar o build publicado:
#   dotnet publish .\src\FinanceApp.Desktop\FinanceApp.Desktop.csproj -c Release -r win-x64 --self-contained false -o .\artifacts\desktop-staging\win-x64

$launcher = Join-Path $PSScriptRoot 'tools\desktop\Start-FinanceAppStaging.ps1'
& $launcher @args
exit $LASTEXITCODE
