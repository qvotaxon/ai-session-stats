# Changelog

## [1.13.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.13.0...v1.13.1) (2027-01-02)


### Bug Fixes

* Delete the copy Copilot CLI saves of a report or Evolve run also after a cancel or timeout, or warn you that it may still be there. The app does not delete copies from earlier runs; the README says how to ([#952](https://github.com/qvotaxon/ai-session-stats/pull/952)) ([e269fe2](https://github.com/qvotaxon/ai-session-stats/commit/e269fe25aca6666dba30de1dd4b5ae7bd9f82985))
* Keep the text you search for in Sessions out of your browser's history; a reload no longer keeps the search text ([#933](https://github.com/qvotaxon/ai-session-stats/pull/933)) ([6fb285c](https://github.com/qvotaxon/ai-session-stats/commit/6fb285cdd4cadf641ccebe0b55afe651344801f1))
* Keep your saved answers when their file cannot be opened or is from a newer version, and stop storing what you withdrew while the app keeps running when the withdrawal cannot be saved ([#934](https://github.com/qvotaxon/ai-session-stats/pull/934)) ([064eaae](https://github.com/qvotaxon/ai-session-stats/commit/064eaae369fe4b8bfe692409cdf47cda6b0c8e0a))
* Read every value plotted in the Usage tab charts in a table, with the keyboard or a screen reader ([#912](https://github.com/qvotaxon/ai-session-stats/pull/912)) ([1f09d7f](https://github.com/qvotaxon/ai-session-stats/commit/1f09d7f0347114529a25c9fc33bfbaef02405afa))
* Remove the unnamed keyboard stops from the Usage tab ([#912](https://github.com/qvotaxon/ai-session-stats/pull/912)) ([1f09d7f](https://github.com/qvotaxon/ai-session-stats/commit/1f09d7f0347114529a25c9fc33bfbaef02405afa))
* Stop your browser from storing the data the app's server sends it ([#933](https://github.com/qvotaxon/ai-session-stats/pull/933)) ([6fb285c](https://github.com/qvotaxon/ai-session-stats/commit/6fb285cdd4cadf641ccebe0b55afe651344801f1))

## [1.13.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.12.2...v1.13.0) (2026-12-28)


### Features

* Open a Claude Code session in the Claude desktop app, straight from its page ([#746](https://github.com/qvotaxon/ai-session-stats/pull/746)) ([f0a514f](https://github.com/qvotaxon/ai-session-stats/commit/f0a514f5be9e71c85f649224d21aa5b2cffb2593))
* Sign the app and its installer, so that you can check who published them ([#788](https://github.com/qvotaxon/ai-session-stats/pull/788)) ([b3ac27f](https://github.com/qvotaxon/ai-session-stats/commit/b3ac27f7681282ab382577a46ad03a331f990760))


### Bug Fixes

* Keep Session Insights running, and updates available, when the status of a report cannot be saved ([#829](https://github.com/qvotaxon/ai-session-stats/pull/829)) ([04cc1a8](https://github.com/qvotaxon/ai-session-stats/commit/04cc1a8cc10491de1f829e70d9f0bcc07f9f5762))
* No longer log the app's folder path at startup ([#805](https://github.com/qvotaxon/ai-session-stats/pull/805)) ([bd18ba7](https://github.com/qvotaxon/ai-session-stats/commit/bd18ba710dd48a794337454e520a3ad0e3a1612d))
* No longer log the full path of the access token file when the app cannot read or create it ([#808](https://github.com/qvotaxon/ai-session-stats/pull/808)) ([c004aab](https://github.com/qvotaxon/ai-session-stats/commit/c004aabd95f0db254724c5e8497857ac80fd2429))
* Say what to do when a damaged app file stops a Copilot report or your usage history ([#781](https://github.com/qvotaxon/ai-session-stats/pull/781)) ([45027f1](https://github.com/qvotaxon/ai-session-stats/commit/45027f1a806d9393216213ea49b45188dea0e572))
* Tell you what to do when the update you chose is no longer the newest version ([#791](https://github.com/qvotaxon/ai-session-stats/pull/791)) ([7e64921](https://github.com/qvotaxon/ai-session-stats/commit/7e6492124d1adbe003dc55b923791af2dcbd6c26))
* Withdrawing a permission and other actions no longer wait when the browser reports no network ([#816](https://github.com/qvotaxon/ai-session-stats/pull/816)) ([0cf5cfb](https://github.com/qvotaxon/ai-session-stats/commit/0cf5cfb2d6f56506d52fd526b3e424ac247e1a00))


### Dependencies

* Update React Query, Lucide icons and Radix UI ([#800](https://github.com/qvotaxon/ai-session-stats/pull/800)) ([629d1ab](https://github.com/qvotaxon/ai-session-stats/commit/629d1ab624d9fe1e76256711fcce35feea32e9b8))

## [1.12.2](https://github.com/qvotaxon/ai-session-stats/compare/v1.12.1...v1.12.2) (2026-12-26)


### Bug Fixes

* say that a Copilot report sends a digest, not the whole session ([#778](https://github.com/qvotaxon/ai-session-stats/pull/778)) ([5620570](https://github.com/qvotaxon/ai-session-stats/commit/562057041afc4209e2bd62c10ce1b3738392b8df))
* security advisory for a fix in an earlier release: [GHSA-hf7c-9w7f-h495](https://github.com/qvotaxon/ai-session-stats/security/advisories/GHSA-hf7c-9w7f-h495) (fixed in 1.12.1) ([5620570](https://github.com/qvotaxon/ai-session-stats/commit/562057041afc4209e2bd62c10ce1b3738392b8df))

## [1.12.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.12.0...v1.12.1) (2026-12-26)


### Bug Fixes

* align how Continue in CLI and Evolve start Claude Code and Copilot CLI ([673adfc](https://github.com/qvotaxon/ai-session-stats/commit/673adfc8dec7d6abb5ed3d4cc707aacf9062ef7a))


### Security advisories

* Fixed in this release: [GHSA-hf7c-9w7f-h495](https://github.com/qvotaxon/ai-session-stats/security/advisories/GHSA-hf7c-9w7f-h495)
* Fixed in 1.12.0, published now: [GHSA-vf5g-m39v-wv2j](https://github.com/qvotaxon/ai-session-stats/security/advisories/GHSA-vf5g-m39v-wv2j)

## [1.12.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.11.1...v1.12.0) (2026-12-25)


### Features

* add the Trends page, with weekly figures about your sessions and, with your permission, use by subagent, skill and plugin name ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* ask before keeping a usage history, with a separate permission for subagent, skill and plugin names ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* manage your usage history in Settings, with export, Clear and switching it off ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* show a banner on Home while storing your usage history is paused ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* show a notice when the consent record is lost and data is still stored ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* show hook runs and failures on the Trends page ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))


### Bug Fixes

* keep sessions and the overview loading when a Claude Code or Copilot CLI session folder is a link to a missing folder ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* load only your own Claude Code settings for report runs ([#755](https://github.com/qvotaxon/ai-session-stats/pull/755)) ([78e8da0](https://github.com/qvotaxon/ai-session-stats/commit/78e8da0a30ee44cfca5ac4ed3049905810f268db))
* skip links in a session folder that lead to a network location or outside your own folders ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* start the app when a folder you set for Claude Code or Copilot CLI does not exist yet in a user folder that another account owns ([d02317b](https://github.com/qvotaxon/ai-session-stats/commit/d02317bc48b1e7a311790dae35db7e36015361a7))
* stop counting a Claude hook that blocked an action or stopped the turn as failed ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* stop saying that your sessions and their analysis always stay on this computer ([198f78a](https://github.com/qvotaxon/ai-session-stats/commit/198f78a659c8cd7d65345d0fc0cd82dc66448269))
* tighten the settings of report and Evolve runs ([#754](https://github.com/qvotaxon/ai-session-stats/pull/754)) ([df2e0d5](https://github.com/qvotaxon/ai-session-stats/commit/df2e0d5b2b75f7beaad89367e593e6cc9a8a0a59))

## [1.11.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.11.0...v1.11.1) (2026-12-24)


### Bug Fixes

* count a permission denial once when its row is in two transcript files ([#606](https://github.com/qvotaxon/ai-session-stats/pull/606)) ([f966192](https://github.com/qvotaxon/ai-session-stats/commit/f9661927526407800a5c643f8d40ef4d9a57db60))
* keep paths out of report failure messages and 422 responses ([#694](https://github.com/qvotaxon/ai-session-stats/pull/694)) ([18f3a89](https://github.com/qvotaxon/ai-session-stats/commit/18f3a8953397c98022adde9540969035f3349ca0))
* log no working folder path in report and skill refusals ([#696](https://github.com/qvotaxon/ai-session-stats/pull/696)) ([b35273e](https://github.com/qvotaxon/ai-session-stats/commit/b35273e893070d46c1766365424605e616e3519e))
* log only the exception type in three more catch blocks ([#674](https://github.com/qvotaxon/ai-session-stats/pull/674)) ([caec507](https://github.com/qvotaxon/ai-session-stats/commit/caec507f124d295d31be53baa9f4f08b533d2c28))
* log only the exception type when a session transcript cannot be read ([#670](https://github.com/qvotaxon/ai-session-stats/pull/670)) ([dc6a83d](https://github.com/qvotaxon/ai-session-stats/commit/dc6a83d630da78baa9a44aa6704ff172b5a58777))
* log only the exception type, and the top frame in the 500 handler, at five more sites ([#675](https://github.com/qvotaxon/ai-session-stats/pull/675)) ([1e62913](https://github.com/qvotaxon/ai-session-stats/commit/1e62913dc1757e0b64e63a07235ce1001e7cdb1e))
* log only the file name of the CLI a report run uses ([#682](https://github.com/qvotaxon/ai-session-stats/pull/682)) ([406d4e4](https://github.com/qvotaxon/ai-session-stats/commit/406d4e4cb2e9e2c225453d463ec52398331614cd))
* refuse inherited Claude and Copilot folder variables that are not your own folders ([#689](https://github.com/qvotaxon/ai-session-stats/pull/689)) ([9e00f89](https://github.com/qvotaxon/ai-session-stats/commit/9e00f899e1a083e3b124d4cc31d04e3bbaad9a15))
* refuse session folders that are not the user's own ([#511](https://github.com/qvotaxon/ai-session-stats/issues/511)) ([#643](https://github.com/qvotaxon/ai-session-stats/pull/643)) ([accb5bc](https://github.com/qvotaxon/ai-session-stats/commit/accb5bc5237a128965fc724d67be9dfe9444de83))
* remove Session Insights' own files from a configured data folder at uninstall ([#697](https://github.com/qvotaxon/ai-session-stats/pull/697)) ([ddcb106](https://github.com/qvotaxon/ai-session-stats/commit/ddcb10627322c350b85191bb7af7e09df9cb0a8d))
* restart the server process from the tray's Restart server ([#714](https://github.com/qvotaxon/ai-session-stats/pull/714)) ([a030bd4](https://github.com/qvotaxon/ai-session-stats/commit/a030bd4d5f6acc82051e07cf0fef073af198d23d))


### Performance Improvements

* start Session Insights from the Start Menu through SessionInsights.exe ([#584](https://github.com/qvotaxon/ai-session-stats/pull/584)) ([f8b58ea](https://github.com/qvotaxon/ai-session-stats/commit/f8b58ea7f11227fe05c8fe0e34fb73b7f1770cd5))


### Dependencies

* bump the npm-minor-patch group with 6 updates ([#565](https://github.com/qvotaxon/ai-session-stats/pull/565)) ([1a9b74e](https://github.com/qvotaxon/ai-session-stats/commit/1a9b74e37de9b65f18453b5cd45d76c9359e1440))
* Bump the nuget-minor-patch group with 4 updates ([#566](https://github.com/qvotaxon/ai-session-stats/pull/566)) ([2acb8e6](https://github.com/qvotaxon/ai-session-stats/commit/2acb8e6074d370c47c60afd9bca6cb121cb8bd57))
* Bump xunit.runner.visualstudio from 3.1.5 to 4.0.2 ([#568](https://github.com/qvotaxon/ai-session-stats/pull/568)) ([a3181e2](https://github.com/qvotaxon/ai-session-stats/commit/a3181e2518fc9c908f6bf4a315bb0bbc9c7daac4))
* update YamlDotNet to 18.1.2 ([#678](https://github.com/qvotaxon/ai-session-stats/pull/678)) ([3bc0384](https://github.com/qvotaxon/ai-session-stats/commit/3bc0384a2247bd25ccc044bd99daf811730f7fa9))

## [1.11.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.10.0...v1.11.0) (2026-12-19)


### Features

* explain Harness version usage with info dialogs ([#525](https://github.com/qvotaxon/ai-session-stats/pull/525)) ([7573d2a](https://github.com/qvotaxon/ai-session-stats/commit/7573d2a1958c299b61430df55e728cbe663d9d40))
* show Windows toast notifications from the tray ([#427](https://github.com/qvotaxon/ai-session-stats/pull/427)) ([3b5c638](https://github.com/qvotaxon/ai-session-stats/commit/3b5c6387e3433684637d10b4e768e675aec22fbf))
* split Copilot permission denials by who decided ([#498](https://github.com/qvotaxon/ai-session-stats/pull/498)) ([18f76d2](https://github.com/qvotaxon/ai-session-stats/commit/18f76d2e497719189d9145fe641c865011eefc44))


### Bug Fixes

* correct the Harness page text on what resets version attribution ([#522](https://github.com/qvotaxon/ai-session-stats/pull/522)) ([8c34c7f](https://github.com/qvotaxon/ai-session-stats/commit/8c34c7f3fdb72cdb665d48a29ab2dfbd6e552c51))
* count one harness activation per session start ([#519](https://github.com/qvotaxon/ai-session-stats/pull/519)) ([5d79004](https://github.com/qvotaxon/ai-session-stats/commit/5d7900484f56e0328d4abb9ac541cc39d6df4ad7))
* sort Harness version rows by semantic version, newest first ([#529](https://github.com/qvotaxon/ai-session-stats/pull/529)) ([481f160](https://github.com/qvotaxon/ai-session-stats/commit/481f160ffe35b24a8f8e676ac2891d40da93c551))


### Dependencies

* Bump the nuget-minor-patch group with 1 update ([#465](https://github.com/qvotaxon/ai-session-stats/pull/465)) ([1bc7564](https://github.com/qvotaxon/ai-session-stats/commit/1bc756467ea0f8d8c91d1434d74da44fffba4440))

## [1.10.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.9.0...v1.10.0) (2026-12-17)


### Features

* show newer Session Insights versions on the dashboard and update from there ([#481](https://github.com/qvotaxon/ai-session-stats/pull/481)) ([a3505e4](https://github.com/qvotaxon/ai-session-stats/commit/a3505e48f8012866ca344a4050bfacb781fa5e3a))
* show what's new after an app update ([#490](https://github.com/qvotaxon/ai-session-stats/pull/490)) ([20a1d34](https://github.com/qvotaxon/ai-session-stats/commit/20a1d34ad1626536d98ca9c9a6836b04180d34f8))

## [1.9.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.8.4...v1.9.0) (2026-12-13)


### Features

* add the app shell with grouped sidebar, command palette and shortcuts ([#395](https://github.com/qvotaxon/ai-session-stats/pull/395)) ([0580559](https://github.com/qvotaxon/ai-session-stats/commit/0580559e9a7b415861da7f1c24b30eb6c68ebd83))
* apply the design-system tokens and bundle the fonts ([#393](https://github.com/qvotaxon/ai-session-stats/pull/393)) ([ee9c280](https://github.com/qvotaxon/ai-session-stats/commit/ee9c2804d16e258308bc7f60d83c27003edf75fb))
* define metric thresholds in docs/metrics.md and use them on Home ([#406](https://github.com/qvotaxon/ai-session-stats/pull/406)) ([d24bc08](https://github.com/qvotaxon/ai-session-stats/commit/d24bc08d2dde069f7ff8a15ab4c8a25f7db4110d))
* restyle Settings, Changelog and Application log in the new design ([#396](https://github.com/qvotaxon/ai-session-stats/pull/396)) ([a781e0b](https://github.com/qvotaxon/ai-session-stats/commit/a781e0bd222c6752a3443a499cb54b084476f7bb))
* restyle the Evolve and Harness pages to the design system ([#397](https://github.com/qvotaxon/ai-session-stats/pull/397)) ([3c9fbb8](https://github.com/qvotaxon/ai-session-stats/commit/3c9fbb8a78143977f7e45d9538a3882a6623a49e))
* restyle the home page ([#402](https://github.com/qvotaxon/ai-session-stats/pull/402)) ([6f77d1d](https://github.com/qvotaxon/ai-session-stats/commit/6f77d1d1c3b0e72c959454982d7d27d95411a555))
* restyle the sessions list and session detail ([#401](https://github.com/qvotaxon/ai-session-stats/pull/401)) ([dc53fde](https://github.com/qvotaxon/ai-session-stats/commit/dc53fde0308ea2ecac5b1444e15904512cab0fa3))
* show subagent assistant turns next to the main agent's in the session detail ([#460](https://github.com/qvotaxon/ai-session-stats/pull/460)) ([9d13cba](https://github.com/qvotaxon/ai-session-stats/commit/9d13cbacd0f2229e01bf60e191892e5cb43fb19d))
* tell the user after the uninstall when the Claude Code deny rules could not be removed ([#461](https://github.com/qvotaxon/ai-session-stats/pull/461)) ([90fe529](https://github.com/qvotaxon/ai-session-stats/commit/90fe529316ade32eb30829f1ac085b74c3951045))
* warn when the Claude status line is changed and offer opt-in deny rules ([#440](https://github.com/qvotaxon/ai-session-stats/pull/440)) ([26741b8](https://github.com/qvotaxon/ai-session-stats/commit/26741b88115932f5d9b2f2e73ba3e593e1e70db0))


### Bug Fixes

* align menu item sizes and make native controls dark ([#403](https://github.com/qvotaxon/ai-session-stats/pull/403)) ([a4e38e7](https://github.com/qvotaxon/ai-session-stats/commit/a4e38e7297c63ae3b7cfa28f4d6fb9fbf098acd9))
* compute release checksums without Get-FileHash so the install and update scripts also run from Git Bash ([#456](https://github.com/qvotaxon/ai-session-stats/pull/456)) ([d57c1cc](https://github.com/qvotaxon/ai-session-stats/commit/d57c1cce793a2f07d8ee85406b0f33aa39d6b51a))
* count only human prompts as user turns and count refused Copilot permissions ([#426](https://github.com/qvotaxon/ai-session-stats/pull/426)) ([ca53df0](https://github.com/qvotaxon/ai-session-stats/commit/ca53df0d004b373ff1433dd2809ead0e3d32c246))
* count only the main agent's turns as Copilot assistant turns ([#442](https://github.com/qvotaxon/ai-session-stats/pull/442)) ([95263e7](https://github.com/qvotaxon/ai-session-stats/commit/95263e7d7a30d38070c6245f7cbe1925302b2d68))
* **frontend:** follow-ups from the Session Insights restyle ([#407](https://github.com/qvotaxon/ai-session-stats/pull/407)) ([b8b1a14](https://github.com/qvotaxon/ai-session-stats/commit/b8b1a149780694c6061fcf24d07e62c3e6dcd9f1))
* leave the other rows of a Claude report turn out of session metrics ([#458](https://github.com/qvotaxon/ai-session-stats/pull/458)) ([c3de4d5](https://github.com/qvotaxon/ai-session-stats/commit/c3de4d529d5231bef141caf6433fc9c27aa1bc6e))
* leave the reply to a report prompt out of Claude session metrics ([#444](https://github.com/qvotaxon/ai-session-stats/pull/444)) ([7bd51c5](https://github.com/qvotaxon/ai-session-stats/commit/7bd51c5b6a9ffd4005aa94a87e6904a3e28aa285))
* take the typed block of an IDE-opened Claude prompt, not the IDE context block ([#429](https://github.com/qvotaxon/ai-session-stats/pull/429)) ([20953fc](https://github.com/qvotaxon/ai-session-stats/commit/20953fca36aff5fd17eba840cf31aba6d92173b9))

## [1.8.4](https://github.com/qvotaxon/ai-session-stats/compare/v1.8.3...v1.8.4) (2026-12-10)


### Dependencies

* Bump System.Text.Json from 11.0.0 to 11.0.1 ([#359](https://github.com/qvotaxon/ai-session-stats/pull/359)) ([c8f3b57](https://github.com/qvotaxon/ai-session-stats/commit/c8f3b57f6a105cdb20594400347a27ae8d10ba6a))
* bump the .NET SDK pin to 10.0.405 and ASP.NET Core packages to 10.0.16 ([#377](https://github.com/qvotaxon/ai-session-stats/pull/377)) ([af80c57](https://github.com/qvotaxon/ai-session-stats/commit/af80c576fe4abea22a9033b16264aef62090b596))
* migrate SessionsTable to @tanstack/react-table 9 ([#386](https://github.com/qvotaxon/ai-session-stats/pull/386)) ([a4930db](https://github.com/qvotaxon/ai-session-stats/commit/a4930db795a55ef344d0d4cecdf077d7e408a8eb))

## [1.8.3](https://github.com/qvotaxon/ai-session-stats/compare/v1.8.2...v1.8.3) (2026-12-07)


No user-facing changes.

## [1.8.2](https://github.com/qvotaxon/ai-session-stats/compare/v1.8.1...v1.8.2) (2026-12-05)


### Bug Fixes

* bind a verified update to the requested release ([#273](https://github.com/qvotaxon/ai-session-stats/pull/273)) ([eadebb7](https://github.com/qvotaxon/ai-session-stats/commit/eadebb7922bc618ea256498c39df4ea20742f6c1))
* bind the updater's provenance check to the release tag's commit and to main ([#231](https://github.com/qvotaxon/ai-session-stats/pull/231)) ([116ee41](https://github.com/qvotaxon/ai-session-stats/commit/116ee414ee7761de9baa2cf071c0029697ba4dea))

## [1.8.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.8.0...v1.8.1) (2026-12-04)


### Bug Fixes

* refuse the Evolve run unless its working folder is empty ([#228](https://github.com/qvotaxon/ai-session-stats/pull/228)) ([6570c58](https://github.com/qvotaxon/ai-session-stats/commit/6570c58b29c563e6cff5d1a98792f8139ee7bfd9))
* run Copilot reports in a fresh, locked-down session ([#168](https://github.com/qvotaxon/ai-session-stats/pull/168)) ([87889c9](https://github.com/qvotaxon/ai-session-stats/commit/87889c9c6a78424550cc13b90bfee980b3a7192e))
* send the skill analysis digest as pure ASCII ([#219](https://github.com/qvotaxon/ai-session-stats/pull/219)) ([11f2110](https://github.com/qvotaxon/ai-session-stats/commit/11f2110f2ec720c72f48615991ebf9c8a96c2462))

## [1.8.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.7.0...v1.8.0) (2026-12-04)


### Features

* **versioning:** read the harness version line before the install path ([#174](https://github.com/qvotaxon/ai-session-stats/pull/174)) ([4573351](https://github.com/qvotaxon/ai-session-stats/commit/457335160cd74bca78b619d147125376a8302790))


### Bug Fixes

* clean up temporary Copilot marketplace caches ([#171](https://github.com/qvotaxon/ai-session-stats/pull/171)) ([6b6dca3](https://github.com/qvotaxon/ai-session-stats/commit/6b6dca39b5ea8a33e89ab2fbe95e19f2c50d8d01))
* lock down Claude report runs like Evolve ([#167](https://github.com/qvotaxon/ai-session-stats/pull/167)) ([8e3451a](https://github.com/qvotaxon/ai-session-stats/commit/8e3451a36bde09e5fe6d81be984dab27d034b498))
* stop serving the API token in the SPA index page ([#177](https://github.com/qvotaxon/ai-session-stats/pull/177)) ([d572865](https://github.com/qvotaxon/ai-session-stats/commit/d57286510050b7e31342213ffcee720948353de0))

## [1.7.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.6.0...v1.7.0) (2026-11-29)


### Features

* add a verifying install script for first installs ([#161](https://github.com/qvotaxon/ai-session-stats/pull/161)) ([2e4af9c](https://github.com/qvotaxon/ai-session-stats/commit/2e4af9c927d4abf9244c48be71d2170ccba9e66c))
* make provenance verification mandatory in the updater ([#157](https://github.com/qvotaxon/ai-session-stats/pull/157)) ([431669d](https://github.com/qvotaxon/ai-session-stats/commit/431669d709af5f080ec89a56bd22430dc7ecdaca))

## [1.6.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.5.0...v1.6.0) (2026-11-29)


### Features

* publish the installer attestation bundle as a release asset ([#159](https://github.com/qvotaxon/ai-session-stats/pull/159)) ([af07bbe](https://github.com/qvotaxon/ai-session-stats/commit/af07bbeb01b5b7efdd302f3ce42e7a134c224bdf))
* ship a pinned gh and Sigstore trusted root as the updater's provenance verifier ([#150](https://github.com/qvotaxon/ai-session-stats/pull/150)) ([98ae716](https://github.com/qvotaxon/ai-session-stats/commit/98ae716ffdc7c11e6289cb46f171ae5736a14ff3))


### Bug Fixes

* pin the attestation signer workflow in the updater's provenance check ([#144](https://github.com/qvotaxon/ai-session-stats/pull/144)) ([93df60d](https://github.com/qvotaxon/ai-session-stats/commit/93df60d7f3b46695476048149c7cfb5440bbc484))
* treat a verifier that cannot load the Sigstore trusted root as unavailable, not failed ([#148](https://github.com/qvotaxon/ai-session-stats/pull/148)) ([66bb78c](https://github.com/qvotaxon/ai-session-stats/commit/66bb78c6d483c44595ccbf907d2b41eb264702c7))

## [1.5.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.4.1...v1.5.0) (2026-11-28)


### Features

* attest build provenance and SBOM for releases, verify in updater ([#139](https://github.com/qvotaxon/ai-session-stats/pull/139)) ([87da8df](https://github.com/qvotaxon/ai-session-stats/commit/87da8df53fdb4bb654464d104da21330e821ab83))

## [1.4.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.4.0...v1.4.1) (2026-11-28)


### Bug Fixes

* address code scanning findings ([#136](https://github.com/qvotaxon/ai-session-stats/pull/136)) ([ee1a055](https://github.com/qvotaxon/ai-session-stats/commit/ee1a055a49593f41f89c2246581f79f30102bda0))

## [1.4.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.3.0...v1.4.0) (2026-11-28)


### Features

* **evolve:** log analysis duration, input size and output size ([#116](https://github.com/qvotaxon/ai-session-stats/pull/116)) ([7e72b12](https://github.com/qvotaxon/ai-session-stats/commit/7e72b12486950f82a41ba2d7526c40d98440aadf))
* show Claude subscription allowance ([#34](https://github.com/qvotaxon/ai-session-stats/pull/34)) ([9fa278d](https://github.com/qvotaxon/ai-session-stats/commit/9fa278dfaec81a16cc8313c90cef1093cdb308f0))
* **versioning:** configure harness plugin and marketplace names ([#114](https://github.com/qvotaxon/ai-session-stats/pull/114)) ([05d9ffe](https://github.com/qvotaxon/ai-session-stats/commit/05d9ffe49d53406ca117fb48ab56c3ad3a282dc2))


### Bug Fixes

* **evolve:** lock down Evolve's Copilot analysis and remove its leftover session ([#105](https://github.com/qvotaxon/ai-session-stats/pull/105)) ([e2b9bd3](https://github.com/qvotaxon/ai-session-stats/commit/e2b9bd31ee49f770eaae18b288d56a2d2ee68203))
* **evolve:** remove false "uses no AI models" claim from page heading ([#96](https://github.com/qvotaxon/ai-session-stats/pull/96)) ([d255f0d](https://github.com/qvotaxon/ai-session-stats/commit/d255f0d25b8ddaa48f02b36aa4213ade78bebb96)), closes [#49](https://github.com/qvotaxon/ai-session-stats/issues/49)
* **evolve:** say where Evolve's AI requests go ([#123](https://github.com/qvotaxon/ai-session-stats/pull/123)) ([4200305](https://github.com/qvotaxon/ai-session-stats/commit/4200305e953de4a8ee577d49343a74b78c140689))
* keep each host's Serilog logger instead of the static one ([#89](https://github.com/qvotaxon/ai-session-stats/pull/89)) ([2c9aae8](https://github.com/qvotaxon/ai-session-stats/commit/2c9aae86a8d85ccaca600f2cd2058449d7f3e9ca)), closes [#87](https://github.com/qvotaxon/ai-session-stats/issues/87)
* refresh Claude allowance when statusline file already exists ([#37](https://github.com/qvotaxon/ai-session-stats/pull/37)) ([67fcc0a](https://github.com/qvotaxon/ai-session-stats/commit/67fcc0a1b72479010e305a63870375b6448a9c63))
* **reports:** say where report requests go ([#129](https://github.com/qvotaxon/ai-session-stats/pull/129)) ([0cc271b](https://github.com/qvotaxon/ai-session-stats/commit/0cc271bd7a2c008307c46181bf1b54bbf0670723))

## [1.3.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.2.0...v1.3.0) (2026-11-18)


### Features

* add local Evolve skill opportunity analysis ([#28](https://github.com/qvotaxon/ai-session-stats/pull/28)) ([4825c31](https://github.com/qvotaxon/ai-session-stats/commit/4825c31b7d536af8109cf642b860942d8951f2b1))
* add MSDC harness plugin update workflow ([#30](https://github.com/qvotaxon/ai-session-stats/pull/30)) ([3dd858b](https://github.com/qvotaxon/ai-session-stats/commit/3dd858bb4a74549fdcd042a5204413da69b6b596))
* **sessions:** add numbered pagination ([aeae05f](https://github.com/qvotaxon/ai-session-stats/commit/aeae05fbb1513986644d95d85ea8e6556c8c4c3a))


### Bug Fixes

* resolve Copilot harness version detection ([f24e2b7](https://github.com/qvotaxon/ai-session-stats/commit/f24e2b7b2e609e45ea50d56033785e3213d1b4e0))
* serve a loading dashboard before initialization finishes ([#32](https://github.com/qvotaxon/ai-session-stats/pull/32)) ([1ba15a9](https://github.com/qvotaxon/ai-session-stats/commit/1ba15a9cc20e9fc6c5e0ac25239bf0e1226c496b))
* show startup page while server launches ([#31](https://github.com/qvotaxon/ai-session-stats/pull/31)) ([4c3fe7b](https://github.com/qvotaxon/ai-session-stats/commit/4c3fe7b1983f69a73798b8960bfc40d30087f779))

## [1.2.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.1.0...v1.2.0) (2026-11-13)


### Features

* add application log viewer and improve CLI discovery ([#20](https://github.com/qvotaxon/ai-session-stats/pull/20)) ([d697dee](https://github.com/qvotaxon/ai-session-stats/commit/d697deea5bc1efda267513d57ebca5a2a16fd345))
* add dashboard and MSDC harness version insights ([#25](https://github.com/qvotaxon/ai-session-stats/pull/25)) ([5a5c1d8](https://github.com/qvotaxon/ai-session-stats/commit/5a5c1d84cc56244d4ca4da721efdfdf69c9f0a56))
* add offline changelog page and tray navigation ([#22](https://github.com/qvotaxon/ai-session-stats/pull/22)) ([6e929a4](https://github.com/qvotaxon/ai-session-stats/commit/6e929a425227ed646d30c7822bf78b063a65e34b))
* publish manually installable preview releases ([#23](https://github.com/qvotaxon/ai-session-stats/pull/23)) ([d458a0e](https://github.com/qvotaxon/ai-session-stats/commit/d458a0e9c059223d5d4cce8bc485b89d2614be78))


### Bug Fixes

* detect Claude harness versions in JSON-escaped hook output ([#26](https://github.com/qvotaxon/ai-session-stats/pull/26)) ([16bb2b2](https://github.com/qvotaxon/ai-session-stats/commit/16bb2b2750ec5dc61e2be96c239cbb87772fc139))

## [1.1.0](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.6...v1.1.0) (2026-11-12)


### Features

* add a per-user Windows installer that keeps self-update working ([#19](https://github.com/qvotaxon/ai-session-stats/pull/19)) ([cd8770b](https://github.com/qvotaxon/ai-session-stats/commit/cd8770be3e35ff3244a3d02291902f1436db9f94))


### Bug Fixes

* prefer the .cmd shim when locating npm-installed CLIs ([#17](https://github.com/qvotaxon/ai-session-stats/pull/17)) ([4ea038f](https://github.com/qvotaxon/ai-session-stats/commit/4ea038fcea098fcddb5aa15f172dfe96517fa451))

## [1.0.6](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.5...v1.0.6) (2026-11-11)


No user-facing changes.

## [1.0.5](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.4...v1.0.5) (2026-11-11)


### Bug Fixes

* wait longer for the updated server and retry locked directory moves ([#13](https://github.com/qvotaxon/ai-session-stats/pull/13)) ([b021923](https://github.com/qvotaxon/ai-session-stats/commit/b021923c813970152bc16aa18484f04fcdc0f4d1))

## [1.0.4](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.3...v1.0.4) (2026-11-10)


### Bug Fixes

* handle release readiness, update errors, and lock cleanup ([#11](https://github.com/qvotaxon/ai-session-stats/pull/11)) ([71c026d](https://github.com/qvotaxon/ai-session-stats/commit/71c026dc04b1612ee00ecb880a926d4a2dba5269))

## [1.0.3](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.2...v1.0.3) (2026-11-10)


### Bug Fixes

* run tray updates silently in the background ([#9](https://github.com/qvotaxon/ai-session-stats/pull/9)) ([fafa2ad](https://github.com/qvotaxon/ai-session-stats/commit/fafa2adb224a907faf180d15f2e02f742195a927))

## [1.0.2](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.1...v1.0.2) (2026-11-10)


### Bug Fixes

* handle updater task launch errors and application file locks ([#7](https://github.com/qvotaxon/ai-session-stats/pull/7)) ([585fe55](https://github.com/qvotaxon/ai-session-stats/commit/585fe55f5bb6f931c3d7f64751572887265825de))

## [1.0.1](https://github.com/qvotaxon/ai-session-stats/compare/v1.0.0...v1.0.1) (2026-11-10)


No user-facing changes.

## 1.0.0 (2026-11-10)


### Features

* add automatic tray updates ([43ec103](https://github.com/qvotaxon/ai-session-stats/commit/43ec1033af9025cddad3411b553792eef7c7f688))
