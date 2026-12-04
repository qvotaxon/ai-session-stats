// The API token reaches the SPA in the URL fragment of the launcher's URL and is kept for the lifetime of the tab.
// This module must stay free of app imports: it runs before anything else (see bootstrapToken.ts).

export const TOKEN_STORAGE_KEY = "session-insights-token";

const TOKEN_PATTERN = /^[A-Za-z0-9_-]{43}$/;

let memoryToken: string | null = null;

const writeStorage = (token: string): void => {
  try {
    window.sessionStorage.setItem(TOKEN_STORAGE_KEY, token);
    memoryToken = null;
  } catch {
    // Storage can be unavailable; the in-memory copy covers the page's lifetime.
    memoryToken = token;
  }
};

/** Returns the token kept for this tab, or null when there is none. */
export const readStoredToken = (): string | null => {
  try {
    const stored = window.sessionStorage.getItem(TOKEN_STORAGE_KEY);
    if (stored && TOKEN_PATTERN.test(stored)) return stored;
  } catch {
    // Storage is unavailable: use the in-memory copy.
  }
  return memoryToken;
};

/** Keeps a valid `token` fragment value for this tab and removes the fragment from the address. */
export const captureTokenFromFragment = (): void => {
  const params = new URLSearchParams(window.location.hash.slice(1));
  if (!params.has("token")) return;

  const token = params.get("token") ?? "";
  if (TOKEN_PATTERN.test(token)) {
    writeStorage(token);
  }
  window.history.replaceState(window.history.state, "", window.location.pathname + window.location.search);
};
