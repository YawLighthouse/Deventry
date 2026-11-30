---
title: GitHub Copilot
parent: Agents and threads
nav_order: 4
summary: "Run the installed GitHub Copilot CLI in its own tab, with Copilot's own sign-in."
---

# GitHub Copilot

{% include unreleased.html %}

Deventry can run GitHub Copilot CLI in a tab of its own, beside Claude Code and Codex. The tab uses Copilot CLI's own sign-in and configuration; Deventry doesn't read or store its credentials.

{% include shot.html name="copilot/settings-copilot" alt="Settings → Agents → GitHub Copilot, with the CLI path and signed-in GitHub account" %}

## Set up Copilot

1. Install [GitHub Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli/set-up-copilot-cli) yourself. Deventry doesn't install or update it.
2. Open **Settings** → **Agents** → **GitHub Copilot**. You'll see the installed version, or **Look again** if the CLI wasn't found. **Browse to…** beside **Path to Copilot** selects another executable; leave it empty to find Copilot automatically. **Show path in use** shows the executable Deventry runs. **Check now** asks the CLI whether a newer release is available. It doesn't install it.
3. Under **Account type**, keep **GitHub**, or choose **GitHub Enterprise** and enter your company's host in **Enterprise address**, such as `example.ghe.com`. Copilot signs in to one of them at a time.
4. If you're already signed in, **Signed in as** your GitHub login appears in green. Otherwise choose **Sign in** and finish in the browser. Deventry checks the result without showing the browser link or the login transcript. **Sign out** signs Copilot out; a sign-in that comes from GitHub CLI or the `GH_TOKEN` variable is signed out there instead. Deventry checks your sign-in when Settings opens; **Check again** checks it now.
5. Choose a **Model** for new tabs. Its description and any reasoning levels, context limits or token prices Copilot reports appear below the picker. You can also hover over another model to compare it without selecting it. Input, cached input and output have separate rates; a long-context rate is labeled separately. These are rates, not credits already spent.
6. Leave **Model** on **Copilot's default** to use your CLI preference. The caption starts with **Default:** and the model's name. Without a model preference, the default is **Auto**: Copilot Fusion chooses a model for each turn. **Auto Routing (Fusion)** shows the routing preference, or the account's default tier, such as **Standard**. Choose another tier to override it for new tabs and read its description below the picker. Both pickers need sign-in, and routing only applies to Auto.

Leave **Reasoning effort** on **The model's default**, or choose a level the model supports. If Copilot reports only `none`, the picker stays on the default and is disabled. **Name sessions after explicitly named tabs** sends Copilot's `/rename` command only for a new tab with a name or when you explicitly rename it; resuming a session alone doesn't rename it.

Before a Copilot tab starts, Deventry may ask you to review project hooks, MCP servers and instruction files it found in the working folder or its repository. It redacts known credential assignments and lets you start or cancel; it doesn't change Copilot's trust settings. Before resuming a conversation, Deventry asks if the available signed-in account differs from the account recorded when that session started.

The automatic update check runs at launch and every four hours when enabled. It asks Copilot CLI for its version status; Deventry doesn't install updates. The **Copilot account and organization settings** button opens GitHub's web settings.

{% include shot.html name="copilot/new-tab-defaults" alt="New Copilot tabs: the default model is Auto, with its description and usage discount; the default routing tier is Standard" %}

## Open a Copilot tab

Choose **GitHub Copilot** in the sidebar or the **New tab** picker, then pick the folder. New tabs now use Copilot, even in a folder you used with another agent. **All agents** returns to showing every tab and using each folder's last agent. You can also right-click a folder group and choose **New GitHub Copilot tab here** once Deventry finds the CLI.

A Copilot tab has its own conversation and shows the tool calls, permission requests and plans that Copilot CLI reports through ACP. Its model and mode can be changed in the tab or in **Tab settings…**. Deventry adds the project's notes in a private instruction folder, not in the project.

Copilot's CLI-reported usage counters appear in the Usage panel, without quota percentages or reset estimates. Deventry's thread-messaging tool and automatic Perforce checkout hook aren't connected to Copilot yet; its MCP servers remain those configured for Copilot CLI.

## Continue an existing conversation

Open [History](../history/history.md) with `Ctrl/Cmd+Shift+H`, choose **GitHub Copilot**, then search for the project, conversation name or a prompt. A conversation shows its saved name, or its summary or first prompt if it has no name. Choose the row to continue the original session in a Copilot tab. There's no import step, and opening it doesn't send a prompt.

The CLI and the GitHub Copilot desktop app [share a local session store](https://docs.github.com/en/copilot/concepts/security-governance-and-network-settings/session-data). Deventry looks in `~/.copilot/session-state`, or under `COPILOT_HOME` if set. **Refresh** picks up new local conversations. Sessions that exist only in the cloud, on another computer or in an IDE aren't listed here. Copilot tabs don't sync through Deventry's session library.

If a conversation is still in Copilot's legacy `history-session-state` store, resume it once with `copilot --resume` so the CLI migrates it, then refresh History.

To keep these conversations under their folders in the sidebar, turn on **Settings → Tabs → Show projects with past sessions in the sidebar**.
