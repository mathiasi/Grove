import * as path from "node:path";
import { bring_program_to_front } from "rust:../../rust";
import { groveLog } from "./grove";

/** How long to wait for the program to have a window: one that is only starting has none yet. */
const WINDOW_WAIT_MS = 5000;

/**
 * Windows: brings the main window of `program` (its path or file name) to the front. For
 * programs that hand a request to their running instance, which Windows keeps from coming to
 * the front itself. Call it after Raycast has hidden, or Raycast stays in front.
 */
export async function bringProgramToFront(program: string): Promise<void> {
  if (process.platform !== "win32") {
    return;
  }
  const name = path.win32.basename(program);
  try {
    const notes = await bring_program_to_front(name, WINDOW_WAIT_MS);
    groveLog().write(`Bringing ${name} to the front: ${notes}`);
  } catch (error) {
    groveLog().error(`Bringing ${name} to the front failed`, error);
  }
}
