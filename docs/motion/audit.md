# Auditoria de motion — rodada 3 (10/12/2026)

Referência comportamental: `compose_system_microanimations_v09.html` (JS e CSS lidos: laboratório de páginas, micro, objetos,
tipografia, grade, sucesso, toast). Brief completo: `brief.md`. Evidências dinâmicas: `evidence/r3/` (filmstrips de 8 quadros
com o tempo de cada um, tirados de rajadas a ~12–20 ms/quadro, e alguns quadros brutos).

Classificação (estrita):

- **Fiel**: reproduz o algoritmo do HTML: mesma geometria, máscara, curva e fases, com tempos dentro do token.
- **Parcial**: o mecanismo certo existe, mas falta uma fase, um contexto ou um detalhe do HTML.
- **Simplificada**: no lugar do efeito há um fade, um deslocamento simples ou o comportamento nativo do WinUI.
- **Não implementada**: não existe na aplicação.
- **N/A**: a tela não tem o objeto que o efeito anima (está escrito por quê). Não é uma desculpa: onde o objeto existe, o item está classificado acima.

A coluna "antes" é o estado depois de M1–M4 (commit `4cd88c3`), que foi o que o leo avaliou.

## Os 11 efeitos obrigatórios

| Efeito | HTML (como funciona) | Antes (M4) | Agora | Onde | Evidência |
|---|---|---|---|---|---|
| **Glyph Decode** | Timer de 42 ms. O caractere *i* trava quando o progresso passa de `.16 + i/(n−1)·.67`. Os destravados mostram kanji aleatório cinza (#cfd1db); os travados aparecem em creme com um leve brilho. | Não implementada | **Fiel**. `MotionFx.GlyphDecode`: o mesmo limiar por caractere e o timer de 42 ms. Os destravados são *Runs* de kanji cinza, um por quadro, e os travados são agrupados. AutomationProperties.Name recebe o texto final desde o início. Cancela se outro decode começar. Nunca em dinheiro, inputs, erros ou texto com mais de 48 caracteres. | Eyebrows das páginas (1ª revelação da sessão), título do formulário do login/cadastro, eyebrow da Carteira/Watchlist, título do mês em Recorrências | `02-…carteira.png`, `05-…month-decode.png`, `08-login-…png`, `frame-carteira-*.png` |
| **Glyph Scramble** | No hover, 16 quadros de 37 ms. Os glifos 森月和空山光川風星水音 resolvem da esquerda para a direita. | Não implementada | **Fiel**. Propriedade anexada `MotionFx.Scramble`: dispara no hover e no foco de teclado, 16 quadros de 37 ms, mesmos glifos. A largura do botão fica travada (Min/MaxWidth = ActualWidth), então o hitbox não muda. O texto original volta ao final. | Rebalanceamento, Editar contas, Limpar filtros, Hoje, Ver recorrências, Criar conta | `07-…png`, `07b-…crop.png` |
| **Editorial Type Wipe** | Cada linha é uma máscara (overflow hidden). O texto sobe de 120 % para 0 entre 15 % e 60 % do tempo; a 2ª linha atrasa `.13·d`; d = 2150 ms. | Simplificada (rise + fade) | **Fiel**. `MotionFx.TypeWipe`: InsetClip de Composition preso à caixa da linha. A Translation e o BottomInset do clip usam os mesmos keyframes (0/.15 em 120 %, .60 em 0, curva .22,1,.36,1), então o texto atravessa uma janela real. A 2ª linha atrasa `.13·d`. d = 1100–1300 ms: os 2150 ms do HTML ficavam lentos para um cabeçalho de app; a forma da curva é a mesma. | Título de todas as páginas, arte do login (2 linhas), Carteira/Watchlist | `01-…dashboard.png`, `08-…png`, `frame-dashboard-*.png` |
| **Split Curtain** | Dois painéis (#101117 e #f34f99) entram de ∓110 % em d·.48, a página troca coberta e eles saem para ±110 % em d·.52 (d = 820). | Não implementada | **Fiel**. `MotionFx.SplitCurtain`: os mesmos dois painéis no FxLayer, as mesmas fases e a troca de página feita com a tela coberta. Uma nova cortina substitui a que estiver em curso. Em Reduzido ou Desativado só troca a página. | Depois do login (antes do shell autenticado) | `06-split-curtain.png`, `09-success-morph-then-split-curtain-login.png`, `16-reduzido-no-curtain.png` |
| **Continuous Track** | A página antiga vai de x 0 para −100 % e a nova entra de 100 % para 0, ao mesmo tempo, com sombra lateral (d = 820). | Simplificada (slide de 36 px + fade) | **Fiel**. `MotionFx.TrackSwap`: um snapshot (RenderTargetBitmap) do conteúdo antigo sai para −dir·w enquanto o host real entra de dir·w com InsetClip, e os dois ficam lado a lado. A direção segue a navegação. Se outra troca chegar no meio, ela é ignorada até a primeira terminar (sem empilhar snapshots). | Abas Carteira ↔ Watchlist, mês anterior/próximo em Recorrências | `02-…png`, `05-…png` |
| **Shared Highlight** | Um bloco rosa "LABEL ↗" cresce do retângulo do card de origem (raio 2) até a tela inteira em d·.47, a página troca e o bloco sai para cima (−105 %) em d·.53. | Não implementada | **Fiel**. `MotionFx.SharedHighlight`: um CompositionGeometricClip com RoundedRectangleGeometry anima posição, tamanho e raio desde o card até a janela. O rótulo vem junto, e as fases e a saída para cima são as mesmas. | Visão geral › "Ver recorrências" (card Recorrências → Recorrências). O botão "Transações" fica dentro de um flyout, sem card de origem, e mantém a navegação normal. | `04-shared-highlight-…png` |
| **Organic Tab Morph** | O indicador da aba se estica: a borda da frente anda primeiro e a de trás segue com atraso, então ele cobre as duas abas no meio do caminho. | Simplificada (deslizamento rígido) | **Fiel**. `InvestmentsPage.MorphTab`: timer de 16 ms por 640 ms. A borda da frente usa `Ease(t/(1−.22))` e a de trás atrasa .22. A geometria (forma e contorno da aba de pasta) é refeita a cada quadro. Antes era `CompositionTarget.Rendering`, que para quando a janela está ocluída; agora é um timer. | Abas Carteira/Watchlist | `02-…png` (quadro de 108 ms: contorno cobrindo as duas abas) |
| **Cursor Spotlight** | Gradiente radial de 170 px (#f34f9957 → transparente a 80 %) que segue o ponteiro; a opacidade entra e sai em .3 s. | Não implementada | **Fiel**. `PointerFx`: SpriteVisual com CompositionRadialGradientBrush (raio e paradas iguais), recortado no raio 23 do card. O EllipseCenter segue o ponteiro e a opacidade anima em 300 ms. | Cards de conta (Contas) | `03-…png`, `03b-…crop.png` |
| **Perspective Tilt** | perspective 900, rotateX((.5−y)·10°), rotateY((x−.5)·14°), transição .4 s em (.2,.8,.2,1). | Não implementada | **Fiel**. ExpressionAnimation no TransformMatrix do visual: rotação em X e Y em torno do centro, perspectiva com M34 = −1/900, mesmos ângulos e transição de 400 ms. Só altera o visual; o hitbox não muda. | Cards de conta | `03-…png`, `03b-…crop.png` |
| **Path Reveal** | `stroke-dasharray 1`, `stroke-dashoffset` 1 → 0 em 2,4 s (.2,.8,.2,1): o traço é desenhado ao longo do caminho. | Simplificada (recorte retangular que se abria) | **Fiel**. `MotionFx.DrawStroke`: mede o comprimento real da geometria (beziers amostradas) e anima StrokeDashOffset → 0 com KeySpline (.2,.8,.2,1). Ao terminar, limpa o dash. 900–1100 ms em vez de 2,4 s. | Ondas do Saldo (Visão geral), ondas da arte do login, linha do caixa (com ≥ 2 pontos) | `08-…png`, `01-…png`. A linha do caixa não foi exercitada: os dados atuais têm um único registro. |
| **Success Morph** | Anel de 115–130 px. Ocupado: traço 48/97 girando a cada 1,05 s. Concluído: preenche de rosa com pop .86 → 1.07 → 1 (.5 s, .16,1,.3,1) e o check `M15 39 L30 52 L60 20` (traço 8) desenha em .65 s. | Não implementada | **Fiel**. `SuccessMark`: anel girando com o dash a cada 1050 ms enquanto a requisição real está em curso (`IsBusy`). No sucesso, disco com pop .86 → 1.07 → 1 em 500 ms e o check desenhado em 650 ms com o mesmo path. Só aparece depois da resposta real da API. Escala reduzida para o botão (28 px) e o toast (18 px). | Botão Entrar/Criar conta (ocupado → concluído → cortina 320 ms depois), ícone do toast de sucesso | `09-…png`, `09b-…crop.png`, `10-…crop.png` |

## Todas as animações do brief (seções 1–18)

### 1. Tokens e sistema
| Item | Classificação | Nota |
|---|---|---|
| Curva (.22,1,.36,1) | Fiel | `MotionTokens.Ease*`, KeySpline nos Storyboards e `EaseValue` no código |
| Durações (Instant…Stagger) | Fiel | Micro 170, Fast 240, Short 380, Medium 560, Long 720, Stagger 55. Efeitos de página: 820 (default do HTML) |
| Cancelar / interromper | Parcial | Decode, scramble, cortina, morph de aba e contadores cancelam ou retomam do valor mostrado. O Track ignora uma segunda troca enquanto anima, em vez de reverter |

### 2. Transições de página
| Item | Classificação | Nota |
|---|---|---|
| Soft Dissolve | Simplificada | Entre páginas do dock fica o stagger de entrada (rise + fade), sem o blur de 10 px nem a fase de saída da página anterior |
| Continuous Track | Fiel | Ver acima; usada nas abas da Carteira e nos meses, não entre páginas do dock |
| Sheet Lift | Fiel | Modais: translateY(106 %) e scale .96 → 1, 520 ms, a partir do topo. O raio 28 → 0 do HTML não se aplica, porque o modal continua arredondado (Figma) |
| Shared Highlight | Fiel | Ver acima |
| Split Curtain (pós-auth) | Fiel | Ver acima |
| Depth Stack, Iris, Mosaic, Diagonal, Type Takeover | Não implementada | Foram avaliadas e não estão em nenhum fluxo. A tela já tem Track, Shared e Curtain como transições espaciais, e mais variantes deixariam a navegação inconsistente |

### 3. Tipografia
| Item | Classificação | Nota |
|---|---|---|
| Glyph Decode | Fiel | Ver acima |
| Editorial Type Wipe | Fiel | Ver acima |
| Glyph Scramble | Fiel | Ver acima |
| Kinetic Underline | Não implementada | |
| Metric Count | Fiel | 720 ms com a curva do sistema (o HTML usa 1100 ms com 1−(1−p)³, de forma equivalente). Nunca recomeça do zero. Corrigido nesta rodada: o contador parava no meio (às vezes em "R$ 0,00") quando a janela ficava ocluída ou quando uma recontagem interrompia outra. Agora usa um timer de 16 ms que sempre termina no texto exato; validado em 3 inícios seguidos |
| Digit Roll | Não implementada | |

### 4. Dock
| Item | Classificação | Nota |
|---|---|---|
| Indicador | Fiel | Desliza na curva do sistema (Short) |
| Hover lift | Parcial | Camada de hover com transição; sem elevação |
| Magnification | Não implementada | |
| Icon Arrival | Não implementada | |
| Label reveal | Parcial | O rótulo da página ativa entra deslizando; os outros não se revelam no hover |
| Press Compression | Fiel | Escala .97 no FaButtonBase |
| Tooltips | Simplificada | ToolTip nativo do WinUI |

### 5. Microinterações
| Item | Classificação | Nota |
|---|---|---|
| Lift | Parcial | Hover de botões e cards com transição; sem a elevação animada do HTML |
| Accent Fill | Não implementada | |
| Underline | Não implementada | |
| Border Trace | Não implementada | |
| Cursor Spotlight | Fiel | Cards de conta |
| Magnetic | Fiel | translate((x−.5)·18, (y−.5)·14), 250 ms seguindo o ponteiro e 400 ms para voltar ao centro. Botões primários "+ Nova …" e "Salvar alterações" (`14-…crop.png`) |
| Perspective Tilt | Fiel | Cards de conta |
| Glyph Scramble | Fiel | |
| Icon Arrival | Não implementada | |
| Press | Fiel | .97 com assentamento de 240 ms |
| Focus Glow | Simplificada | Foco visual nativo |
| Toggle Morph | Parcial | O knob desliza (template próprio); o trilho não se deforma como no HTML |
| Checkbox Draw | Não implementada | CheckBox nativo |
| Chevron Rotation | Simplificada | Comportamento nativo de ComboBox e Expander |
| Tooltip Reveal | Simplificada | Nativo |

### 6. Visão geral
| Item | Classificação | Nota |
|---|---|---|
| Type Wipe no cabeçalho | Fiel | Eyebrow com decode na 1ª revelação e título com wipe |
| Grid Stagger | Fiel | `GridStagger`: opacidade, y 22 e escala .96 entre 13 % e 57 % (mosaicIn do HTML), passo 55 ms |
| Metric Count | Fiel | |
| Path Reveal | Fiel | Ondas do Saldo e linha do caixa (ver acima) |
| Donut Sweep | N/A | A Visão geral não tem donut (o design usa uma barra de gastos); o ring da Carteira está em Allocation |
| Bar Growth | Parcial | A barra cresce da esquerda (GrowFromLeft); sem crescimento por segmento |
| Chart Morph | Não implementada | Ao trocar o mês, o gráfico é redesenhado em vez de transformado |
| Skeleton universal | Fiel | `ShowSkeleton`: barras na geometria real de cada texto, forma e botão, com shimmer de 220 px. Na saída: fantasma some entre 43 % e 69 %, conteúdo sobe 7 px entre 48 % e 74 %. Sem atraso artificial: só aparece enquanto a requisição real não respondeu (com o túnel rápido costuma ser invisível). A evidência usa um probe DEBUG que o mantém por 1,4 s (`11-…png`) |
| Privacy Reveal | Parcial | Os valores voltam com fade; sem decode (não vai em dinheiro, por regra) |

### 7. Contas
| Item | Classificação | Nota |
|---|---|---|
| Tilt, Spotlight | Fiel | |
| Lift | Parcial | |
| Shared Highlight | N/A | O card de conta não abre uma página de detalhe |
| Tile Shuffle | Não implementada | |
| Live Preview | Parcial | A prévia no modal assenta com transição; não é um morph |
| Count | Fiel | |

### 8. Investimentos
| Item | Classificação | Nota |
|---|---|---|
| Organic Tab Morph, Continuous Track | Fiel | |
| Grid Stagger | Fiel | |
| Sparkline Path Reveal | N/A | A Carteira e a Watchlist não desenham sparklines nos dados atuais |
| Candlestick | N/A | Não há gráfico de candles |
| Chart Morph | Não implementada | |
| Allocation Morph | Parcial | O anel de alocação varre de 0 até o valor (SweepIn); não faz morph entre estados |
| Tile Shuffle, Icon Arrival, Signal Sweep | Não implementada | |
| Count | Fiel | |
| Orbit (Watchlist) | Fiel | Loop ambiente que para quando a página está oculta, a janela inativa ou o nível abaixo de Completo |

### 9. Transações
| Item | Classificação | Nota |
|---|---|---|
| Row Stagger | Fiel | Primeiras linhas; virtualização mantida |
| Insert Reveal | Parcial | A nova linha entra com fade e rise; sem abrir espaço antes |
| Collapse Exit | Parcial | As linhas se reposicionam depois de excluir; a linha removida não colapsa |
| Tile Shuffle, Icon Arrival, Accent Fill | Não implementada | |
| Count | Fiel | Totais |
| Success Morph | Fiel | No toast de sucesso, depois da resposta real |
| Undo | Não implementada | Não é seguro: a exclusão é imediata na API e não há endpoint de restauração (contrato não alterado) |

### 10. Recorrências
| Item | Classificação | Nota |
|---|---|---|
| Continuous Track (meses) | Fiel | Com decode do nome do mês |
| Selection Morph | Parcial | O destaque do dia desliza e assenta; sem deformação |
| Grid Stagger (mosaico do calendário) | Fiel | Diagonal |
| Event Reveal | Parcial | Fade + rise |
| Progress Tape, State Sequence | Não implementada | |
| Sheet Lift | Fiel | Modal "Nova recorrência" (`12-…png`) |

### 11. Login
| Item | Classificação | Nota |
|---|---|---|
| Type Wipe | Fiel | "Mais clareza. / Mais possibilidades.", por linha |
| Glyph Decode nos destaques | Fiel | Título do formulário ("Entre na sua conta." / "Crie sua conta.") |
| Campos em stagger | Fiel | 35 ms |
| Border Trace | Não implementada | |
| Success Morph | Fiel | |
| Split Curtain | Fiel | |
| Referências ambientes | Fiel | As ondas da arte são desenhadas por Path Reveal na 1ª carga |

### 12. Configurações
| Item | Classificação | Nota |
|---|---|---|
| Palette Dissolve | Não implementada | |
| Toggle Morph | Parcial | |
| Save Sync | Não implementada | |
| Border Trace | Não implementada | |
| Accordion | Não implementada | Seções abrem sem animação de altura |
| Success Morph | Fiel | No ícone de qualquer toast de sucesso (o mesmo SuccessMark) |

### 13. Modais
| Item | Classificação | Nota |
|---|---|---|
| Sheet Lift | Fiel | |
| Depth Stack | Não implementada | |
| Backdrop | Simplificada | Smoke nativo do ContentDialog |
| Campos em stagger | Fiel | 60 ms |
| Focus Glow | Simplificada | |
| Border Trace | Não implementada | |
| Validação | Fiel | A mensagem sobe e o rodapé faz Shake (0, −7, 6, −4, 2, 0 px em 360 ms; só em Completo) (`13-…png`) |
| Dropdown | Simplificada | Nativo |
| Checkbox Draw | Não implementada | |
| Toggle | Parcial | |
| Success, Save Sync | Fiel / Não implementada | O sucesso aparece no toast; não há Save Sync |
| Nunca bloquear a digitação | Fiel | Nenhum efeito tira o foco nem desabilita inputs |

### 14. Loading e feedback
| Item | Classificação | Nota |
|---|---|---|
| Skeleton | Fiel | |
| Orbit | Fiel | |
| Tape, Signal, State Sequence | Não implementada | |
| Success | Fiel | |
| Save Sync | Não implementada | |
| Toast Stack | Parcial | Um toast por vez, que se reassenta quando outro chega; não há pilha de até 3 |
| Undo | Não implementada | Ver Transações |
| Approval / Publish | N/A | Não há esses fluxos |
| Sem percentuais inventados, sem sucesso antes da resposta | Fiel | |

### 15–18. Preferência, performance, aceite
| Item | Classificação | Nota |
|---|---|---|
| Completo / Reduzido / Desativado | Fiel | Em Reduzido, todos os efeitos novos viram fades de 140 ms: sem decode, wipe, cortina, track, morph, tilt ou spotlight (`15-…png`, `16-…png`). Em Desativado, nada anima |
| Pausar loops quando ocultos | Fiel | Orbit, shimmer do skeleton (removido ao esconder), timers de decode, scramble e contadores |
| 60 FPS, sem vazamento, hitbox | Fiel | A maior parte roda no compositor. Os timers de 16 ms existem só durante o efeito e ficam numa lista viva até parar (sem coleta no meio). CPU ociosa em Debug, 1440×900: Visão geral ~1 %, Contas ~2,5 %, Carteira ~3,8 %, medidos logo após a entrada. O hitbox nunca muda (tilt e magnetic só no visual; o scramble trava a largura) |
| Documentação por animação | Fiel | Este arquivo, `spec.md` (seção da rodada 3) e `progress.md` |

## Como os efeitos de ponteiro foram validados

O Spotlight, o Tilt e o Magnetic dependem do ponteiro. Nenhuma entrada sintética de mouse ou teclado foi enviada ao sistema.
Num build **DEBUG**, `Controls/MotionProbe.cs` observa um arquivo indicado por `FINANCEAPP_MOTION_PROBE`, e o passo `probe:` da
ferramenta de captura escreve nele. O probe alimenta posições simuladas direto no PointerFx e no Magnetic, pela thread de UI do app. Ele também
dispara a cortina, o sucesso do login (só visual) e um toast de sucesso com o texto "Prévia de movimento (DEBUG): nenhum dado foi
alterado.". O probe não chama a API e não grava dados. O build Release não contém o probe.

## Fora de escopo nesta rodada (lista honesta do que ainda não existe)

Kinetic Underline, Digit Roll, Border Trace, Accent Fill, Icon Arrival, magnificação do dock, Checkbox Draw, Palette Dissolve,
Save Sync, Toast Stack de 3, Tile Shuffle, Chart Morph, Progress Tape, State Sequence, Signal Sweep, Depth Stack, Iris, Mosaic,
Diagonal, Type Takeover e Undo (este último bloqueado pelo contrato da API).
