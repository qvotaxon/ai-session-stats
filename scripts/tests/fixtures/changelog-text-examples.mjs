// Valid changelog texts, shared by the tests of check-pr-changelog.mjs and release-please: what the check
// accepts and what release-please makes of it must stay the same. `entries` is what the changelog shows,
// without the pull request number.

const BEGIN = 'BEGIN_COMMIT_OVERRIDE';
const END = 'END_COMMIT_OVERRIDE';

const block = (...entries) => `## Changelog text\n\n${BEGIN}\n${entries.join('\n\n')}\n${END}\n`;

export const VALID_EXAMPLES = [
  {
    name: 'one entry',
    title: 'feat: show delivered points per sprint',
    number: 123,
    body: `Refs #7\n\n${block('feat: Show delivered points per sprint (#123)')}`,
    entries: [{ type: 'feat', text: 'Show delivered points per sprint' }],
  },
  {
    name: 'three entries under a feat title',
    title: 'feat: show delivered points per sprint',
    number: 123,
    body: block(
      'feat: Show delivered points per sprint (#123)',
      'fix: Keep your filter when you open a session (#123)',
      'perf: Open the overview faster (#123)',
    ),
    entries: [
      { type: 'feat', text: 'Show delivered points per sprint' },
      { type: 'fix', text: 'Keep your filter when you open a session' },
      { type: 'perf', text: 'Open the overview faster' },
    ],
  },
  {
    name: 'breaking first entry',
    title: 'feat!: drop the old export format',
    number: 45,
    body: block('feat!: Export sessions in the new format only (#45)', 'feat: Choose where to save an export (#45)'),
    entries: [
      { type: 'feat', breaking: true, text: 'Export sessions in the new format only' },
      { type: 'feat', text: 'Choose where to save an export' },
    ],
  },
  {
    name: 'title with a scope',
    title: 'fix(tray): notice text',
    number: 9,
    body: block('fix: Show the whole notice in the tray (#9)'),
    entries: [{ type: 'fix', text: 'Show the whole notice in the tray' }],
  },
  {
    name: 'CRLF line breaks',
    title: 'fix: keep the filter',
    number: 10,
    body: block('fix: Keep your filter (#10)', 'fix: Keep your sort order (#10)').replaceAll('\n', '\r\n'),
    entries: [
      { type: 'fix', text: 'Keep your filter' },
      { type: 'fix', text: 'Keep your sort order' },
    ],
  },
];
