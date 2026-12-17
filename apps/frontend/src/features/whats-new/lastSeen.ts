export const LAST_SEEN_KEY = "si-whats-new-seen";
const VERSION = /^\d+\.\d+\.\d+$/;
/** True for a plain `x.y.z` version, the only kind that is ever stored. */
export const isPlainVersion = (value: string): boolean => VERSION.test(value);

/**
 * The last version whose what's-new was shown: a version string, never personal data, kept only in this browser.
 * Null when there is none (or the stored value is not a plain version); "unavailable" when storage cannot be read,
 * in which case the popup stays closed rather than reopening on every load.
 */
export const readLastSeen = (): string | null | "unavailable" => {
  try {
    const value = window.localStorage.getItem(LAST_SEEN_KEY);
    return value !== null && VERSION.test(value) ? value : null;
  } catch {
    return "unavailable";
  }
};

/** Stores a plain `x.y.z` version. True only when it was written; a preview or source version writes nothing. */
export const writeLastSeen = (version: string): boolean => {
  if (!VERSION.test(version)) return false;
  try {
    window.localStorage.setItem(LAST_SEEN_KEY, version);
    return true;
  } catch {
    return false;
  }
};
