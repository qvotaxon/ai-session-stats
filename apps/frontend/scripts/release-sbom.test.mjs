import { execFileSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { afterAll, describe, expect, it } from "vitest";
import { check, stage } from "./release-sbom.mjs";

// Every folder a test creates, so that only those are removed afterwards.
const created = [];
const tempFolder = (prefix) => {
    // The long form of the path, as Vite reports modules; the temp folder can be a short name on Windows.
    const folder = realpathSync.native(mkdtempSync(path.join(tmpdir(), prefix)));
    created.push(folder);
    return folder;
};
afterAll(() => {
    for (const folder of created) rmSync(folder, { recursive: true, force: true });
});

const REQUIRED = [
    "react",
    "react-dom",
    "tailwindcss",
    "tw-animate-css",
    "@fontsource-variable/inter",
    "@fontsource-variable/jetbrains-mono",
];

const APP_CSS = `@import "tailwindcss";
@import "tw-animate-css";
@import "@fontsource-variable/inter/wght.css";
@import "@fontsource-variable/jetbrains-mono/wght.css";
`;

const storeDir = (name, version) => `node_modules/.pnpm/${name.replace("/", "+")}@${version}/node_modules/${name}`;

/** A made-up app: the required packages, one build plugin and whatever a test adds. */
function project({
    css = APP_CSS,
    files = {},
    packages = {},
    dependencies = ["react", "react-dom", "@tailwindcss/vite", "radix-ui"],
    modules = [],
    assets = [],
    lockExtra = [],
} = {}) {
    const root = tempFolder("sbom-").replaceAll("\\", "/");
    const write = (file, text) => {
        const full = path.resolve(root, file);
        mkdirSync(path.dirname(full), { recursive: true });
        writeFileSync(full, text);
    };
    const all = { ...Object.fromEntries(REQUIRED.map((name) => [name, {}])), ...packages };
    for (const [name, { version = "1.0.0", ...manifest }] of Object.entries(all)) {
        const text = JSON.stringify({ name, version, ...manifest });
        write(`${storeDir(name, version)}/package.json`, text);
        // Stands in for the link pnpm makes for a direct dependency.
        write(`node_modules/${name}/package.json`, text);
    }
    write(
        "package.json",
        JSON.stringify({ dependencies: Object.fromEntries(dependencies.map((name) => [name, "^1"])) }),
    );
    write("src/index.css", css);
    for (const [file, text] of Object.entries(files)) write(file, text);

    const keys = [...Object.entries(all).map(([name, { version = "1.0.0" }]) => `${name}@${version}`), ...lockExtra];
    const quote = (key) => (key.startsWith("@") ? `'${key}'` : key);
    write(
        "lock.yaml",
        [
            "lockfileVersion: '9.0'",
            "",
            "importers:",
            "",
            "  apps/frontend:",
            "    dependencies: {}",
            "",
            "packages:",
            "",
            ...keys.flatMap((key) => [`  ${quote(key)}:`, `    resolution: {integrity: sha512-${key}}`, ""]),
            "  vitest@5.0.0:",
            "    resolution: {integrity: sha512-vitest}",
            "",
            "snapshots:",
            "",
            ...keys.flatMap((key) => [`  ${quote(key)}: {}`, ""]),
            "  vitest@5.0.0(react@1.0.0):",
            "    dependencies:",
            "      react: 1.0.0",
            "",
        ].join("\r\n"),
    );

    const bundled = ["react", "react-dom"].map((name) => `${root}/${storeDir(name, "1.0.0")}/index.js`);
    write(
        "record.json",
        JSON.stringify({ root, moduleIds: [`${root}/src/index.css`, ...bundled, ...modules], assets }),
    );
    const run = () => {
        stage(`${root}/record.json`, `${root}/lock.yaml`, `${root}/out/pnpm-lock.yaml`, `${root}/out/list.json`);
        return {
            list: JSON.parse(readFileSync(`${root}/out/list.json`, "utf8")),
            lock: readFileSync(`${root}/out/pnpm-lock.yaml`, "utf8"),
        };
    };
    return { root, run };
}

const BASE = REQUIRED.map((name) => `${name}@1.0.0`).sort();

describe("release-sbom stage", () => {
    it("lists CSS-only packages, keeps a bundled dev dependency and drops a build plugin", () => {
        const { list, lock } = project({ packages: { "@tailwindcss/vite": {} } }).run();

        expect(list).toEqual(BASE);
        expect(lock).not.toContain("@tailwindcss/vite");
        expect(lock).not.toContain("vitest");
        expect(lock).not.toContain("importers:");
        expect(lock).toContain("lockfileVersion: '9.0'");
        expect(lock).toContain("  tw-animate-css@1.0.0:");
    });

    it("maps a scoped, transitive, nested path with a query to its package folder", () => {
        const fixture = project({ packages: { "@scope/leaf": { version: "2.1.0" } } });
        const folder = storeDir("@scope/leaf", "2.1.0");
        const id = `${fixture.root}/${folder}/dist/esm/index.js?commonjs-proxy`;
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(id.replaceAll("/", "\\"));
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run().list).toContain("@scope/leaf@2.1.0");
    });

    it("adds a package that only an asset comes from", () => {
        const { list } = project({
            packages: { glyphs: {} },
            assets: [{ fileName: "assets/a.woff2", originalFileNames: ["node_modules/glyphs/a.woff2"] }],
        }).run();

        expect(list).toContain("glyphs@1.0.0");
    });

    it("keeps each bundled version of a name and every peer-suffixed snapshot, text unchanged", () => {
        const fixture = project({
            packages: { "@scope/leaf": { version: "2.0.0" } },
            lockExtra: ["@scope/leaf@1.0.0"],
        });
        const lockFile = `${fixture.root}/lock.yaml`;
        writeFileSync(
            lockFile,
            `${readFileSync(lockFile, "utf8")}\r\n  '@scope/leaf@2.0.0(react@1.0.0)':\r\n    dependencies:\r\n      react: 1.0.0\r\n`,
        );
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(`${fixture.root}/${storeDir("@scope/leaf", "2.0.0")}/index.js`);
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        const { lock } = fixture.run();

        expect(lock).toContain("  '@scope/leaf@2.0.0':\n    resolution: {integrity: sha512-@scope/leaf@2.0.0}\n");
        expect(lock).toContain("  '@scope/leaf@2.0.0(react@1.0.0)':\n    dependencies:\n      react: 1.0.0\n");
        expect(lock).not.toContain("leaf@1.0.0");
    });

    it("fails when a bundled package has no lockfile entry", () => {
        const fixture = project({ assets: [{ fileName: "a.png", originalFileNames: ["node_modules/ghost/a.png"] }] });
        mkdirSync(`${fixture.root}/node_modules/ghost`, { recursive: true });
        writeFileSync(`${fixture.root}/node_modules/ghost/package.json`, '{"name":"ghost","version":"9.9.9"}');

        expect(fixture.run).toThrow("ghost@9.9.9");
    });

    it("follows nested relative and @/ CSS imports", () => {
        const { list } = project({
            css: `${APP_CSS}@import "./styles/a.css" layer(base);\n`,
            files: {
                "src/styles/a.css": '/* @import "commented-out"; */\n@import "@/styles/b.css";\n',
                "src/styles/b.css": "@import 'deep-css';\n",
            },
            packages: { "deep-css": {} },
        }).run();

        expect(list).toContain("deep-css@1.0.0");
        expect(list).not.toContain("commented-out@1.0.0");
    });

    it("parses a CSS module and a package's CSS that JavaScript imports", () => {
        const fixture = project({
            files: { "src/card.module.css": '@plugin "from-module";\n' },
            packages: { "from-module": {}, widget: { peerDependencies: { "from-widget": "^1" } }, "from-widget": {} },
        });
        const folder = storeDir("widget", "1.0.0");
        mkdirSync(`${fixture.root}/${folder}`, { recursive: true });
        writeFileSync(`${fixture.root}/${folder}/widget.css`, '@import "from-widget";\n');
        const peer = `${fixture.root}/node_modules/.pnpm/widget@1.0.0/node_modules/from-widget`;
        mkdirSync(peer, { recursive: true });
        writeFileSync(`${peer}/package.json`, '{"name":"from-widget","version":"1.0.0"}');
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(`${fixture.root}/src/card.module.css`, `${fixture.root}/${folder}/widget.css`);
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run().list).toEqual(expect.arrayContaining(["from-module@1.0.0", "from-widget@1.0.0"]));
    });

    it.each([
        ["an url() import", '@import url("./a.css");'],
        ["a remote import", '@import "https://example.com/a.css";'],
        ["a media query", '@import "tailwindcss" screen;'],
        ["a local plugin", '@plugin "./plugin.js";'],
        ["a local config", '@config "../tailwind.config.js";'],
        ["a missing file", '@import "./nowhere.css";'],
    ])("fails on %s", (_name, rule) => {
        expect(project({ css: `${APP_CSS}${rule}\n` }).run).toThrow(/CSS/);
    });

    it("fails on a CSS package with dependencies of its own", () => {
        const fixture = project({
            css: `${APP_CSS}@import "heavy";\n`,
            packages: { heavy: { dependencies: { other: "^1" } } },
        });

        expect(fixture.run).toThrow("heavy");
    });

    it("allows index.html, the raw changelog and the three bundler helpers", () => {
        const fixture = project({
            modules: ["\0rolldown/runtime.js", "\0vite/modulepreload-polyfill.js", "\0vite/preload-helper.js"],
            assets: [{ fileName: "index.html", originalFileNames: ["index.html"] }],
        });
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(
            `${fixture.root}/index.html`,
            `${path.resolve(fixture.root, "../../CHANGELOG.md").replaceAll("\\", "/")}?raw`,
        );
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run().list).toEqual(BASE);
    });

    it.each([
        ["an unknown virtual module", "\0vite/something-new.js"],
        ["a file outside the app", "/elsewhere/CHANGELOG.md?raw"],
    ])("fails on %s", (_name, id) => {
        expect(project({ modules: [id] }).run).toThrow("unexpected module");
    });

    it("maps a virtual module that names a node_modules path", () => {
        const fixture = project({ packages: { cjs: {} } });
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(`\0${fixture.root}/${storeDir("cjs", "1.0.0")}/index.js?commonjs-module`);
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run().list).toContain("cjs@1.0.0");
    });

    it.each(["assets/worker-1a.js", "assets/w.mjs", "assets/lib.wasm"])("fails on the emitted asset %s", (fileName) => {
        expect(project({ assets: [{ fileName, originalFileNames: [] }] }).run).toThrow(fileName);
    });

    it.each(["x.ts?worker&inline", "x.ts?worker", "x.ts?sharedworker&inline"])(
        "fails on the worker import %s",
        (id) => {
            const fixture = project();
            const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
            record.moduleIds.push(`${fixture.root}/src/${id}`);
            writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

            expect(fixture.run).toThrow("web worker");
        },
    );

    it("fails on a CSS package with optional dependencies of its own", () => {
        const fixture = project({
            css: `${APP_CSS}@import "heavy";\n`,
            packages: { heavy: { optionalDependencies: { other: "^1" } } },
        });

        expect(fixture.run).toThrow("heavy");
    });

    it("fails when a required package is not in the record", () => {
        expect(project({ css: '@import "tailwindcss";\n' }).run).toThrow("tw-animate-css");
    });

    it("fails when a dependency is not in the record", () => {
        expect(project({ dependencies: ["react", "lost"] }).run).toThrow("lost");
    });

    /** The same made-up app, with a package.json that also names development dependencies. */
    function withDevDependencies(devDependencies, options = {}) {
        const fixture = project(options);
        const manifest = JSON.parse(readFileSync(`${fixture.root}/package.json`, "utf8"));
        manifest.devDependencies = Object.fromEntries(devDependencies.map((name) => [name, "^1"]));
        writeFileSync(`${fixture.root}/package.json`, JSON.stringify(manifest));
        return fixture;
    }

    it("fails and names a development dependency that a stylesheet brings into the bundle", () => {
        const fixture = withDevDependencies(["tw-animate-css"]);

        expect(fixture.run).toThrow("listed in devDependencies, move it to dependencies: tw-animate-css");
    });

    it("fails and names a development dependency that a script brings into the bundle", () => {
        const fixture = withDevDependencies(["@scope/leaf"], { packages: { "@scope/leaf": {} } });
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(`${fixture.root}/${storeDir("@scope/leaf", "1.0.0")}/index.js`);
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run).toThrow("listed in devDependencies, move it to dependencies: @scope/leaf");
    });

    it("passes a development dependency that is not in the bundle", () => {
        expect(withDevDependencies(["vitest"]).run().list).toEqual(BASE);
    });
});

