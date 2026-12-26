import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig, type Plugin } from "vite";

const BACKEND = "http://127.0.0.1:5180";

/**
 * For the release SBOM (scripts/release-sbom.mjs): writes what this build bundled to `out`, and changes nothing in the
 * build itself. A web worker is built separately and would need this under `worker.plugins` too; there is none today,
 * and release-sbom.mjs fails on a worker import (also an inline one, which emits no file) and on the script file a
 * worker would emit.
 */
const bundleInventory = (out: string): Plugin => {
  let root = "";
  // Collected per chunk while it renders: Vite removes a chunk that holds only CSS before generateBundle.
  const moduleIds = new Set<string>();
  return {
    name: "si-bundle-inventory",
    apply: "build",
    enforce: "post",
    configResolved(config) {
      root = config.root;
    },
    renderChunk(_code, chunk) {
      for (const id of chunk.moduleIds) moduleIds.add(id);
      return null;
    },
    generateBundle: {
      order: "post",
      handler(_options, bundle) {
        const record = {
          root,
          moduleIds: [...moduleIds].sort(),
          assets: Object.values(bundle)
            .filter((file) => file.type === "asset")
            .map(({ fileName, originalFileNames }) => ({ fileName, originalFileNames }))
            .sort((a, b) => a.fileName.localeCompare(b.fileName)),
        };
        writeFileSync(out, JSON.stringify(record, null, 2));
      },
    },
  };
};

/** Read lazily per request so the dev server works when the backend (and its token file) starts later. */
const readToken = (): string | undefined => {
  const base = process.env.LOCALAPPDATA;
  if (!base) return undefined;
  try {
    return readFileSync(path.join(base, "SessionInsights", "token"), "utf8").trim();
  } catch {
    return undefined;
  }
};

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    process.env.SI_BUNDLE_INVENTORY ? bundleInventory(process.env.SI_BUNDLE_INVENTORY) : null,
  ],
  resolve: {
    alias: {
      "@": path.resolve(__dirname, "./src"),
    },
  },
  build: {
    // The production CSP allows fonts from 'self' only, which excludes data: URLs. Keep every font a file.
    assetsInlineLimit: (file) => (file.endsWith(".woff2") ? false : undefined),
  },
  server: {
    port: 5173,
    strictPort: true,
    proxy: {
      "/startup": {
        target: process.env.SI_API_URL ?? BACKEND,
        changeOrigin: true,
      },
      "/api": {
        target: process.env.SI_API_URL ?? BACKEND,
        changeOrigin: true,
        configure: (proxy) => {
          proxy.on("proxyReq", (proxyReq) => {
            const token = readToken();
            if (token) proxyReq.setHeader("X-Session-Insights-Token", token);
          });
        },
      },
    },
  },
  preview: {
    port: 4173,
    strictPort: true,
  },
});
