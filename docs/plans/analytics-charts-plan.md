# Plano — gráficos e análises do FinanceApp (desktop)

> Status: **planejamento**. Nada deste documento está implementado. Escrito em 11/12/2026 sobre o branch `ui/figma-fidelity` (após o commit `71222b5`).
> Quem executar: leia o documento inteiro antes de começar, siga as fases em ordem e respeite as fronteiras da seção 1.

---

## 0. Pedido do leo (resumo fiel)

Os gráficos atuais são simples demais para os dados que existem no banco. Ele quer:

- ver **evoluções mensais** e **tendências**;
- saber **quais ações/investimentos contribuíram ou atrapalharam** a renda/resultado em um mês;
- **acompanhar em detalhe** o avanço dos investimentos, a ponto de ajudar a perceber momentos de compra e venda;
- trazer de volta **boxplots** e **gráficos por mês**, mas **em harmonia com o visual atual** (Figma + sistema de motion), com **animações próprias**.

---

## 1. Fronteiras (valem para todas as fases)

- Não fazer push, merge, PR nem deploy. Só commits locais em `ui/figma-fidelity` (ou num branch local derivado dele).
- Não alterar backend, API, contratos, banco, autenticação nem regras financeiras. A Fase 6 (backend opcional) **só começa com aprovação explícita do leo**, em mensagem dele.
- O app conversa com a **API remota de staging** pelo túnel: `Api__BaseUrl=http://127.0.0.1:5000/`. Não subir API local.
- **Sem dados falsos no ambiente real.** Não criar transações/investimentos de teste no staging. O endpoint de seed em `AuthController` (cria snapshots sintéticos de PETR/ITUB/BTC) **não deve ser chamado**. Dados sintéticos só em testes unitários e em um modo de pré-visualização DEBUG que nunca envia nada à API.
- Validação visual só pela automação: `tools/desktop/Capture-FinanceAppWindow.ps1` (UI Automation e o probe DEBUG). Sem mouse/teclado sintético.
- Os indicadores de compra/venda são **informativos**, nunca recomendação. Texto obrigatório na UI (ver 6.5).
- Movimento sempre via `Controls/Motion`, respeitando `Motion.AnimationsEnabled` e os níveis Completo / Reduzido / Desativado.
- Depois de mudanças de UI, republicar em `artifacts/desktop-staging/win-x64` (o atalho do leo abre essa build), só quando nenhuma instância do leo estiver aberta.

---

## 2. O que existe hoje (levantamento de 11/12)

### 2.1 Entidades no banco (`src/FinanceApp.Domain/Entities`)

| Entidade | Campos úteis para análise | Observações |
|---|---|---|
| `Transaction` | `TransactionType` (`income`, `expense`, `transfer`, `investment_buy`, `investment_sell`, `investment_yield`, `adjustment`), `Status` (planejada/confirmada), `CompetenceDate`, `DueDate`, `PaidAt`, `AmountExpected`, `AmountActual` (`EffectiveAmount`), `AccountId`, `DestinationAccountId`, `InvestmentId`, `IncomeCategoryId`, `ExpenseCategoryId`, `RecurringTransactionId`, `IsFixed`, `InvestmentQuantity`, `UnitPrice` | É a fonte mais rica: fluxos por mês, por categoria e **por ativo** (compras, vendas e rendimentos com quantidade e preço). Soft delete. |
| `Investment` | `Ticker`, `AssetType`, `Quantity`, `AveragePrice`, `CurrentPrice`, `IndexerType/Rate/AdditionalRate`, `RiskLevel`, `IsWatchlist`, `PurchaseDate`, `WalletId`, `AccountId` | Só a posição **atual** (sem histórico de quantidade nem de preço médio). |
| `InvestmentSnapshot` | `InvestmentId`, `Value`, `SnapshotDate` | Diário (worker de hora em hora preenche lacunas). **Ver ressalvas em 2.4.** |
| `BalanceSnapshot` | `AccountId`, `Balance`, `SnapshotDate` | Diário por conta, preenchido com a soma das transações. |
| `RecurringTransaction` / `Run` | frequência, valor padrão, próxima execução | Dá a parte "fixa" do mês e projeções. |
| `ExpenseCategory` / `IncomeCategory` | nome, limite de orçamento (gasto) | Fonte das categorias. |
| `Account`, `Wallet` | tipo, inclusão no patrimônio, carteira | Agrupamentos. |

### 2.2 Endpoints disponíveis (`src/FinanceApp.Api/Controllers`)

