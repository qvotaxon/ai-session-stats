# Session Insights design system

This is the design system of the Session Insights dashboard: the rules, tokens, components and patterns that every page follows. It describes the redesign of the developer-insights epic (#247). The frontend implements it in #264; until a page is migrated, the current UI may still differ.

Read it before you design, build or review anything a user sees: a page, a component, a chart, a state, a label or an error message.

## Files

| File | What it covers |
|---|---|
| [foundations.md](foundations.md) | Colour tokens (dark and light, with contrast values), typography, spacing, density, radii, elevation, icons, layout |
| [components.md](components.md) | Each component, its variants and states, and the file in `apps/frontend/src/components/ui` it maps to |
| [patterns.md](patterns.md) | App shell and navigation, page anatomy, master-detail, honest metrics, status and warnings, destructive actions, gated features, data visualisation, keyboard |
| [motion.md](motion.md) | Durations, easing, the animations we use, and reduced motion |
| [writing.md](writing.md) | Voice, labels, numbers, units, dates and error messages |

## Principles

1. **An instrument panel, not a marketing page.** Calm and precise. Numbers first, chrome quiet. Colour carries meaning; it is never decoration.
2. **Dense, but readable.** Desktop first, from 1280 px wide. Compact density by default, comfortable on request. More on screen beats more whitespace, as long as text stays legible and targets stay usable.
3. **Metrics never lie.** Every number has a unit and, where it is a comparison, a sample size. Below the minimum sample a metric says "too little data" instead of showing a colour. Comparisons are against the user's own baseline. See [patterns.md](patterns.md#honest-metrics).
4. **Explain every metric.** Each metric has an info button. Its dialog starts from what the figure is for (what you can use it to do), then what its terms mean, what the data does and does not count, and how to read it; how it is calculated is one click further, and a fixed line states where the figures are calculated and that Session Insights does not send them anywhere.
5. **Come to the user only when it matters.** System status (disk space, licence, consent) stays out of sight while it is fine and appears, with text, when it is not.
6. **Never surprise with a destructive action.** Confirm inline with the exact consequence, say when it cannot be undone, and refuse in the API what must never happen.
7. **Nothing is loaded from elsewhere.** The app makes no request to a third-party host for fonts, icons, scripts or analytics. This follows from the hard rules in `AGENTS.md` and ADR-0017.
8. **Accessible by default.** WCAG 2.2 AA: contrast, keyboard access, visible focus, no meaning by colour alone, and reduced motion respected.

## How to use it

- Use tokens, never raw colour values. In Tailwind that means the theme classes (`bg-card`, `text-muted-foreground`, `border-border`) that `apps/frontend/src/index.css` maps to the tokens in [foundations.md](foundations.md).
- Build from the components in `apps/frontend/src/components/ui`. Add a variant there before you style a one-off in a page.
- If the design system does not cover what you need, extend it in the same pull request: add the token, component or pattern here with its reason. Do not invent a local rule in a page.
- A deliberate deviation needs the owner's agreement in the issue or pull request, and the deviation is then written down here.

## Status and open decisions

- **Implementation:** not yet migrated. #264 replaces the current tokens (indigo primary) with the ones in [foundations.md](foundations.md) and builds the pages.
- **Fonts (decided):** Inter and JetBrains Mono are bundled with the app through the packages `@fontsource-variable/inter` and `@fontsource-variable/jetbrains-mono`, as the owner decided in [#357](https://github.com/qvotaxon/ai-session-stats/issues/357#issuecomment-7550326509); package approval covers these two only. They are never loaded from Google Fonts or another CDN, because that sends the user's IP address to a third party (LG München I, judgment of 20 January 2022, 3 O 17493/20). #264 adds the packages and lists both fonts under the SIL Open Font License 1.1 in `THIRD-PARTY-NOTICES.md`, because the build ships only the `.woff2` files and not the packages' licence files.
- **Icons:** the design demo used another icon set; the product uses `lucide-react`, which is already a dependency. [foundations.md](foundations.md#icons) maps the concepts.
- **Charts:** use Recharts through `components/ui/chart.tsx`, which is already a dependency.
