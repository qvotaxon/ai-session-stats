/**
 * What was searched for in Sessions, kept in the memory of the open tab only: a search can be the name of a client or a
 * person, and a browser writes addresses, history state and web storage to disk. The address holds a random key in its
 * place, so every history entry keeps its own text, and a reload finds none. No limit: a dropped text would break Back.
 */
const texts = new Map<string, string>();

/** A new key for this text; an empty search has none. */
export const keepSearch = (text: string): string | undefined => {
  if (text === "") return undefined;
  // Random, not a counter: after a reload a counter would start again and find the text of another entry.
  const key = crypto.randomUUID();
  texts.set(key, text);
  return key;
};

export const searchText = (key: string | undefined): string => (key === undefined ? "" : (texts.get(key) ?? ""));

/** Test hook: an empty memory, as after a reload. */
export const forgetSearches = () => texts.clear();
