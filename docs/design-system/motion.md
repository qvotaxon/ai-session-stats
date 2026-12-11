# Motion

Motion explains a change of state; it never decorates. It is short, it starts fast and settles softly, and it is switched off entirely when the user prefers reduced motion.

## Easing and durations

- **Easing:** `cubic-bezier(.2, .8, .2, 1)` for anything that moves or resizes (token `--ease`, *new*). Plain `ease` or `ease-out` for colour and opacity.
- **Durations:**

| Duration | Use |
|---|---|
| 120 ms | Hover colour, row hover, button press |
| 150–180 ms | Overlay and backdrop fade, palette and dialog scale-in, tooltip |
| 220–250 ms | Sliding indicators (nav pill, segmented thumb, tab underline), sidebar collapse |
| 300–350 ms | Row leaving a list, error shake |
| 600–700 ms | Chart bars and lines drawing in, success pulse |
| 1.3 s loop | Skeleton shimmer |

Nothing that blocks the user lasts longer than 250 ms.

## The animations we use

| Animation | Where | How |
|---|---|---|
| Page enter | A page's content after navigation | Fade in and rise 5 px, 200 ms |
| Sliding indicator | Active nav item, segmented thumb, tab underline | Translate and resize to the new target |
| Panel slide-in | The detail panel of a master-detail page (Sessions) | Slide 16 px from the right while fading in, 220 ms, `--ease`; `transform` and `opacity` only. The class `si-panel-in` is left off under reduced motion |
| Button press | Every button | Scale to 0.965 while pressed |
| Busy → done | Buttons that run a task | Spinner, then a check that draws itself (stroke-dashoffset) with one soft pulse in `--success` |
| Error shake | A button or field whose action failed | ±3 px horizontally, twice, 350 ms |
| Count-up | Key values when their page or tile mounts (Home plays it on every visit, so it does not play on a refresh of the data) | From 0 to the value in about 600 ms; a later change of the value shows at once |
| Draw-in | Charts on first render | Bars grow from the axis, lines draw along their path |
| Row exit | A row removed by an action | Fade out and slide 8 px right, then the list closes the gap |
| New item | A row or item that just arrived | Its background fades from `--brand-soft` to transparent |
| Theme switch | Light/dark toggle | A cross-fade through the View Transitions API where supported |
| Live state | "Waiting on you" indicator | A slow pulse in `--warning`: two cycles of 1.8 s, then a static indicator (SC 2.2.2). Only loaders loop without end |

Use the keyframes from `tw-animate-css` (already a dependency) where one fits, and add the rest once in `index.css`, not per component.

## Reduced motion

Under `prefers-reduced-motion: reduce` all animations and transitions are off: states change instantly, counts show their final value, charts appear drawn, and the theme switches without a cross-fade. Busy and done states still show, as static icons and text. Test every new animation with the setting on.
