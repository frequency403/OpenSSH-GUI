# Contributing to OpenSSH GUI

Thank you for considering a contribution. This is a hobby project, maintained by one person in their spare time. Bug reports, ideas, translations, documentation and code are all welcome.

Please follow the [Code of Conduct](CODE_OF_CONDUCT.md).

## Where to start

| You want to | Go to |
|---|---|
| Ask a question or suggest a feature | [Discussions](https://github.com/frequency403/OpenSSH-GUI/discussions) |
| Report a bug | [Bug report](https://github.com/frequency403/OpenSSH-GUI/issues/new?template=bug-report.yml) |
| Report a vulnerability | [SECURITY.md](SECURITY.md), never a public issue |
| Work on the code for the first time | Issues labeled [`good first issue`](https://github.com/frequency403/OpenSSH-GUI/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22) |

Before you report a bug, update to the [latest version](https://github.com/frequency403/OpenSSH-GUI/releases/latest) and search the [existing issues](https://github.com/frequency403/OpenSSH-GUI/issues). Include the steps to reproduce it, your operating system and how you installed the application.

## Contribute code

For larger changes, start a discussion first, so that nobody works on something that does not fit the project. If you pick an issue, leave a comment there.

1. Fork the repository and create a branch:

   ```bash
   git clone https://github.com/YOUR_USERNAME/OpenSSH-GUI.git
   cd OpenSSH-GUI
   git checkout -b fix/short-description
   ```

2. Make the change. You need the .NET 11 SDK. The [development notes](docs/development.md) explain the structure of the project, [AGENTS.md](AGENTS.md) contains the conventions and the rules for security-sensitive code.

3. Build, test and start the application:

   ```bash
   dotnet build OpenSSH_GUI.slnx
   dotnet test OpenSSH_GUI.slnx
   dotnet run --project OpenSSH_GUI
   ```

4. Open a pull request against `main` and fill out the template. Reference the issue with `Closes #123`.

## Pull requests

- Keep a pull request small and limited to one topic.
- Start the title and every commit with a type in lower case. The changelog is made from them, and the check `Conventional title` must pass before a merge:

  | Type | Use it for |
  |---|---|
  | `feat: ...` | A new feature for users |
  | `fix: ...` | A corrected bug that users could notice |
  | `perf: ...` | A faster or smaller application |
  | `test: ...` | Tests only, also new ones |
  | `docs: ...` | Documentation only |
  | `refactor: ...` | Code changes without a new behavior |
  | `build: ...`, `ci: ...` | Packages, build and workflows |

  If the check fails, its summary names the commits. Correct them with `git rebase -i` and `git push --force-with-lease`.
- Add new texts of the user interface to `StringsAndTexts.resx` and `StringsAndTexts.de.resx`.
- Do not change version numbers or `CHANGELOG.md`, the release process does that.
- The build and all tests must pass without new warnings.

Reviews usually take a few days. If you have heard nothing after a week, leave a comment in the pull request.
