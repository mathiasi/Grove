import { describe, expect, it } from "vitest";
import { GitClassifier } from "../src/core/git/classifier";
import { normalize } from "../src/core/paths";
import { CatalogScanner } from "../src/core/scanner";

/**
 * Opt-in timings against a real catalog folder:
 *   GROVE_BENCH_ROOT=D:\src npx vitest run test/benchmark.test.ts
 * Optional: GROVE_BENCH_DEPTH (default 10), GROVE_BENCH_PATTERNS (default "*.sln;*.slnx").
 */
const root = process.env.GROVE_BENCH_ROOT;
const depth = Number(process.env.GROVE_BENCH_DEPTH ?? 10);
const patterns = process.env.GROVE_BENCH_PATTERNS ?? "*.sln;*.slnx";
const skip = ["bin", "obj", "node_modules", ".git", ".vs", "packages"];

describe.runIf(root)("benchmark on a real catalog", () => {
  const entry = () => ({ path: normalize(root!), patterns, depth, folders: "repoRoots" as const, exclude: [] });

  it.each([4, 16, 64])("full scan with %i folder reads in flight", { timeout: 600_000 }, async (concurrency) => {
    const result = await new CatalogScanner(new GitClassifier(), skip, { concurrency }).scan([entry()]);
    console.log(
      `concurrency ${concurrency}: ${result.directoriesVisited.toLocaleString()} folders, ` +
        `${result.itemsByKey.size.toLocaleString()} items, ${result.rootsByKey.size} worktree roots ` +
        `in ${(result.elapsedMs / 1000).toFixed(1)} s`,
    );
    expect(result.itemsByKey.size).toBeGreaterThan(0);
  });
});
