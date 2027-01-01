# For AI assistants

- **Setting up the widget for someone?** Follow [docs/setup-with-an-llm.md](docs/setup-with-an-llm.md). You don't need to build anything.
- **Working on the code?** Read [CONTRIBUTING.md](CONTRIBUTING.md). Build with `dotnet build src/AiUsage -c Release`, and try changes with the sample data described there, not with the user's own.

Two rules hold for both: never read another app's sign-in or credential files, and never ask for a key in the chat.
