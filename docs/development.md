# Development notes

[AGENTS.md](../AGENTS.md) describes the architecture, conventions, security invariants and release process in detail.

## Building from source

Requirements: .NET 11 SDK.

```bash
git clone https://github.com/frequency403/OpenSSH-GUI
cd OpenSSH-GUI
dotnet build OpenSSH_GUI.slnx
dotnet run --project OpenSSH_GUI
dotnet test OpenSSH_GUI.slnx
```

## Architecture overview

The project is split into four assemblies:

| Assembly | Role |
|---|---|
| `OpenSSH_GUI` | Avalonia application shell — views, view models, DI wiring, app lifecycle |
| `OpenSSH_GUI.Core` | Domain logic — key management, SSH config crawling, server connections, backup service |
| `OpenSSH_GUI.SshConfig` | SSH `~/.ssh/config` parser, serialiser, and `IConfiguration` provider |
| `OpenSSH_GUI.Dialogs` | Reusable modal dialogs (message box, secure password input, validated text input) |

### Key Components

**`SshKeyManager`** is the central service. It owns the observable collection of `SshKeyFile` instances and exposes async operations for generate, rename, change-password, change-format, delete, and reload. Every destructive operation backs up the affected files first and restores them on failure.

**`SshKeyFile`** is a reactive record. It uses `ReactiveUI.SourceGenerators` to expose observable properties for fingerprint, comment, key type, format, password state, and file metadata. The fingerprint is extracted without decrypting the private key by parsing the unencrypted public key blob directly (supports OpenSSH `.pub`, OpenSSH private key header, and PPK v2/v3 headers).

**`DirectoryCrawler`** is an `IAsyncEnumerable`-based crawler that reads `~/.ssh/config` identity files first (marking them as config-provided) and then enumerates the configured lookup directories for any remaining key files.

**`SshConfigParser`** is a zero-dependency recursive-descent parser for `ssh_config(5)` syntax. It handles `Host`, `Match`, and `Include` directives, wildcard patterns, quoted values, and inline comments, and exposes the result as an `IConfiguration` source so the rest of the app can bind directly via `IOptions<T>`.

**`ServerConnection`** wraps SSH.NET's `SshClient` and adds OS detection, tunnels for `ProxyJump`, remote `known_hosts`/`authorized_keys` read/write, and environment variable resolution on both Unix and Windows remote shells.

## Security notes

- Passphrases are handled as raw byte buffers (`SshKeyFilePassword`) backed by a `ReactiveBufferWriter<byte>`. The buffer is zeroed via `CryptographicOperations.ZeroMemory` when cleared or disposed.
- The secure password input dialog (`SecureInputDialog`) intercepts `TextInputEvent` at tunnel phase to avoid Avalonia's default string accumulation in the `TextBox` internal buffer.
- Fingerprints and metadata come from the unencrypted public part of a key file, so no passphrase is needed to list keys.
- Renaming a key, converting it or changing its passphrase creates a backup first and restores it on failure. If the restore fails too, the backup stays in a directory of its own below `~/.ssh/OpenSSH_GUI`. Deleting a key does not create a backup.
- The backup that a user creates (`SshBackupService`) is a ZIP file with AES-256 from `System.IO.Compression`. Its key derivation uses only 1000 iterations of PBKDF2, so the application generates the password with 125 bits. File names are not encrypted.

## Used libraries

| Library | Purpose |
|---|---|
| [Avalonia UI](https://avaloniaui.net/) | Cross-platform UI framework |
| [ReactiveUI](https://reactiveui.net/) | MVVM + reactive extensions |
| [ReactiveUI.SourceGenerators](https://github.com/reactiveui/ReactiveUI.SourceGenerators) | Source-generated reactive properties and commands |
| [ReactiveUI.Validation](https://github.com/reactiveui/ReactiveUI.Validation) | Inline form validation |
| [SSH.NET](https://github.com/sshnet/SSH.NET) | SSH client |
| [SshNet.Keygen](https://github.com/darinkes/SshNet.Keygen) | Key generation and format conversion |
| [SshNet.PuttyKeyFile](https://github.com/darinkes/SshNet.PuttyKeyFile) | PuTTY key file support |
| [Material.Icons.Avalonia](https://github.com/SKProCH/Material.Icons) | Icon set |
| [Serilog](https://serilog.net/) | Structured logging |
| [BouncyCastle](https://www.bouncycastle.org/) | SHA-256 fingerprint computation |
| [Microsoft.Extensions.Hosting](https://learn.microsoft.com/dotnet/core/extensions/hosting) | DI, configuration, hosted services |