| Endpoint | Retorno | Uso no plano |
|---|---|---|
| `GET api/v1/transactions?page&pageSize` | `PagedResult<TransactionDto>` (todas as transações do usuário, paginadas) | Base de quase todos os agregados mensais. **O desktop hoje só busca a página 1 com 100 itens** (`ApiClient.GetTransactionsAsync`), o que corta o histórico: corrigir paginando (Fase 1, mudança só no cliente). |
| `GET api/v1/dashboards/overview?from&to` | saldo, receitas/despesas do mês, `CashflowSeries` (diária: income/expense/balance), `NetWorthSeries` (diária, soma dos `BalanceSnapshot`), `WaterfallSeries`, `ExpenseByCategory` (com orçamento) | O desktop chama **sem** `from/to` (usa o padrão do servidor). Passar o período escolhido é só mudança de cliente. |
| `GET api/v1/investments` (`walletId`, `isWatchlist`) | `InvestmentDto` (inclui `TotalInvested`, `CurrentValue`, `GainLossPercent`, `AccumulatedYield`, `TotalReturn`) | Posição atual por ativo. |
| `GET api/v1/investments/summary` | `PortfolioSummaryDto` | KPIs. |
| `GET api/v1/investments/history?category&investmentId` | `InvestmentHistoryPointDto` (data, valor somado) | Série diária do valor de mercado por ativo ou categoria (ver ressalvas). |
| `GET api/v1/investments/{id}/candlesticks?from&to` | `CandlestickPointDto` diário (OHLC + volume) via Yahoo Finance | Histórico de **preço** real de ativos com ticker, em qualquer janela. |
| `GET api/v1/investments/benchmark/{ticker}?from&to` | idem, para qualquer ticker (ex.: `^BVSP`, `IVVB11.SA`, `BTC-USD`) | Comparação com índice. |
| `GET api/v1/projections?months` | `ProjectionPointDto` mensal (saldo, receita, despesa, investimentos projetados) | Continuação tracejada das séries mensais. |
| `GET api/v1/snapshots` | `BalanceSnapshotDto` | Patrimônio por conta ao longo do tempo. |
| `GET api/v1/wallets`, categorias, recorrências, contas | listas | Agrupamentos e filtros. |

### 2.3 Gráficos no desktop hoje

- `Controls/LineChart`, `DonutChart`, `WaterfallChart`, `CandlestickChart` (Canvas/Path em XAML, criados em jul/2026, commits `b892c3a` e `98a6713`). O antigo `DashboardPage` (antes da reconstrução do Figma, snapshot `cbe1a05`) usava linha de fluxo de caixa, donut por categoria, cascata e linha de patrimônio. O `InvestmentsPage` antigo tinha linha de patrimônio investido + candlestick.
- Hoje: o Dashboard tem só uma mini área de fluxo (`CashChartHost`, 110 px). O `AssetBentoCard` da Carteira usa `LineChart`/`CandlestickChart`. A Watchlist tem a órbita animada.
- **Boxplots:** não encontrei nenhum boxplot nem gráfico de "meses" no histórico git deste repositório nem nas pastas vizinhas do homelab (busquei `boxplot`, `whisker`, `quartile`, `percentile`, `MonthlyReturn`). Ou eles existiam em outra versão/ferramenta (web antiga, Power BI, planilha?), ou num estado que nunca foi commitado. **Pergunta aberta Q1.** O plano os constrói do zero.

### 2.4 Ressalvas nos dados (importantes para os cálculos)

1. **Snapshots de investimento usam a quantidade atual.** O `SnapshotWorker` calcula `Quantity (de hoje) × preço do dia`. Se o leo comprou ou vendeu no meio do período, a série histórica fica errada antes da operação. **Solução no cliente:** reconstruir a posição diária a partir das transações `investment_buy/sell` (quantidade e preço unitário) e multiplicar pelo fechamento diário do candlestick. Snapshot só como fallback para ativos sem ticker.
2. **Snapshots não separam aporte de valorização.** A variação do valor inclui dinheiro novo. Retorno e atribuição precisam descontar os fluxos (ver 5.3).
3. **Renda fixa sem ticker** (CDI/IPCA/pré) tem histórico **estimado** pelo worker (CDI fixo 10,5 % a.a., IPCA fixo 4,5 % a.a.), para trás a partir do valor atual. Mostrar esses pontos como "estimado" (traço mais claro + legenda) e nunca misturá-los em boxplots de volatilidade.
4. **Ativos sem ticker e sem indexador** têm valor constante no histórico (o worker repete o valor atual). Excluir das análises de preço/volatilidade, com aviso.
5. **Transações planejadas vs confirmadas:** séries "realizadas" usam só confirmadas (`Status`); a visão "previsto" inclui planejadas, com estilo distinto.
6. Transferências entre contas não são receita nem despesa. Ajustes (`adjustment`) ficam de fora dos agregados de receita/despesa, mas entram no patrimônio.
7. Multi-moeda: tudo em BRL hoje (`CurrencyCode`). Se surgir outra moeda, mostrar sem converter e sinalizar (sem inventar câmbio).

