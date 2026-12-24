---
title: The first launch
parent: Getting started
nav_order: 4
summary: "When Deventry starts it shows Looking for your agents… while it finds Claude Code and asks whether it's signed in."
---

# The first launch

When Deventry starts it shows *Looking for your agents…* while it finds Claude Code, asks it for its version and asks whether it's signed in. On macOS and Linux it also reads your login shell's environment first, which can take a few seconds. If Claude Code is ready, the window opens. If it isn't, Deventry asks Codex and GitHub Copilot CLI the same, and opens on the first that's ready. With none of them ready, you see the start screen.

## The start screen

{% include shot.html name="guide/getting-started/sign-in" alt="Deventry's start screen: Choose an agent to start with, the Agent list with Claude Code chosen and Sign-in needed, and Claude Code's Sign in, I've already signed in and More options under it" %}

The start screen says *Choose an agent to start with*. Its **Agent** list has every agent Deventry can run: Claude Code, Codex and GitHub Copilot CLI, each with who makes it, the version Deventry found, and where it stands:

| It says | What that means |
|---|---|
| **Ready** | Found and signed in. |
| **Sign-in needed** | Found, and not signed in. |
| **Needs an update** | Found, but older than Deventry needs. |
| **Can't be used** | Found, but it didn't answer, or it's an install Deventry can't start. |
| **Not installed** | Not found. |

Deventry chooses the agent closest to ready, and Claude Code among agents as close. Choose another from the list to set that one up instead. Under the list is the chosen agent's own part: installing it, updating it and signing it in. While it installs or signs in, the list says so and stays on it.

Once an agent is ready, the window opens on it. A folder's new tabs start that agent, until you choose another for the folder: see [Your first tab](your-first-tab.md). You can set up the other agents any time, in Settings → Agents.

**Try the demo**, at the foot, opens Deventry on made-up projects, with a stand-in for Claude, which needs no agent at all: see [Trying the demo](trying-the-demo.md).

## Claude Code

If Claude Code can't be used, its part of the start screen says why, with what to do:

| Title | What happened |
|---|---|
| **Claude Code isn't installed** | Deventry found no `claude` on your `PATH` or where Claude Code installs to, or no file at the path you gave it, or that path is the Claude desktop app's. |
| **Claude Code needs an update** | Claude Code is installed but older than the minimum version. It says which version it found. |
| **Claude Code didn't respond** | `claude --version` failed, timed out or printed something Deventry couldn't read as a version. |
| **This Claude Code install isn't supported yet** | On Windows, Claude Code was installed with npm and only provides `claude.cmd`, which Deventry can't start. |

The buttons under the explanation:

- **Update now** runs the update command for the way Claude Code was installed, and shows its output. It appears only when Claude Code is too old. When the update works, Deventry checks again.
- **Install Claude Code** runs Claude Code's own installer, and shows its output. It appears when Claude Code isn't installed: see [Installing Claude Code from the start screen](#installing-claude-code-from-the-start-screen).
- **Check again** looks for `claude` again, after you've installed or fixed it.
- **Choose claude…** opens a file picker for the `claude` program. Deventry remembers your choice in Settings → Claude Code → **Path to claude**.
- **Install instructions** opens Claude Code's [setup page](https://code.claude.com/docs/en/setup).

With Claude Code found but not signed in, its part is its sign-in: see [Signing in](signing-in.md).

Deventry needs Claude Code {{ site.claude_code.minimum }} or later. It was last tested with {{ site.claude_code.tested }}. A newer version is allowed, and an older one in between works too, with a quiet note in Settings. [Claude Code missing or too old](../troubleshooting/claude-code-missing-or-too-old.md) has the fixes for each case.

## Installing Claude Code from the start screen

When Claude Code isn't installed, its part of the start screen shows the command that Claude Code's [setup page](https://code.claude.com/docs/en/setup) gives for your system, and **Install Claude Code** runs it:

| System | The command |
|---|---|
| Windows | `irm https://claude.ai/install.ps1 \| iex`, in PowerShell |
| macOS and Linux | `curl -fsSL https://claude.ai/install.sh \| bash` |

It runs on the start screen rather than in a terminal, and shows what the installer prints. The installer prints nothing while it downloads Claude Code, which can take a few minutes. Claude Code goes in your home folder, so nothing asks for an administrator's password. When it's done, Deventry looks for Claude Code again and carries on to [signing in](signing-in.md). If it fails, the screen says why, and [Claude Code missing or too old](../troubleshooting/claude-code-missing-or-too-old.md) has what to try.

### The Claude desktop app isn't Claude Code

The Claude desktop app keeps a copy of Claude Code for its own use, but Deventry doesn't use it: the app replaces that copy whenever it updates, and doesn't make a `claude` you can run. If you have the desktop app and not Claude Code, Claude Code's part of the start screen says so above **Install Claude Code**. The two live side by side: installing Claude Code doesn't change the desktop app.

## Codex and GitHub Copilot CLI

Choose **Codex** in the list for **Install Codex**, then **Sign in to Codex**: see [Adding Codex](../codex/adding-codex.md). Choose **GitHub Copilot** for the command that installs Copilot CLI on your system, which you run in a terminal, then **Look again** and **Sign in**: see [GitHub Copilot](../copilot/index.md). Either one ready is enough for Deventry to open, without Claude Code.

## Where Deventry looks

- Your `PATH`. On macOS and Linux that is the `PATH` your login shell builds, unless you started Deventry from a terminal.
- The folders Claude Code installs to, such as `~/.local/bin` for its own installer. Deventry looks there after your `PATH`, so it finds a Claude Code installed while it's open.
- The path in Settings → Agents → Claude Code → **Path to claude**, when you've set one. Leave it empty to find Claude Code automatically, and the line under it says where it was found. After changing it, choose **Check now** to use that copy for new tabs without restarting Deventry. If the path stops working and Deventry then finds Claude Code by looking, from **Check again** or **Install Claude Code**, it clears the path.

Deventry never runs the Claude desktop app's files, even when **Path to claude** points at one.

## After it's found

Once an agent is ready, the window opens with no tabs on a first launch, and [Your first tab](your-first-tab.md) takes it from there.

On later launches, tabs you pinned come back where they left off. Unpinned tabs come back too when Settings → General → **Also restore unpinned tabs when Deventry starts** is on. [Closing and restoring](../tabs/closing-and-restoring.md) has the details.
