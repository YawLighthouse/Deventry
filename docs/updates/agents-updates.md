---
title: Your agents' updates
parent: Updates
nav_order: 1
redirect_from: /updates/claude-codes-updates/
summary: "Claude Code, Codex and GitHub Copilot: when a new version is out, and installing it."
---

# Your agents' updates

Deventry checks for new versions of each agent it found, Claude Code, Codex and GitHub Copilot CLI, tells you when one is out, and installs it for you when it can, or by itself if you'd like. How an agent updates depends on how it was installed. Deventry never restarts a tab to apply an update.

It matters more than it might seem: the agents' own updaters don't run in Deventry's tabs. Claude Code seems to update itself only when it's started in a terminal, and Deventry starts GitHub Copilot with its updates turned off, so a tab doesn't change under you. If you only use them in Deventry, Deventry's updates are the ones that happen. A new version is often what brings a new model: Claude Code's list of models is what the installed version offers.

## The badge

A small badge appears at the foot of the sidebar for each agent with something to say: *Claude Code 2.1.354 is ready*. With the sidebar collapsed it's an icon. It appears when:

- a newer version than the one installed is out: your package manager has it, or the agent has released it, or
- the installed version is newer than the one an open tab of the agent is running.

Choose it to open a card with the current and the new version, **What's new** (a link to the agent's changelog or releases), and the actions that apply:

- **Update now** runs the update and shows its output in the card. When it works, the card reports the new version. When nothing newer was out, it says so, and **Update now** isn't offered again until the next check, or until **Check now** in Settings runs one.
- **Update on next launch**, for installs that can't be replaced while a tab runs them (see the tables). It runs the update the next time Deventry starts, before any tab starts. **Don't update on next launch** takes it back.
- **Dismiss** hides the badge until a newer version comes along. It stays hidden across restarts, and goes away by itself once no open tab runs an older version.

Each agent's page in Settings → Agents shows the same details and actions, under its installed version and how it was installed. Claude Code's also shows whether it updates itself, its channel, the last update attempt, and any warnings `claude doctor` found, with the fix it suggests.

## Tell me, or install them automatically

Each agent's page in Settings → Agents has **Updates**:

- **Tell me when there's one**, the default: the badge and a notification, once for each version, and you choose when.
- **Install them automatically**: Deventry installs a new version as soon as a check finds it, and a notification says when it's installed. Open tabs keep the version they started with, and new tabs use the new one. Where Windows can't replace a program a tab is running (WinGet), it waits for the next launch. An update that needs administrator rights, or that you run yourself (npm's Codex), still only tells you. One that fails isn't tried again by itself: the badge offers it, with what went wrong.
- **Don't check**: no checks, and no badge. **Check now** still runs one.

**Install them automatically** is Deventry's choice, and it goes ahead even when the agent's own updates are turned off. Only Claude Code's `DISABLE_UPDATES`, often set by an administrator, stops it: then Deventry shows the version and doesn't offer to update.

## What **Update now** does

### Claude Code

| How Claude Code was installed | How it updates | What Deventry does |
|---|---|---|
| The native installer | Updates itself in the background when you start it in a terminal, unless that's turned off; not, it seems, in Deventry's tabs. The new version is used the next time a `claude` starts. | Tells you an update is out, or installed. **Update now** runs `claude update`. |
| npm | Updates itself, if the npm global folder is writable. | The same. If it can't update, the card shows the fix `claude doctor` suggests. |
| Homebrew | Doesn't update itself. | **Update now** runs `brew upgrade claude-code`, or `claude-code@latest` for that cask. |
| WinGet | Doesn't update itself. | **Update now** runs `winget upgrade Anthropic.ClaudeCode`. Windows locks a running program, so this fails while a tab runs it, and **Update on next launch** takes its place. |
| apt, dnf or apk | Needs administrator rights. | Shows the command, with **Copy**. Run it in a terminal; Deventry doesn't. |

Claude Code's own docs describe [its installation and updates](https://code.claude.com/docs/en/setup).

### Codex

| How Codex was installed | What Deventry does |
|---|---|
| Its own installer (**Install Codex**, or the command from its docs) | **Update now** runs `codex update`. |
| Homebrew | **Update now** runs `brew upgrade codex`. |
| npm | Shows `npm install -g @openai/codex@latest`, with **Copy**. Run it in a terminal with Codex's tabs closed: Deventry runs the program inside npm's package, which `codex update` may not know as npm's. |

### GitHub Copilot

However GitHub Copilot CLI was installed, **Update now** runs `copilot update`, which puts the new version where Copilot keeps its versions, and Deventry's tabs use it from their next start.

## Tabs keep their version

Open tabs are never restarted. Each tab's agent keeps the version it started with until you close the tab.

- **New tabs** start on the newly installed version.
- **To move an open tab** to it, close the tab and open a new one, or reopen the session from [History](../history/history.md).
- **Pinned tabs** pick it up the next time Deventry launches, because restored tabs start new processes.

A tab running an older version says so in its tooltip: *Running 2.1.284; 2.1.290 is installed. New tabs use 2.1.290.*

## When Deventry checks

At launch and every 4 hours, Deventry asks each agent it found for its version. For Claude Code it also reads what `claude doctor` reports. Homebrew and WinGet installs are asked of the package manager. For the rest, Deventry asks npm, where every agent publishes its releases, which version is out: for Claude Code, the version its release channel is on. That's because `claude update`, `codex update` and `copilot update` install what they find, so none of them can say what's out without installing it. It's a plain request to registry.npmjs.org for the agent's release tags, without signing in: see [What leaves this computer](../privacy/what-leaves-this-computer.md).

- If **Update now** then finds nothing newer, the agent's installer doesn't have that version yet. The card says so, and the badge waits for the next version.
- Without a connection to npm, Deventry notices a new version once something else has installed it.
- An agent found later, from the start screen or its page in Settings, starts its checks then.

## A version that's too old

Deventry needs Claude Code {{ site.claude_code.minimum }} or later. With an older one, Claude Code's part of the start screen offers **Update now** before any of its tabs starts: see [The first launch](../getting-started/the-first-launch.md) and [Claude Code missing or too old](../troubleshooting/claude-code-missing-or-too-old.md).

## Settings

- Settings → Agents → Claude Code, Codex or GitHub Copilot → **Updates**: **Tell me when there's one** by default. Each computer has its own.

## See also

- [Deventry's updates](deventrys-updates.md), for updating Deventry itself.
- [How Deventry uses Claude Code](../getting-started/how-deventry-uses-claude-code.md).
