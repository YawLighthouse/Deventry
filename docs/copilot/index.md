---
title: GitHub Copilot
parent: Agents and threads
nav_order: 4
summary: "GitHub Copilot CLI as a third agent, in tabs of its own beside Claude Code's and Codex's."
---

# GitHub Copilot

{% include unreleased.html %}

Deventry can run GitHub Copilot CLI beside Claude Code and Codex, a tab at a time, through Copilot's own Agent Client Protocol endpoint. A Copilot tab works as a Claude Code tab does for the conversation and its cards, Changed files, permission prompts, the model and effort, stopping a turn, its plan as the to-do list, subagents and History. Claude Code stays the default: nothing changes for someone who never adds Copilot.

## Adding Copilot

Install GitHub Copilot CLI as [GitHub's docs](https://docs.github.com/en/copilot/how-tos/set-up/install-copilot-cli) say. When no agent is ready yet, the start screen gives the command for your system: choose **GitHub Copilot** in its **Agent** list, run the command in a terminal, then click **Look again**, and **Sign in** once it's found ([The first launch](../getting-started/the-first-launch.md#the-start-screen)). Once Copilot is signed in, Deventry opens on it, with or without Claude Code. Deventry looks for it as it starts: on your `PATH`, and where Copilot's installers put it. Settings → Agents → **GitHub Copilot** says what it found under **Found**; if Copilot is somewhere Deventry doesn't look, type its path in **Path to copilot**, then click **Look again**.

Under **Account**, **Sign in** runs Copilot's own `copilot login`, which opens your browser to sign in with your GitHub account, as it would in a terminal, and **Sign out** signs Copilot out. Deventry never reads or keeps Copilot's credentials: Copilot keeps them. A sign-in that comes from GitHub CLI or a `GH_TOKEN` variable is signed out there instead. For a GitHub Enterprise Cloud account with data residency, type its host, such as `example.ghe.com`, in **GitHub host**, and every Copilot Deventry starts signs in there.

**New GitHub Copilot tabs** sets the model, effort and mode a new Copilot tab starts with. **Model** is a dropdown of the models your account has, with **Copilot's default** first. Pick one. Copilot's Auto is shown as **Auto (Fusion)**, as it is in GitHub's own apps. **Effort** is one of the chosen model's levels, **The model's default** unless you choose one. For Auto (Fusion), the effort is its **tier**: standard, high or max, and a line under **Effort** says so while Auto (Fusion) is the model. A tier is set when a tab starts: Copilot can't change it in a tab that's running, so that tab's effort menu offers only **Default**, and Settings' effort applies to new Copilot tabs only, not to a session picked up where it was left. A model only gets an effort it offers.

## Copilot tabs

Once Copilot is found, a folder group's menu offers **New GitHub Copilot tab here**, and the folder's next new tabs start Copilot too, until you choose another agent there. While a Copilot tab is selected, the header's left shows Copilot's premium requests this month, as a bar with when they reset, or the GitHub account Copilot is signed in to when it can't say them, and its line at the header's right, with GitHub's status for Copilot, is outlined: see [Your agents in the header](../usage/your-agents-in-the-header.md).

A Copilot tab has Copilot's own modes:

- **Agent** asks before changing files or running commands, on a permission card as a Claude Code tab's does.
- **Plan** plans, and asks its questions, before changing anything.
- **Autopilot** does anything without asking, and keeps going until the task is done, so the tab takes the same warning style as Claude Code's bypass mode.

Deventry's notes for the folder, such as the project's and the Perforce workspace's, reach Copilot as custom instructions, in a folder of the tab's own under Deventry's data folder; your project's own files aren't changed. When Settings → Agents → All agents → **Subagents** says not to use them, Copilot starts without its tools for them.

In a repository with Copilot hooks in `.github/hooks`, or MCP servers in a `.mcp.json` or `.github/mcp.json`, the first tab of any agent asks whether to trust the folder, listing them under **GitHub Copilot**. A Copilot tab can't start without them, so its card offers only **Trust this folder** and closing the tab: see [Folder trust](../permissions/folder-trust.md).

A Copilot tab picks up where it left off: when Deventry restarts, or from History, Copilot loads the session and hands its earlier conversation back to show. If Copilot no longer has the session, the tab says its earlier conversation is gone and offers **Start a new session**, as a Claude Code tab does. A tab that starts while Copilot isn't signed in says so: sign in from Settings → Agents → GitHub Copilot, or Copilot's line in the header, then **Restart** the tab.

## What a Copilot tab doesn't do

- It can't be a thread, as Copilot has no way to send sub-threads messages; it can be a sub-thread of another agent's thread.
- It can't go back to an earlier message, branch or open a copy, and its menu has no **Duplicate tab**: Copilot can't carry a session on from a point in it.
- Its sessions stay on this computer: **Sync to other machines** isn't offered, and History on your other machines doesn't list them. Copilot keeps its sessions itself, and Settings → Agents → GitHub Copilot says so under **Sessions**. Copilot's own sync of your sessions to your GitHub account, if it's on, is Copilot's.
- Its usage is premium requests, not tokens: its meter is the month's premium requests, which warn at the same levels as a session ([Alerts](../usage/alerts.md)). [The Usage window](../usage/the-usage-window.md) and the tab's [Tokens tool window](../usage/token-breakdown.md#the-tokens-tool-window) count its tokens and turns with no cost, and the Tokens window has a **Premium requests** tile.
- What only Claude Code has, such as the Claude app's Remote Control, usage credits and Ultracode, isn't offered.

Copilot support is based on work by Nicholas Helish.
