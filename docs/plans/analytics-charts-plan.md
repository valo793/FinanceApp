# Plano: análises do FinanceApp (banco, backend e desktop)

> **Versão 2, 11/12/2026.** Substitui a v1 (commit `98a57e3`), que proibia mexer no backend. O leo liberou banco e backend e enviou 6 mockups como produto final. O foco agora é estrutura de dados e backend; o desktop vem depois.
> Mockups: `docs/design/figma/analytics/*.png`. Progresso: seção 10.

## 1. Fronteiras

- Só commits locais em `ui/figma-fidelity`. Sem push, PR ou merge. **Push em `main` dispara `release.yml`, que publica imagens no GHCR.**
- Deploy, migração do banco do servidor e promoção a produção são feitos **somente pelo leo**. Nada aqui acessa o servidor, segredos ou infraestrutura.
- O desktop publicado precisa continuar funcionando com a API atual de staging, e a API nova precisa atender o desktop atual. Toda mudança de contrato é aditiva.
- Dados sintéticos só em testes e em banco local. O app não mostra os rótulos "dados ilustrativos/fictícios" dos mockups.
- Sinais da Watchlist são informativos. A interface diz que não são recomendação.

## 2. O que encontrei no código (11/12)

| # | Achado | Efeito | Tratamento |
|---|---|---|---|
| A1 | `CustodyService.RecalculatePositionAsync` refaz a posição só com compras e vendas. O cadastro de ativo grava a quantidade sem criar compra. | Registrar um rendimento (ou a primeira compra) em um ativo cadastrado com posição **zera ou substitui a posição existente**. | Fase B1: evento de abertura de posição. |
| A2 | `SnapshotWorker` calcula `quantidade de hoje × preço do dia`. | Histórico errado antes de qualquer compra ou venda. | As análises novas não usam `investment_snapshots`; recalculam pela razão de eventos. |
| A3 | `SnapshotWorker`, `ProjectionService` e os candles de renda fixa usam CDI 10,5% e IPCA 4,5% fixos. | Renda fixa estimada com taxa errada. | Fase B3: séries reais do Banco Central. |
| A4 | `register` cria posições fictícias (PETR4, ITUB4, BTC), conta "Corretora XP" com R$ 50.000, transações e snapshots em toda conta nova. | Contamina qualquer análise com dados reais. | Novas contas deixam de receber dados fictícios (B1). Nas existentes, **o leo decide** o que apagar (Q2). |
| A5 | Cotações vêm do Yahoo a cada chamada, sem gravação. Falhas são engolidas. | Sem histórico próprio e sem aviso de dado velho. | B3: `market_prices` e registro de sincronização. |
| A6 | Transações não têm taxas nem impostos. | Bruto → líquido não existe. | B1: `FeesAmount` e `TaxesAmount`. |
| A7 | O diálogo "Novo investimento" não envia conta nem data de compra. | Ativo novo fica sem instituição e sem data. | Correção no desktop (D1). A API já aceita os campos. |
| A8 | Projeções atuais não têm meta, cenários nem inflação. | Tela Projeções sem base. | B1: `projection_settings`; B4: endpoint próprio. |

## 3. Mockups → dados

Convenções: **EXT** fluxo externo, **R** retorno, **V** valor de mercado. "Líquido" = descontadas as taxas e os impostos **registrados**; não estimo IR futuro.

### Dashboard · Visão geral — `GET /api/v1/analytics/overview?months=12`

| Elemento | Origem |
|---|---|
| Patrimônio total | Caixa (contas com `IncludeInNetWorth`: saldo inicial + transações confirmadas) + V dos ativos fora da watchlist |
| Aportes líquidos | Δ patrimônio − ganho líquido dos investimentos. Transferências internas se anulam |
| Ganho líquido, bruto, custos | Motor de performance (seção 5) |
| Retorno real líquido | `(1 + TWR) / (1 + IPCA) − 1` |
| Evolução patrimonial | Patrimônio e capital líquido no fim de cada mês |
| Resultado do mês | Receitas, despesas, fluxo líquido, EXT, ganho |
| Ganhos mensais, Fluxo de caixa | Séries mensais |
| Quem moveu a carteira | Contribuição em R$ por ativo no mês |

