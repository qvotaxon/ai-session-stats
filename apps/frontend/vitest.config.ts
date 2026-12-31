import { defineConfig } from "vitest/config";
import tsconfigPaths from "vite-tsconfig-paths";

export default defineConfig({
  plugins: [tsconfigPaths()],
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: "src/common/testSetup/setup.ts",
    // Keep this above asyncUtilTimeout (5 s, in setup.ts), so a stuck wait reports its own error
    // instead of only "Test timed out" (issue #685).
    testTimeout: 10_000,
    coverage: {
      provider: "v8",
      reporter: ["text", "json", "html", "lcov"],
      // Also counts the source files that no test imports. Vitest leaves the test files themselves out.
      include: ["src/**/*.{ts,tsx}"],
      // The set-up of the tests, and files that hold types only.
      exclude: ["src/common/testSetup/**", "src/**/*.d.ts"],
      reportsDirectory: "./coverage",
    },
  },
});
