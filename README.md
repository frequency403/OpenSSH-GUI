# OpenSSH GUI

[![Development Build](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/staging.yml/badge.svg?branch=development)](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/staging.yml)  
[![Release](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/build.yml/badge.svg)](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/build.yml)  
![GitHub Release](https://img.shields.io/github/v/release/frequency403/OpenSSH-GUI?sort=semver&display_name=tag&logo=keeweb&link=https%3A%2F%2Fgithub.com%2Ffrequency403%2FOpenSSH-GUI%2Freleases%2Flatest)  
![AUR Version](https://img.shields.io/aur/version/openssh-gui-bin?style=plastic&logo=archlinux&label=openssh-gui-bin&link=https%3A%2F%2Faur.archlinux.org%2Fpackages%2Fopenssh-gui-bin)  
![AUR Version](https://img.shields.io/aur/version/openssh-gui-git?style=plastic&logo=archlinux&label=openssh-gui-git&link=https%3A%2F%2Faur.archlinux.org%2Fpackages%2Fopenssh-gui-git)  
![WinGet Package Version](https://img.shields.io/winget/v/frequency403.OpenSSHGUI?style=plastic&logo=gitforwindows)


**A free, open-source SSH key manager with a GUI for Windows, Linux and macOS.** Generate SSH keys, convert them between OpenSSH and PuTTY (`.ppk`), and edit `known_hosts` and `authorized_keys` without `ssh-keygen` or a text editor. No cloud, no telemetry.

![OpenSSH GUI main window with a list of SSH keys](images/MainView.png)

## Quick install

| Platform | Command or download |
|---|---|
| **Windows** (winget) | `winget install frequency403.OpenSSHGUI` |
| **Windows** (installer) | `OpenSSH-GUI-<version>-Setup.exe` from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest) |
| **Arch Linux** (AUR) | `yay -S openssh-gui-bin` or `yay -S openssh-gui-git` |
| **Linux** (AppImage) | `OpenSSH-GUI-x86_64.AppImage` from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest) |
| **macOS** | `OpenSSH-GUI-osx-arm64.app.zip` (Apple Silicon) or `OpenSSH-GUI-osx-x64.app.zip` (Intel), see [notes](#macos) |

If OpenSSH GUI is useful to you, a star helps others find it. Questions and ideas are welcome in the [discussions](https://github.com/frequency403/OpenSSH-GUI/discussions).

---

## Features

- Browse, inspect, and manage all SSH key files in your configured lookup paths
- Generate new SSH keys (RSA, ECDSA, ED25519) with configurable bit size, comment, password, and format
- Convert keys between **OpenSSH** and **PuTTY v2/v3** formats in one click
- Change or clear the passphrase of any key file
- Rename key files safely (both private and public halves move together)
- Display SHA-256 fingerprints without ever unlocking the private key
- Open a **FileInfo** window per key to inspect, rename, delete, convert, or copy the password
- Edit the local `known_hosts` file; mark individual key entries or whole hosts for deletion
- Edit the local `authorized_keys` file
- Edit the local `~/.ssh/config` with a syntax check before saving, a backup and a form to add hosts
- Connect to a remote SSH server and edit its `known_hosts` and `authorized_keys` in the same UI
- Quick-connect from pre-configured `~/.ssh/config` host blocks
- Export public or private key content to the clipboard
- Application settings: log level, theme (dark/light/system), font size, lookup paths, cache cleanup
- Full dark and light theme with a VS Code–inspired teal/amber/red colour palette

---

## Screenshots

### Main Window

![Main Window](images/MainView.png)

The main window lists all discovered SSH keys in a table. Each row shows:

- Lock/key icon indicating whether the key is encrypted and whether the passphrase has been provided
- Key algorithm (RSA, ECDSA, ED25519) and format (OpenSSH / PuTTY)
- SHA-256 fingerprint; password-protected keys show a **Provide Password** button inline
- Comment
- Action buttons: export public key, export private key, open FileInfo window

### Main Window — Password Entered

![Main Window with password unlocked](images/MainViewPassEntered.png)

Once a passphrase is provided, the fingerprint column shows the actual hash and a **Forget Password** button appears.

### Add New SSH Key

![Add Key Window](images/AddKeyWindow.png)

Fields:

| Field | Notes |
|---|---|
| Key filename | Directory dropdown (from lookup paths) + filename text box |
| Keytype | RSA / ECDSA / ED25519 — default name updates automatically |
| Bitsize | Populated from the cryptographic legal key sizes for the chosen type; hidden for ED25519 |
| Password | Optional; leave blank for an unencrypted key |
| Comment | Defaults to `user@hostname` |
| Key Format | OpenSSH or PuTTY v2/v3 |

The **Add** button stays disabled until the filename passes validation (non-empty and not already on disk).

### FileInfo Window

![FileInfo Window](images/FileInfoWindow.png)
![FileInfo Window — password visible](images/FileInfoWindowPasswordVisible.png)

Shows all files associated with the key (e.g. `id_ed25519` + `id_ed25519.pub`). From here you can:

- **Change password** — prompts for the new passphrase via a secure input dialog
- **Rename** — moves both halves, prompts for overwrite if a conflict is detected
- **Delete** — removes all associated files from disk
- **Convert format** — the SplitButton converts to the default target; the dropdown allows choosing any other available format
- **Password field** — shows masked passphrase with a toggle-visibility eye button and a copy-to-clipboard button

### Application Settings

![Application Settings](images/ApplicationSettings.png)

| Section | Options |
|---|---|
| Log Level | Verbose / Debug / Information / Warning / Error / Fatal |
| Theme | Default (system) / Dark / Light |
| Cache Options | Delete log files older than N days; clear whole application cache |
| Font Size | Numeric up/down; reset button restores the default |
| Lookup Paths | Add/remove directories the key crawler searches |

### Connect to Server

![Connect to Server — empty](images/ConnectToServerWindowEmpty.png)
![Connect to Server — connected](images/ConnectToServerWindowFilled.png)

The connection window supports:

- **Preconfigured connections** — populated automatically from `~/.ssh/config` host blocks that carry an `IdentityFile` directive
- Manual entry of hostname, username, and either a password or a public key from the recognised key list
- **Test connection** button — attempts a connection and shows a colour-coded status badge (unknown / success / failed)
- After a successful test, the **Accept** button becomes active and establishes the session for the rest of the UI

### Edit known_hosts

![Edit known_hosts](images/EditKnownHostsWindow.png)

Displays every known host in a collapsible list. Each host shows its individual key entries (algorithm + fingerprint). Toggle buttons mark individual keys or entire hosts for deletion on save. A **Remote** tab appears when a server connection is active, allowing the same edits on the server's `known_hosts`.

---

## Architecture Overview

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

**`ServerConnection`** wraps SSH.NET's `SshClient` and adds OS detection, remote `known_hosts`/`authorized_keys` read/write, and environment variable resolution on both Unix and Windows remote shells.

---

## Installation

All downloads are self-contained, so no .NET runtime is required. They are on the [releases page](https://github.com/frequency403/OpenSSH-GUI/releases/latest). See [Quick install](#quick-install) for package managers.

### Windows

Install with winget or run the setup file. The setup file is not code-signed, so Windows SmartScreen may show a warning.

### Linux

```bash
# AppImage
chmod +x OpenSSH-GUI-x86_64.AppImage
./OpenSSH-GUI-x86_64.AppImage

# Plain binary
chmod +x OpenSSH-GUI-linux-x64
./OpenSSH-GUI-linux-x64
```

### macOS

Download the app for your Mac, unzip it and move it to `/Applications`:

- Apple Silicon: `OpenSSH-GUI-osx-arm64.app.zip`
- Intel: `OpenSSH-GUI-osx-x64.app.zip`

The app is not notarized, so macOS blocks it after the download until you remove the quarantine attribute:

```bash
xattr -dr com.apple.quarantine "/Applications/OpenSSH GUI.app"
```

### Files created on first launch

The application creates the following paths on first launch if they do not exist:

- `~/.ssh/` (mode 700 on Unix)
- `/etc/ssh/` or `%PROGRAMDATA%\ssh\` (mode 755 on Unix)
- `~/.ssh/known_hosts` and `~/.ssh/authorized_keys`
- `%APPDATA%\OpenSSH_GUI\` — configuration and log files

---

## Configuration File

Application settings are stored as JSON at:

- **Linux / macOS:** `~/.config/OpenSSH_GUI/openssh_gui.json`
- **Windows:** `%APPDATA%\OpenSSH_GUI\openssh_gui.json`

The file is created automatically on first run. You can also edit it by hand — changes are picked up at runtime via `IOptionsMonitor`.

```json
{
  "LookupPaths": [ "/home/user/.ssh" ],
  "PreferredTheme": "Dark",
  "LogLevel": "Warning",
  "FontSize": 14,
  "LoggerConfiguration": {
    "LogFileName": "OpenSSH_GUI.log",
    "LogFilePath": "/home/user/.config/OpenSSH_GUI/log"
  }
}
```

---

## Building from Source

Requirements: .NET 10 SDK.

```bash
git clone https://github.com/frequency403/OpenSSH-GUI
cd OpenSSH-GUI
dotnet build
dotnet run --project OpenSSH_GUI
```

Tests:

```bash
dotnet test OpenSSH_GUI.Tests
```

---

## Security Notes

- Passphrases are handled as raw byte buffers (`SshKeyFilePassword`) backed by a `ReactiveBufferWriter<byte>`. The buffer is zeroed via `CryptographicOperations.ZeroMemory` when cleared or disposed.
- The secure password input dialog (`SecureInputDialog`) intercepts `TextInputEvent` at tunnel phase to avoid Avalonia's default string accumulation in the `TextBox` internal buffer.
- Private key files are never read unless the user explicitly provides a passphrase. Fingerprints and metadata are always extracted from the unencrypted public portions of the key file.
- All destructive file operations (rename, convert, change password) create backups before modifying any file and restore them automatically on failure.

---

## Known Limitations

- Editing `sshd_config` and the remote SSH config is not yet implemented (placeholder menu items exist).
- Remote server operations require the connecting user to have read/write access to `~/.ssh/known_hosts` and `~/.ssh/authorized_keys` on the remote machine.

---

## Used Libraries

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

---

## Authors

- **Oliver Schantz** — idea and primary development — [GitHub](https://github.com/frequency403)

See also the [contributors](https://github.com/frequency403/OpenSSH-GUI/contributors) list.

## License

This project is licensed under the [MIT License](LICENSE).
