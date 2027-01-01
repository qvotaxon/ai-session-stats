# Patterns

## App shell and navigation

The sidebar is grouped by who the insight is for:

| Group | Pages | Question it answers |
|---|---|---|
| You | Home, Sessions, Trends, Working style, Recommendations, Reports | How do I work with AI agents, and how can I work better? |
| Repositories | Overview, and a detail page per repository | Where does a repository get in the way of the agent? |
| Harness | To be designed | How does the shared agent configuration perform? |
| System (bottom) | This machine, Settings | What does the app and the agents' work leave on this machine, and how is the app set up? |

Rules:

- **No orphan routes.** Every page has a sidebar item, or a parent that has one. A detail page highlights its parent in the sidebar and shows a breadcrumb ("Repositories / name"). The top bar may link to a page, but it is never the only way there.
- **The top bar is for context and system status,** not navigation: the page title or breadcrumb, a time range where the page uses one, the search and command palette, density and theme toggles, the shortcut help, and the status chip when a system status needs attention.
- **Pages keep their state.** Going back restores the previous page's filters, selection and scroll position. The URL holds the route and, where useful, the selection, so a link (for example from a Windows notification) opens the right view.

### How the shell is built (#364)

- **Only existing pages get a sidebar item and a go-to key.** A group with no page yet (Repositories) is left out until its issue lands, so there are no dead links. Today the go-to keys are G then H (Home), S (Sessions), T (Trends) and `,` (Settings). Evolve and Harness have no go-to key until the table below assigns one.
- **Evolve sits under You** until #262 decides its place. The existing Harness page sits under Harness.
- **Child pages.** Changelog and Application log are children of Settings: reached from the Settings page and the command palette, shown with a "Settings / Changelog" breadcrumb, with Settings highlighted. They are not sidebar items.
- **Local choices** are stored in `localStorage`: `si-theme`, `si-density`, `si-sidebar` (collapsed or expanded) and `si-single-key-shortcuts` (on or off). Below 900 px wide the sidebar shows icons only, whatever is stored.
- **What's new key.** `si-whats-new-seen` holds the last app version whose what's-new dialog was handled, as a plain version number such as `1.9.0` and nothing else (#480). It is written when the dialog opens, and when there is nothing to show for the installed version: a first load with nothing stored, a release without user-facing changes, a downgrade, or the Changelog page in view. It is never written for a preview or source build, or when the installed version is not the newest entry of the bundled changelog, and a value that is not a plain version counts as missing. A stored version that the bundled changelog does not contain means the app was downgraded: the dialog stays closed and the installed version is stored. When another tab of the same browser profile writes a version, a tab that has not shown the dialog yet drops it, and a tab that shows it closes it; neither writes anything. If storage cannot be read or written, the dialog does not open.
- **Palette.** Pages and actions are filtered in the browser; sessions come from the existing sessions list (search term, newest first), so the palette adds no endpoint. Without a query it shows pages, the latest sessions and actions.
- **Sidebar indicator.** One `--hover` pill slides to the active item (220 ms, `--ease`, off under reduced motion), also between the main group and Settings; the 2 px `--brand` bar sits on the active item itself.
- **Collapse below 900 px.** The sidebar is forced to icons, so the collapse button, the `[` key and the palette action are not offered, and the stored choice is left alone.
- **Not part of #364:** the page-enter animation (motion.md).

### How Settings and its child pages are built (#366)

- **Settings** is cards of settings rows (see "Settings card and row" in [components.md](components.md)): Terminal, Notifications, Keyboard, Claude Code protection, Usage history (#555, see [Consent prompt](#consent-prompt) and "Settings card and row" in [components.md](components.md)), and About and diagnostics, which links to the two child pages. The Keyboard card holds the "Single-key shortcuts" switch, on the same stored preference as the switch in the shortcut help, so both stay in step and both confirm with a toast.
- **Notifications card** (#413, ADR-0022) holds the "Windows notifications" switch (off by default; it saves at once and confirms with a toast), a status line for what Windows says about notifications from the app, and three notes: where the test notification is (the tray menu, not this page), what the lock screen and the Action Center can show, and that the app never asks the browser to open an app. The status line is a `role="status"` row with an icon and text, never colour alone: `--success` for allowed, `--warning` only while the switch is on and the user has something to fix, else `--muted-foreground`. With the switch on and a `disabled-*` state it leads with "Notifications are on in Session Insights but Windows blocks them." A failed save shows a destructive alert in the card (the user has to act on it, so it is not a toast), puts the switch back and says nothing was changed. The card asks the API again every 30 seconds while open, because the tray writes the state on its own poll. This needs no new token or component.
- **Page header.** Every page starts with `components/layout/PageHeader.tsx`: the title (18 px, 600), one sentence, and the page actions on the right. Page titles are sentence case ("Application log").
- **Changelog** is the bundled release history in one card. A release heading is card-title sized (13 px) so the page title stays the largest text.
- **Application log** is a table of entries (Time, Level, Message), read from the text the log endpoint already returns: an entry starts at a line in Serilog's file layout (`<timestamp> [LVL] message`) and later lines, such as a stack trace, belong to it. Rows are `--row-height` high (cells without vertical padding, `Badge size="dense"` (18 px)) and one line with ellipsis. The time, the message and the dialog text use `--font-size-code` (11.5 px compact, 12.5 px comfortable, see Typography in [foundations.md](foundations.md)); the row height does not change. The message of a row is a button (`aria-haspopup="dialog"`) that opens the whole entry, wrapped, in a dialog with a Close button; clicking anywhere in the row does the same. Only one row's button is in the tab order; the arrow keys move between rows and Enter or Space opens one, and closing the dialog returns focus to that button. Warning and error levels are badges with an icon and text. "Copy log" still copies the raw text.
- **Version row and update banner (#479, ADR-0024).** The first row of About and diagnostics always shows the installed version, and the latest version and the time of the last check when known; a failed check shows its fixed reason text under them, never a path or a server body. "Check for updates" goes busy (`state="busy"`) and its outcome stays next to it ("You are up to date (checked 10:05).", "v1.2.4 is available.", the reason). Within 15 minutes of the last check the server answers from that check and the outcome says so, with the time. "Update to vX.Y.Z" follows "Destructive actions": the confirmation replaces the button in place, says what happens (stops, installs, starts, unavailable for a few minutes), focuses Yes, and cancels with No or Esc without a request. While the update runs the button is busy and disabled. A refusal by the server (a report or Evolve run is active, the update changed, a start is already running) takes the place of the button with the Lock icon and the server's text; there is no way to go on anyway. After the server accepts the update the row waits for the new version (asking `/version` every 5 seconds, 5 minutes at most), then reloads the page and shows "Updated to vX.Y.Z". At the end of the wait it shows one of two messages, "still not reachable" or "back on the old version", each with Try again. Home shows an info banner (`Alert variant="info"`) with both versions and a "View update" link to the Version row, only while an update is available. While exactly that wait runs, a card elsewhere on the page whose request got no answer at all (the server is down) shows a calm neutral note, "Waiting for Session Insights to restart", instead of the red error card and its Try again (`QueryErrorAlert` does this by itself). It ends with the wait: on the timeout, on Try again, on leaving the page and on a reload the red card is back. An error answered by a live server (500, 401, 403) is never softened. The update state is read at most once a minute and not again on window focus. No new token or component was needed.
- **Body text** in these pages inherits the density's base size (13 px compact, 14 px comfortable); only card titles, table headers, descriptions and monospace values use the fixed sizes of the type scale.

## Page anatomy

1. **Header:** the page title (one per page) with one plain sentence on what the page is for; page actions on the right ("Scan again").
2. **Banners:** only for a state that affects the user now (see [Status and warnings](#status-and-warnings)).
3. **Summary:** KPI tiles or a composition bar where the page has headline figures. A list page whose figures are only counts over the page on screen (Sessions) shows them as one line of label and value pairs in the toolbar row, each naming its basis ("Tokens on this page"), to leave the height to the list. This is a decision of #365, confirmed by the owner.
4. **Content:** cards in a grid. Lists that open details use master-detail.

Home shows only what needs the user now (agents waiting, sessions to rate, deviations, warnings), not a copy of the other pages.

### How Home is built (#367)

- **Layout.** `PageHeader` ("Home"), a banner area, a row of four KPI tiles, then a grid with the recently active sessions card (two thirds) and the Claude allowance card (one third), and a footnote with the snapshot time.
- **Banner area.** Four banners, each shown only while its state holds, warnings first: (1) a `warning` alert while storing usage history is paused (#555), with the server's title and context and the one action "Open Settings" to the usage history card; it cannot be dismissed; (2) a `warning` alert while stored data has no consent record (#711), with a title, the first two sentences of the server's message (what is stored and what happened) and the one action "Open Settings" to the usage history card; it cannot be dismissed; (3) an `info` alert while a newer Session Insights is available (see "Version row and update banner"); (4) an `info` alert "An MSDC harness update is available" with a link to the MSDC harness page. The licence and disk banners (#370, #371) go in the same place.
- **Figures.** Sessions active (last 7 days), sessions indexed, tokens recorded, tool failures (of N tool calls), each with its unit and basis. Only sessions active has a comparison (the 7 days before, a lower bound), and only tool failures has a threshold; both are defined in `docs/metrics.md`. Version evidence, the hook totals and the plugin inventory are on the MSDC harness page and are not repeated on Home.
- **Allowance.** One meter per limit (`meter.tsx`) with "N% remaining" as text, clamped to 0–100%, the reset time, a warning or destructive meter and badge at the thresholds of `docs/metrics.md`, and a "Stale" badge when Claude Code has not reported lately.
- **Loading.** Skeletons in the shape of the content, so the page does not shift when data arrives; an overview error shows in place of the tiles and the sessions card while the allowance card keeps working.
- **Rows** of the sessions card are `--row-height` high; the title and project truncate and show in full in a tooltip on hover and focus. Links use the documented focus ring (2 px `--ring`, 2 px gap in the card colour).

## Master-detail

A list (table) on the left; the selected item's detail in a panel on the right, with tabs. The list stays visible and keyboard driven while the panel is open: J/K or the arrow keys move the selection, Enter opens or widens the panel, Esc narrows or closes it. When the panel is open, columns that the panel repeats hide from the table.

How Sessions builds it (#365):

- **Route.** `/sessions/$sessionId` is a child of `/sessions`: the list stays mounted, so focus, scroll and filters survive opening and closing. The search params (filters, sort, page) belong to the list route and every link to the detail keeps them. The one exception is the search text: it can be the name of a client or a person, and the browser keeps addresses, so it stays in the memory of the open tab and the address holds only a random key for it (`searchKey`). Each history entry keeps its own text; a reload, a bookmark, a copied link and a new tab start without it. Sorting, a filter, paging, the page size and the search all keep the open session, also when the new filter no longer lists it: the panel follows the URL, not the list (decided by the owner). The panel shows the session (loaded by id) until the user closes it; Close, Esc and "Back to sessions" then return focus to the list's tab-stop row, because the open row is not in the list.
- **Widths.** Narrow: 24 to 36 rem. Wide: 60% of the content. The panel slides in (220 ms, `--ease`, transform and opacity only; at once under reduced motion; [motion.md](motion.md)). Below 1024 px the panel stacks under the list.
- **Keys.** J/K or the arrows move focus between rows while the list has focus (one row link is in the tab order: the row with focus, else the open row, else the first, so the tab stop follows the user). Enter on a row opens it; Enter on the open row widens or narrows the panel. Esc narrows a wide panel, then closes it, and returns focus to the row; it works from anywhere on the page, also with focus in the toolbar, and does nothing while focus is in a text field or an open dialog, menu or list popup, which keep their own Esc. 1 to 9 switch tabs while the tab list or its panel has focus. Clicking a row with the mouse puts focus on its link, so these keys work at once.
- **Close.** The Close button, Esc and "Back to sessions" in the panel's not-found state all close the panel and return focus to the row.
- **Columns.** The list shows the columns that fit its width and never scrolls sideways ([components.md](components.md#table--tablets-with-tanstack-table)); with the panel open only Source, Title, Last active and Tokens stay. The single-choice source filter is a segmented control ([components.md](components.md#segmented-control--segmented-controltsx-radix-togglegroup)).
- **Scroll.** The list's scroll position is remembered per filter set (the last 20) and restored when the page comes back.

## Honest metrics

Numbers in this app describe the user's own sessions, repositories, setup and harness, never the user (ADR-0029), so they must be fair and never look more certain than they are.

- **Unit and basis.** Every value has a unit ("tokens", "min", "GB", "per 10 prompts") and every comparison names its basis ("vs your median", "last 30 days").
- **Sample size.** A comparison shows how many sessions, prompts or ratings it rests on. Below the minimum sample that `docs/metrics.md` defines for that metric, show "too little data" with what is missing, and no colour. Until a metric is defined in `docs/metrics.md`, show its value with unit and sample size only: no comparison, colour or label.
- **Own baseline.** Compare with the user's own median or history, never with other people (ADR-0017), and never across providers unless the metric definition says the values are comparable.
- **Stable labels.** A label such as a repository's friction level changes only after the change has held for the period the metric definition sets, so it does not flicker week to week.
- **Say why.** A label states its main cause in words ("searches long before the first edit"), with the underlying signals one click away.
- **Colour is never the only signal.** Pair every status colour with text, and with an icon or shape where it helps scanning. Charts get a legend or direct labels.
- **Ratings are the user's.** Unrated sessions are left out of comparisons, never counted as good.

## Status and warnings

| Level | Colour token | Icon | Typical use |
|---|---|---|---|
| Neutral | `--muted-foreground` | — | Default, unknown, not rated |
| Good | `--success` | `CircleCheck` | Active, smooth, improved, up to date |
| Attention | `--warning` | `TriangleAlert` | Stale, some friction, below the warning threshold |
| Bad | `--destructive` | `OctagonAlert` | Hard going, failed, leftover, critical |
| Info | `--brand` | `Info` | Explanations, recaps |

These tokens are for text and icons on a plain surface. On a soft fill, such as a badge or banner, use the matching `-on-soft` token ([foundations.md](foundations.md#accent-and-status)).

System status escalates in steps and disappears when it clears:

1. Fine: nothing is shown outside its own page.
2. Warning: a status chip in the top bar and a banner on Home, both linking to the page that explains it.
3. Critical: the same in the destructive colour, plus a Windows notification (one per incident, with snooze), also when the browser is closed.

Thresholds are user settings with documented defaults, shown on the page they govern.

**Paused storing of usage history** has the banner on Home and no status chip in the top bar (#555). Leaving the chip out is a deviation from step 2 above that the owner agreed to (#555): the chip does not exist yet, and #371 builds it.

## Start-up screen

The screen the user sees before the app shell exists, while the server starts or when it cannot (`StartupGate.tsx`, #511). It is a centred `main` with no app shell, no navigation and no page header, so the "below the page header" rule of the [Alert banner](components.md#alert-banner--alerttsx) does not apply to it: the alert is the only element on the screen, centred, at most `max-w-xl` wide. It has these states:

| State | What shows | Why |
|---|---|---|
| Starting | `Loader`, the heading "Starting Session Insights" and one muted sentence. Polls once a second and opens the dashboard by itself. | The user only has to wait. |
| Failed | The same, with the muted sentence saying that initialization failed and is retried. | The server retries by itself. |
| Readiness request failed | `QueryErrorAlert`: destructive, `AlertCircle`, the message and a "Try again" action. | A retry can help: the server may simply not be up yet. |
| Configuration error | Destructive `Alert` with the `OctagonAlert` icon and no action. Polling stops. | The app cannot repair itself. |

**Configuration error (agreed deviation, #511; extended in #658).** When a configured folder option or an inherited folder variable (`CLAUDE_CONFIG_DIR`, `COPILOT_HOME`) is not the user's own folder, the server starts only a small error host and `/startup` answers `configuration-error` with the refused option names and a fixed reason each (never a value, path or user name). The alert follows the Errors rule of [writing.md](writing.md#errors): the title "Session Insights did not start", one line per refused option or variable that says why (for example "The setting SessionInsights:ClaudeRoot is not used: it must be a folder inside your own user profile." or "The environment variable CLAUDE_CONFIG_DIR is not used: it is a folder that another Windows account owns."), then one what-to-do paragraph for each kind that is present. For a setting: "Change or remove the setting. Then choose Restart server in the tray icon menu, then Open dashboard. If the tray icon is not there, start Session Insights from the Start Menu." For a variable: "Change or remove the environment variable in your Windows user or system environment variables." and the same restart sentences. The two kinds need two paragraphs because the user changes them in different places, and a setting paragraph would send someone with a variable problem to a file that does not help. The variable names are fixed strings, not values, so they are allowed on this anonymous screen like the option names. It differs from the readiness alert on purpose, and the owner agreed to the difference on 2026-12-22:

- It uses `OctagonAlert`, the "Bad" icon of [Status and warnings](#status-and-warnings), where `QueryErrorAlert` uses `AlertCircle`, because this is a failure that stays until the user acts.
- It has no "Try again" action, because nothing on the page can fix the cause: the user has to change the setting and restart the server from the tray icon.
- Its body is a title, up to six lines (four options and two variables) and one instruction paragraph per kind present, which is more than the one sentence of context the Alert banner allows. Each line names a different setting or variable, and each instruction applies to all of its kind, so none of them can be left out or merged into one sentence.

## Destructive actions

- **Inline confirmation** in the row or card where the action is: "Delete permanently? 184 GB, too large for the Recycle Bin. **Yes** · **No**". Focus moves to the confirm button; Esc or No restores the row. Use a dialog only when there is no row to confirm in.
- **Say what happens,** with the size or count, and say when it cannot be undone. Offer Undo in a toast only when it really works.
- **Refuse what must never happen** in the API, not only in the UI, and show the reason in place of the action: a `Lock` icon with "A session is running here" or "3 unpushed commits".
- **Report failures precisely:** which file or process blocked it and what to do ("in use by node.exe; close the dev server and try again"), with a "Try again" action.
- **Agreed deviation: "Try again" after a Clear of the usage history that did not finish** (#70, `ClearPendingNotice` in `features/usage-history`, for the Trends page and the Settings card). It deviates from "Inline confirmation" and "Report failures precisely" above, as agreed by the owner:
  - **One click, no second confirmation,** although a retry clears a little more than was confirmed: also the usage since the last try. The warning "This also clears usage since your last try." stands next to the button. Reason: the user already confirmed this Clear, and until it is finished no figure is shown.
  - **No file name.** The app does not know after a reload which file blocked the Clear. The notice says that a file could not be changed or deleted, and after a failed retry it gives the steps to delete the files by hand.
  - **Form of the alert,** a deviation from [Alert banner](components.md#alert-banner--alerttsx): "Try again" stands under the text, with its warning, and after a failed retry the heading "Delete the files yourself" with numbered steps opens inside the alert. Reason: a warning next to the button and five steps do not fit one row.

## Consent prompt

A question for permission that the app asks by itself: usage history, and after it the names of subagents, skills and plugins (ADR-0021). The one dialog for this is `ConsentPrompt`; Settings holds the same choices afterwards.

- **Once, and first.** It opens when the server says a question is due, one question at a time in the same dialog. It comes before "what is new", and waits for any other dialog and for an update restart.
- **The words are the server's.** Title, text and folder warnings are shown unchanged. Figures about stored data stand beside the text, never in it.
- **Two equal answers.** "Keep" and "Do not keep" are both `outline` and the same size. Neither is primary or chosen in advance, and focus starts on the heading. A box that records a confirmation is never ticked in advance.
- **Closing declines.** **Close** and Esc send one decline; a click beside the dialog does nothing (see Dialog in [components.md](components.md#dialog--alert-dialogtsx-and-radix-dialog)). The dialog says above its buttons that closing counts as "Do not keep", for as long as that is true. After a failed save they send nothing, and the question returns at the next load.
- **No nagging.** A closed question does not return in the same load, and nothing in the app is closed to a user who did not agree. After an answer in Settings the prompt asks nothing more in that load.
- **Not after a lost record.** While data is stored that the consent record says nothing about, the question does not open by itself: the notice below asks instead, so that closing a dialog never records an answer over a record the user may want back. It does not open either while the record cannot be opened or is from a newer version: the answers in it count again later (#924).
- **Notice for a kept record.** While the record cannot be opened or is from a newer version, Home shows the same `warning` banner with **Open Settings**, titled "Your saved answers cannot be opened" or "Your saved answers are from a newer version", with the server's first two sentences. The card shows the server's whole message in its first warning. Neither offers to remove or to give permission, because nothing is lost; the message names **Clear**. Both switches are then unavailable, with "See the warning above." (#924).
- **Notice for a lost record.** A `warning` Alert with `role="note"`, a title and the server's sentences, on the usage history card below the other notices, and on Home with **Open Settings** (the form of the paused banner, `role="status"`). The card one has three `outline` actions of the same size: remove (with an inline confirmation that names the counts and what is not reached), give permission (the text as under "From Settings"; disabled with its reason when a permission cannot be given) and restore the file, which opens the steps inside the alert (`aria-expanded`). It has no close button and stays until the data is removed, permission is given or the file is back. Three actions and the steps do not fit beside the text, so they stand under it, a deviation from [Alert banner](components.md#alert-banner--alerttsx) like the "Try again" one below.
- **After a new text.** While a new text of a kind is not answered or was declined, the server's message says that the earlier permission still applies and how to take it back (#883). A question that returns shows it under the text and above the buttons, outside the scrolling part, so that it is read at the moment of declining. The usage history card shows it in the description of the row of its own kind, beside its withdraw button, and not in the warning above the rows. "Delete names" is offered there also when no names are stored.
- **From Settings.** A text opened from the usage history card is the same view with **Keep** and **Cancel**, both `outline` and the same size. Cancel, **Close**, Esc and a click beside it send nothing, because the user already has an answer.
- **Notices on the usage history card.** At the top of the card, above the switches, a `warning` Alert with `role="note"` and a `TriangleAlert` holds the notices: one `Alert` for the state (paused, a folder that cannot be checked) and one for where the data and the session folders are (a configured, synchronised or network data folder, a configured session or configuration folder, another Windows account). The second one's words are the app's and describe the setup, never the person. While a pause can be ended, the first one carries the action **Resume**, which opens the whole text as under "From Settings". The first one shows the server's notices about switching on, pausing and resuming unchanged; under the server's cannot-check message it adds one line per session folder raised as `not-local` or `not-fully-qualified`, with the CLI's name and the server's reason. A folder raised for another reason gets no line here. The first one also shows the server's notices about a kept record, a withdrawal that is not saved, a restart that is needed and deleting that is not finished or cannot be checked, unchanged, so that they are read before the switches (#924). The server's notices about stored data without a record and about a new project key stand beside the delete actions and the project key instead. While a folder cannot be checked, the reason stands only in this warning, above the rows: a switch that it disables says "See the warning above."
- **Export on the usage history card.** "Export" is enabled in every state, and its description says that a saved file is a copy the app cannot protect. The save picker comes first, so closing it sends no request; a browser without one downloads the file. A failure stands under the row with "Try again", and says that the chosen file may be empty.
- **An action that is refused.** "Start a new project key" is a button only while a key can be started. Otherwise its reason stands in its place, in muted text, not a disabled button.

## Gated features

Features that send data to an AI service are gated by licence and consent (#244, #258). When a gate blocks:

- show the feature and say why it is blocked ("Copilot CLI is signed in with a personal plan"), with a link to the setting;
- keep everything that does not need the gate working (indexing, local metrics);
- never fall back silently to another provider or account.

A consent setting says in its description what is read or sent, to where, and what is never read ("only sizes, never contents").

## Data visualisation

Use Recharts through `components/ui/chart.tsx`.

- **Choose by question:** a line or area for a trend over time; horizontal bars for a ranking or a breakdown by category; one stacked bar for parts of a whole; a timeline with markers for events within a session; a range strip for a value against a median and spread. No pie or donut charts, no 3D, no dual axes.
- **Series:** at most five, coloured with `--chart-1` to `--chart-5` in that order; the user's own value is `--chart-1`; providers use their provider colours; medians and baselines are `--chart-5`, dashed.
- **Axes and grid:** subtle (`--chart-grid`, `--subtle-foreground` labels at 11 px), no chart border, tabular numbers, units in the axis label or tooltip.
- **Tooltip:** follows the pointer, one row per series with its colour, label and value, and the date or category as the heading. Every value in a tooltip is also reachable without hovering (a table, the legend or the info dialog).
- **Annotations:** mark events that explain a change (a compaction, a harness version, the date a recommendation was applied) with a thin vertical line and a short label.
- **Loading:** a skeleton in the chart's shape; draw-in animation once, off under reduced motion.

## Chart with a figures table

For a series over time whose every value must be reachable, such as the trend cards (`features/trends`, #70) and the working-style series cards (`features/working-style`, #666). The reason: a chart alone puts values in a tooltip only, and `ChartCard` puts `role="img"` around its content, which hides a table from assistive technology (#505).

- The chart is `aria-hidden`, so it holds no focus stop: set `accessibilityLayer={false}` on the Recharts chart, which otherwise gives the svg `tabindex="0"`.
- Under it a [Collapsible](components.md#collapsible--collapsibletsx) "Figures per week" holds a real table with a caption and header cells, closed until asked for. The card is a plain `Card`, not `ChartCard`.
- Every value a tooltip can show is also in the table, a percentage or a summed line included. An axis of counts has whole numbers only.
- A week without a value is a gap, never a point at 0, and the table row says why. The week in progress is in the table only.
- Each series differs by its dash as well as its colour, and the legend draws a piece of each line. A chart with one series has no legend. No animation.
- When a chart would have no point at all, one line says why instead of an empty chart, and the table stays.
- One chart never mixes Claude and Copilot: each provider gets its own chart and axis, under its name.
- No median, trend line or change between periods, unless `docs/metrics.md` defines one for the figure.

The working-style series cards use the same closed table (`FiguresTable`), with the columns Week, Figure and Sample. Where the median is drawn, the table has a row for it. With no row at all (no complete week and nothing yet this week), the card has no table and no trigger. They differ from the list above in two points:

- Their chart has no legend: the dashed median line is labelled on the line.
- The week in progress is not plotted, but it is also named in a "This week so far" line under the chart.

The charts on the Usage tab of a session (#683) use the same idea for breakdowns and rankings too. No Recharts chart there is a keyboard stop (`accessibilityLayer={false}`, and `rootTabIndex={-1}` on a `Pie`, which has its own stop). Each card keeps its `ChartCard` summary and has, outside the `role="img"` wrapper, a closed Collapsible "Figures" (named "Figures for" plus the card title) with every figure of the chart (`ChartFigures`). The table of names in the Guards card does not scroll either, because a scroll box is a keyboard stop without a name: long names wrap. The reason: the stops had no name and no focus ring, and their values were only in tooltips.

## Keyboard

Shortcuts follow WCAG 2.2 SC 2.1.4: a single-key shortcut is either active only while its component has focus, or the user can turn it off.

| Keys | Action | Kind |
|---|---|---|
| Ctrl+K | Command palette | With a modifier: always on |
| Esc | Close the panel, dialog or palette | Not a character key: always on |
| Enter | Open the selected item | Not a character key: always on |
| J / K or ↓ / ↑ | Next / previous item | Only while the list has focus |
| 1–9 | Switch tabs | Only while the tab list or its panel has focus |
| ? | Shortcut help | Global single key |
| G then H, S, T, W, A, R, P, M, `,` | Go to Home, Sessions, Trends, Working style, Recommendations, Reports, Repositories, This machine, Settings | Global single key |
| N | Add a finding to the active session | Global single key |
| T | Toggle theme | Global single key |
| [ | Collapse the sidebar | Global single key |
| / | Focus the list's search field | Global single key |

- A setting **"Single-key shortcuts"** in Settings, on by default, turns all global single-key shortcuts off. The shortcut help lists it, and the help itself stays reachable through the command palette and the top-bar button.
- Shortcuts never fire while focus is in a text field.
- Every shortcut action is also reachable with the mouse and listed in the help.

## Privacy in the interface

- Show prompt or response text only from the user's own transcript, only where a feature needs it, and never store it beyond what ADR-0017 allows; the usage snapshot store never holds it (ADR-0008).
- Screenshots, examples and fixtures in the repository use made-up data: no real repository, client, employer or person names, no local paths. Screenshots in a UI pull request follow "Screenshots for UI changes" in `AGENTS.md`.
- Settings that read or send data say exactly what and where, and are off until the user turns them on.