### Dashboard · Projeções — `GET /api/v1/analytics/projections`, `GET|PUT …/projection-settings`

| Elemento | Origem |
|---|---|
| Patrimônio de partida | Patrimônio total atual |
| Meta, horizonte, renda desejada | `projection_settings`. Sem cadastro, a API devolve `null` e a tela pede o preenchimento |
| Aporte mensal atual | Valor informado; sem ele, média de receitas menos despesas nos últimos 12 meses fechados |
| Aporte mínimo | Fórmula fechada por cenário |
| Trajetória, três cenários, renda passiva | Juros compostos mensais, aporte no fim do mês, retirada configurável (4% padrão) |

Os números do mockup conferem com a fórmula (R$ 810.104 no cenário base) e viram teste de referência.

### Investimentos · Performance — `GET /api/v1/analytics/performance?months&assetType&institution&investmentId`

| Elemento | Origem |
|---|---|
| Filtros | Classe = `AssetType`; instituição = `Account.InstitutionName` (ou nome da conta) da conta vinculada; sem conta = "Sem custódia vinculada" |
| R$/%, Mensal/Acumulado, Nominal/Real | Uma resposta traz tudo; a troca é local no desktop |
| KPIs | Ganho do mês, ganho do período, realizados (proventos + vendas), não realizados |
| Rentabilidade mensal, mapa de calor | TWR mensal por ativo e da carteira |
| Distribuição | Ganho por classe; bruto − custos = líquido |
| Ranking e atribuição | Ganho e retorno por ativo, classe e instituição |

### Investimentos · Comparativos — `GET /api/v1/analytics/comparison` (mesmos filtros)

CDI e Selic diários, IPCA mensal (Banco Central), Ibovespa e S&P 500 × dólar (Yahoo), CDB 110% simulado bruto e meta pessoal (taxa anual de `projection_settings`). Todas as séries começam na mesma data da carteira.

### Investimentos · Watchlist — `GET /api/v1/analytics/watchlist`

| Elemento | Origem |
|---|---|
| Histórico útil / insuficiente | ≥ 200 fechamentos gravados (necessário para a MM 200) |
| Fechamento, MM 50, MM 200, vs. máx., drawdown, volatilidade, tendência | `market_prices` |
| Alertas | Fechamento fora da faixa anterior; cruzamento MM 50 × MM 200 |
| P/VP e outros fundamentos | **Sem fonte hoje.** A API devolve `null` e a tela mostra "Indisponível" (Q6) |
| Taxa real de título público | **Sem fonte hoje** (Q6) |

### Interações

Os painéis de ativo, referência, filtros, cenários e dicas usam os mesmos campos acima. Nenhum exige endpoint próprio.

## 4. Banco de dados

PostgreSQL com EF Core 10. Tudo é aditivo: a imagem atual da API funciona com o banco novo, o que torna o rollback uma troca de imagem.

| Mudança | Conteúdo | Motivo |
|---|---|---|
| `transactions` + `FeesAmount`, `TaxesAmount` (`numeric(19,4)`, nulos) | `null` = não informado | Bruto → líquido. `AmountActual` continua sendo o dinheiro que entrou ou saiu da conta |
| `investment_events` | `opening` e `adjustment` (diferença de quantidade e de custo) e `split` (fator), com data | Tudo que muda posição sem ser transação: posição inicial, correção manual, desdobramento |
| `investment_price_marks` | Preço unitário por ativo e data | Histórico de ativos sem ticker, cujo preço é manual |
| `market_prices` | Símbolo, data, OHLC, volume, moeda | Histórico diário próprio, compartilhado entre usuários |
| `index_rates` | Índice (`CDI`, `SELIC`, `IPCA`), data, taxa do período | Benchmarks e retorno real |
| `investments.Quantity`, `transactions.InvestmentQuantity` | De 4 para 8 casas decimais | Frações de cripto |
| `market_sync_states` | Série, última sincronização, último erro, início do histórico pedido | Mostrar dado atrasado em vez de esconder |
| `projection_settings` | Uma linha por usuário: meta, horizonte, aporte, renda, taxas | Tela Projeções e meta pessoal |

