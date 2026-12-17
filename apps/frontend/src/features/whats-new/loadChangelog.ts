/**
 * Loads the parser and the bundled changelog on demand, so neither is in the main bundle: they are only needed when the
 * installed version differs from the last one shown. Kept in its own module so a test can make it fail.
 */
export const loadChangelog = async () => {
  const [{ parseReleases, summarise }, { default: markdown }] = await Promise.all([
    import("./parseChangelog"),
    import("../../../../../CHANGELOG.md?raw"),
  ]);
  return { releases: parseReleases(markdown), summarise };
};
