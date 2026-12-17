const KEY = "si-updated-to";
const VERSION = /^\d+\.\d+\.\d+(-preview)?$/;

/** Called just before the page reloads after a successful update, so the reloaded page can say what happened. */
export const rememberUpdate = (version: string): void => {
  try {
    if (VERSION.test(version)) window.sessionStorage.setItem(KEY, version);
  } catch {
    // Storage may be blocked: the update still succeeded, only the message is lost.
  }
};

/** The version of an update that just finished, once; null when there is none. */
export const takeUpdateNotice = (): string | null => {
  try {
    const version = window.sessionStorage.getItem(KEY);
    window.sessionStorage.removeItem(KEY);
    return version !== null && VERSION.test(version) ? version : null;
  } catch {
    return null;
  }
};