describe("release-sbom stage on stylesheets that could ship a package unseen", () => {
    /** A real production build of a made-up app, so that the test holds what Vite itself records. */
    function built(files) {
        const installed = Object.fromEntries(
            REQUIRED.flatMap((name) => {
                const sheet = name.startsWith("@fontsource") ? "wght.css" : "index.css";
                const manifest = { name, version: "1.0.0", main: "index.js", style: sheet };
                return [
                    [`node_modules/${name}/package.json`, JSON.stringify(manifest)],
                    [`node_modules/${name}/index.js`, `globalThis["${name}"] = true;\n`],
                    [`node_modules/${name}/${sheet}`, `.from-${name.replace(/\W/g, "-")} { color: red; }\n`],
                ];
            }),
        );
        const fixture = project({
            packages: { extra: {} },
            files: {
                ...installed,
                "index.html": '<!doctype html><script type="module" src="/src/main.js"></script>\n',
                "src/main.js": [
                    'import "react";',
                    'import "react-dom";',
                    'import "./index.css";',
                    ...Object.keys(files)
                        .filter((file) => file.startsWith("src/"))
                        .map((file, index) => `import * as added${index} from "./${file.slice(4)}";`),
                    ...Object.keys(files)
                        .filter((file) => file.startsWith("src/"))
                        .map((_file, index) => `console.log(added${index});`),
                ].join("\n"),
                ...files,
            },
        });
        execFileSync(
            process.execPath,
            [
                "node_modules/vite/bin/vite.js",
                "build",
                fixture.root,
                "--config",
                "vite.config.ts",
                "--logLevel",
                "error",
            ],
            { env: { ...process.env, NODE_ENV: "production", SI_BUNDLE_INVENTORY: `${fixture.root}/record.json` } },
        );
        return fixture;
    }

    it("passes a made-up app without any of them", () => {
        expect(built({}).run().list).toEqual(BASE);
    }, 60_000);

    it("fails on a small asset of a package that url() inlines", () => {
        const fixture = built({
            "src/icons.css": '.icon { background: url("extra/small.svg"); }\n',
            "node_modules/extra/small.svg": '<svg xmlns="http://www.w3.org/2000/svg"/>\n',
        });

        expect(fixture.run).toThrow("extra/small.svg");
    }, 60_000);

    it("fails on a package that a .pcss file imports", () => {
        const fixture = built({
            "src/extra.pcss": '@import "extra/extra.css";\n',
            "node_modules/extra/extra.css": ".extra { color: red; }\n",
        });

        expect(fixture.run).toThrow("extra.pcss");
    }, 60_000);

    it("fails on a CSS module that composes from a package", () => {
        const fixture = built({
            "src/card.module.css": '.card { composes: extra from "extra/extra.css"; }\n',
            "node_modules/extra/extra.css": ".extra { color: red; }\n",
        });

        expect(fixture.run).toThrow("extra/extra.css");
    }, 60_000);

    it.each(["pcss", "postcss", "sass", "scss", "less", "styl", "stylus", "sss"])("fails on a .%s module", (ext) => {
        const fixture = project();
        const record = JSON.parse(readFileSync(`${fixture.root}/record.json`, "utf8"));
        record.moduleIds.push(`${fixture.root}/src/a.${ext}`);
        writeFileSync(`${fixture.root}/record.json`, JSON.stringify(record));

        expect(fixture.run).toThrow(`src/a.${ext}`);
    });

    it.each([
        ["an unquoted url() of a package", ".a { background: url(extra/a.svg); }"],
        ["a ~ url() of a package", '.a { background: url("~extra/a.svg"); }'],
        ["a url() into node_modules", '.a { background: url("../node_modules/extra/a.svg"); }'],
        ["a url() from the root into node_modules", '.a { background: url("/node_modules/extra/a.svg"); }'],
        ["a url() of a scoped package", '.a { background: url("@scope/extra/a.svg"); }'],
        ["an image-set() of a package", '.a { background: image-set("extra/a.png" 1x); }'],
        ["an @value from a package", '@value red from "extra/a.css";'],
        ["an @value from a name", "@value red from colors;"],
        ["a composes from a name", ".a { composes: b from colors; }"],
        ["an :import of a package", ':import("extra/a.css") { a: b; }'],
        ["a url() that leaves src through @/", '.a { background: url("@/../node_modules/extra/a.svg"); }'],
        ["a url() that leaves src through /src", '.a { background: url("/src/../node_modules/extra/a.svg"); }'],
        ["a url() with an escape the script cannot read", ".a { background: url(extra/my\\ icon.svg); }"],
    ])("fails on %s", (_name, rule) => {
        const fixture = project({
            css: `${APP_CSS}${rule}\n`,
            files: { "node_modules/extra/a.svg": "<svg/>", "node_modules/extra/a.png": "png" },
        });

        expect(fixture.run).toThrow(/CSS/);
    });

    it("allows references that stay with the app or ship nothing from a package", () => {
        const fixture = project({
            css: `${APP_CSS}.a { background: url("./icons/a.svg#x"), url(@/icons/a.svg), url("/vite.svg"); }
.b { background: url(data:image/svg+xml;base64,AA==), url("#id"), url(https://example.com/a.png); }
.c { composes: d from global; composes: e from "./e.module.css"; }
.d { content: "url(extra/a.svg)"; }
.e { background: url(data:image/svg+xml,%3Csvg xmlns='x'%3E); }
`,
            files: { "src/icons/a.svg": "<svg/>", "src/e.module.css": ".e { color: red; }\n" },
        });

        expect(fixture.run().list).toEqual(BASE);
    });
});

