# Leitura de teste de fatura PDF

Ferramenta local e somente leitura, anterior ao adaptador de PDF do pipeline. Lê a fatura na memória e mostra apenas contagens, quais totais conferem e erros. Não imprime descrição, valor, data nem dígitos de cartão. Não grava arquivo, não acessa rede, banco, Gmail ou GitHub. Se o PDF tiver senha, ela é pedida com entrada oculta, até 3 vezes, e não é gravada nem impressa.

## Rodar no Windows

Deixe a fatura fora do repositório (por exemplo em `Downloads`). No PowerShell, a partir desta pasta:

```powershell
python -m venv $env:LOCALAPPDATA\finsync-pdf-probe
& $env:LOCALAPPDATA\finsync-pdf-probe\Scripts\python.exe -m pip install -r requirements.txt
& $env:LOCALAPPDATA\finsync-pdf-probe\Scripts\python.exe -B invoice_probe.py "$env:USERPROFILE\Downloads\fatura.pdf"
```

Saída esperada (exemplo do PDF sintético):

```text
Páginas: 1
Protegido por senha: não
Texto extraível: sim
Lançamentos reconhecidos: 10
  compra: 4
  parcela: 2
  pagamento: 1
  estorno_credito: 1
  encargo_iof: 1
  internacional: 1
Linhas com data e sem valor reconhecido: 0
Rótulos de resumo encontrados: total_due, previous, purchases
Total: soma dos lançamentos = total a pagar: não confere
Total: fatura anterior + lançamentos = total a pagar: confere
Total: compras = total de compras: confere
```

Código de saída: 0 quando ao menos um total confere, 2 quando nenhum confere, 1 em erro. Em uma fatura real, “Linhas com data e sem valor” acima de zero indica lançamentos quebrados em duas linhas (comum em compras internacionais), e “nenhum texto extraído” indica PDF de imagem. Os dois casos mudam o adaptador: informe os números, não o conteúdo.

## PDF sintético

`make_synthetic_invoice.py saida.pdf` gera uma fatura fictícia (marcada como sintética em cada página, sem marca de banco) com compra, parcela repetida legitimamente, compra internacional, IOF, estorno e pagamento recebido. Com `--password-from-env VAR` ela sai cifrada (AES-256) com a senha da variável. É a fixture proposta para o teste ponta a ponta em staging, ajustada ao layout real depois da leitura de teste.

Testes: `python -B -m pytest -q -p no:cacheprovider` nesta pasta.
