# Foundations

Tokens are CSS custom properties defined in `apps/frontend/src/index.css`: light values on `:root`, dark values on `.dark` (the class the app already uses), and exposed to Tailwind through `@theme inline`. Where the current file has a variable with the same role, the token keeps that name, so the migration in #264 changes values, not names. New tokens are marked *new*. `color-scheme` is set with them (`light` on `:root`, `dark` on `.dark`), so native controls (the date picker button, scrollbars) are drawn for the theme in use.

Hex is the reference value; the `oklch()` value is the same colour, for `index.css`, which uses oklch. Each new token also gets a `--color-<name>` entry in `@theme inline`, so Tailwind classes such as `text-brand` or `bg-warning-soft` exist.

## Colour

### Surfaces and lines

Neutrals are zinc with a faint cool tint. Surfaces step up in lightness in dark mode and stay near white in light mode.

| Token | Role | Dark | Light |
|---|---|---|---|
| `--background` | App background, table header background | `#09090b` oklch(0.141 0.004 285.8) | `#f6f6f7` oklch(0.973 0 0) |
| `--sidebar` *new* | Sidebar background | `#0c0c0e` oklch(0.155 0.004 285.9) | `#fafafa` oklch(0.985 0 0) |
| `--card`, `--popover` | Cards, dialogs, menus, palette | `#111113` oklch(0.179 0.004 286.0) | `#ffffff` oklch(1 0 0) |
| `--muted`, `--secondary` | Sunken areas: segmented track, bar tracks, code blocks | `#18181b` oklch(0.210 0.006 285.9) | `#f4f4f5` oklch(0.967 0 0) |
| `--border` | Dividers, card and table lines (decorative) | `#232327` oklch(0.258 0.007 285.9) | `#e4e4e7` oklch(0.920 0.004 286.3) |
| `--border-strong` *new* | Outline of neutral buttons, chips, hover outlines (decorative; the fill also marks the control) | `#34343a` oklch(0.327 0.011 285.8) | `#d4d4d8` oklch(0.871 0.005 286.3) |
| `--input` | Boundary of inputs, switches, checkboxes: anything identified only by its outline | `#66666f` oklch(0.513 0.014 285.9) | `#8a8a93` oklch(0.636 0.013 286.0) |
| `--hover` *new* | Row and item hover | `rgb(255 255 255 / 4.5%)` | `rgb(0 0 0 / 3.5%)` |
| `--selection` *new* | Selected row (with a 2 px `--brand` bar on its left edge) | `--brand` at 10% | `--brand` at 8% |

### Text

| Token | Role | Dark | Light |
|---|---|---|---|
| `--foreground`, `--card-foreground`, `--popover-foreground`, `--secondary-foreground`, `--accent-foreground` | Primary text, values; the other four keep their names and take the same value | `#f4f4f5` oklch(0.967 0 0) | `#18181b` oklch(0.210 0.006 285.9) |
| `--muted-foreground` | Secondary text, labels, inactive navigation | `#a1a1aa` oklch(0.712 0.013 286.1) | `#52525b` oklch(0.442 0.015 285.8) |
| `--subtle-foreground` *new* | Meta text: timestamps, table headers, hints, shortcut keys | `#85858e` oklch(0.620 0.013 286.0) | `#6b6b74` oklch(0.531 0.014 285.9) |

### Accent and status

Teal is the one accent. It marks the active item, links, focus and the primary action. Status colours mean status and nothing else.

