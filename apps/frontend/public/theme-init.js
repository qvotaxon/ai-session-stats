/* global window, document */
// Sets the dark class on <html> before the first paint, so a dark theme never flashes light.
// A same-origin file, because the backend CSP allows no inline script. It reads the theme the user stored
// (si-theme) or the OS preference and sends nothing anywhere. ThemeProvider (src/common/theme) owns the class
// after load and uses the same rule: "dark" is dark, "light" is light, anything else follows the OS.
(function () {
  var stored = null;
  try {
    stored = window.localStorage.getItem("si-theme");
  } catch {
    // Storage is blocked: follow the OS.
  }
  var dark = stored === "dark";
  if (stored !== "dark" && stored !== "light") {
    try {
      dark = window.matchMedia("(prefers-color-scheme: dark)").matches;
    } catch {
      // No matchMedia: stay light.
    }
  }
  if (dark) document.documentElement.classList.add("dark");
})();
