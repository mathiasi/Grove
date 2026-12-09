import { user_environment } from "rust:../../rust";
import { missingEnv, parseEnvEntries } from "../core/env";
import { groveLog } from "./grove";

/** Go on with Raycast's environment when the helper has not answered after this long. */
const TIMEOUT_MS = 5000;
/** Of the variables that were missing, grove.log names these. */
const NOTABLE = [
  "SystemRoot",
  "windir",
  "ComSpec",
  "PATHEXT",
  "APPDATA",
  "LOCALAPPDATA",
  "USERPROFILE",
  "ProgramFiles",
];

let filled: Promise<void> | undefined;

/**
 * Windows: adds the user's own environment variables that Raycast left out to process.env, once
 * per command; the values Raycast set stay. What reads the environment afterwards (programs
 * Grove starts, %VAR% in grove.json, the tool lookup, Visual Studio's recent solutions) then sees
 * what a program started from Explorer sees. Never fails: when the helper does, Grove goes on
 * with Raycast's environment.
 */
export function fillUserEnvironment(): Promise<void> {
  filled ??= process.platform === "win32" ? fill() : Promise.resolve();
  return filled;
}

async function fill(): Promise<void> {
  const log = groveLog();
  let timer: NodeJS.Timeout | undefined;
  try {
    const entries = await Promise.race([
      user_environment(),
      new Promise<undefined>((resolve) => {
        timer = setTimeout(() => resolve(undefined), TIMEOUT_MS);
      }),
    ]);
    if (entries === undefined) {
      log.write(`Reading the user's environment timed out after ${TIMEOUT_MS / 1000} s`);
      return;
    }
    const added = missingEnv(process.env, parseEnvEntries(entries));
    Object.assign(process.env, added);
    const names = Object.keys(added);
    if (names.length > 0) {
      const notable = NOTABLE.filter((n) => names.some((name) => name.toLowerCase() === n.toLowerCase()));
      log.write(
        `Added ${names.length} environment variables Raycast left out` +
          (notable.length > 0 ? `, among them ${notable.join(", ")}` : ""),
      );
    }
  } catch (error) {
    log.error("Reading the user's environment failed", error);
  } finally {
    clearTimeout(timer);
  }
}