| Token | Role | Dark | Light |
|---|---|---|---|
| `--brand` *new* | Accent as text, icon, link, active nav icon and bar, focus ring | `#2dd4bf` oklch(0.785 0.133 181.9) | `#0f766e` oklch(0.511 0.086 186.4) |
| `--brand-soft` *new* | Accent tint behind selected chips, info recaps | `--brand` at 12% | `--brand` at 10% |
| `--brand-on-soft` *new* | Text and icons on `--brand-soft` | same as `--brand` | `#115e59` oklch(0.437 0.071 188.2) |
| `--primary` | Fill of the primary button | `#14b8a6` oklch(0.704 0.123 182.5) | `#0f766e` oklch(0.511 0.086 186.4) |
| `--primary-foreground` | Text on `--primary` | `#022c27` oklch(0.264 0.045 183.0) | `#ffffff` |
| `--ring` | Focus ring | same as `--brand` | same as `--brand` |
| `--success` *new* | OK, smooth, improved | `#4ade80` oklch(0.800 0.182 151.7) | `#15803d` oklch(0.527 0.137 150.1) |
| `--success-fill` *new* | Fill of a button in its success state (white text) | `#15803d` | `#15803d` |
| `--success-fill-foreground` *new* | Text and icons on `--success-fill` | `#ffffff` | `#ffffff` |
| `--warning` *new* | Needs attention, some friction, stale | `#fbbf24` oklch(0.837 0.164 84.4) | `#b45309` oklch(0.555 0.146 49.0) |
| `--destructive` | Error, hard going, critical, delete | `#f87171` oklch(0.711 0.166 22.2) | `#c81e1e` oklch(0.535 0.203 27.6) |
| `--success-soft`, `--warning-soft`, `--destructive-soft` *new* | Backgrounds of badges, banners, the status chip and the button Done and Failed states | the colour at 12% | the colour at 10% |
| `--success-on-soft` *new* | Text and icons on `--success-soft` | same as `--success` | `#166534` oklch(0.448 0.108 151.3) |
| `--warning-on-soft` *new* | Text and icons on `--warning-soft` | same as `--warning` | `#92400e` oklch(0.473 0.125 46.2) |
| `--destructive-on-soft` *new* | Text and icons on `--destructive-soft` | same as `--destructive` | `#991b1b` oklch(0.444 0.161 26.9) |

Soft fills use exactly these alphas. In light mode a status colour on its own soft fill measures only 4.0–4.5:1, so text and icons on a soft fill always use the matching `-on-soft` token, never the plain status colour.

The current `--accent` variable is shadcn's hover surface, not the brand colour; keep it for that role (same value as `--hover` on an opaque surface) and use `--brand` for the teal.

### Providers

Claude and Copilot each have a colour, used only as a small dot, a series colour or an icon tint, always next to the provider's name or in a legend. Never use a provider's logo. The Claude colour is close to `--warning`, so neither colour may carry its meaning alone: a warning always has its icon and text, and one chart never uses both colours as series.

| Token | Dark | Light |
|---|---|---|
| `--provider-claude` *new* | `#f59e0b` oklch(0.769 0.165 70.1) | `#c2680a` oklch(0.609 0.145 56.8) |
| `--provider-copilot` *new* | `#60a5fa` oklch(0.714 0.143 254.6) | `#2563eb` oklch(0.546 0.215 262.9) |

### Charts

| Token | Use | Dark | Light |
|---|---|---|---|
| `--chart-1` | First series, the user's own value | `#2dd4bf` | `#0d9488` |
| `--chart-2` | Copilot, or second series | `#60a5fa` | `#2563eb` |
| `--chart-3` | Claude, or third series | `#f59e0b` | `#c2680a` |
| `--chart-4` | Fourth series | `#a78bfa` | `#7c3aed` |
| `--chart-5` | "Other", baselines, medians | `#a1a1aa` | `#71717a` |
| `--chart-failed` | Failures, errors | `#f87171` | `#c81e1e` |
| `--chart-grid` *new* | Grid lines | `rgb(255 255 255 / 6%)` | `rgb(0 0 0 / 6%)` |

### Measured contrast

Minimum ratio against `--background`, `--card` and `--muted`, measured with the WCAG 2 formula. Text needs 4.5:1; UI boundaries and graphics need 3:1.

| Token | Needs | Dark | Light |
|---|---|---|---|
| `--foreground` | 4.5 | 16.1 | 16.1 |
| `--muted-foreground` | 4.5 | 6.9 | 7.0 |
| `--subtle-foreground` | 4.5 | 4.85 | 4.80 |
| `--brand` | 4.5 | 9.5 | 5.0 |
| `--success` | 4.5 | 10.2 | 4.6 |
| `--warning` | 4.5 | 10.6 | 4.6 |
| `--destructive` | 4.5 | 6.4 | 5.2 |
| `--primary-foreground` on `--primary` | 4.5 | 6.1 | 5.5 |
| white on `--success-fill` | 4.5 | 5.0 | 5.0 |
| `--input` | 3 | 3.1 | 3.1 |
| `--provider-claude` | 3 | 8.3 | 3.6 |
| `--provider-copilot` | 3 | 7.0 | 4.7 |
| `--chart-1` … `--chart-5` | 3 | ≥ 6.5 | ≥ 3.4 |

