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
Not started (the preference itself exists since M1; the Configurações control comes in M4).
