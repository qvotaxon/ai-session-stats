// The /api/v1/usage-history routes of the mock API (docs/api-contract.md), with made-up data.
// Choose the state with MOCK_USAGE=<scene>, or on a running server with POST /mock/usage-scene/<scene>.
// The consent texts are read from docs/privacy/consent-texts-v1.md, so that screenshots show the real words.
import { readFileSync } from "node:fs";

const doc = readFileSync(new URL("../../../docs/privacy/consent-texts-v1.md", import.meta.url), "utf8").replaceAll(
    "\r\n",
    "\n",
);

/** The paragraphs between the two "---" lines that follow a heading of the document. */
const paragraphs = (heading) => doc.slice(doc.indexOf(heading)).split("\n---\n")[1].trim().split("\n\n");

const labelled = (paragraph) => {
    const match = /^([^.:]{1,60}): (.*)$/s.exec(paragraph);
    return match ? { label: match[1], text: match[2] } : { label: null, text: paragraph };
};

const consentText = (kind, form) => {
    const [title, versionLabel, ...rest] = paragraphs(`### \`${kind}\`: DefaultFolder, ${form}\n`);
    const more = rest.indexOf("More information");
    return {
        title,
        versionLabel,
        // The document holds no markup: the first paragraph is the one the app shows in bold.
        parts: rest.slice(0, more).map((paragraph, index) => ({ ...labelled(paragraph), strong: index === 0 })),
        moreInformation: rest.slice(more + 1).map((paragraph) => {
            const { label, text } = labelled(paragraph);
            return { heading: label, text };
        }),
    };
};

const message = (name) => paragraphs(`### \`${name}\``)[0];

const blockParagraphs = paragraphs("## Own-sessions block");
const [heading, warning] = blockParagraphs;
const [confirmation, consequence, record] = blockParagraphs.slice(-3);
const block = { heading, warning, confirmation, consequence, record };
const reasonOf = (name) => labelled(blockParagraphs.find((paragraph) => paragraph.startsWith(`${name}: `))).text;

const raisedOwner = [{ source: "claude", kind: "other-owner", reason: reasonOf("OtherOwner") }];
const raisedDrive = [{ source: "copilot", kind: "not-local", reason: reasonOf("NotLocal") }];

/** What each scene changes on: history given, names not asked, nothing raised, a readable store. */
const BASE = {
    history: "given",
    names: "not-asked",
    asks: [],
    stored: true,
    raised: [],
    confirmable: true,
    paused: false,
    clearPending: false,
    storeUnreadable: false,
    heldSessions: 0,
    projectKey: "present",
    namesHeld: false,
    aside: false,
};

const SCENES = {
    "prompt-normal": { history: "not-asked", asks: ["usage-history"], stored: false },
    "prompt-stored": { history: "record-missing", asks: ["usage-history"] },
    "lost-record": { history: "record-missing", asks: ["usage-history"], namesHeld: true, aside: true },
    "lost-names": { namesHeld: true },
    "own-sessions": { history: "not-asked", asks: ["usage-history"], stored: false, raised: raisedOwner },
    "names-question": { asks: ["agent-names"] },
    paused: { names: "given", raised: raisedOwner, paused: true, namesHeld: true },
    "not-given": { history: "declined", stored: false },
    given: { names: "given", namesHeld: true },
    "cannot-check": { history: "declined", stored: false, raised: raisedDrive, confirmable: false },
    "held-names": { names: "declined", namesHeld: true },
    "unfinished-clear": { clearPending: true },
    "unreadable-store": { storeUnreadable: true, heldSessions: 2 },
    "missing-key": { projectKey: "missing" },
    "new-text-pending": {
        history: "new-text-pending",
        names: "new-text-pending",
        asks: ["usage-history", "agent-names"],
        namesHeld: true,
    },
    "new-text-declined": { history: "new-text-declined", names: "new-text-declined", namesHeld: true },
};

const pick = (name) => ({ ...BASE, ...(SCENES[name] ?? SCENES["not-given"]) });

let state = pick(process.env.MOCK_USAGE ?? "not-given");

const kindView = (kind, consentState) => {
    const form = (kind === "usage-history" ? state.stored : state.namesHeld) ? "stored-data" : "normal";
    return {
        state: consentState,
        asks: state.asks.includes(kind),
        version: 1,
        revision: 1,
        variant: "default-folder",
        form,
        text: consentText(kind, form === "normal" ? "Normal" : "StoredData"),
    };
};