---

## 3. Objetivos

1. **Mês a mês**: receitas, despesas, resultado e patrimônio, com tendência.
2. **Por quê**: o que puxou o mês para cima ou para baixo (categorias de gasto, fontes de renda, ativos).
3. **Investimentos em detalhe**: preço vs preço médio, resultado por ativo, histórico de posição, rebaixamento (drawdown), volatilidade, distribuição de retornos mensais (boxplots), comparação com índice.
4. **Sinais informativos** para ajudar a decidir o momento de compra/venda, sem recomendar.
5. Tudo no **visual do Figma** (tokens `Fa*`, bento, tipografia editorial) e com **motion próprio** por gráfico.

Fora do escopo: previsão de preços, recomendações, ordens, integrações com corretora.

---

## 4. Onde cada coisa mora (UI)

Mantém a navegação atual (dock). Nada de página nova no dock na primeira entrega; a análise entra como **abas** nas páginas existentes, no mesmo padrão de aba com geometria orgânica já usado na Carteira (`TabShape`/`TabOutline`).

| Página | Nova aba / área | Conteúdo |
|---|---|---|
| **Visão geral** | Card "Mês a mês" (substitui a mini área de 110 px por um bento maior) + link "Ver análise" | Barras mensais de receita × despesa com linha de resultado; KPIs do mês com variação vs média de 3 meses. |
| **Transações** | Aba **"Análise"** ao lado da lista | Evolução mensal (barras empilhadas por categoria), tendência com média móvel, cascata do mês (o que mudou vs mês anterior), heatmap de gasto por dia × semana, boxplot do gasto mensal por categoria. |
| **Carteira** | Aba **"Desempenho"** (ao lado de Ativos/Rebalanceamento) | Patrimônio investido mensal (aporte × valorização empilhados), contribuição por ativo no mês (barras divergentes), boxplots de retornos mensais por ativo e por classe, tabela de risco (volatilidade, drawdown máx., melhor/pior mês). |
| **Carteira › ativo** (drill-down do `AssetBentoCard`) | Painel de detalhe (sheet lateral ou página de detalhe com transição compartilhada) | Preço com preço médio e marcadores de compra/venda/rendimento, faixa de lucro/prejuízo, drawdown, médias móveis, bandas de volatilidade, comparação com benchmark, sinais informativos. |
| **Watchlist** | Mesmo painel de detalhe (sem preço médio) | Preço, médias, bandas, distância da máxima de 52 semanas. |

Layout bento a 1440×900 (referência), 12 colunas, gutter/raios/superfícies dos tokens existentes (`FaSurface*`, `FaLine*`, `FaPink*`, tipografia `FaDisplay*`/`FaLabel*`). Em densidade compacta (< 1360 × 800), os cards de 6 colunas viram 12 e os boxplots passam a rolar horizontalmente (sem cortar). Nenhum desenho novo é inventado sem conferir os Figmas `03 Visão geral`, `04 Transações`, `07 Carteira`, `08 Watchlist` e `Sistema de componentes`. Onde o Figma não tem o gráfico, derivar do card mais próximo e registrar em `docs/design/divergence-matrix.md` como "extensão aprovada pendente" (Q2).

Paleta dos gráficos (sem cores novas fora dos tokens): rosa (`FaPink`) = série principal/resultado; verde/vermelho já usados para ganho/perda; cinzas `FaLine*` para grade; valores estimados com opacidade 50 % e traço pontilhado. Validar contraste em modo escuro.

---

## 5. Análises e cálculos

Todos os cálculos ficam numa biblioteca **pura e testável**, sem WinUI: `src/FinanceApp.Desktop/Analytics/` (ou um projeto `FinanceApp.Desktop.Analytics` se o projeto WinUI atrapalhar os testes; os testes vão em `tests/FinanceApp.UnitTests`). Entrada = DTOs da API; saída = séries prontas para desenhar. Nada de regra financeira nova no backend.

### 5.1 Evolução mensal (receita, despesa, resultado, patrimônio)