Text on a soft fill, measured over each of the three surfaces with the fill at its alpha (worst case):

| Pair | Needs | Dark | Light |
|---|---|---|---|
| `--success-on-soft` on `--success-soft` | 4.5 | 8.0 | 5.7 |
| `--warning-on-soft` on `--warning-soft` | 4.5 | 8.3 | 5.7 |
| `--destructive-on-soft` on `--destructive-soft` | 4.5 | 5.4 | 6.4 |
| `--brand-on-soft` on `--brand-soft` | 4.5 | 7.6 | 6.0 |

Indicators of a selected state (SC 1.4.11):

| Indicator | Against | Needs | Dark | Light |
|---|---|---|---|---|
| `--input` outline of the segmented thumb | `--muted` track | 3 | 3.1 | 3.1 |
| `--brand` bar of the active nav item and selected row | `--sidebar`, `--card` | 3 | ≥ 9.5 | ≥ 5.0 |

The design demo used lighter values for meta text, the light accent, light success and the Claude colour, which missed these ratios; the values above replace them. Any new colour pair is measured before use and added to these tables.

### Focus ring

`--ring` is `--brand`, drawn solid (never at partial opacity: the earlier `ring-ring/50` gave 2.1:1 in the light theme) as a 2 px outline with a 2 px gap. Contrast of `--ring` against the surface it sits on, computed from the tokens (WCAG relative luminance, overlays composited over their surface):

| Surface | Light | Dark |
|---|---|---|
| `--background` | 5.06 | 10.70 |
| `--card`, `--popover` | 5.47 | 10.14 |
| `--sidebar` | 5.24 | 10.52 |
| `--muted` | 4.97 | 9.54 |
| `--accent` (menu item highlight) | 4.94 | 9.41 |
| `--background` + `--hover` | 4.69 | 9.89 |
| `--card` + `--hover` | 5.07 | 9.18 |
| `--card` + `--selection` (selected row) | 4.90 | 8.59 |
| `--background` + `--selection` | 4.55 | 9.31 |

The lowest is 4.55:1 (light) and 8.59:1 (dark), above the 3:1 that SC 1.4.11 asks for. `focus-ring-contrast.test.ts` recomputes these from `index.css` and fails below 3:1.

## Typography

