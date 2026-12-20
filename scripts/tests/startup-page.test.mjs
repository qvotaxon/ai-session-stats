import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import vm from "node:vm";

const html = readFileSync(new URL("../../apps/frontend/public/starting.html", import.meta.url), "utf8");
const scriptStartTag = "<script>";
const scriptEndTag = "</script>";
const scriptStart = html.indexOf(scriptStartTag);
const scriptEnd = html.indexOf(scriptEndTag, scriptStart + scriptStartTag.length);
assert.notEqual(scriptStart, -1, "The startup page must contain a script");
assert.notEqual(scriptEnd, -1, "The startup page script must be closed");
const script = html.slice(scriptStart + scriptStartTag.length, scriptEnd);
const markup = html.slice(0, scriptStart) + html.slice(scriptEnd + scriptEndTag.length);

const readyHeading = "Session Insights is ready";
const readyText = "If the dashboard does not open in a new tab, open Session Insights from the tray icon or the Start Menu.";
const timeoutHeading = "Session Insights did not start";
const timeoutText = "Nothing was opened. Start it from the Start Menu, or choose Restart in the tray icon menu.";
const startingHeading = "Starting Session Insights";

// The page may read only location.hash. Any other use of location, document.location or a browsing-context global
// throws: the context defines no window, open, top or parent, so a reference to one is a ReferenceError.
function start(hash = "") {
  const timers = new Map();
  const images = [];
  const message = { textContent: "" };
  const spinner = { hidden: false };
  const heading = { textContent: startingHeading };
  let nextTimer = 0;
  const refuse = (what) => {
    throw new Error(`The page touched ${what}`);
  };
  const location = new Proxy(
    {},
    {
      get: (_, property) => (property === "hash" ? hash : refuse(`location.${String(property)}`)),
      set: (_, property) => refuse(`location.${String(property)} (set)`),
      has: () => refuse("location (has)"),
      defineProperty: () => refuse("location (define)"),
    },
  );
  const document = new Proxy(
    { getElementById: (id) => (id === "spinner" ? spinner : id === "heading" ? heading : message) },
    { get: (target, property) => (property === "getElementById" ? target.getElementById : refuse(`document.${String(property)}`)) },
  );
  const context = {
    URLSearchParams,
    location,
    document,
    Image: class {
      constructor() {
        images.push(this);
      }
    },
    setTimeout: (callback, delay) => {
      const id = ++nextTimer;
      timers.set(id, { callback, delay });
      return id;
    },
    clearTimeout: (id) => timers.delete(id),
  };
  vm.runInNewContext(script, context);
  return {
    images,
    message,
    heading,
    spinner,
    get pendingDelays() {
      return [...timers.values()].map((timer) => timer.delay);
    },
    tick(delay) {
      const entry = [...timers.entries()].find(([, timer]) => timer.delay === delay);
      assert.ok(entry, `No ${delay}ms timer`);
      timers.delete(entry[0]);
      entry[1].callback();
    },
  };
}

test("addresses the server by 127.0.0.1 and never by the name localhost", () => {
  assert.doesNotMatch(html, /localhost/i);
  assert.match(script, /http:\/\/127\.0\.0\.1:\$\{Number\(port\)\}/);
});

test("starts with progress text that promises no automatic open", () => {
  const page = start("#port=5180");
  assert.match(html, /<h1 id="heading">Starting Session Insights<\/h1>/);
  assert.equal(page.heading.textContent, startingHeading);
  assert.match(html, /<p id="message">Waiting for the server to answer\.<\/p>/);
  assert.equal(page.spinner.hidden, false);
  assert.match(page.images[0].src, /^http:\/\/127\.0\.0\.1:5180\/startup-probe\.svg\?/);
});

test("retries until the server responds, then shows the ready text and stops", () => {
  const page = start("#port=5180");
  page.images[0].onerror();
  page.tick(1000);
  assert.equal(page.images.length, 2);
  page.images[1].onload();
  assert.equal(page.message.textContent, readyText);
  assert.equal(page.heading.textContent, readyHeading);
  assert.equal(page.spinner.hidden, true);
  assert.deepEqual(page.pendingDelays, [], "the 30 s timer, the 200 s timer and the probe timers are cancelled");
  assert.equal(page.images.length, 2, "no probe follows");
});