const consentView = () => {
    const blocked = state.raised.length > 0 && !state.confirmable;
    const paused = message("Paused");
    const [title, context] = paused.slice(0, paused.indexOf(". ") + 1).split(", because ");
    const notices = [
        [blocked && state.history !== "given", "cannot-switch-on", "CannotSwitchOn"],
        [blocked, "cannot-check", "CannotCheck"],
        [state.paused, "paused", "Paused"],
        [state.paused && state.confirmable, "resume", "Resume"],
        [state.paused, "not-while-paused", "NotWhilePaused"],
        [state.history === "record-missing" && state.stored, "stored-without-record", "StoredWithoutRecord"],
        [state.history === "record-missing" && state.stored, "record-lost", "RecordLost"],
        [
            state.history === "given" && state.names === "not-asked" && state.namesHeld,
            "names-record-lost",
            "NamesRecordLost",
        ],
        [state.history.startsWith("new-text-"), "history-earlier-permission", "HistoryEarlierPermission"],
        [state.names.startsWith("new-text-"), "names-earlier-permission", "NamesEarlierPermission"],
    ];
    return {
        usageHistory: kindView("usage-history", state.history),
        agentNames: kindView("agent-names", state.names),
        ownSessions: {
            flagRaised: state.raised.length > 0,
            confirmable: state.confirmable,
            paused: state.paused,
            raised: state.raised,
            block: state.raised.length > 0 && state.confirmable ? block : null,
            banner: state.paused ? { title, context } : null,
            notices: notices.filter(([when]) => when).map(([, id, name]) => ({ id, text: message(name) })),
        },
    };
};

const summary = () => ({
    months: state.stored ? 3 : 0,
    earliestDay: state.stored ? "2026-10-05" : null,
    rows: state.stored ? 1200 : 0,
    bytes: state.stored ? 345_678 : 0,
    namesHeld: state.namesHeld,
    nameRows: state.namesHeld ? 40 : 0,
});

const usageHistory = () => {
    const recording = state.history === "given" && !state.paused;
    const reason = !recording
        ? "history-not-recording"
        : state.clearPending
          ? "clear-not-finished"
          : state.projectKey === "present"
            ? "project-key-present"
            : null;
    return {
        usageHistory: state.history,
        agentNames: state.names,
        usageHistoryText: { current: 1, given: state.history === "given" ? 1 : null },
        agentNamesText: { current: 1, given: state.names === "given" ? 1 : null },
        clearPending: state.clearPending,
        storeUnreadable: state.storeUnreadable,
        excludedSessionsUnreadable: false,
        ...(state.clearPending ? {} : { heldSessions: state.heldSessions }),
        projectKey: state.projectKey,
        summary: state.clearPending ? null : summary(),
        asideConsentFiles: state.clearPending
            ? null
            : state.aside && state.stored
              ? [{ name: "consents.unreadable-20261220T100000Z.json", bytes: 512 }]
              : [],
        dataFolder: "D:\\Example\\SessionInsights",
        folderFlags: {
            dataRootConfigured: false,
            dataRootSynchronised: false,
            dataRootNetwork: false,
            sourceOrConfigFolderConfigured: false,
            processUserDiffersFromSourceOwner: false,
            needsOwnSessionsConfirmation: state.raised.length > 0,
        },
        actions: {
            clear: state.stored ? { available: true, reason: null } : { available: false, reason: "nothing-to-clear" },
            newProjectKey: { available: reason === null, reason },
        },
    };
};

const answer = ({ kind, action }) => {
    const next = { give: "given", decline: "declined", withdraw: "withdrawn" }[action];
    const asks = state.asks.filter((asked) => asked !== kind);
    if (action !== "withdraw") {
        // The names question follows a give of the history.
        if (kind === "usage-history") {
            state = { ...state, history: next, asks: action === "give" ? [...asks, "agent-names"] : asks };
            if (action === "give") state.paused = false;
        } else state = { ...state, names: next, asks };
        return { deleted: null };
    }
    const names = state.namesHeld ? 40 : 0;
    if (kind === "agent-names") {
        state = { ...state, names: next, asks, namesHeld: false };
        return { deleted: { months: 0, rows: 0, bytes: null, nameRows: names } };
    }
    const { months, rows, bytes } = summary();
    state = { ...state, history: next, names: "not-asked", asks, stored: false, namesHeld: false, paused: false };
    return { deleted: { months, rows, bytes, nameRows: names } };
};

/** Answers a usage-history request; returns false for any other path. */
export const usageHistoryRoutes = (req, res, pathname, send) => {
    const scene = /^\/mock\/usage-scene\/([a-z-]+)$/.exec(pathname)?.[1];
    if (scene && req.method === "POST") {
        state = pick(scene);
        send(res, 200, { scene });
        return true;
    }
    const route = `${req.method} ${pathname.replace("/api/v1/usage-history", "")}`;
    if (!pathname.startsWith("/api/v1/usage-history")) return false;
    if (route === "GET ") send(res, 200, usageHistory());
    else if (route === "GET /consent") send(res, 200, consentView());
    else if (route === "PUT /consent") {
        let body = "";
        req.on("data", (chunk) => (body += chunk));
        req.on("end", () => send(res, 200, answer(JSON.parse(body))));
    } else if (route === "DELETE ") {
        if (state.clearPending) {
            send(res, 409, { status: 409, code: "clear-not-finished" }, "application/problem+json");
        } else {
            state = { ...state, stored: false, namesHeld: false };
            send(res, 200, { result: "done" });
        }
    } else if (route === "GET /export") send(res, 200, { exportedAt: new Date().toISOString(), rows: [] });
    else if (route === "POST /project-key") {
        state = { ...state, projectKey: "present" };
        send(res, 200, { result: "created" });
    } else send(res, 404, { status: 404, title: "Not found" }, "application/problem+json");
    return true;
};
