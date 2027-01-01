# GrifballWebApp documentation

## Getting started

- [Developer setup](development-setup.md) - Tools, configuration, Halo Infinite modes, running the app and the tests
- [Architecture](architecture.md) - The backend's Clean Architecture layers and domain-driven design, and what enforces them
- [Database](database.md) - Providers, migrations, row history and temporal queries, converting between SQL Server and PostgreSQL
- [Frontend structure](frontend.md) - The client's feature folders, core and shared, and the lint check on what may import what
- [Agent guide](../AGENTS.md) - The rules for AI agents (Claude Code reads it through [CLAUDE.md](../CLAUDE.md), Copilot through [copilot-instructions.md](../.github/copilot-instructions.md))

## Testing and CI

- [.NET tests](ci-cd/dotnet-tests.md) - The test projects, where each kind of test goes, and the CI workflow
- [Frontend testing](frontend-testing.md) - Karma and Jasmine, coverage, and writing client tests
- [Code coverage](code-coverage.md) - Running the tests with coverage
- [Reproducible builds](reproducible-builds.md) - Rebuilding the images byte for byte, their attestations, and checking the live site against the build

## Features

- [Bid drafts](bid-drafts.md) - How a season is drafted by bids: its settings, the rules, and where it runs
- [Background jobs](jobs.md) - The Quartz jobs, where they run, and the Jobs page
- [Match replays](replays.md) - League matches' theater films from Halo, the decoder, and the replays made from them
- [Discord commands](discord-commands.md) - The bot's slash commands, who may run each, and adding one
- [MCP server](mcp-server.md) - The MCP server for AI agents, its access tokens and its tools
- [API tokens](api-tokens.md) - Calling the REST API with a personal access token: scope, read-only, and what no token may do
- [Blog](blog.md) - The blog: who writes and comments, the editor, how posts and images are kept, link previews, the Discord announcement and the feed
- [Season awards](season-awards.md) - The awards staff give a season: drafts, publishing, the import leaving them alone, and where they are
- [Season rules](season-rules.md) - A season's rules text: written by staff in the blog's editor, published, copied from another season; the page, Discord, tools and the dashboard checklist
- [Staff audit log](staff-audit-log.md) - The staff-only page of what commissioners and sysadmins changed, and which domain events write it
- [Telemetry page](telemetry-page.md) - The sysadmins' view of the app's own logs, metrics and traces, and its settings
- [Historical import](historical-import.md) - How the app downloads, snapshots and imports the historical archive
- [Password reset](PasswordReset.md) - Sysadmin-made, time-limited reset links for users who sign in with a password
- [SQLite](sqlite.md) - Running on a SQLite file instead of SQL Server or PostgreSQL, and its limits

## Deployment

- [Helm chart](../charts/grifballwebapp/README.md) - Every environment's deployment: values, migrations Job, backups, previews
- [Retired workflows](../.github/retired-workflows/README.md) - How the app was deployed from GitHub Actions before the homelab's Argo CD

New docs go in this folder (never the repository root), with a line here.
