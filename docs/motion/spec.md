# Motion spec — FinanceApp desktop

Reference: `compose_system_microanimations_v09.html` (COMPOSE.SYSTEM v0.9, found in the user's Downloads; not copied into the repo).
`compose_v09.html` was not found on this machine. Tokens live in `src/FinanceApp.Desktop/Controls/Motion.cs` (`MotionTokens`, `Motion`).

## Tokens

| Token | Value | Reference source |
|-------|-------|------------------|
| Ease (primary) | cubic-bezier(0.22, 1, 0.36, 1) | `--ease` |
| Settle | cubic-bezier(0.2, 0.8, 0.2, 1) | transforms .4–.6s |
| Pop | cubic-bezier(0.16, 1, 0.3, 1) | `pop .5s`, `slide .35s` |
| Micro | 170 ms | colour/border/background `.15–.2s` |
| Fast | 240 ms | `transform .2s`, `.25s` |
| Short | 380 ms | `.35–.45s` |
| Medium | 560 ms | `.55–.65s` |
| Long | 720 ms | `.7–.75s` |
| ReducedFade | 140 ms | opacity-only replacement |
| StaggerStep | 55 ms | — |

## Preference

`MotionPreference`: **Completo** (Full), **Reduzido** (Reduced), **Desativado** (Off). Stored in `%LOCALAPPDATA%\FinanceApp\motion.txt`.
Effective level = Off if the user chose Off; otherwise Reduced when Windows "Animation effects" is off; otherwise the user's choice.
Reduced: opacity fades of 140 ms, never translate/scale. Off: final state immediately.

## Animations

| Name | Component | Trigger | Duration | Easing | Start → end | Cancellation | Reduced / Off | Evidence |
|------|-----------|---------|----------|--------|-------------|--------------|---------------|----------|
| Page entrance | Every page (`Motion.Stagger`) | Page Loaded | Medium, step 55–70 ms | Ease | opacity 0, y+14–18 → 1, 0 | New navigation restarts it; frame transition suppressed | Fade 140 / none | `evidence/m1-page-entrance` (Contas via dock) |
| Login ↔ Cadastro | LoginPage | "Criar conta" / "Entrar" | Medium, step 60 | Ease | opacity 0, y+12 → 1, 0 | Next switch restarts | Fade / none | `evidence/m1-login-switch-full`, `-reduced` |
| Dock indicator | MainWindow dock | Navigation | Short | Ease (KeySpline) | x/width of previous item → new item | New Storyboard replaces running one | Jumps | Final state in `m1-page-entrance`; the 380 ms glide ends before the first capturable frame |
| Dock label reveal | Dock selected label | Navigation | Short | Ease | opacity 0, x−8 → 1, 0 | Restarts | Fade / none | pending |
| Dock arrival | Dock | Sign-in | Medium (delay 120) | Ease | y+24, opacity 0 → 0, 1 | — | Fade / none | pending |
| Carteira/Watchlist tab | InvestmentsPage | Tab click | Medium | Ease | organic tab x → new tab; panel x ±28, opacity 0 → 0, 1 | New Storyboard replaces running one | Panel fade / none | `evidence/m1-carteira-tab` (frame 1: tab between the two labels) |
| Search / modal pop | Busca global, menus | Open | Short | Pop | scale 0.96, opacity 0 → 1 | — | Fade / none | pending |
| Card hover lift | Account cards | Pointer enter/exit/cancel/capture lost | Fast | Settle | y 0 → −3 | Exit/cancel animate back | No movement | pending |
| Orbit signature | Investments | Loaded, window active | 9 s loop | linear | rotation | Stops when window inactive or level changes | Stopped | — |
| Toggle knob | ToggleSwitch (Configurações) | IsOn change | 240 ms | Ease (Spline key frames, KeySpline 0.22,1 0.36,1; knob colour via SplineColorKeyFrame) | knob x 0 → 22, track fade to pink | Next toggle reverses | `MotionStateManager`: instant switch | not capturable via UIA (toggle pattern resolves to the label) |
| Button hover | All Fa* buttons | Pointer over / out | Micro 170 ms | Ease (SplineDoubleKeyFrame KeySpline 0.22,1 0.36,1) | hover layer opacity 0 ↔ 1 | Reverses mid-way | Instant colour change | — (pointer-only; UIA cannot hover) |
| Button press / release | All Fa* buttons | Pressed / released | 80 ms in, 240 ms out | linear in, BackEase (amplitude 0.35) out | scale 1 → 0.97 → 1 with slight overshoot | Release reverses | Press scale applied instantly (3 %, kept as tactile feedback), no overshoot | — |
| Modal open | Every DialogFrame | Loaded | Medium, step 60 ms | Ease | value panel, form column(s), footer: opacity 0, y+12 → 1, 0 | Closing removes the dialog | Fade 140 / none | `evidence/m2-modal-open` (frame 1: value panel in, form column still fading) |
| Validation message | DialogFrame error line | Primary blocked by validation | Fast 240 ms | Ease | opacity 0, y+6 → 1, 0 | Replaced by next message | Fade / none | `evidence/m2-validation-error` (end state) |
| Metric count | Dashboard saldo, patrimônio investido, resultado; Carteira atual/aportado; Contas total; Transações entradas/saídas/resultado | Value change | Long 720 ms | Ease (evaluated per frame) | First reveal in the session: 0 → value. Afterwards: last value shown → new value. Unchanged value: no animation | Stops if the binding writes a newer value; masked values never animate nor update the memory | Final value at once | `m3-carteira-intro`, `m3-accounts-count`, `m3-revisit-no-recount` (revisits show the final value), `m3-dashboard-reduced` |
| Bar growth | Dashboard spend bar, Carteira capital bar | First data of the session | Long, delay 120 | Ease | scaleX 0 → 1 from the left edge | — | Fade 140 / none | same as above (frame 1: bars partly grown) |
| Line trace | Dashboard cash chart | First data of the session (when ≥ 2 points) | 1120 ms, delay 200 | Settle | inset clip opens left → right | — | Fade / none | not exercised: the account has 1 cash record (chart hidden) |
| Ring sweep | Carteira allocation donut | First data of the session | 920 ms | Ease | rotation −90° → 0°, opacity 0 → 1 | — | Fade / none | `m3-carteira-intro` (frame 1: ring mid-turn) |
| Calendar mosaic | Recorrências day grid | First build of each visit | Short, 22 ms per diagonal | Ease | opacity 0, y+8 → 1, 0 | Next month rebuilds | Fade / none | `evidence/m3-calendar-mosaic` |
| Row stagger | Transações list | First screenful of containers | Short, step 55 ms | Ease | opacity 0, y+10 → 1, 0 | Recycled containers do not replay | Fade / none | `evidence/m3-transactions-rows` |
| Grid stagger | Dashboard Bento cards (each card), Carteira and Watchlist asset rows | Page Loaded / first rows of the session | Medium, step 55 / 45 ms | Ease | opacity 0, y+18/10 → 1, 0 | New navigation restarts | Fade / none | `m3-revisit-no-recount` (cards mid-stagger) |
| Privacy reveal | Dashboard, Carteira, Contas, Recorrências figures | Hide/show values | Fast 240 ms | Ease | opacity 0.15 → 1 over the new text | Next toggle restarts | Fade 140 / none | — (the toggle is not reachable by UI Automation without changing the user's preference) |
| Continuous track | Recorrências grid | Previous/next month | Medium | Ease | grid x ±36, opacity → 0, 1 from the side of travel | Next click restarts | Fade / none | `evidence/m3-month-track` |
| Selection morph | Recorrências selected day | Day click | Short | Pop | scale 0.92 → 1 around the centre | Next selection | Fade / none | `evidence/m3-day-selection` |
| Event reveal | Recorrências day detail | Day change / data | Short, step 50 | Ease | eyebrow and items: opacity 0, y+10 → 1, 0 | Restarts | Fade / none | `m3-day-selection` |
| Live preview | Gerenciar cartão (Contas) preview card | Account/variant/image change | Fast | Pop | scale 0.98 → 1 | Restarts | Fade / none | — (dialog not exercised: opening it is harmless, but changing art would write the user's local card art) |
| Collapse / reposition | Transações rows | Item removed (confirmed delete) or filter | system RepositionThemeTransition | system | remaining rows slide into place | — | Not added below Completo | — (no delete performed: it would change real data) |
| Insert reveal | Transações rows | Container realised (first 12 indices, incl. a new row at the top) | Short, step 55 | Ease | opacity 0, y+10 → 1, 0 | Recycled containers do not replay | Fade / none | `m3-transactions-rows` |

| Toast arrival / exit | Global InfoBar (top right) | Show / auto-dismiss | Short in, Fast out; success and info leave after 4.5 s | Pop in, Settle out | from y−12, opacity 0 → 0, 1; exit fade + rise 8; a new message while open settles (scale 0.97 → 1) | New message restarts the timer; errors and warnings stay until closed | Fade / instant | — (no safe action triggers a toast without changing data; build and review only) |
| Watchlist orbit sway | InvestmentsPage Watchlist art | Watchlist visible, window active | 9 s, alternate, forever | SineEase | rotation −6° ↔ 6° on a bitmap-cached canvas | Stops on Carteira tab, window deactivated, page unloaded or level below Completo | Stopped | `evidence/m4-performance` (two frames 2 s apart differ only in the art) |

### Items from the brief not implemented (with reason)

| Item | Status | Reason |
|------|--------|--------|
| Dashboard Editorial Type Wipe | not implemented | Headings enter with their section (rise + fade). A per-glyph wipe needs a clip per TextBlock and conflicts with the compact-density font changes; deferred. |
| Dashboard Donut Sweep | not applicable | The dashboard has no donut in the Figma; the Carteira ring sweeps. |
| Dashboard Chart Morph on period change | not applicable | The month selector has only the current month (no other period loads). Figures that change go through Metric count. |
| Universal Skeleton | not implemented | The ViewModels keep the last data, so after the first load pages open with real content; on the very first load cards show their empty states for under a second. A geometry-matched skeleton per card is a new component; deferred. |
| Contas Perspective Tilt, Cursor Spotlight | not implemented | Pointer-only effects; they cannot be validated without synthetic mouse input, which the brief forbids. Cards keep the hover lift. |
| Contas Shared Highlight to details, Tile Shuffle | not applicable | There is no account details view and no sorting of cards. |
| Investimentos sparkline Path Reveal, Candlestick Reveal | not applicable | `LineChart`/`CandlestickChart` exist in Controls but no page in the Figma build uses them. |
| Investimentos Allocation Morph, Tile Shuffle, Icon Arrival, Signal Sweep | not applicable | No in-place allocation change, no sorting, no contextual action icons and no quote refresh action in the UI. |
| Transações Accent Fill on filters | not implemented | Filters are a menu and a combo (no chips); the selected state is a check mark. |
| Transações Success Morph, Undo Window | M4 / not applicable | Success feedback is handled in M4 (operational feedback). There is no safe undo in the API, so no undo window. |
| Recorrências Sheet Lift | covered | "Ver todas" opens a DialogFrame, which uses the modal open stagger (M2). |

## Round 3 — behavioural fidelity to the COMPOSE HTML (10/12)

The table rows above for Track, Tab glide, Type Wipe, Skeleton, Tilt/Spotlight and the "not implemented" list describe the M1–M4 state;
round 3 replaces them as follows. Per-item classification of the whole brief: `audit.md`. Evidence: `evidence/r3/`.

| Animation | Component | Trigger | Duration | Easing | Start → end | Cancellation | Reduced / Off | Evidence |
|-----------|-----------|---------|----------|--------|-------------|--------------|---------------|----------|
| Glyph Decode | `MotionFx.GlyphDecode`: page eyebrows (first reveal), login form title, Carteira eyebrow, Recorrências month | Page/mode/month change | 600–1000 ms, 42 ms steps | per-char threshold .16 + i/(n−1)·.67 | random kanji (grey, .58 em) → final glyphs | A new decode on the same text stops the old timer | Fade / none | r3/02, r3/05, r3/08 |
| Glyph Scramble | `MotionFx.Scramble` (attached) on secondary buttons | Pointer enter, keyboard focus | 16 × 37 ms | linear resolve left → right | 森月和空山光川風星水音 → label; width locked | Restarts only after finishing | None | r3/07 |
| Editorial Type Wipe | `MotionFx.TypeWipe` on page headlines, login art lines | Page entrance, mode change | 1100–1300 ms; line 2 delayed .13·d | (.22,1,.36,1), keyframes .15 → .60 | text y 120 % → 0 inside an InsetClip mask | Composition animation replaced on restart | Fade / none | r3/01, r3/08 |
| Split Curtain | `MotionFx.SplitCurtain` in FxLayer | Login success (after 320 ms success beat) | 820 ms: close .48, open .52 | Ease | ink/pink panes ∓110 % → 0 → ±110 %; page swap while covered | A new curtain replaces the running one | Swap only | r3/06, r3/09, r3/16 |
| Panel In | `MotionFx.PanelIn` | Tabs of Investimentos and Visão geral | 240 ms | Ease | x ±28 → 0 from the side of the tab, opacity 0 → 1; the content is swapped with the click | A new tab restarts it; clicks are never ignored | Fade / none | |
| Continuous Track | `MotionFx.TrackSwap` | Month prev/next | 820 ms | Ease | snapshot 0 → −dir·w, live host dir·w → 0 (InsetClip) | Second request ignored while running | Fade / none | r3/02, r3/05 |
| Shared Highlight | `MotionFx.SharedHighlight` | Visão geral › Ver recorrências | 820 ms: grow .47, leave .53 | Ease | pink tile from card rect (r 2) → window; label "RECORRÊNCIAS ↗"; tile y → −105 % | — | Plain navigation | r3/04 |
| Organic Tab Morph | `OrganicTabs.Morph` | Tab change | 260 ms (16 ms timer) | Ease; trailing edge delayed .22 | folder-tab shape stretches over both tabs, then contracts | Stopped on new change / Unloaded | Instant | r3/02 |
| Cursor Spotlight | `PointerFx` on AccountCard | Pointer move (mouse/pen) | opacity 300 ms | Ease | radial 170 px #57F34F99 → transparent at .8, follows pointer | Leave fades out | None | r3/03 |
| Perspective Tilt | `PointerFx` on AccountCard | Pointer move | 400 ms | (.2,.8,.2,1)-like settle | rotX (.5−y)·10°, rotY (x−.5)·14°, persp 900 | Leave returns to 0 | None | r3/03 |
| Magnetic | `MotionFx.Magnetic` on primary "+ Nova …" / Salvar | Pointer move | 250 ms follow, 400 ms return | Settle | translate (x−.5)·18, (y−.5)·14 (visual only) | Leave/cancel | None | r3/14 |
| Path Reveal | `MotionFx.DrawStroke`, `WaveLines.Reveal` | First reveal (saldo waves, login art, cash line) | 900–1100 ms, stagger 30–40 | (.2,.8,.2,1) | StrokeDashOffset = length → 0 | Dash cleared on completion | Visible at once | r3/01, r3/08 |
| Success Morph | `SuccessMark` in login button and success toast icon | IsBusy → real success | busy spin 1050 ms; pop 500 ms; tick 650 ms | Pop; (.25,.1,.25,1) | dash ring spinning → pink disc .86 → 1.07 → 1 + tick drawn | Busy false without success restores the button | Fade | r3/09, r3/10 |
| Skeleton | `MotionFx.ShowSkeleton/HideSkeleton` on Visão geral | First load while Overview is null | shimmer 1.15 s loop; exit 760 ms | linear; Ease | bars at each leaf's real rect → ghost out 43–69 %, content in 48–74 % with y 7 | Removed on data, error or Unloaded | Fade | r3/11 |
| Sheet Lift | `MotionFx.SheetLift` in DialogFrame | Modal open | 520 ms | Ease | y 106 %, scale .96 → 0, 1 | — | Fade | r3/12 |
| Grid Stagger | `MotionFx.GridStagger` | Page entrance | 900 ms, step 55 | Ease, 13 % → 57 % | opacity 0, y 22, scale .96 → 1 | — | Fade | r3/01 |
| Shake | `MotionFx.Shake` on dialog footer | Validation error | 360 ms | linear keyframes | x 0, −7, 6, −4, 2, 0 | — | None | r3/13 |

Metric count now runs on a 16 ms dispatcher timer (not `CompositionTarget.Rendering`, which pauses while the window is occluded and
left figures stuck mid-count, sometimes at "R$ 0,00"); a recount that interrupts another resumes from the shown value and always ends on
the exact text.
## Round 4 — micro-interactions and remaining transitions (11/12)

| Effect | Behaviour | Where |
|---|---|---|
| Accent Fill | pink fill scaleX 0→1 from the left, 600 ms (.2,.8,.2,1); label turns ink | `Hover="Fill"` (Carteira range chips) |
| Kinetic Underline | 4 px pink line scaleX from the left, 450 ms | `Hover="Underline"` (Settings index) |
| Border Trace | 3 px top line from the left, bottom from the right, 580 ms | `Hover="Border"` (Exportar); field focus |
| Focus Glow | 9 px ring #F34F99 at 15 %, fades with the trace | TextBox, PasswordBox, ComboBox |
| Icon Arrival | ↗ arrives from −19 px with fade, label shifts −7 | `Hover="Icon"` (Ver recorrências, Ver todas) |
| Checkbox Draw | tick stroked along its path, 320 ms | CheckBox style |
| Dropdown / Chevron | list unmasked top→bottom 380 ms, items 25 ms stagger; chevron 180°, 240 ms | ComboBox style |
| Tooltip Reveal | fade, y 6→0, scale .96→1 from bottom centre, 240 ms | ToolTip style |
| Dock magnification | icon scale ≤1.3, lift ≤6 px, cosine falloff over 130 px | dock |
| Soft Dissolve | out d·.48 (fade, y −18, blur by 8 offset copies), in d·.52 (fade, y 18→0); d = 640 | dock navigation |
| Palette Dissolve | snapshot of the old state fades out over the new, 620 ms | privacy mode (Ctrl+H) |
| Digit Roll | old value out above, new in from below inside a mask (reverse when decreasing) | pending count, history caption |
| Tile Shuffle | FLIP from old to new positions | account strip |
| Toast Stack | newest on top, y 12→0 in 350 ms (.16,1,.3,1), FLIP for the rest, max 3, auto-dismiss 5.6 s (not errors) | `InfoBarService` |
| Save Sync | Não salvo (#C99451 dot) / Salvando… (dot breathes 700 ms) / Salvo (#CE3177 dot, pink badge) after the API accepts | Settings |
| Toggle Morph | knob 1.4 × .86 mid-travel, back to round on arrival | ToggleSwitch template |

At Reduzido every item above becomes a 140 ms fade (or no motion); at Desativado nothing animates.