- Mês = `CompetenceDate` (regime de competência, igual ao resto do app). Opção futura "caixa" (`PaidAt`) fica como Q3.
- Receita = `income` + `investment_yield` (separável por toggle "incluir rendimentos"). Despesa = `expense`. Resultado = receita − despesa. Compras/vendas de investimento não são despesa/receita; aparecem como "aportes líquidos" numa série à parte.
- Patrimônio no fim do mês = último `BalanceSnapshot` do mês somado por conta (contas com `IncludeInNetWorth`) + valor de mercado dos investimentos no último dia útil do mês (5.4).
- Meses sem movimento aparecem com zero (receita/despesa) e com o patrimônio repetido; meses antes da primeira transação não aparecem.
- Mês corrente: marcado "parcial" (barra hachurada + rótulo "até dd/mm"); opcionalmente projetar o restante com `api/v1/projections` (tracejado).

### 5.2 Tendências

- Média móvel simples de 3 e 6 meses (selecionável) sobre resultado e despesa; exige ≥ 3 meses para aparecer.
- Variação % vs mês anterior e vs média de 3 meses nos KPIs.
- Regressão linear simples (inclinação por mês) para dizer "gasto subindo R$ X/mês" — só com ≥ 6 meses, com texto cauteloso.
- Sazonalidade (mesmo mês do ano anterior) quando houver ≥ 13 meses.

### 5.3 Atribuição do mês ("quem ajudou, quem atrapalhou")

Dois níveis:

**a) Resultado do mês vs mês anterior (cascata):** início = resultado do mês anterior; passos = variação por categoria de receita e por categoria de despesa (top 6 + "outros"); fim = resultado do mês. Barras positivas verdes, negativas vermelhas, total rosa.

**b) Carteira no mês (barras divergentes por ativo):** para cada ativo `i` no mês `m`:

- `V0` = valor no fim do mês anterior, `V1` = valor no fim do mês (5.4);
- `F` = fluxo líquido no mês = compras − vendas (das transações `investment_buy/sell`, `quantidade × preço` ou `EffectiveAmount`);
- `D` = rendimentos recebidos (`investment_yield` com `InvestmentId`);
- **Contribuição em R$** = `V1 − V0 − F + D` (valorização + proventos, sem o dinheiro novo);
- **Retorno do mês** (Dietz modificado) = `(V1 − V0 − F + D) / (V0 + Σ wₖ·Fₖ)`, com `wₖ` = fração do mês restante após cada fluxo;
- ordenar por contribuição; mostrar soma = resultado total da carteira no mês. Separar "valorização" e "proventos" na mesma barra (dois tons).

Ativos com histórico estimado entram com marcação "estimado". Ativos sem dados no mês ficam fora, com nota.

### 5.4 Valor diário de cada ativo (reconstrução)

1. Posição diária = soma acumulada de `InvestmentQuantity` das transações de compra (+) e venda (−) por `InvestmentId` até o dia. Se não houver transações para o ativo, usar a `Quantity` atual desde `PurchaseDate` (ou desde o primeiro snapshot) e marcar "posição inferida".
2. Preço diário = fechamento do candlestick (dia sem pregão = último fechamento conhecido).
3. Valor = posição × preço. Sem ticker: série de `investments/history?investmentId=` (marcada "estimado" se indexado).
4. Preço médio histórico = média ponderada móvel das compras (vendas não alteram o preço médio), para desenhar a linha de preço médio ao longo do tempo.
5. **Consistência:** a posição reconstruída hoje deve bater com `Investment.Quantity`; se divergir > 0,5 %, mostrar aviso discreto "posição reconstruída diverge do cadastro" e cair para o modo snapshot nesse ativo.

### 5.5 Indicadores por ativo

- Resultado: não realizado = `(preço − preço médio) × quantidade`; realizado = soma de `(preço de venda − preço médio na data) × quantidade vendida`; proventos acumulados; retorno total.
- Retornos mensais = fechamento do último pregão de cada mês / anterior − 1 (preço puro) e retorno do ativo na carteira (5.3).
- Volatilidade anualizada = desvio-padrão dos retornos diários × √252 (janelas 3/6/12 meses); exige ≥ 20 pregões.
- Drawdown = preço / máximo acumulado − 1; drawdown máximo e duração da recuperação.
- Médias móveis 20/50/200 pregões; bandas de Bollinger (20, 2σ); IFR (RSI 14); distância da máxima e mínima de 52 semanas; beta e correlação vs benchmark (≥ 60 pregões em comum).

### 5.6 Boxplots

