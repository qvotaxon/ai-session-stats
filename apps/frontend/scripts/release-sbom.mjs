// The npm part of the release SBOM: the packages whose content the production build ships.
//
//   node release-sbom.mjs stage <record> <pnpm-lock.yaml> <output lockfile> <output list>
//   node release-sbom.mjs check <sbom.spdx.json> <output list> <SessionInsights.Web.deps.json> <gh-pin.json>
//
// `check` compares the finished SBOM with the list `stage` wrote; it does not show that the list is complete.
//
// <record> is what vite.config.ts writes to SI_BUNDLE_INVENTORY. The output lockfile holds only those packages, and the
// SBOM scanner reads it instead of the workspace lockfile. Anything this script does not recognise fails: a person has
// to look, because a skipped entry would be a package missing from the SBOM.
//
// A stylesheet can ship a package without the bundler naming it. Those routes fail: a url() or image-set() that leaves the
// app (or the package's own folder) is inlined when small; a preprocessor or PostCSS file (.pcss, .scss, ...) can import
// a package; and `composes`, `@value` and `:import` in a CSS module copy from another file.
//
// Not seen by the record: a package that is only re-exported (it has no content of its own in the bundle); the files in
// apps/frontend/public/, which Vite copies as they are; and a small file of a package inlined from outside a stylesheet
// file: `new URL(..., import.meta.url)` in a script, a url() in a Tailwind class name, or a style in index.html.

import { existsSync, mkdirSync, readFileSync, realpathSync, writeFileSync } from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

// Small runtime code of the bundler itself; like THIRD-PARTY-NOTICES.md, the bundler is not listed.
const BUNDLER_HELPERS = new Set([
    "\0rolldown/runtime.js",
    "\0vite/modulepreload-polyfill.js",
    "\0vite/preload-helper.js",
]);

// Must be in every record, so that an empty or half record cannot pass.
const REQUIRED = [
    "react",
    "react-dom",
    "tailwindcss",
    "tw-animate-css",
    "@fontsource-variable/inter",
    "@fontsource-variable/jetbrains-mono",
];

// Names in `dependencies` of package.json that are rightly not in the record.
const NOT_BUNDLED = new Set([
    "@tailwindcss/vite", // a build plugin
    "radix-ui", // only re-exports the @radix-ui/* packages, which are recorded
]);

const STRING = String.raw`"(?:\\.|[^"\\\n])*"|'(?:\\.|[^'\\\n])*'`;
const COMMENT_OR_STRING = new RegExp(String.raw`(${STRING})|\/\*[\s\S]*?\*\/`, "g");
const AT_RULE = new RegExp(
    String.raw`(${STRING})|@(import|plugin|config)(?![\w-])((?:${STRING}|[^;{}"'])*)([;{])?`,
    "gi",
);
const QUOTED = /^\s*(?:"([^"]*)"|'([^']*)')(.*)$/s;
const IMPORT_MODIFIERS = /^(?:\s|layer(?:\([\w.-]*\))?|source\([^()]*\)|theme\([^()]*\)|prefix\([\w-]*\)|important)*$/;

