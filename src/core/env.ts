/**
 * Filling in the environment Raycast leaves out. On Windows, Raycast starts extension commands
 * with a handful of variables: no SystemRoot, APPDATA, LOCALAPPDATA, ProgramFiles, ComSpec or
 * PATHEXT. The UI reads the user's own environment once and adds what is missing, so programs
 * Grove starts, %VAR% in grove.json and the tool lookup see what a program started from
 * Explorer would.
 */

/** Variables from "NAME=value" entries. Entries without a name ("=C:=C:\src") are skipped. */
export function parseEnvEntries(entries: readonly string[]): Record<string, string> {
  const result: Record<string, string> = {};
  for (const entry of entries) {
    const i = entry.indexOf("=");
    if (i > 0) {
      result[entry.slice(0, i)] = entry.slice(i + 1);
    }
  }
  return result;
}

/**
 * The variables of `user` that `env` lacks: add them to `env` to have both, with the values
 * already in `env` winning. Names compare case-insensitively on Windows, where "Path" is PATH.
 */
export function missingEnv(
  env: NodeJS.ProcessEnv,
  user: Readonly<Record<string, string>>,
  platform: NodeJS.Platform = process.platform,
): Record<string, string> {
  const key = (name: string) => (platform === "win32" ? name.toLowerCase() : name);
  const present = new Set(
    Object.keys(env)
      .filter((name) => env[name] !== undefined)
      .map(key),
  );
  const result: Record<string, string> = {};
  for (const [name, value] of Object.entries(user)) {
    if (name.length > 0 && !name.startsWith("=") && !present.has(key(name))) {
      result[name] = value;
      present.add(key(name));
    }
  }
  return result;
}
