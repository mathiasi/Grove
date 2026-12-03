import { showHUD } from "@raycast/api";

export default async function RefreshIndexCommand() {
  await showHUD("Grove: indexing arrives in a later step");
}
