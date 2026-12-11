# Motion brief (summary)

Source: leo's motion brief (sections 1–18), the round-3 verdict of 10/12/2026 and the reference file
`compose_system_microanimations_v09.html` (not in the repo). This summary is the checklist used by `audit.md`.

**Round-3 verdict (leo):** the visual work is approved; the motion was judged well below the request. Fades, basic slides,
opacity and native WinUI effects are not acceptable substitutes. The goal is behavioural fidelity to the HTML (read its JS and CSS),
not aesthetic inspiration. The following are mandatory: Glyph Decode (transient Japanese characters resolving into the final text), Glyph Scramble, Editorial Type
Wipe with real typographic masks, Split Curtain, Continuous Track, Shared Highlight, Organic Tab Morph, Cursor Spotlight,
Perspective Tilt, Path Reveal and Success Morph. Do not redesign pages. Validate in the running app with dynamic evidence.

1. **Tokens.** Instant 60–100, Micro 120–180, Standard 200–300, Spatial 280–400, Cinematic 450–650, Data 400–900, Stagger 25–60 ms.
   The curve is (.22,1,.36,1). Every animation must cancel, interrupt and reverse cleanly.
2. **Page transitions.** Soft Dissolve, Continuous Track, Sheet Lift, Shared Highlight, and Split Curtain after auth. Also evaluate
   Depth Stack, Iris, Mosaic, Diagonal and Type Takeover.
3. **Typography.** Glyph Decode, Type Wipe, Scramble, Kinetic Underline, Metric Count, Digit Roll. Never decode money, inputs,
   errors or long text.
4. **Dock.** Indicator, hover lift, magnification, Icon Arrival, label reveal, Press Compression, tooltips.
5. **Microinteractions.** Lift, Accent Fill, Underline, Border Trace, Spotlight, Magnetic, Tilt, Scramble, Icon Arrival, Press,
   Focus Glow, Toggle Morph, Checkbox Draw, Chevron Rotation, Tooltip Reveal.
6. **Visão geral.** Type Wipe header, Grid Stagger, Metric Count, Path Reveal, Donut Sweep, Bar Growth, Chart Morph, a universal
   Skeleton with the real geometry (no artificial delay), Privacy Reveal.
7. **Contas.** Tilt, Spotlight, Lift, Shared Highlight, Tile Shuffle, Live Preview, Count.
8. **Investimentos.** Organic Tab Morph, Continuous Track, Grid Stagger, sparkline Path Reveal, Candlestick, Chart Morph,
   Allocation Morph, Tile Shuffle, Icon Arrival, Signal Sweep, Count.
9. **Transações.** Row Stagger, Insert Reveal, Collapse Exit, Tile Shuffle, Icon Arrival, Accent Fill, Count, Success Morph.
   Undo only if it is safe. Keep virtualization.
10. **Recorrências.** Continuous Track for months, Selection Morph, Grid Stagger, Event Reveal, Progress Tape, State Sequence,
    Sheet Lift.
11. **Login.** Type Wipe, Glyph Decode on highlights, staggered fields, Border Trace, Success Morph, Split Curtain. Evaluate the
    ambient references.
12. **Configurações.** Palette Dissolve, Toggle Morph, Save Sync, Border Trace, Accordion, Success Morph.
13. **Modals.** Sheet Lift or Depth Stack, backdrop, staggered fields, Focus Glow, Border Trace, validation, Shake, Dropdown,
    Checkbox Draw, Toggle, Success, Save Sync. Never block typing.
14. **Loading and feedback.** Skeleton, Orbit, Tape, Signal, State Sequence, Success, Save Sync, Toast Stack, Undo.
    Approval/Publish only for real steps. No invented percentages, and no success shown before the real response.
15. **Preference.** Completo / Reduzido / Desativado. Pause loops when hidden.
16. **Performance.** 60 FPS, no leaks or orphan timers, no hitbox changes.
17–18. **Acceptance.** Document every animation: name, component, trigger, duration, easing, start/end, cancellation, reduced
    behaviour and evidence. Static screenshots are not enough. Do not declare an animation implemented just because a method with its name
    exists. Finish with a Release build, a startup test, docs and the launcher.