- **Por ativo:** distribuição dos retornos mensais (preço) nos últimos 12/24/36 meses. Caixa = Q1–Q3, linha = mediana, bigodes = 1,5 × IQR (Tukey), pontos = outliers, losango = mês selecionado/mês atual. Quartis pelo método linear (tipo 7, igual a Excel/NumPy) — testar contra valores conhecidos.
- **Por classe** (`AssetType`): retornos mensais da classe ponderados pelo valor.
- **Gastos:** distribuição do gasto mensal por categoria (mostra se o mês atual está fora do normal).
- **Mínimo de 6 observações** para desenhar a caixa; com 3–5, mostrar só os pontos (dot plot) e a mediana; com < 3, estado vazio explicado.

### 5.7 Sinais informativos (compra/venda)

Mostrados como **etiquetas neutras** no painel do ativo, cada uma com explicação no tooltip e a regra usada. Exemplos:

- "Preço abaixo do seu preço médio (−8,2 %)" / "acima (+12 %)".
- "Abaixo da média de 200 dias" / "cruzou acima da média de 50 dias há 3 dias".
- "IFR 14 em 27 (região historicamente associada a sobrevenda)".
- "No fundo da faixa dos últimos 12 meses (percentil 10 dos retornos mensais)".
- "Drawdown atual −18 % (máx. histórico −31 %)".
- "Peso na carteira 34 % (acima da meta de rebalanceamento 25 %)" — usa as metas do Rebalanceamento existente.

Texto fixo no painel: **"Indicadores informativos calculados a partir de dados históricos. Não são recomendação de compra ou venda."** Nada de "compre"/"venda" no texto, nada de pontuação agregada tipo "nota de compra".

### 5.8 Formatação e casos-limite

- `pt-BR`: `R$ 1.234,56`, percentuais com vírgula e sinal (`+3,4 %`, `−1,2 %` com sinal de menos tipográfico, igual ao resto do app), meses `dez/26`, eixos abreviados (`R$ 12,3 mil`, `R$ 1,2 mi`).
- Privacidade: quando os valores estão ocultos (botão de privacidade existente), eixos e tooltips mostram `R$ •••` e o gráfico mantém a forma (ou só percentuais), seguindo a Palette Dissolve atual.
- Estados: carregando (skeleton existente), vazio (texto explicando o que falta), erro (InfoBar), dados parciais (rótulos "estimado", "parcial", "inferido").
- Fuso: datas são `DateOnly`; mês = mês civil local.
- Ativos excluídos/inativos continuam no histórico até a data de saída.

---

## 6. Gráficos, interações e motion

Curva de movimento padrão `cubic-bezier(.22,1,.36,1)` (`MotionTokens.Ease*`). Durações base: entrada 600–900 ms, troca de período 450 ms, hover 120–180 ms. **Reduzido** = só fade 140 ms; **Desativado** = estado final direto. Nada de loops ambientes nos gráficos. Entrada só na primeira vez que o card fica visível na sessão (igual ao `CountUp`), depois troca suave.

| Gráfico | Interação | Motion próprio (Completo) |
|---|---|---|
| Barras mensais receita × despesa + linha de resultado | Hover mostra tooltip do mês (receita, despesa, resultado, variação); clique no mês filtra as abas Transações/Análise para aquele mês; toggle "incluir rendimentos" | Barras crescem da linha zero com atraso escalonado da esquerda para a direita (24 ms por mês); a linha de resultado se desenha depois (path reveal 700 ms) e o ponto do mês atual pulsa uma vez. Trocar período: barras fazem morph de altura/posição (FLIP), meses que entram/saem fazem fade + deslizamento. |
| Linha de patrimônio mensal + média móvel + projeção | Hover com régua vertical e tooltip; arraste para escolher intervalo (pointer, não sintético); botões de período 6M/12M/24M/Tudo | Path reveal com máscara deslizante; área preenchida sobe em fade; projeção tracejada aparece depois com traço "andando" (dash offset) uma vez. |
| Cascata do mês | Hover destaca o passo e mostra valor/percentual; clique abre transações daquela categoria no mês | Cada barra cai do nível anterior até sua posição (ordem do fluxo), conectores desenham-se entre barras; total final ganha o brilho rosa de borda (mesma luz do morph de diálogo, 600 ms, uma vez). |
| Barras divergentes por ativo | Hover mostra valorização × proventos × fluxo; clique abre o painel do ativo (transição compartilhada a partir da barra) | Barras crescem a partir do eixo central para a esquerda/direita; ordenação ao trocar de mês com FLIP (reordenar deslizando). |
| Boxplots | Hover na caixa mostra mínimo, Q1, mediana, Q3, máximo, n; hover em outlier mostra o mês; seletor 12/24/36 meses; alternar ativo/classe | "Desenho técnico": bigodes se estendem do centro (scale Y), caixa abre de mediana para Q1/Q3, mediana desenha-se da esquerda para a direita, outliers aparecem com pop pequeno (scale .6→1) escalonado. Trocar janela: morph dos quartis (interpolar posições). |
| Heatmap de gasto (dia × semana) | Hover mostra o dia; clique filtra a lista | Células acendem em onda diagonal (reaproveitar a lógica do Mosaico das transições, em escala pequena). |
| Preço do ativo (painel) | Régua com tooltip OHLC; alternar linha/candle (já existe `AssetBentoCard.SetGlobalChartMode`); camadas liga/desliga: preço médio, médias, bandas, marcadores de operação, benchmark | Linha desenha-se; preço médio entra como linha que "varre" horizontalmente; marcadores de compra/venda caem no ponto com pop; faixa lucro/prejuízo (área entre preço e preço médio) aparece em fade com cor verde/vermelha. Trocar entre linha e candle: morph (corpo do candle cresce a partir da linha). |
| Drawdown | Hover com data e % | Área "afunda" a partir do zero (scale Y a partir do topo). |
| KPIs | — | `Motion.CountUp` existente; nunca reinicia do zero depois da primeira vez. |

