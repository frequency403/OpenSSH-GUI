# OpenSSH GUI

**A free, open-source SSH key manager with a GUI for Windows, Linux and macOS.** Generate and convert SSH keys, edit your `~/.ssh/config`, `known_hosts` and `authorized_keys`. No cloud, no telemetry.

[![Release](https://img.shields.io/github/v/release/frequency403/OpenSSH-GUI?sort=semver&display_name=tag&label=release)](https://github.com/frequency403/OpenSSH-GUI/releases/latest)
[![Tests](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/test.yml/badge.svg)](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/test.yml)
[![winget](https://img.shields.io/winget/v/frequency403.OpenSSHGUI?label=winget)](https://github.com/microsoft/winget-pkgs/tree/master/manifests/f/frequency403/OpenSSHGUI)
[![Chocolatey](https://img.shields.io/chocolatey/v/openssh-gui?label=Chocolatey)](https://community.chocolatey.org/packages/openssh-gui)
[![AUR](https://img.shields.io/aur/version/openssh-gui-bin?label=AUR)](https://aur.archlinux.org/packages/openssh-gui-bin)

![Converting a PuTTY key to the OpenSSH format in the key details](docs/images/demo.gif)

## Install

| Platform | Command or download |
|---|---|
| **Windows** | `winget install frequency403.OpenSSHGUI`, `choco install openssh-gui` or the [setup file](https://github.com/frequency403/OpenSSH-GUI/releases/latest/download/OpenSSH-GUI-Setup.exe) |
| **Arch Linux** | `yay -S openssh-gui-bin` |
| **Debian, Ubuntu** | [package repository](docs/usage.md#linux) with updates through apt, or the [`.deb` package](https://github.com/frequency403/OpenSSH-GUI/releases/latest/download/OpenSSH-GUI-x86_64.deb) |
| **Fedora** | [package repository](docs/usage.md#linux) with updates through dnf, or the [`.rpm` package](https://github.com/frequency403/OpenSSH-GUI/releases/latest/download/OpenSSH-GUI-x86_64.rpm) |
| **Other Linux** | [AppImage](https://github.com/frequency403/OpenSSH-GUI/releases/latest/download/OpenSSH-GUI-x86_64.AppImage), see the [installation notes](docs/usage.md#linux) |
| **macOS** | `.app.zip` from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest) (`osx-arm64` for Apple Silicon, `osx-x64` for Intel) |

The Windows setup is not code-signed and the macOS app is not notarized, so both systems show a warning. See the [installation notes](docs/usage.md#installation-notes). You can [check that a download was built from this repository](docs/usage.md#verify-a-download).

Package repository hosting is graciously provided by [Cloudsmith](https://cloudsmith.com).

## Features

- **Keys:** generate RSA, ECDSA and ED25519 keys, change passphrases, rename, delete and export
- **Server setup:** upload a public key to the connected server and test the login, like `ssh-copy-id` (from version 3.8.0)
- **GitHub, GitLab and other Git servers:** copy the public key and open the right page, add a host for each account, test the login and sign commits with the key (from version 3.9.0; your own servers, Gitea, Forgejo and Bitbucket from version 4.0.0)
- **PuTTY:** convert keys between OpenSSH and `.ppk` (v2 and v3)
- **Import:** drag private keys into the window to copy them to `~/.ssh` (from version 3.9.0)
- **Health check:** find keys that SSH ignores, missing passphrases, short or outdated keys and orphaned entries, and correct them (from version 4.1.0)
- **Backup:** save all keys, certificates and SSH files in one encrypted file and restore them on any computer (from version 3.10.0)
- **SSH config:** edit `~/.ssh/config` with syntax colors, search, a form for new hosts, a syntax check and a backup
- **SSH server config:** edit `sshd_config` on this computer or on a connected Linux server, as a form or as text. A failed login test restores the previous version (from version 4.0.0)
- **Security keys:** create keys on a FIDO2 device such as a YubiKey and log in with them (from version 4.1.0)
- **Smart cards and tokens:** see the keys of PIV cards and other PKCS#11 tokens, load them into the SSH agent and log in with them (from version 4.1.0)
- **SSH agent:** see which keys the agent holds, add and remove them
- **Replace a key on all servers:** add a new key, test the login with it, and only then remove the old one (from version 4.1.0)
- **Map of keys and servers:** see which key is on which server, as of the last connection, and which Git host accepts it (from version 4.1.0)
- **Known hosts and authorized keys:** edit both files locally or on a connected server

![Editor for the SSH config with a form for new hosts](docs/images/ssh-config-editor.png)

More screenshots and all options are in the [user guide](docs/usage.md).

## Guides

- [Convert a PuTTY `.ppk` key to OpenSSH](https://frequency403.github.io/OpenSSH-GUI/convert-ppk-to-openssh/)
- [Create an SSH key on Windows](https://frequency403.github.io/OpenSSH-GUI/create-ssh-key-windows/)
- [Create and edit the SSH config file on Windows](https://frequency403.github.io/OpenSSH-GUI/ssh-config-windows/)
- [Use `ssh-copy-id` on Windows](https://frequency403.github.io/OpenSSH-GUI/ssh-copy-id-windows/)
- [Use several SSH keys for GitHub or GitLab](https://frequency403.github.io/OpenSSH-GUI/multiple-ssh-keys-github/)
- [Remove a host from `known_hosts`](https://frequency403.github.io/OpenSSH-GUI/remove-host-from-known-hosts/)
- [Change or remove the passphrase of an SSH key](https://frequency403.github.io/OpenSSH-GUI/change-ssh-key-passphrase/)
- [Fix "UNPROTECTED PRIVATE KEY FILE"](https://frequency403.github.io/OpenSSH-GUI/unprotected-private-key-file/)
- [Fix "Could not open a connection to your authentication agent"](https://frequency403.github.io/OpenSSH-GUI/ssh-agent-connection-error/)

<a href="https://www.linuxlinks.com/openssh-gui-graphical-frontend/">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/images/linuxlinks-badge-black.png">
    <img src="docs/images/linuxlinks-badge-white.png" width="240" height="80" alt="Featured on LinuxLinks">
  </picture>
</a>

## Contributing

Bug reports and pull requests are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md) and the [development notes](docs/development.md). Ask questions in the [discussions](https://github.com/frequency403/OpenSSH-GUI/discussions), and report vulnerabilities as described in [SECURITY.md](SECURITY.md).

If OpenSSH GUI is useful to you, a star helps others find it.

## Use of AI

OpenSSH GUI has been developed since December 2023. Until the end of 2025, the maintainer used generative AI only now and then, to discuss problems. Since the beginning of 2026 it is used more extensively, and since version 3.3.0 (November 2026) most of the work is done with Claude by Anthropic.

- **Extent:** Claude was involved in more than 90 percent of the commits since version 3.3.0. As of December 2026, about half of the lines of the application code and most of the tests come from these commits.
- **Purpose:** new features, bug fixes, refactoring, tests, build and release workflows, documentation, the website and the summaries in the release notes.
- **Decisions:** the maintainer decides on features and design and approves the releases.
- **Review:** the maintainer looks at every diff. In addition, Claude reviews pull requests in an [automated workflow](.github/workflows/claude-review.yml) that checks for bugs and for violations of the [security rules](AGENTS.md#security-sensitive-areas-and-invariants-do-not-break).
- **Tests:** the maintainer tests every release by hand. [Automated tests](.github/workflows/test.yml), including tests of the user interface, cover the basic functions. They run on Linux and Windows for every pull request, and on macOS every week and for changes that can behave differently there.

## Authors

Created by [Oliver Schantz](https://github.com/frequency403), with help from these [contributors](https://github.com/frequency403/OpenSSH-GUI/contributors). Licensed under the [MIT License](LICENSE).
