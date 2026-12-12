import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import dns from "node:dns/promises";
import net from "node:net";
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

function start(hash = "") {
  const timers = new Map();
  const images = [];
  const message = { textContent: "" };
  let nextTimer = 0;
  let redirected;
  const context = {
    URLSearchParams,
    location: { hash, replace: (url) => (redirected = url) },
    document: { getElementById: () => message },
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
    get redirected() {
      return redirected;
    },
    tick(delay) {
      const entry = [...timers.entries()].find(([, timer]) => timer.delay === delay);
      assert.ok(entry, `No ${delay}ms timer`);
      timers.delete(entry[0]);
      entry[1].callback();
    },
  };
}

function connectOutcome(port, host) {
  return new Promise((resolve) => {
    const socket = net.connect(port, host);
    socket.once("connect", () => {
      socket.destroy();
      resolve("connected");
    });
    socket.once("error", (error) => resolve(error.code));
  });
}

test("evidence: the name localhost reaches a listener that 127.0.0.1 does not", async (t) => {
  const addresses = await dns.lookup("localhost", { all: true });
  t.diagnostic(`localhost resolves to ${addresses.map((a) => a.address).join(", ")}`);
  if (!addresses.some((a) => a.family === 6)) {
    t.skip("localhost has no IPv6 address on this machine, so there is no alternate listener to reach");
    return;
  }
  const alternate = net.createServer();
  try {
    await new Promise((resolve, reject) => {
      alternate.once("error", reject);
      alternate.listen(0, "::1", resolve);
    });
  } catch {
    t.skip("cannot listen on ::1 on this machine");
    return;
  }
  try {
    const { port } = alternate.address();
    assert.equal(await connectOutcome(port, "127.0.0.1"), "ECONNREFUSED");
    assert.equal(await connectOutcome(port, "localhost"), "connected");
  } finally {
    alternate.close();
  }
});

test("addresses the server by 127.0.0.1 and never by the name localhost", () => {
  assert.doesNotMatch(html, /localhost/i);
  assert.match(script, /http:\/\/127\.0\.0\.1:\$\{Number\(port\)\}/);
});

test("retries until the server responds, then opens the dashboard", () => {
  const page = start("#port=5180");
  assert.match(page.images[0].src, /^http:\/\/127\.0\.0\.1:5180\/startup-probe\.svg\?/);
  page.images[0].onerror();
  page.tick(1000);
  assert.equal(page.images.length, 2);
  page.images[1].onload();
  assert.equal(page.redirected, "http://127.0.0.1:5180/");
});

test("retries a stalled probe and ignores its late response", () => {
  const page = start("#port=1234&path=changelog");
  page.tick(5000);
  page.images[0].onload();
  assert.equal(page.redirected, undefined);
  page.tick(1000);
  page.images[1].onload();
  assert.equal(page.redirected, "http://127.0.0.1:1234/changelog");
});

test("explains a long wait and rejects invalid ports", () => {
  const page = start();
  page.tick(30000);
  assert.match(page.message.textContent, /Still waiting/);
  const invalid = start("#port=99999");
  assert.match(invalid.message.textContent, /invalid/);
  assert.equal(invalid.images.length, 0);
  const malformed = start("#port=5180@evil.example&path=//evil.example");
  assert.match(malformed.message.textContent, /invalid/);
  assert.equal(malformed.images.length, 0);
});
