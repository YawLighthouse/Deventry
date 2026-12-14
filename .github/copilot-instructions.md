# Deventry

Use [AGENTS.md](../AGENTS.md) to find the relevant sections of [CLAUDE.md](../CLAUDE.md), the full contributor reference, and the `issues`, `review-pr` and `ci-failures` workflows. Read the relevant sections if they aren't already in context.

Read [DESIGN.md](../DESIGN.md) before implementing a feature. Ask before making product decisions. Keep the spec, guide and changelog in step with user-visible changes.

For pull requests that change the app's visible UI, include labeled before and after screenshots when useful, using comparable views and settings. Don't include private information.

Target `dev`, check remotes in forks and don't push unless asked. Don't install tools without permission. Use mocks, not real accounts. After building, run `dotnet test Deventry.slnx --no-build --filter "Category!=RealCli&Category!=Live"` for tests that need no agent CLI.