Índices: chave primária `(Symbol, PriceDate)` e `(IndexCode, RefDate)`; `investment_events (UserId, InvestmentId, EventDate)`. As transações do usuário são lidas inteiras, então um índice novo nelas não ajudaria.

**Sem tabelas de agregados mensais nem views materializadas.** Medido na B4 neste PC, em Release, com 30 ativos, 5 anos e 6.800 transações: 0,13 a 0,34 s por consulta de carteira, abaixo do limite de 500 ms. Falta medir no servidor.

## 5. Cálculo (biblioteca pura em `FinanceApp.Domain/Analytics`, com testes)

- **Razão de posição:** transações confirmadas + `investment_events`, em ordem de data. Custo médio ponderado; venda não muda o preço médio.
- **Retorno diário** em dois fatores, encadeado em meses e períodos (TWR): o ganho do que já estava na carteira sobre V₀, e o ganho do que entrou no dia sobre o capital total. Com uma base só, uma compra grande esconderia o resultado do dia dos ativos antigos.
- **Ganho:** `V₁ − V₀ − compras + vendas + proventos`. **Realizado** = proventos + (venda − custo médio). **Não realizado** = ganho − realizado.
- **Líquido** usa o dinheiro movimentado; **bruto** soma de volta as taxas e os impostos.
- **`opening` e `adjustment`** entram como fluxo a preço de mercado do dia, para uma correção de cadastro não virar lucro. São diferenças, e não o resultado final, para uma operação antiga lançada depois ainda somar.
- **Preço do dia:** com ticker, fechamento gravado (último conhecido em dia sem pregão), convertido para BRL se preciso. Sem ticker, último preço informado, corrigido pelo indexador com taxas reais. Cada ativo informa a qualidade: `market`, `indexed`, `manual`.
- **Desdobramento:** o Yahoo reescreve o passado; a sincronização detecta a divergência e baixa a série inteira de novo.
- **TIR (XIRR)** da carteira, como dado complementar.
- **Arredondamento** só na borda da API. Retornos são frações (`0,0062` = 0,62%).

## 6. Serviços em segundo plano

`MarketDataSyncWorker`, no Worker existente. Acorda a cada 15 minutos e busca só as séries vencidas (6 h após sucesso, 1 h após falha), para um ativo novo ter histórico logo: cotações dos tickers (carteira e watchlist), Ibovespa, S&P 500, dólar; CDI (série 12), Selic (11) e IPCA (433) na API pública SGS do Banco Central. Busca incremental com sobreposição de 7 dias, gravação idempotente e falha isolada por série. A data de cada cotação é a do fuso da bolsa. Só símbolos e datas saem do servidor, nunca dados do usuário.

## 7. Entrega para o leo

`deploy/analytics/`: `DEPLOY.md` passo a passo, SQL idempotente da migração, SQL de rollback, consultas de conferência. O preenchimento inicial roda junto com `--migrate` e também como `--backfill-analytics --dry-run` (só mostra) para conferência antes.

## 8. Fases

| Fase | Entrega | Aceite |
|---|---|---|
| **B1** Esquema e integridade | Entidades, migração, eventos, correção de A1 e A4, taxas e impostos, backfill | Rendimento não zera posição; backfill duas vezes = mesmo estado; posição recalculada = cadastrada |
| **B2** Motor de cálculo | Razão, valoração, TWR, XIRR, indicadores, projeções | Testes com casos à mão e com os números dos mockups |
| **B3** Dados de mercado | Tabelas, clientes, worker | Sincronizar duas vezes não duplica; falha de uma série não derruba as outras |
| **B4** Endpoints | 5 consultas + configurações + eventos | Isolamento por usuário testado; desktop atual intacto; tempo medido |
| **B5** Pacote de deploy | `DEPLOY.md`, SQL, rollback | Migração, backfill e rollback ensaiados em PostgreSQL local |
| **D1** Desktop: dados | `ApiClient`, correção A7, taxas no diálogo, mensagem quando a API ainda não tem as análises | Funciona com a API antiga e a nova |
| **D2** Desktop: kit de gráficos | Seção 11 | Evidência de motion |
| **D3** Desktop: telas | As 5 telas e os painéis | Capturas nas 3 resoluções |

## 9. Perguntas para o leo e o que assumo enquanto isso

