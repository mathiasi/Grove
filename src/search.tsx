import { List } from "@raycast/api";

export default function SearchCommand() {
  return (
    <List searchBarPlaceholder="Search files, repos, worktrees and branches">
      <List.EmptyView title="Grove is being rebuilt" description="Search arrives in a later step." />
    </List>
  );
}