// Style languages Vite handles besides plain CSS. Their imports follow other rules, which this script does not read.
const OTHER_STYLE = /\.(?:pcss|postcss|sass|scss|less|styl|stylus|sss)$/i;
// A url( written inside a string is taken as part of that string. Inlined data can hold quotes and spaces. Any other
// url( that the first form cannot read is the last group, and fails.
const URL_REFERENCE = new RegExp(
    String.raw`url\(\s*(?:"((?:\\.|[^"\\\n])*)"|'((?:\\.|[^'\\\n])*)'|([^"'()\s]*(?:\([^)]*\)?)?))\s*\)|url\(\s*data:[^)]*\)|${STRING}|(url\([^;{}]*)`,
    "gi",
);
const IMAGE_SET = /image-set\(((?:[^()]|\((?:[^()]|\([^()]*\))*\))*)\)/gi;
// Each copies from another file in a CSS module.
const MODULE_REFERENCE = /(?<![\w-])(composes|compose-with|@value)(?![\w-])[^;{}]*?\sfrom\s+([^;{}]+)/gi;
const MODULE_IMPORT = /:import\s*\(/i;
// Ships nothing from a file: inlined data, a fragment of the page or another host.
const NO_FILE = /^(?:data:|https?:|\/\/|#|$)/i;

const slashes = (value) => value.replaceAll("\\", "/");
const withoutQuery = (id) => id.replace(/[?#].*$/s, "");
const readJson = (file) => JSON.parse(readFileSync(file, "utf8"));

/** The folder of the package a path under node_modules belongs to, or undefined. */
function packageFolder(file) {
    return /^(.*\/node_modules\/(?:@[^/]+\/)?[^/]+)(?:\/|$)/.exec(file)?.[1];
}

function bundledPackages(record) {
    const root = slashes(record.root);
    const source = `${root}/src/`;
    const changelog = `${slashes(path.resolve(root, "../../CHANGELOG.md"))}?raw`;
    const indexHtml = `${slashes(path.resolve(root))}/index.html`;
    const packages = new Set();
    const problems = [];
    const stylesheets = new Set();

    function addPackage(folder) {
        try {
            const manifest = readJson(`${folder}/package.json`);
            if (!manifest.name || !manifest.version) throw new Error("no name or version");
            packages.add(`${manifest.name}@${manifest.version}`);
            return manifest;
        } catch (error) {
            problems.push(
                `cannot read the package.json of ${folder.replace(/^.*\/node_modules\//, "")}: ${error.code ?? error.message}`,
            );
            return undefined;
        }
    }

    function addFile(id) {
        const virtual = id.startsWith("\0");
        if (BUNDLER_HELPERS.has(id)) return;
        // A worker is built on its own, also when it is inlined, so the record does not hold its packages.
        if (/[?&](?:shared)?worker(?:[&=]|$)/.test(id)) {
            problems.push(`web worker import, its packages are not recorded: ${id.replace(/^.*\//, "")}`);
            return;
        }
        const raw = slashes(virtual ? id.slice(1) : id);
        const full = slashes(path.resolve(root, raw));
        const file = withoutQuery(full);
        const folder = packageFolder(file);
        if (folder) {
            addPackage(folder);
        } else if (virtual || !(file.startsWith(source) || full === indexHtml || full === changelog)) {
            problems.push(`unexpected module: ${JSON.stringify(id)}`);
            return;
        }
        if (OTHER_STYLE.test(file)) {
            problems.push(
                `style file that is not plain CSS, what it imports is not read: ${file.replace(`${root}/`, "")}`,
            );
        }
        if (!virtual && file.endsWith(".css")) addStylesheet(file);
    }

    /** A package a stylesheet pulls in. Its own dependencies would be invisible, so it must have none. */
    function addCssPackage(folder) {
        const manifest = addPackage(folder);
        if (!manifest) return;
        const own = [
            ...Object.keys({ ...manifest.dependencies, ...manifest.optionalDependencies }),
            ...Object.keys(manifest.peerDependencies ?? {}).filter(
                (name) => !manifest.peerDependenciesMeta?.[name]?.optional,
            ),
        ];
        if (own.length > 0)
            problems.push(`CSS package ${manifest.name} has dependencies of its own: ${own.join(", ")}`);
    }

    /** The folder of a package named in a stylesheet, resolved from where that stylesheet is. */
    function resolvePackage(name, fromFile) {
        const owner = packageFolder(fromFile);
        if (!owner) return `${root}/node_modules/${name}`;
        const manifest = readJson(`${owner}/package.json`);
        if (name !== manifest.name && !{ ...manifest.dependencies, ...manifest.peerDependencies }[name])
            return undefined;
        let folder = slashes(path.dirname(realpathSync(fromFile)));
        while (folder !== slashes(path.dirname(folder))) {
            if (existsSync(`${folder}/node_modules/${name}/package.json`)) return `${folder}/node_modules/${name}`;
            folder = slashes(path.dirname(folder));
        }
        return undefined;
    }

    function addStylesheet(file) {
        if (stylesheets.has(file)) return;
        stylesheets.add(file);
        const shown = file.replace(`${root}/`, "").replace(/^.*\/node_modules\//, "");
        if (!existsSync(file)) {
            problems.push(`CSS file not found: ${shown}`);
            return;
        }
        const css = readFileSync(file, "utf8").replace(COMMENT_OR_STRING, (_match, text) => text ?? " ");
        for (const [rule, string, keyword, params, end] of css.matchAll(AT_RULE)) {
            if (string) continue;
            const kind = keyword.toLowerCase();
            const [, double, single, rest] = QUOTED.exec(params) ?? [];
            const specifier = double ?? single;
            const known =
                specifier &&
                !/^[a-z][\w+.-]*:|^\/|^#/i.test(specifier) &&
                (kind === "import" ? IMPORT_MODIFIERS.test(rest) && end !== "{" : rest.trim() === "") &&
                (kind === "plugin" || end !== "{");
            if (!known || !follow(kind, specifier, file)) {
                problems.push(`CSS rule not recognised in ${shown}: ${rule.trim()}`);
            }
        }
        checkAssets(css, file, shown);
        checkModuleReferences(css, file, shown);
    }

    /** The file a reference in a stylesheet names, if it is the app's own, or for a package's CSS that package's. */
    function ownFile(specifier, fromFile) {
        const clean = withoutQuery(specifier);
        let target;
        // Resolved, so that a `..` cannot leave the folder the path seems to start in.
        const resolve = (base, rest) => slashes(path.resolve(base, rest));
        if (clean.startsWith("@/")) target = resolve(source, `./${clean.slice(2)}`);
        else if (clean.startsWith("/")) {
            // Vite takes a path from the root; what is not there comes from public/ and is copied, not bundled.
            target = resolve(root, `.${clean}`);
            if (!existsSync(target)) return target;
        } else target = resolve(path.dirname(fromFile), clean);
        const owner = packageFolder(fromFile);
        const own = owner ? packageFolder(target) === owner : target.startsWith(source);
        return own && existsSync(target) ? target : undefined;
    }

    /** Vite inlines a small file a stylesheet refers to, and nothing then records the package it came from. */
    function checkAssets(css, file, shown) {
        const references = [];
        for (const [, double, single, unquoted, unreadable] of css.matchAll(URL_REFERENCE)) {
            if (unreadable) problems.push(`CSS rule not recognised in ${shown}: ${unreadable.trim()}`);
            else references.push(double ?? single ?? unquoted);
        }
        for (const [, set] of css.matchAll(IMAGE_SET)) {
            const bare = set.replace(/(?:url|type)\([^)]*\)/gi, "");
            references.push(...[...bare.matchAll(/"([^"]*)"|'([^']*)'/g)].map((match) => match[1] ?? match[2]));
        }
        for (const reference of references) {
            // undefined: the match was a string, not a reference.
            if (reference === undefined || NO_FILE.test(reference)) continue;
            if (!ownFile(reference, file)) {
                problems.push(`CSS in ${shown} refers to a file that is not its own: ${reference}`);
            }
        }
    }

    function checkModuleReferences(css, file, shown) {
        if (MODULE_IMPORT.test(css)) problems.push(`CSS rule not recognised in ${shown}: :import`);
        for (const [rule, keyword, from] of css.matchAll(MODULE_REFERENCE)) {
            const source = from.trim();
            if (keyword !== "@value" && source === "global") continue;
            const [, double, single] = /^(?:"([^"]*)"|'([^']*)')$/.exec(source) ?? [];
            const specifier = double ?? single;
            const target = specifier && ownFile(specifier, file);
            if (target?.endsWith(".css")) addStylesheet(target);
            else problems.push(`CSS rule in ${shown} copies from a file that is not its own: ${rule.trim()}`);
        }
    }

    function follow(kind, specifier, fromFile) {
        let target;
        if (specifier.startsWith("@/")) target = `${source}${specifier.slice(2)}`;
        else {
            const sibling = slashes(path.resolve(path.dirname(fromFile), specifier));
            const relative = specifier.startsWith(".");
            if (relative || (specifier.endsWith(".css") && existsSync(sibling))) target = sibling;
        }

        if (target) {
            // A local plugin or config is JavaScript whose imports this script does not follow.
            if (kind !== "import" || !target.endsWith(".css")) return false;
            const folder = packageFolder(target);
            if (folder && folder !== packageFolder(fromFile)) addCssPackage(folder);
            addStylesheet(target);
            return true;
        }

        const name = /^(?:@[\w.-]+\/)?[\w.-]+/.exec(specifier)?.[0];
        const folder = name && resolvePackage(name, fromFile);
        if (!folder) return false;
        addCssPackage(folder);
        return true;
    }

    for (const id of record.moduleIds) addFile(id);
    for (const asset of record.assets) {
        // A web worker is built on its own and arrives here as an asset; its packages are not recorded.
        if (/\.(?:[cm]?js|wasm)$/.test(asset.fileName))
            problems.push(`script or wasm asset outside the chunks: ${asset.fileName}`);
        for (const original of asset.originalFileNames) addFile(original);
    }

    const names = new Set([...packages].map((key) => key.slice(0, key.lastIndexOf("@"))));
    const manifest = readJson(`${root}/package.json`);
    const declared = Object.keys(manifest.dependencies ?? {});
    for (const name of new Set([...REQUIRED, ...declared.filter((name) => !NOT_BUNDLED.has(name))])) {
        if (!names.has(name)) problems.push(`expected in the bundle, not recorded: ${name}`);
    }
    // What ships stands in `dependencies`, so that `devDependencies` stays out of the installed app.
    for (const name of Object.keys(manifest.devDependencies ?? {})) {
        if (names.has(name))
            problems.push(`in the bundle but listed in devDependencies, move it to dependencies: ${name}`);
    }

    return { packages: [...packages].sort(), problems };
}

/** The entries of one top-level section of a pnpm lockfile, as unchanged text. */
function lockSection(lines, section) {
    const starts = lines.flatMap((line, index) => (line === `${section}:` ? [index] : []));
    if (starts.length !== 1)
        throw new Error(`release-sbom: expected one "${section}:" section, found ${starts.length}`);
    const entries = [];
    for (const line of lines.slice(starts[0] + 1)) {
        if (/^\S/.test(line)) break;
        const key = /^ {2}(?! )(?:'([^']+)'|([^'\s].*?)):(?: \{\})?$/.exec(line);
        if (key) entries.push({ key: key[1] ?? key[2], lines: [line] });
        else if (line.startsWith("    ")) entries.at(-1).lines.push(line);
        else if (line !== "") throw new Error(`release-sbom: unexpected line in "${section}:": ${line}`);
    }
    return entries;
}

