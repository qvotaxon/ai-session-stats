/** Dates of ISO weeks, as the Working style page names them: dates only, never a time of day or a count of days. */

const MONTHS = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"] as const;

type Day = { year: number; month: number; day: number };

const toDay = (date: Date): Day => ({ year: date.getUTCFullYear(), month: date.getUTCMonth(), day: date.getUTCDate() });

/** The Monday of an ISO week id such as `2026-W50`. */
export const weekMonday = (weekId: string): Day => {
  const match = /^(\d{4})-W(\d{2})$/.exec(weekId);
  if (!match) throw new Error(`Not an ISO week id: ${weekId}`);
  const [year, week] = [Number(match[1]), Number(match[2])];
  // 4 January is always in week 1; step back to that week's Monday, then forward whole weeks.
  const fourth = new Date(Date.UTC(year, 0, 4));
  const monday = new Date(fourth.getTime() - ((fourth.getUTCDay() + 6) % 7) * 86_400_000);
  return toDay(new Date(monday.getTime() + (week - 1) * 7 * 86_400_000));
};

const label = ({ day, month }: Day) => `${day} ${MONTHS[month]}`;

/** "Week of 7 Dec". */
export const formatWeekOf = (weekId: string): string => `Week of ${label(weekMonday(weekId))}`;

/** "7 Dec", the week's Monday. */
export const formatWeekStart = (weekId: string): string => label(weekMonday(weekId));

/** The dates from the Monday of the week to today: "14 to 16 Dec", "28 Dec to 3 Jan", or one date on the Monday. */
export const formatWeekSpan = (weekId: string, today: Date): string => {
  const from = weekMonday(weekId);
  const to: Day = { year: today.getFullYear(), month: today.getMonth(), day: today.getDate() };
  if (Date.UTC(to.year, to.month, to.day) <= Date.UTC(from.year, from.month, from.day)) return label(from);
  return from.month === to.month ? `${from.day} to ${label(to)}` : `${label(from)} to ${label(to)}`;
};
