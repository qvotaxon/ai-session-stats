---
applyTo: "apps/frontend/**,docs/design-system/**"
---

# Design system

These rules apply to every change to the interface, for people and for every AI agent, and need no plugin. The design system itself is in `docs/design-system/`; where a plugin skill or a generic UI habit says something else, the design system wins.

## Before you start

- Read `docs/design-system/README.md`, then the files it names for your task: `foundations.md` for colours, type, spacing and icons; `components.md` before you add or change a component; `patterns.md` for navigation, metrics, warnings, destructive actions and charts; `motion.md` before you animate anything; `writing.md` for any text a user reads.
- Check `apps/frontend/src/components/ui` for an existing component or variant before you build one.

## While you build

- Use tokens through the Tailwind theme classes (`bg-card`, `text-muted-foreground`, `border-input`, `text-brand`). Never a raw colour value, and never a size, radius, shadow or duration outside the scales in `foundations.md` and `motion.md`.
- Support both themes (`.dark` class) and both densities (`data-density`). Check every change in dark and light, compact and comfortable.
- Text colour tokens meet WCAG AA 4.5:1 and UI boundaries 3:1 on the surfaces `foundations.md` lists. Text and icons on a soft fill use the `-on-soft` tokens. A selected or active state has a 3:1 indicator and a second signal besides colour. A new colour combination is measured before use and its ratio written down.
- Every interactive element is reachable by keyboard and shows the focus ring; icon-only buttons have an `aria-label` and a tooltip; no meaning by colour alone. A single-key shortcut is active only while its component has focus, or falls under the "Single-key shortcuts" setting ("Keyboard" in `patterns.md`).
- Every animation is off under `prefers-reduced-motion: reduce`.
- Metrics show their unit, basis and sample size, and "too little data" below the minimum in `docs/metrics.md` ("Honest metrics" in `patterns.md`). That file comes with #68 and #251; until a metric is defined there, show its value with unit and sample size only, without a comparison, colour or label.
- Destructive actions confirm inline with the consequence, and the API refuses what must never happen ("Destructive actions" in `patterns.md`).
- No request to a third-party host at runtime: fonts, icons, scripts and styles are bundled. Adding a package (fonts, icons, a component library) needs the owner's approval first, as `AGENTS.md` says.
- A pull request that changes the UI includes screenshots, added by the agent itself, in light and dark always, and in compact and comfortable when sizes, spacing or controls change, as "Screenshots for UI changes" in `AGENTS.md` says.
- Examples, fixtures and screenshots use made-up data, never a real repository, client, employer, person or local path.

## When the design system does not cover it

Extend `docs/design-system/` in the same pull request: add the token, component variant or pattern with its reason. A deliberate deviation needs the owner's agreement in the issue or pull request and is then written down there. Never leave a one-off rule only in a page.