- **Families:** `"Inter Variable", ui-sans-serif, system-ui, "Segoe UI", sans-serif` for the interface, with tabular figures (`tnum`); `"JetBrains Mono Variable", ui-monospace, Consolas, monospace` for code, paths, commands, file names, ids and formulas. The family names are the ones that `@fontsource-variable/inter` and `@fontsource-variable/jetbrains-mono` register; both packages are bundled with the app (see the decision in the [README](README.md#status-and-open-decisions)).
- **Numbers:** always tabular (`font-variant-numeric: tabular-nums`) and right-aligned in tables.
- **Weights:** 400 body, 500 labels, buttons and emphasis, 600 headings and key values. No other weights.

| Style | Size (compact / comfortable) | Weight | Use |
|---|---|---|---|
| Page title | 18 px | 600, letter-spacing −0.01em | One per page, in the page header |
| Key value | 20–22 px | 600, letter-spacing −0.02em | KPI tiles, the main figure of a card |
| Body | 13 / 14 px | 400 | Default text, table cells |
| Card title | 13 px | 600 | Card headers |
| Secondary | 12 px | 400–500 | Table headers, small buttons, card subtitles, chips |
| Meta | 11–11.5 px | 400–500 | Badges, shortcut hints, timestamps, sidebar group labels |

Line height 1.45 for body text. Never go below 11 px.

**Code size.** Monospace text that people read as running content, the Application log (the message, the time, the file name and the entry dialog), follows the density scale through `--font-size-code`, which is `--font-size-base` minus 1.5 px: 11.5 px compact, 12.5 px comfortable. The offset keeps the compact look the same as before and makes the comfortable log one pixel larger, in step with the body. JetBrains Mono has a taller x-height than Inter, so it takes a smaller size than the body text to look equal. Short monospace labels (ids, version numbers, shortcut keys) stay at the fixed Meta sizes in the table above; they are labels, not text to read, and do not follow density.

## Spacing, density and size

The base unit is 4 px. Common steps: 4, 6, 8, 10, 12, 16, 20, 24.

| Measure | Compact (default) | Comfortable |
|---|---|---|
| Base font size | 13 px | 14 px |
| Table row height | 32 px | 40 px |
| Control height (button, input, segmented) | 28 px | 32 px |
| Small control height | 24 px | 24 px |

Every pointer target is at least 24 × 24 px (SC 2.5.8). A control that looks smaller, such as the switch, gets a larger hit area. Links inside a sentence are exempt.

Density is a user setting stored locally, applied as `data-density="compact"` or `"comfortable"` on the root element, which switches these variables.

Layout measures: page padding 16 px top, 20 px sides; maximum content width 1680 px; gap between cards 12 px; card padding 10–12 px; sidebar 224 px wide, 56 px collapsed; top bar 48 px high.

## Radii

| Token | Value | Use |
|---|---|---|
| `--radius-sm` | 6 px | Badges, small chips, segmented thumb |
| `--radius-md` | 8 px | Buttons, inputs, nav items, menu items |
| `--radius-lg` (`--radius`) | 10 px | Cards, banners |
| `--radius-xl` | 14 px | Dialogs, command palette |
| full | 9999 px | Filter chips, status dots |

These follow the scale the current `index.css` derives from `--radius: 0.625rem`.

## Elevation

The interface is flat: cards have a 1 px border and no shadow. Only floating layers get a shadow: menus, tooltips, toasts, dialogs and the command palette.

| Token | Dark | Light |
|---|---|---|
| `--shadow-overlay` *new* | `0 12px 32px rgb(0 0 0 / 50%), 0 2px 6px rgb(0 0 0 / 40%)` | `0 12px 32px rgb(0 0 0 / 12%), 0 2px 6px rgb(0 0 0 / 6%)` |

Overlays sit on a backdrop of `rgb(0 0 0 / 45%)`.

## Icons

Use `lucide-react` (already a dependency), at 16 px in controls and lists, 14 px inline with small text, 20 px in banners. Stroke width 2, colour `currentColor`. An icon next to a label is decorative (`aria-hidden`); an icon-only button needs an `aria-label` and a tooltip.

Concepts and the icon to use; check the exact export name in the installed `lucide-react` version.

| Concept | Icon |
|---|---|
| Home | `House` |
| Sessions | `ListTree` or `Rows3` |
| Trends | `ChartLine` (a neutral line, never an upward arrow: the page judges no direction) |
| Working style | `Fingerprint` |
| Recommendations | `Lightbulb` |
| Reports | a chart-file icon (`FileChartColumn`) |
| Repositories | `FolderGit2` |
| Harness | `Plug` |
| This machine | `Monitor` |
| Settings | `Settings` |
| Info about a metric | `Info` |
| Finding (note) | `NotebookPen` |
| Warning / critical | `TriangleAlert` / `OctagonAlert` |
| Locked (action refused) | `Lock` |
| Delete | `Trash2` |
| Working, loading | `LoaderCircle` (spinning) |
| Success | `CircleCheck` |
| Hook (the Trends card "Hook runs and failures") | `Webhook` |
| Provider | a coloured dot (`--provider-claude`, `--provider-copilot`), never a logo |

## Layout

- **Shell:** sidebar on the left, a thin top bar, content that fills the rest. Only the content area scrolls.
- **Grids:** CSS grid with 12 px gaps. Common splits: three equal columns on Home, 1.3 : 1 and 1.4 : 1 for a main card beside a side card, five KPI tiles in a row (three below 1200 px).
- **Breakpoints:** designed for 1280 px and wider. Below 900 px the sidebar collapses and secondary sidebar content hides; there is no mobile layout.