describe("release-sbom check", () => {
    const LIST = ["react@19.0.0", "@scope/leaf@2.0.0+build"];
    const PURLS = [
        "pkg:npm/react@19.0.0",
        "pkg:npm/%40scope/leaf@2.0.0%2Bbuild",
        "pkg:nuget/Some.Package@1.2.3",
        "pkg:nuget/runtimepack.Some.Runtime@10.0.1",
        "pkg:nuget/SessionInsights@1.0.0",
        "pkg:nuget/SessionInsights.Web@1.0.0",
        "pkg:nuget/SessionInsights.Open@1.0.0",
        "pkg:golang/github.com/cli/cli/v2@v2.5.0",
    ];
    const DEPS = {
        runtimeTarget: { name: "net" },
        targets: {
            net: {
                "Some.Package/1.2.3": { runtime: { "a.dll": {} } },
                "runtimepack.Some.Runtime/10.0.1": { native: { "a.so": {} } },
                "No.Files/1.0.0": { dependencies: {} },
                "A.Project/1.0.0": { runtime: { "b.dll": {} } },
            },
        },
        libraries: {
            "Some.Package/1.2.3": { type: "package" },
            "runtimepack.Some.Runtime/10.0.1": { type: "runtimepack" },
            "No.Files/1.0.0": { type: "package" },
            "A.Project/1.0.0": { type: "project" },
        },
    };

    function run(purls, pin = "2.5.0") {
        const root = tempFolder("sbom-check-");
        const write = (name, value) => {
            writeFileSync(path.join(root, name), JSON.stringify(value));
            return path.join(root, name);
        };
        const sbom = {
            packages: [
                { name: "no-purl" },
                ...purls.map((purl) => ({ externalRefs: [{ referenceType: "purl", referenceLocator: purl }] })),
            ],
        };
        return () =>
            check(
                write("sbom.json", sbom),
                write("list.json", LIST),
                write("deps.json", DEPS),
                write("pin.json", { version: pin }),
            );
    }
    const without = (part) => PURLS.filter((purl) => !purl.includes(part));

    it("passes on a complete SBOM, with or without a v on the pinned version", () => {
        expect(run(PURLS)).not.toThrow();
        expect(run(PURLS, "v2.5.0")).not.toThrow();
    });

    it.each([
        ["an npm package that is not bundled", [...PURLS, "pkg:npm/vitest@5.0.0"], "vitest@5.0.0"],
        ["a missing bundled package", without("npm/react"), "react@19.0.0"],
        ["a missing NuGet package", without("Some.Package"), "Some.Package@1.2.3"],
        ["a missing runtime pack", without("runtimepack"), "runtimepack.Some.Runtime@10.0.1"],
        ["a missing app project", without("SessionInsights.Open"), "SessionInsights.Open"],
        ["a missing tool", without("cli/cli"), "github.com/cli/cli/v2@2.5.0"],
        [
            "a tool at another version",
            [...without("cli/cli"), "pkg:golang/github.com/cli/cli/v2@v2.4.0"],
            "github.com/cli/cli/v2@2.5.0",
        ],
    ])("fails on %s", (_name, purls, message) => {
        expect(run(purls)).toThrow(message);
    });

    it("matches the module path on the major version of the pin", () => {
        expect(run([...without("cli/cli"), "pkg:golang/github.com/cli/cli/v3@v3.0.0"], "3.0.0")).not.toThrow();
    });
});