| # | Pergunta | Assumo |
|---|---|---|
| Q1 | Posso baixar o PostgreSQL portátil (zip oficial, sem instalar) para ensaiar a migração neste PC? | **Respondida em 11/12: sim** |
| Q2 | Sua conta ainda tem os ativos e lançamentos fictícios criados no cadastro? Quer apagá-los? | Não apago nada |
| Q3 | Qual a versão do PostgreSQL no servidor? | 16 ou mais nova; SQL sem recurso específico |
| Q4 | Suas notas trazem corretagem, emolumentos e IR? Quer informar por operação? | Campos opcionais; vazio conta como zero |
| Q5 | A conta vinculada ao ativo representa a instituição onde ele está? | Sim |
| Q6 | Quer P/VP e taxa do Tesouro? Digitados ou de alguma fonte? | "Indisponível" por enquanto |
| Q7 | Taxas de compra devem entrar no preço médio mostrado na Carteira? | Entram só no ganho líquido das análises; preço médio não muda |
| Q8 | Qual é a sua meta (valor, prazo, renda desejada)? | Tela pede o preenchimento |
| Q9 | Você guarda ativos em dólar? O preço médio é digitado em reais ou em dólar? | Tudo digitado em reais; cotação externa convertida |
| Q10 | O deploy continua manual por `/srv/apps/financeapp`, com o override do worker? | Sim, conforme `homelab-deploy/docs` |

## 10. Decisões e progresso

| Data | Decisão |
|---|---|
| 11/12 | Transações continuam sendo a fonte de compras, vendas e proventos. `investment_events` guarda só o que não é transação, para não duplicar dados |
| 11/12 | `PUT /transactions` com taxas ausentes mantém o valor gravado, porque o desktop atual não envia esses campos |
| 11/12 | Instituição vem da conta vinculada; nenhuma coluna nova |
| 11/12 | Aporte estimado usa o fluxo de caixa, porque cadastrar um ativo ou uma conta antiga contaria como aporte |
| 11/12 | Ativo excluído sai das análises, exceto se já tinha sido vendido: o resultado dele faz parte do passado |
| 11/12 | Cotação em moeda estrangeira é convertida para reais nas análises. A Carteira atual soma sem converter, então os totais podem diferir |
| 11/12 | Sem data da meta, a projeção usa 10 anos |
| 12/12 | Os gráficos são controles próprios (`TrendChart`, `BarChart`), sem biblioteca. A seção 11 descreve ideias da v1; as telas seguem os seis mockups |
| 12/12 | Filtros e períodos novos consultam a API; R$/%, Mensal/Acumulado e Nominal/Real trocam localmente, porque uma resposta traz todos |
| 12/12 | As telas são validadas com respostas sintéticas locais (`FINANCEAPP_FIXTURE`, só em DEBUG). Nada fictício vai para o staging |
| 12/12 | A TIR só aparece com 12 meses ou mais na janela, porque a taxa anual de poucas semanas engana. Histórico menor que a janela aparece como "desde nov 26" |
| 12/12 | `dashboards/overview` soma investimentos ao saldo e lista a queda da carteira como gasto. O app desconta os dois; o contrato não mudou |
| 12/12 | Pendente no backend: o Yahoo não conhece `BTC-BRL`. Usar `BTC-USD` exige antes converter moeda na Carteira |
| 11/12 | Desdobramentos têm endpoint próprio: `GET /investments/{id}/events`, `POST` e `DELETE /investments/{id}/splits` |

| Fase | Estado em 12/12 |
|---|---|
| B1 a B4 | Prontas no branch `ui/figma-fidelity`: 83 testes unitários e 17 de integração |
| B5 | `deploy/analytics/DEPLOY.md` pronto. Migração, volta de versão, rollback e restauração ensaiados com os executáveis reais no PostgreSQL local. Os comandos Docker não foram ensaiados |
| D1 a D3 | Prontas no branch e conferidas com a API nova em 12/12 (só leitura). Estado dos containers e tabela `market_sync_states` não foram vistos |

## 11. Desktop: gráficos, interações e motion (da v1, vale para D2 e D3)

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

## 12. Desktop: abordagem técnica (da v1; cálculos agora vêm da API)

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

