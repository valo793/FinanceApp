# Motion — progress

Branch `ui/figma-fidelity` (local). Spec and tokens: `docs/motion/spec.md`.

## M1 — infrastructure, shell, dock, page transitions

- `Motion.cs`: COMPOSE tokens (ease, settle, pop; Micro…Long), `MotionPreference` (Completo / Reduzido / Desativado) persisted locally,
  effective level capped by the Windows animation setting, `LevelChanged` event, Storyboard helper with the same curve (`EasedTo`).
- Every primitive (EnterFromBelow, PopIn, SlideIn, Stagger, hover lift) implements Reduced as a 140 ms fade without movement, Off as no animation.
- `EditorialMotion`, `HoverMotion`, `OrbitSignature`, `MainWindow` and the Carteira tabs now read the shared level instead of `UISettings` directly.
- Navigation: frame entrance transition removed (it doubled the pages' own stagger with another curve).
- Dock: indicator glides on the COMPOSE ease (Short); selected label slides in.
- Carteira/Watchlist: organic tab glides (Medium) and the panel slides in from the side it comes from.

Status: Implementado · Compilado · Executado (signed-out). Validated in the app: Login ↔ Cadastro, Full and Reduced (frame captures in
`evidence/`, ~190 ms between frames: the capture tool cannot record faster). After the user signed in again (10/12): Carteira tab and page entrance validated with
frame captures (`evidence/m1-carteira-tab`, `evidence/m1-page-entrance`). The dock indicator glide (380 ms) finishes before the first frame
the capture tool can take; its end state is verified.

### Blocker found during M1

`ApiClient.TryRestoreSessionAsync` deletes the stored session on *any* failure, including a network error. The staging tunnel was down
while the app was launched for a capture, so the trusted-device session was erased. Fixed with the user's approval in de1ffc6 (only a 401/403/400 from the server clears it).

## M2 — typography, shared controls, modals, microinteractions

- `MotionStateManager` (custom VisualStateManager) on the Fa button and toggle templates: transitions only at level Completo.
- Buttons: hover 170 ms ease-out; release after press settles with a slight overshoot (240 ms).
- Toggle: custom template (Figma 09) with gliding knob.
- Modals: value panel, form columns and footer enter staggered (60 ms); inline validation message rises in.
- Typography: page and modal headings enter with their section (rise + fade); hero number motion is part of M3 (dashboard).

Status: Implementado · Compilado · Executado · validated with frame captures for modal open and validation (1440).
Hover and toggle cannot be driven through UI Automation without synthetic input; they are verified by build and code review only.

## M3 — dashboard, charts, accounts, investments, transactions, recurrences

- New primitives in `Motion`: `CountUp`, `GrowFromLeft`, `TraceIn`, `SweepIn`, `EaseValue` (the bezier evaluated in code).
- Dashboard: saldo counts up, spend bar grows, cash line traced (when it has ≥ 2 points). Replays on every visit (cached pages reset on Unloaded).
- Carteira: patrimônio counts up, capital bar grows, allocation ring sweeps in.
- Recorrências: calendar cells arrive as a diagonal mosaic. Transações: first rows stagger in; system ListView transitions removed (they ignored the motion level).
- Hover and toggle now use Spline key frames with the exact COMPOSE curve (coordinator note).

Status: Implementado · Compilado · Executado · validated with frame captures at 1440 in Completo, and Reduzido for the dashboard (final values at once).
Not exercised: cash line trace (current data has one record).

### M3 gaps (coordinator review, 10/12)

- Counters no longer restart from zero on every visit: per figure, the last value shown in the session is remembered.
  First reveal counts from 0, later changes interpolate from the last value, an unchanged value does not animate
  (`evidence/m3-revisit-no-recount`). Bars, ring and line play once per session.
- Added: grid stagger per card, privacy reveal, Contas metric count and live preview settle, Transações totals count and
  reposition after delete, Recorrências continuous month track, selection morph and event reveal.
- Every remaining item of the brief is listed in `spec.md` as not applicable or not implemented, with the reason.

## M4 — operational feedback, preference UI, performance, final validation

- **Preference UI**: Configurações › 01 / Aparência › **Movimento** (Completo / Reduzido / Desativado). Device setting,
  applied and stored at once (`motion.txt`), not part of "Salvar alterações". When Windows animation effects are off,
  a note says the app uses Reduzido. Validated through UI Automation: choosing Reduzido wrote the file and the next page
  (Contas) opened with final values and no movement (`evidence/m4-preference`). The user's preference file was removed
  afterwards (default Completo).
- **Operational feedback**: the global toast drops in on the Pop curve, re-settles when a new message replaces it, and
  success/info leave by themselves after 4.5 s (errors/warnings stay). Not triggered in the app: every action that shows a
  toast changes real data.
- **Performance** (Debug build, 1440×900, 5 s samples of process CPU):
  - Visão geral idle: 0.0 % of one core.
  - Carteira idle: was 16.2 % (Watchlist orbit loop kept running while hidden) → 1.6 % after gating the loop.
  - Watchlist idle with the orbit swaying: 13.1 % → 0.0 % after caching the art as a bitmap.
  - Count-up uses `CompositionTarget.Rendering` only while a figure changes (unsubscribes at the end); every other
    animation runs on the compositor (Composition or independent Storyboards).
- **Capture tool**: `select:` step (SelectionItemPattern) added; `expand:` prefers the element that can expand.
- **Final validation**: build republished to rtifacts\desktop-staging\win-x64 (10/12 20:22). The 51 static captures in
  docs/design/validation/after (17 screens/modals × 1280/1440/1920) were retaken from the published build with the motion level
  temporarily set to Desativado, so figures show final values instead of a frame mid count; motion itself is evidenced
  in docs/motion/evidence. The user's motion preference was restored (default) and the session kept.

## Round 3 — fidelity to compose_system_microanimations_v09.html

leo's review: M1–M4 relied on fades, slides and native effects. This round re-read the HTML's JS/CSS and rebuilt the effects with the
same algorithms (`Controls/MotionFx.cs`, `PointerFx.cs`, `SuccessMark.cs`; FxLayer overlay in MainWindow).

- Audit of every item in the brief, before → after: `audit.md`. All 11 mandatory effects are now classified **Fiel**; the rest are classified honestly
  (partial, simplified, not implemented or N/A, with reasons).
- Capture tool: `burst:name:count[:ms]` records ~12–20 ms/frame in memory and writes an 8-frame filmstrip; `probe:<cmd>` drives the
  DEBUG-only `MotionProbe` (simulated pointer for Spotlight/Tilt/Magnetic, curtain, login success beat, a DEBUG-labelled toast). No OS input, no API
  calls, no data written; not compiled into Release.
- Fixes found while validating: metric counters could freeze mid-count (render tick paused while occluded, and interrupted recounts);
  the toast success mark was never placed (call missing); the login Success Morph was hidden by the curtain (320 ms beat added).
- Validated in the running app (Debug, 1440×900, signed in and signed out), Completo and Reduzido: `evidence/r3/`.
- Idle CPU (Debug, 1440×900): Visão geral ~1 %, Contas ~2.5 %, Carteira ~3.8 % of one core, no growth over time.
- `motion.txt` was set to Reduced only during the Reduzido capture and removed afterwards (default Completo).
## Round 4 — remaining audit items (11/12)

- Done: Kinetic Underline, Accent Fill, Border Trace, Icon Arrival, Focus Glow, Checkbox Draw, Dropdown + Chevron, Tooltip Reveal,
  dock magnification, Soft Dissolve (dock pages), Palette Dissolve (privacy mode), Digit Roll, Tile Shuffle (FLIP), Toast Stack (3),
  Save Sync (Settings), Toggle Morph, Event Reveal (mosaicIn). Code: `Controls/MicroFx.cs`, `Services/InfoBarService.cs`, `SettingsPage`.
- Evaluated, not applied (reasons in `audit.md`): Chart Morph, Accordion, Progress Tape, Signal Sweep, State Sequence, Depth Stack, Iris,
  Mosaic, Diagonal, Type Takeover. Undo stays out (API contract).
- Fixed during validation: Magnetic `StopAnimation` crash on page unload; ComboBox chevron rotation crash (E_ACCESSDENIED).
- Capture tool: bursts now composite popup windows (dropdown lists, tooltips).
- Evidence: `evidence/r4/` (Completo strips and crops, `reduzido-*` for Reduced).

## Round 5 — analytics screens (12/12)

- Charts draw once when first shown, then morph from the old scale to the new one on a toggle or a filter. No ambient loop.
- `MotionFx.TrackSwap` takes the page's `ScrollViewer`: it returns the page to the top, and the leaving panel stays between the tabs
  and the dock. Before, it covered the tab labels when the header grew, and the top bar when the page was scrolled.
- Reduzido fades only. Desativado shows the final state in the first captured frame.
- `probe:hittest` with a detail dialog open: every button is the topmost target.
- Evidence: `evidence/analytics/`.