describe("the bundle record of vite.config.ts", () => {
    it("holds the modules of a lazy chunk that has only CSS", () => {
        const root = tempFolder("sbom-vite-");
        mkdirSync(path.join(root, "src"));
        const files = {
            "index.html": '<!doctype html><script type="module" src="/src/main.js"></script>\n',
            "src/main.js": 'onclick = () => import("./lazy.css");\nonkeyup = () => import("./only-css.js");\n',
            "src/lazy.css": ".lazy { color: red; }\n",
            "src/only-css.js": 'import "./other.css";\n',
            "src/other.css": ".other { color: blue; }\n",
        };
        for (const [file, text] of Object.entries(files)) writeFileSync(path.join(root, file), text);
        const record = path.join(root, "record.json");

        execFileSync(
            process.execPath,
            ["node_modules/vite/bin/vite.js", "build", root, "--config", "vite.config.ts", "--logLevel", "error"],
            { env: { ...process.env, NODE_ENV: "production", SI_BUNDLE_INVENTORY: record } },
        );

        const ids = JSON.parse(readFileSync(record, "utf8")).moduleIds;
        for (const file of ["src/lazy.css", "src/only-css.js", "src/other.css"]) {
            expect(
                ids.some((id) => id.endsWith(file)),
                file,
            ).toBe(true);
        }
    }, 60_000);
});