Seletor de período global por aba (mês, 3M, 6M, 12M, 24M, Tudo), com o mesmo componente de pílulas da Carteira. Comparação: "vs mês anterior" e "vs mesmo mês do ano anterior" como toggles nos cards mensais; no ativo, "vs benchmark" (Ibovespa, CDI estimado, S&P via IVVB11, BTC) usando `investments/benchmark/{ticker}`.

---

## 7. Abordagem técnica (WinUI 3)

**Decisão recomendada: componentes próprios na Composition (Visual Layer), sem biblioteca de gráficos.**

- Motivo: o motion do app já é todo Composition (`Controls/Motion`, `MotionFx`, `PageTransitions`); bibliotecas como LiveCharts2/ScottPlot/OxyPlot trazem visual e animação próprios difíceis de alinhar ao Figma e ao sistema de níveis de motion, e adicionam dependência ao pacote. Win2D só se aparecer necessidade de milhares de pontos (não é o caso: séries diárias de 5 anos ≈ 1.300 pontos por ativo).
- Base comum `Controls/Charts/ChartSurface` (UserControl): escala (linear/tempo), eixos e grade em `TextBlock`/`Line` XAML leves, marcas desenhadas com `ShapeVisual` + `CompositionPathGeometry` (path reveal via `TrimEnd`), barras com `SpriteVisual` (animar `Scale`/`Offset` — sem layout por frame), hit-testing próprio por posição do ponteiro (sem um elemento XAML por ponto), tooltip reaproveitando `MicroFx.TooltipReveal`.
- Cada gráfico = `ChartSurface` + um "renderer": `BarSeriesRenderer`, `LineSeriesRenderer`, `WaterfallRenderer`, `DivergingBarRenderer`, `BoxPlotRenderer`, `HeatmapRenderer`, `CandleRenderer`. Os controles antigos (`LineChart`, `WaterfallChart`, `CandlestickChart`, `DonutChart`) são substituídos gradualmente; o `AssetBentoCard` migra na Fase 4.
- Morph entre estados: guardar o último layout de cada marca (chave = mês/ativo) e animar de layout antigo → novo (FLIP), igual ao `MicroFx.Flip`.
- Dados: um `AnalyticsDataService` no desktop que busca e guarda em memória por sessão (transações paginadas, candles por ticker/janela, histórico), com invalidação ao criar/editar transação ou investimento (eventos já existentes nos ViewModels). Candles buscados por janela máxima necessária e recortados localmente. Chamadas em paralelo com limite (ex.: 4 simultâneas) para não pesar no staging/Yahoo.
- ViewModels: `MonthlyAnalyticsViewModel` (Transações › Análise e card da Visão geral) e `PortfolioAnalyticsViewModel` (Carteira › Desempenho e painel do ativo). Só apresentação; cálculo na biblioteca pura.
- Desempenho: cálculo fora da thread de UI (`Task.Run`), atualização em lote; desenhar só cards visíveis (`EffectiveViewportChanged`); parar qualquer animação ao esconder a página ou quando a janela fica inativa (regra das animações ambientes); meta: troca de período < 100 ms de cálculo para 5 anos de dados, 60 fps na animação a 1440.
- Acessibilidade: cada gráfico expõe `AutomationProperties.Name` com resumo ("Despesas de dez/26: R$ 4.210, 12 % acima da média") e uma tabela alternativa ("Ver dados") — também útil para validação por UI Automation.