function filterLockfile(text, packages) {
    const lines = text.split(/\r?\n/);
    if (lines.includes("---")) throw new Error("release-sbom: the lockfile holds more than one document");
    const version = lines.find((line) => line.startsWith("lockfileVersion:"));
    if (version !== "lockfileVersion: '9.0'") throw new Error(`release-sbom: unsupported ${version ?? "lockfile"}`);

    const wanted = new Set(packages);
    const missing = new Set(packages);
    const output = [version, ""];
    for (const section of ["packages", "snapshots"]) {
        output.push(`${section}:`, "");
        for (const entry of lockSection(lines, section)) {
            // A snapshot key can carry peer suffixes: name@version(peer@x).
            const key = entry.key.replace(/\(.*$/, "");
            if (!wanted.has(key)) continue;
            if (section === "packages") missing.delete(key);
            output.push(...entry.lines, "");
        }
    }
    if (missing.size > 0) throw new Error(`release-sbom: no lockfile entry for ${[...missing].join(", ")}`);
    return output.join("\n");
}

export function stage(recordFile, lockfile, outputLockfile, outputList) {
    const { packages, problems } = bundledPackages(readJson(recordFile));
    if (problems.length > 0) throw new Error(`release-sbom:\n- ${problems.join("\n- ")}`);
    const filtered = filterLockfile(readFileSync(lockfile, "utf8"), packages);
    for (const [file, text] of [
        [outputLockfile, filtered],
        [outputList, `${JSON.stringify(packages, null, 2)}\n`],
    ]) {
        mkdirSync(path.dirname(path.resolve(file)), { recursive: true });
        writeFileSync(file, text);
    }
    return packages;
}

/** The NuGet packages and runtime packs that have files in the published server. */
function publishedPackages(deps) {
    const target = deps.targets[deps.runtimeTarget.name];
    return Object.entries(deps.libraries)
        .filter(([key, { type }]) => {
            const hasFiles = ["runtime", "native", "resources"].some(
                (group) => Object.keys(target[key]?.[group] ?? {}).length > 0,
            );
            return (type === "package" || type === "runtimepack") && hasFiles;
        })
        .map(([key]) => key.replace("/", "@"));
}

/** Fails unless the finished SBOM holds exactly the bundled npm packages, the .NET parts and the shipped gh. */
export function check(sbomFile, listFile, depsFile, pinFile) {
    const purls = readJson(sbomFile)
        .packages.flatMap((entry) => entry.externalRefs ?? [])
        .filter((ref) => ref.referenceType === "purl")
        .map((ref) => decodeURIComponent(ref.referenceLocator.replace(/[?#].*$/, "")));
    const ofType = (type) =>
        new Set(purls.filter((purl) => purl.startsWith(`pkg:${type}/`)).map((purl) => purl.slice(type.length + 5)));
    const npm = ofType("npm");
    const nuget = ofType("nuget");
    const bundled = new Set(readJson(listFile));
    const problems = [];

    for (const key of npm) if (!bundled.has(key)) problems.push(`npm package that is not in the bundle: ${key}`);
    for (const key of bundled) if (!npm.has(key)) problems.push(`bundled npm package missing: ${key}`);

    for (const key of publishedPackages(readJson(depsFile))) {
        if (!nuget.has(key)) problems.push(`NuGet package or runtime pack missing: ${key}`);
    }
    for (const project of ["SessionInsights", "SessionInsights.Web", "SessionInsights.Open"]) {
        if (![...nuget].some((key) => key.startsWith(`${project}@`))) problems.push(`app project missing: ${project}`);
    }

    const version = readJson(pinFile).version.replace(/^v/, "");
    const gh = `github.com/cli/cli/v${version.split(".")[0]}`;
    const golang = ofType("golang");
    if (!golang.has(`${gh}@v${version}`) && !golang.has(`${gh}@${version}`)) {
        problems.push(`shipped tool missing: ${gh}@${version}`);
    }

    if (problems.length > 0) throw new Error(`release-sbom:\n- ${problems.join("\n- ")}`);
    return { npm: npm.size };
}

// Both paths are resolved: started through a linked folder, this script would otherwise do nothing and report success (#846).
if (process.argv[1] && realpathSync(process.argv[1]) === realpathSync(fileURLToPath(import.meta.url))) {
    const [command, ...args] = process.argv.slice(2);
    try {
        if (command === "stage" && args.length === 4) {
            console.log(`release-sbom: ${stage(...args).length} packages in the bundle`);
        } else if (command === "check" && args.length === 4) {
            console.log(`release-sbom: the SBOM holds the ${check(...args).npm} bundled npm packages and no other`);
        } else {
            throw new Error(
                "usage: release-sbom.mjs stage <record> <pnpm-lock.yaml> <output lockfile> <output list>\n" +
                    "       release-sbom.mjs check <sbom.spdx.json> <output list> <deps.json> <gh-pin.json>",
            );
        }
    } catch (error) {
        console.error(error.message);
        process.exitCode = 1;
    }
}
