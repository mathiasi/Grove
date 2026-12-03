import { closeMainWindow, open, showToast, Toast } from "@raycast/api";
import * as path from "node:path";
import { LaunchHistory } from "../core/index/history";
import { LaunchAction } from "../core/launch/model";
import { startProcess } from "../core/launch/process";
import { dataDir, errorText, groveLog } from "./grove";

/**
 * Runs a planned action. Opening with the OS goes through Raycast; programs are started by
 * Grove. On success the launch is recorded (when it counts as one) and Raycast closes; on
 * failure a toast says why and Raycast stays open.
 */
export async function runAction(action: LaunchAction): Promise<void> {
  const spec = action.spec;
  if (!spec) {
    return;
  }
  let error: string | undefined;
  if (spec.shell && !spec.admin) {
    try {
      await open(spec.file, spec.app);
    } catch (e) {
      error = `Could not open ${path.basename(spec.file)}: ${errorText(e)}`;
    }
  } else {
    error = await startProcess(spec);
  }

  if (error) {
    groveLog().write(`${action.title}: ${error}`);
    await showToast({ style: Toast.Style.Failure, title: error });
    return;
  }
  if (action.historyPath) {
    new LaunchHistory(dataDir()).load().record(action.historyPath);
  }
  await closeMainWindow({ clearRootSearch: true });
}
