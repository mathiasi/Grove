import { Action, ActionPanel, Color, Icon, Image, Keyboard, List } from "@raycast/api";
import { ReactNode } from "react";
import { OpenWithRule } from "../core/config";
import { LaunchAction, LaunchActionKind, launchContext, LaunchEnvironment } from "../core/launch/model";
import { planActions } from "../core/launch/planner";
import { ItemView } from "../core/present";
import { openConfigFile } from "./grove";
import { runAction } from "./run";

const windows = process.platform === "win32";

/** ⌘⇧key on macOS, Ctrl+Shift+key on Windows. */
function shortcut(key: Keyboard.KeyEquivalent): Keyboard.Shortcut {
  return { macOS: { modifiers: ["cmd", "shift"], key }, Windows: { modifiers: ["ctrl", "shift"], key } };
}

const ICONS: Record<LaunchActionKind, Image.ImageLike> = {
  open: Icon.ArrowRight,
  rule: Icon.Bolt,
  visualStudio: Icon.Code,
  rider: Icon.Code,
  explorer: Icon.Finder,
  terminal: Icon.Terminal,
  vsCode: Icon.CodeBlock,
  runAsAdmin: Icon.Shield,
  copyPath: Icon.Clipboard,
  copyBranch: Icon.CopyClipboard,
};

const SHORTCUTS: Partial<Record<LaunchActionKind, Keyboard.Shortcut>> = {
  explorer: shortcut("e"),
  terminal: shortcut("t"),
  vsCode: shortcut("v"),
  copyPath: Keyboard.Shortcut.Common.CopyPath,
  copyBranch: shortcut("b"),
  runAsAdmin: shortcut("a"),
};

/** One search result: name, location, and a tag for the main checkout or a linked worktree. */
export function ItemRow(props: {
  view: ItemView;
  rules: readonly OpenWithRule[];
  environment: LaunchEnvironment;
  common: ReactNode;
}) {
  const { view } = props;
  const actions = planActions(launchContext(view.item, view.location), props.rules, props.environment);
  return (
    <List.Item
      id={view.item.path}
      title={view.title}
      subtitle={view.subtitle}
      icon={{ fileIcon: view.item.path }}
      accessories={accessories(view)}
      actions={
        <ActionPanel title={view.title}>
          <ActionPanel.Section>
            {actions.map((action, i) => (
              <PlannedAction key={i} action={action} />
            ))}
          </ActionPanel.Section>
          <ActionPanel.Section>
            <Action.ShowInFinder
              title={windows ? "Show in Explorer" : "Show in Finder"}
              path={view.item.path}
              shortcut={shortcut("r")}
            />
          </ActionPanel.Section>
          {props.common}
        </ActionPanel>
      }
    />
  );
}

function PlannedAction({ action }: { action: LaunchAction }) {
  const icon = ICONS[action.kind];
  const shortcut = SHORTCUTS[action.kind];
  if (action.copyText !== undefined) {
    return <Action.CopyToClipboard title={action.title} icon={icon} content={action.copyText} shortcut={shortcut} />;
  }
  return <Action title={action.title} icon={icon} shortcut={shortcut} onAction={() => runAction(action)} />;
}

function accessories(view: ItemView): List.Item.Accessory[] {
  const result: List.Item.Accessory[] = [];
  if (view.item.source === "vsRecent") {
    result.push({ icon: Icon.Clock, tooltip: "In Visual Studio's recent list" });
  }
  const repo = view.location?.repoName;
  if (view.locationTag === "main") {
    result.push({ tag: { value: "main", color: Color.Green }, tooltip: `The main checkout of ${repo}` });
  } else if (view.locationTag === "worktree") {
    result.push({ tag: { value: "worktree", color: Color.Blue }, tooltip: `A linked worktree of ${repo}` });
  }
  return result;
}

/** Refresh and Edit Catalog, under every item's own actions. */
export function CommonActions({ onRescan }: { onRescan: () => void }) {
  return (
    <ActionPanel.Section>
      <Action
        title="Refresh Index"
        icon={Icon.ArrowClockwise}
        shortcut={Keyboard.Shortcut.Common.Refresh}
        onAction={onRescan}
      />
      <Action
        title="Edit Catalog"
        icon={Icon.Pencil}
        shortcut={Keyboard.Shortcut.Common.Edit}
        onAction={() => void openConfigFile()}
      />
    </ActionPanel.Section>
  );
}

/** grove.json's problems, one row each. */
export function ProblemsSection({ problems, common }: { problems: string[]; common: ReactNode }) {
  if (problems.length === 0) {
    return null;
  }
  return (
    <List.Section title="grove.json has problems">
      {problems.map((problem, i) => (
        <List.Item
          key={`problem-${i}`}
          id={`problem-${i}`}
          icon={{ source: Icon.Warning, tintColor: Color.Orange }}
          title={problem}
          actions={
            <ActionPanel>
              <Action title="Edit Catalog" icon={Icon.Pencil} onAction={() => void openConfigFile()} />
              <Action.CopyToClipboard title="Copy Problem" content={problem} />
              {common}
            </ActionPanel>
          }
        />
      ))}
    </List.Section>
  );
}
