---
title: Codex accounts
parent: Codex
nav_order: 4
summary: "Codex tabs can run under an OpenAI API key or another ChatGPT sign-in besides your own, chosen for a folder or a tab."
---

# Codex accounts

{% include unreleased.html %}

Codex tabs run under your own Codex sign-in, **Default**, unless you give them another account: an **OpenAI API key**, billed by the token with no plan limits, or **Another ChatGPT sign-in**, a second plan such as a work account, with its own limits. A folder remembers which account its new Codex tabs use, as it does for Claude Code's [accounts](../accounts/index.md), and each tab can move to another.

## Adding an account

Open Settings → Agents → **Codex**, and under **Accounts**:

1. Under **Add an account**, choose **OpenAI API key** or **Another ChatGPT sign-in**.
2. Give it a name, such as *Work*.
3. For an API key, paste the key. For a ChatGPT sign-in, Codex opens your browser to sign in, as `codex login` does in a terminal.
4. Choose **Add**.

The account is listed under **Default**, with what Codex says of its sign-in, such as *API key configured - sk-ab\*\*\*xy12*. Codex doesn't check an API key when it's added: a wrong one fails at the tab's first message.

## Where an account lives

Codex keeps one sign-in a folder, so each account is a Codex folder of Deventry's own, in Deventry's data folder. It runs your own Codex configuration: before each of its tabs starts, Deventry copies your `config.toml`, `hooks.json` and `AGENTS.md` into it from your own Codex folder, so a change you make there reaches every account. It adds one line, which keeps the account's sign-in in your credential store rather than a plain file.

The account's sessions are kept in its folder too. [History](../history/history.md) lists them with your own, and opening one goes on under its account.

In a Perforce workspace, Deventry's hook is trusted in an account's tabs if you've trusted it in your own: that's in your configuration, which is copied in. Trusting it in an account's tab lasts until the tab starts again, when your configuration is copied in again.

## Choosing one

- **For a folder:** right-click the folder group and choose **Account ▸**. Once more than one agent has accounts, the menu has a section for each agent with tabs in the folder, the folder's usual agent first, so the folder's Claude Code tabs and its Codex tabs each have their own. The group's label shows the usual agent's account as a tag.
- **For a tab:** right-click the tab and choose **Account ▸**. The conversation goes on under the account picked: Codex starts again in that account's folder, reads the conversation there, and its turns from then on are that account's. A turn running finishes first. A tab whose account isn't its folder's shows the account as a tag on its row.

A tab's turns are recorded under its account, so the [Usage window](../usage/the-usage-window.md) lists their cost with the account's name. A ChatGPT account's own limits stay with its tabs, apart from yours in the header.

## Removing one

Choose **Remove…** beside the account, then **Remove**. Deventry signs it out, deletes its Codex folder with its sessions, and the entry Codex kept in your credential store. Folders that used it go back to Default.

## See also

- [Adding Codex](adding-codex.md), for your own sign-in.
- [Accounts](../accounts/index.md), Claude Code's.
