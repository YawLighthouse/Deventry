---
title: Your agents' updates
parent: Updates
nav_order: 1
summary: "How Claude Code, Codex and GitHub Copilot update, and what Deventry does about it."
redirect_from: /updates/claude-codes-updates/
---

# Your agents' updates

Deventry runs Claude Code, Codex and GitHub Copilot CLI, each installed on your computer, and each updates in its own way depending on how you installed it. Deventry looks at how yours was, tells you when a newer version is out, and runs the update for you when it can. It never restarts a tab to apply one.

{% include unreleased.html %}

Codex and GitHub Copilot used to have no update checks in Deventry. Now every agent gets the same: its own badge, its own notification, and the same row at the top of its page in Settings → Agents.

## The badge

A small badge appears at the foot of the sidebar for each agent with a newer version: *Claude Code 2.1.290 is ready*, *Codex 0.180.0 is ready*. With the sidebar collapsed, each is an icon. A badge appears when:

- a newer version is out than the one installed, or
- the installed version is newer than the one an open tab is running.

Choose it to open a card with the current and the new version, **What's new in Claude Code** (or in Codex, or GitHub Copilot: a link to its release notes), and the actions that apply:

- **Update now** runs the update and shows its output in the card. When it works, the card reports the new version, and new tabs use it. When nothing newer came of it after all, it says the agent is up to date, and **Update now** isn't offered again until the next check.
- **Update on next launch**, for installs that can't be replaced while a tab runs them (see the tables below). It runs the update the next time Deventry starts, before any of the agent's tabs starts. **Don't update on next launch** takes it back.
- A command to run in a terminal, with **Copy**, when Deventry can't run the update itself.
- **Dismiss** hides the badge until a newer version comes along. It stays hidden across restarts, and goes away by itself once no open tab runs an older version.

## In Settings

The first section of each agent's page in Settings → Agents shows the same: the installed version and how it was installed, and under it whether a newer version is out.

- *2.1.290 is ready. Checked 5 min ago.* A newer version is out: **Update now** is there, or **Update on next launch**, or the command to run.
- *Up to date. Checked just now.* The newest version is the one installed. There's nothing to update, so **Update now** isn't offered.
- *Couldn't find out whether a newer version is out.* Deventry couldn't reach the release feed or read the package manager's answer. **Update now** isn't offered, since there may be nothing to update; choose **Check now** to try again.

After you install an agent or change its path, choose **Check now**. Deventry looks for the program again, then checks that installation for updates. If it can't use the program, it says why instead of offering updates for the old one. **What's new** opens the agent's release notes.

For Claude Code, the section also shows whether Claude Code updates itself, its channel, its last update attempt, and any warnings `claude doctor` found, with the fix it suggests.

## Claude Code

| How Claude Code was installed | How it updates | What Deventry does |
|---|---|---|
| The native installer | Updates itself in the background. The new version is used the next time a `claude` starts. | Tells you an update is installed. Once a newer version is out, **Update now** runs `claude update`. |
| npm | Updates itself, if the npm global folder is writable. | The same. If it can't update, the card shows the fix `claude doctor` suggests. |
| Homebrew | Doesn't update itself. | **Update now** runs `brew upgrade claude-code`, or `claude-code@latest` for that cask. |
| WinGet | Doesn't update itself. | **Update now** runs `winget upgrade Anthropic.ClaudeCode`. Windows locks a running program, so this fails while a tab runs it, and **Update on next launch** takes its place. |
| apt, dnf or apk | Needs administrator rights. | Once a newer version is out, shows the command, with **Copy**. Run it in a terminal; Deventry doesn't. |

Claude Code's own docs describe [its installation and updates](https://code.claude.com/docs/en/setup). If updates are turned off in Claude Code itself (`DISABLE_UPDATES`, set directly or by managed settings), Deventry shows the version and doesn't offer to update.

## Codex

{% include unreleased.html %}

| How Codex was installed | What Deventry does |
|---|---|
| Codex's own installer, which **Install Codex** runs | **Update now** runs the installer again. It puts the new version beside the running one, so open tabs carry on. |
| Homebrew | **Update now** runs `brew upgrade codex`, with `--cask` when Homebrew has it as a cask. |
| npm | Shows `npm install -g @openai/codex@latest`, with **Copy**. Run it in a terminal; Deventry doesn't. |

**What's new in Codex** opens [Codex's releases](https://github.com/openai/codex/releases) on GitHub.

## GitHub Copilot

{% include unreleased.html %}

| How GitHub Copilot CLI was installed | What Deventry does |
|---|---|
| WinGet | **Update now** runs `winget upgrade --id GitHub.Copilot`. Windows locks a running program, so while a tab runs Copilot, **Update on next launch** takes its place. |
| Homebrew | **Update now** runs `brew upgrade copilot-cli`, with `--cask` when Homebrew has it as a cask. |
| npm | Shows `npm install -g @github/copilot`, with **Copy**. |
| Its install script | Shows the script's command, `curl -fsSL https://gh.io/copilot-install \| bash`, with **Copy**. |

Deventry starts every `copilot` with its own updates turned off, so a tab runs the version installed, and Deventry's update replaces it. **What's new in GitHub Copilot** opens [Copilot CLI's releases](https://github.com/github/copilot-cli/releases) on GitHub.

## Tabs keep their version

Open tabs are never restarted. Each tab's agent keeps the version it started with until you close the tab.

- **New tabs** start on the newly installed version.
- **To move an open tab** to it, close the tab and open a new one, or reopen the session from [History](../history/history.md).
- **Pinned tabs** pick it up the next time Deventry launches, because restored tabs start new processes.

A tab running an older version says so in its tooltip: *Running Claude Code 2.1.284; 2.1.290 is installed. New tabs use 2.1.290.*

## When Deventry checks

At launch and every 4 hours, Deventry asks each agent it found for its version. For Homebrew and WinGet it asks the package manager what's newer. Otherwise it checks Codex's latest stable release on GitHub, even for a copy installed with npm. For Claude Code and GitHub Copilot it checks npm, following the channel `claude doctor` reports for Claude Code.

- **Check for Claude Code updates automatically**, **Check for Codex updates automatically** and **Check for GitHub Copilot updates automatically**, on each agent's page in Settings → Agents, turn the checks off. **Check now** there runs one.
- [Notifications](../away/notifications.md): **An agent update is ready** tells you once for each agent and version, while Deventry isn't in front.

## A version that's too old

Deventry needs Claude Code {{ site.claude_code.minimum }} or later. With an older one, Claude Code's part of the start screen offers **Update now** before any of its tabs starts: see [The first launch](../getting-started/the-first-launch.md) and [Claude Code missing or too old](../troubleshooting/claude-code-missing-or-too-old.md).

## Settings

| Setting | Where | Default |
|---|---|---|
| **Check for Claude Code updates automatically** | Settings → Agents → Claude Code | On |
| **Check for Codex updates automatically** | Settings → Agents → Codex | On |
| **Check for GitHub Copilot updates automatically** | Settings → Agents → GitHub Copilot | On |
| **An agent update is ready** | Settings → Notifications | On |

## See also

- [Deventry's updates](deventrys-updates.md), for updating Deventry itself.
- [How Deventry uses Claude Code](../getting-started/how-deventry-uses-claude-code.md).
- [Adding Codex](../codex/adding-codex.md) and [GitHub Copilot](../copilot/index.md), for installing them.