test("the ready text is not overwritten by a late timer", () => {
  const page = start("#port=5180");
  page.images[0].onload();
  assert.throws(() => page.tick(30000));
  assert.throws(() => page.tick(200000));
  assert.equal(page.message.textContent, readyText);
  assert.equal(page.heading.textContent, readyHeading);
});

test("retries a stalled probe and ignores its late response", () => {
  const page = start("#port=1234");
  page.tick(5000);
  page.images[0].onload();
  assert.notEqual(page.message.textContent, readyText);
  assert.equal(page.heading.textContent, startingHeading);
  assert.equal(page.spinner.hidden, false);
  page.tick(1000);
  page.images[1].onload();
  assert.equal(page.message.textContent, readyText);
  assert.equal(page.heading.textContent, readyHeading);
});

test("explains a long wait", () => {
  const page = start();
  page.tick(30000);
  assert.match(page.message.textContent, /Still waiting for the server/);
  assert.equal(page.spinner.hidden, false);
});

test("gives up after 200 seconds, stops probing and ignores a late answer", () => {
  const page = start("#port=5180");
  page.images[0].onerror();
  page.tick(200000);
  assert.equal(page.message.textContent, timeoutText);
  assert.equal(page.heading.textContent, timeoutHeading);
  assert.equal(page.spinner.hidden, true);
  assert.deepEqual(page.pendingDelays, [], "no timer is left, so no probe follows");
  page.images[0].onload();
  assert.equal(page.message.textContent, timeoutText);
  assert.equal(page.heading.textContent, timeoutHeading);
});

test("rejects invalid ports", () => {
  for (const hash of ["#port=99999", "#port=0", "#port=5180@evil.example&path=//evil.example"]) {
    const page = start(hash);
    assert.match(page.message.textContent, /invalid/);
    assert.equal(page.images.length, 0);
  }
});

test("ignores the path value that the launchers still send", () => {
  const page = start("#port=5180&path=changelog");
  page.images[0].onload();
  assert.equal(page.message.textContent, readyText);
  assert.equal(page.heading.textContent, readyHeading);
});

test("the page uses only the tags it needs and has no way to navigate", () => {
  const tags = new Set([...markup.matchAll(/<([a-z][a-z0-9]*)/gi)].map((match) => match[1].toLowerCase()));
  const allowed = ["html", "head", "meta", "title", "style", "body", "main", "div", "h1", "p", "noscript"];
  assert.deepEqual([...tags].filter((tag) => !allowed.includes(tag)), []);
  for (const meta of markup.match(/<meta[^>]*>/gi) ?? []) {
    assert.match(meta, /charset=|name="viewport"/);
    assert.doesNotMatch(meta, /http-equiv|refresh/i);
  }
  assert.doesNotMatch(markup, /\b(href|src|action|formaction)\s*=/i);
  assert.match(markup, /<noscript>JavaScript is required to show when Session Insights is ready\.<\/noscript>/);
});

test("the page gives up later than the Start Menu launcher stops waiting", () => {
  const giveUp = Number(/const GIVE_UP_MS = (\d+);/.exec(script)?.[1]);
  assert.ok(giveUp > 0, "GIVE_UP_MS is defined");
  const launcher = readFileSync(new URL("../../apps/app/src/StartPath.cs", import.meta.url), "utf8");
  const wait = Number(/HealthWait = TimeSpan\.FromSeconds\((\d+)\)/.exec(launcher)?.[1]);
  assert.ok(wait > 0, "the launcher's wait is found");
  assert.ok(giveUp > wait * 1000, "GIVE_UP_MS is greater than the launcher's wait");
});

test("the page gives up later than the tray stops waiting for a pending open", () => {
  const giveUp = Number(/const GIVE_UP_MS = (\d+);/.exec(script)?.[1]);
  const tray = readFileSync(new URL("../tray.ps1", import.meta.url), "utf8");
  const wait = Number(/\$script:pendingOpenSeconds = (\d+)/.exec(tray)?.[1]);
  assert.ok(wait > 0, "the tray's pending-open deadline is found");
  assert.ok(giveUp > wait * 1000, "GIVE_UP_MS is greater than the tray's pending-open deadline");
});
