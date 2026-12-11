# Clipping audit — animated elements vs. their containers (11/12)

leo's report: some animations look "boxed in". Their containers were never laid out to give the effects room. This audit lists every animated element, what clips it, and the fix. The rule is to give the effect room, never to shrink it to nothing. The one exception is the dock shadow, which leo asked to make small (≤ ~5 px past the edge).

Captures are at 1280×720, 1440×900 and 1920×1080 (Debug build, UIA + DEBUG probe only). Crops are in `evidence/clipping/`.

| Element | What clipped it | Fix | Evidence |
|---|---|---|---|
| Dock shadow | The shadow was a `LayerVisual` + `DropShadow`, and a LayerVisual clips its shadow to its own bounds, which were the dock's size. Result: a flat cut below the dock. Enlarging the layer only turned it into a dark rectangle. | `SpriteVisual` + `DropShadow` with `Mask` = the dock's rounded shape (through `CompositionVisualSurface`). It is not bounds-clipped and follows the 30 px corners. Values: blur 5, offset y 1.5, opacity .45. It reaches ~5 px past the edge. | `dock-shadow-before-1440.png`, `dock-shadow-after-1440.png`, `dock-shadow-after-zoom4x.png` |
| Magnetic buttons (header primary actions) | Pull of ±9 × ±7 px: the button visibly left its slot and ran into the edge of its group. | Pull reduced to ±3 × ±2 px (`MotionFx.MagnetX/Y`), 320 ms settle. Nothing clips at that range. | `magnet-after-zoom3x.png` |
| Account cards (tilt + spotlight + 3 px hover lift) | `CardScroller` (horizontal ScrollViewer) clips to its viewport: the lifted and tilted card lost its top edge and corners. | The scroller extends 12 px past the row on every side (`Margin=-12`), and the strip pads it back (`Padding=12`), so the visual position is unchanged. `SizeCards` subtracts that padding. | `account-card-tilt-after-1280.png` |
| "Transição de páginas" selector | It was not the effect that clipped. A second row in the Aparência card exceeded the star-sized row (178*), so only the top of the field showed. | It is now the 4th column of the same grid (same width and height rules as Tema / Modo / Movimento). The longer explanation is in the tooltip. | `appearance-before-1440.png`, `appearance-after-1280/1440/1920.png` |
| Dock icon magnification | — | Since af3f800 the icon is rasterised at 1.22× and rests scaled down. Its 22 px layout box is unchanged and there is no parent clip in `DockItems`. | `../r5/dock-hover-zoom.png` |
| Page transitions | — | Overlays live in the page's own grid cell under the chrome, with a clip equal to the page. That is intended: the top bar and the dock stay sharp. | `../r5/*-strip.png` |
| Tabs morph (Carteira/Watchlist) | — | Fixed in 2b51464 (strip 55 px, `Margin=0,-3,0,-1`): the top is no longer eaten. | `../r4-fix/` |
| Field trace (focus outline) | — | It draws inside the field's own bounds (uniform stroke since 2b51464). | `../r4-fix/` |
| Toasts | `ToastHost` is an unclipped StackPanel. | No change. At 1920 the stack sits over the header actions (Salvar alterações) while it is shown. It is not clipped, but it overlaps; noted for the design. | — |
| Hover fills / underline / border (MicroFx.Hover) | They draw inside the control's own template. | No change. | — |
| Glyph Decode on titles | `NoWrap` while running. Titles are ≤ 48 characters, and kanji are drawn at .58 em, so the line keeps its width. | It now runs on every page's title and eyebrow (replaces the Type Wipe rise). It was removed from the 6 buttons that scrambled on hover. | `title-decode-strip-1440.png` |

Not covered: Windows display scaling of 125 % / 150 % (it needs a system setting change).
