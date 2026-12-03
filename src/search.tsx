import { Action, ActionPanel, Icon, List } from "@raycast/api";
import { ReactNode, useMemo, useState } from "react";
import { CommonActions, ItemRow, ProblemsSection } from "./ui/components";
import { openConfigFile } from "./ui/grove";
import { Grove, useGrove } from "./ui/useGrove";

export default function SearchCommand() {
  const grove = useGrove();
  const [query, setQuery] = useState("");
  const results = useMemo(() => grove.index.search(query, grove.history), [grove.index, grove.history, query]);
  const rules = grove.config?.openWith ?? [];
  const common = <CommonActions onRescan={grove.rescan} />;

  return (
    <List
      filtering={false}
      onSearchTextChange={setQuery}
      isLoading={grove.isLoading}
      searchBarPlaceholder="Search files, repos, worktrees and branches"
    >
      {query === "" && <ProblemsSection problems={grove.problems} common={common} />}
      {results.map((view) => (
        <ItemRow key={view.item.path} view={view} rules={rules} environment={grove.environment} common={common} />
      ))}
      <EmptyView grove={grove} query={query} common={common} />
    </List>
  );
}

function EmptyView({ grove, query, common }: { grove: Grove; query: string; common: ReactNode }) {
  const actions = (
    <ActionPanel>
      <Action title="Edit Catalog" icon={Icon.Pencil} onAction={() => void openConfigFile()} />
      {common}
    </ActionPanel>
  );
  if (grove.snapshot === null) {
    return grove.isLoading ? (
      <List.EmptyView
        icon={Icon.Tree}
        title="Indexing your catalog…"
        description="The first scan can take a little while."
        actions={actions}
      />
    ) : (
      <List.EmptyView
        icon={Icon.Warning}
        title="There is no index yet"
        description="Fix grove.json, then refresh."
        actions={actions}
      />
    );
  }
  if (grove.snapshot.items.length === 0) {
    return (
      <List.EmptyView
        icon={Icon.Tree}
        title="Nothing in your catalog yet"
        description="Add folders and file patterns to grove.json."
        actions={actions}
      />
    );
  }
  return <List.EmptyView icon={Icon.MagnifyingGlass} title={`No matches for “${query}”`} actions={actions} />;
}