---

## 8. Testes e validação

**Unitários (`tests/FinanceApp.UnitTests`, dados sintéticos só aqui):**

- agregação mensal (competência, confirmadas vs planejadas, transferências/ajustes fora, meses vazios, mês parcial);
- médias móveis, regressão, variações;
- reconstrução de posição (compras/vendas parciais, venda total e recompra, ativo sem transações) e preço médio histórico;
- Dietz modificado e contribuição (com aporte no meio do mês, com venda, com proventos; soma das contribuições = total);
- quartis tipo 7, IQR, outliers, n mínimo;
- volatilidade, drawdown (máximo e recuperação), RSI, Bollinger, beta;
- formatação pt-BR (mil/mi, sinais, meses);
- preenchimento de dias sem pregão.

**Visual (app real, staging, UI Automation):**

- capturas a 1280×720, 1440×900, 1920×1080 de cada aba nova, em `docs/design/validation/analytics/`;
- conferir que nada é cortado (tooltip, outliers, bordas brilhantes) — mesmo checklist de `docs/motion/clipping-audit.md`;
- privacidade ligada/desligada.

**Motion:** `burst:` de cada entrada e troca de período a 1440 (e 1280 para os bento compactos), Reduzido e Desativado; evidências em `docs/motion/evidence/analytics/` e itens novos em `docs/motion/audit.md`. Adicionar probes DEBUG se precisar (ex.: `probe:chart-period:<valor>`), sem entrada sintética.

**Dados reais:** conferir com o leo 2–3 números por gráfico (ex.: despesa de um mês na aba Análise = soma da lista de Transações do mesmo mês) e registrar o resultado no progresso.

Smoke test da build publicada (0 `Unhandled` novos em `%LOCALAPPDATA%\FinanceApp\Logs\desktop-startup.log`) a cada republicação.

---

## 9. Fases e critérios de aceite

Cada fase termina com: testes passando, capturas nas 3 resoluções, evidência de motion, commit local, republicação e relatório curto ao leo.

**Fase 0 — Descoberta e decisões (curta).**
- Responder Q1–Q6 com o leo; conferir os Figmas citados; checar volume real de dados (quantas transações, desde quando, quantos ativos com ticker) contando pela API, sem gravar nada.
- Aceite: seção "Decisões" adicionada a este arquivo.

**Fase 1 — Fundação de dados e cálculo.**
- Paginar `GetTransactionsAsync` (todas as páginas); passar `from/to` no overview; `AnalyticsDataService`; biblioteca `Analytics/` com 5.1–5.6 e testes.
- Aceite: testes cobrindo os casos de 8; totais mensais batem com a lista de Transações em 3 meses reais; nenhum contrato da API alterado.

**Fase 2 — Kit de gráficos e motion.**
- `ChartSurface` + renderers de barra, linha, cascata, divergente, boxplot; tooltip; morph de período; níveis de motion; modo de pré-visualização DEBUG com dados sintéticos locais (nunca enviados) para afinar animações.
- Aceite: galeria DEBUG com todos os renderers; strips de entrada e troca; Reduzido/Desativado corretos; nada cortado; 60 fps a 1440 sem CPU ociosa depois de parado.

**Fase 3 — Mês a mês (Visão geral + Transações › Análise).**
- Card mensal na Visão geral; aba Análise com evolução empilhada, tendência, cascata, heatmap e boxplot de gastos; drill-down para a lista.
- Aceite: leo confirma 2–3 números; capturas e motion OK; privacidade funciona.

**Fase 4 — Carteira › Desempenho.**
- Reconstrução de posição; aporte × valorização mensal; barras divergentes por ativo; boxplots por ativo/classe; tabela de risco; migração do `AssetBentoCard`.
- Aceite: posição reconstruída bate com o cadastro (ou aviso aparece); soma das contribuições = resultado da carteira; ativos estimados sinalizados.

**Fase 5 — Painel do ativo e sinais informativos.**
- Preço com preço médio, marcadores de operação, faixa de lucro/prejuízo, drawdown, médias, bandas, RSI, benchmark, etiquetas informativas com o aviso fixo; mesmo painel na Watchlist.
- Aceite: cada etiqueta mostra a regra no tooltip; texto de aviso visível; transição compartilhada barra → painel validada.

**Fase 6 — (Opcional, backend, só com aprovação do leo.)** Ver seção 10.

---

## 10. Lacunas da API e como contornar

| Lacuna | Contorno sem backend (padrão) | Melhoria opcional de backend (Fase 6, precisa aprovação) |
|---|---|---|
| Snapshots usam quantidade atual | Reconstruir posição pelas transações × candles (5.4) | Gravar quantidade e preço médio no `InvestmentSnapshot`; corrigir o backfill. |
| Renda fixa histórica estimada com taxas fixas | Marcar "estimado"; não usar em volatilidade | Série histórica real de CDI/IPCA (BCB SGS) no worker. |
| Desktop busca só 100 transações | Paginar no cliente | Endpoint agregado `GET api/v1/analytics/monthly?from&to` (evita baixar tudo). |
| Candles: uma chamada por ativo, depende do Yahoo | Cache em memória por sessão; limite de concorrência; mensagem amigável se o Yahoo falhar | Cache de cotações no banco (tabela de preços diários) alimentado pelo `AssetPriceSyncWorker`. |
| Sem histórico de metas de alocação | Usar as metas atuais do Rebalanceamento | Persistir metas por data. |
| Proventos sem tipo (dividendo × JCP × juros) | Tratar como "proventos" | Campo de subtipo em `investment_yield`. |

Nenhuma dessas mudanças de backend entra sem uma mensagem do leo aprovando a fase e o item.

---

## 11. Riscos

- **Dados históricos curtos ou incompletos** (poucos meses, ativos cadastrados com posição já montada): boxplots e tendências ficam pobres. Mitigação: mínimos explícitos (5.6), estados vazios explicativos, posição inferida sinalizada.
- **Yahoo Finance instável/limitado**: cache, concorrência baixa, falha graciosa por ativo.
- **Desempenho** ao baixar todas as transações: medir na Fase 1; se passar de ~2 s, propor o endpoint agregado (Fase 6).
- **Sobrecarga visual**: muitos gráficos competindo. Mitigação: uma pergunta por card, títulos editoriais, camadas opcionais no painel do ativo.
- **Interpretação como recomendação**: textos neutros, aviso fixo, nada de pontuação de compra.
- **Clipping de efeitos** (problema crônico já visto): cada card com respiro para tooltip/brilho/outliers; checklist de clipping em toda captura.

---

## 12. Perguntas abertas para o leo

- **Q1.** Onde estavam os boxplots e "gráficos de meses" de que você lembra (outra versão do app, web, planilha, Power BI)? Se tiver print, ajuda a manter o que funcionava.
- **Q2.** Os gráficos novos não existem no Figma. Posso derivar do visual dos cards atuais e registrar como extensão, ou você prefere desenhar no Figma antes da Fase 3?
- **Q3.** Mês por competência (padrão do app) ou por data de pagamento? Ou um toggle?
- **Q4.** Rendimentos de investimento contam como "renda do mês" na visão mensal (padrão: sim, com toggle)?
- **Q5.** Benchmarks desejados: Ibovespa, CDI, IPCA, S&P 500 (IVVB11), BTC? Outros?
- **Q6.** Quais sinais informativos você quer ver primeiro (preço vs preço médio, médias móveis, IFR, faixa de 12 meses, peso na carteira)? E aceita a Fase 6 de backend no futuro, se os dados históricos se mostrarem fracos?

---

## 13. Arquivos que a implementação deve tocar (previsão)

- Novo: `src/FinanceApp.Desktop/Analytics/*` (cálculos puros), `Services/AnalyticsDataService.cs`, `ViewModels/MonthlyAnalyticsViewModel.cs`, `ViewModels/PortfolioAnalyticsViewModel.cs`, `Controls/Charts/*` (ChartSurface + renderers), páginas/abas novas em `Pages/TransactionsPage`, `Pages/InvestmentsPage`, `Pages/DashboardPage`, painel do ativo.
- Alterado (só cliente): `Services/ApiClient.cs` (paginação, `from/to`), `Controls/AssetBentoCard.*`, `Themes/Controls.xaml` (estilos de gráfico com tokens existentes).
- Docs: este plano (seção Decisões e progresso), `docs/design/progress.md`, `docs/design/divergence-matrix.md`, `docs/motion/audit.md`, evidências em `docs/design/validation/analytics/` e `docs/motion/evidence/analytics/`, linha nova no `CLAUDE.md` sobre `Controls/Charts`.
- Testes: `tests/FinanceApp.UnitTests/Analytics/*`.
