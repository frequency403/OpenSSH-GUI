# OpenSSH GUI

[![Tests](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/test.yml/badge.svg)](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/test.yml)  
[![Release](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/release.yml/badge.svg)](https://github.com/frequency403/OpenSSH-GUI/actions/workflows/release.yml)  
![GitHub Release](https://img.shields.io/github/v/release/frequency403/OpenSSH-GUI?sort=semver&display_name=tag&logo=keeweb&link=https%3A%2F%2Fgithub.com%2Ffrequency403%2FOpenSSH-GUI%2Freleases%2Flatest)  
![AUR Version](https://img.shields.io/aur/version/openssh-gui-bin?style=plastic&logo=archlinux&label=openssh-gui-bin&link=https%3A%2F%2Faur.archlinux.org%2Fpackages%2Fopenssh-gui-bin)  
![AUR Version](https://img.shields.io/aur/version/openssh-gui-git?style=plastic&logo=archlinux&label=openssh-gui-git&link=https%3A%2F%2Faur.archlinux.org%2Fpackages%2Fopenssh-gui-git)  
![WinGet Package Version](https://img.shields.io/winget/v/frequency403.OpenSSHGUI?style=plastic&logo=gitforwindows)

**A free, open-source SSH key manager with a GUI for Windows, Linux and macOS.** Generate and convert SSH keys, edit your `~/.ssh/config`, `known_hosts` and `authorized_keys`. No cloud, no telemetry.

[Website with guides](https://frequency403.github.io/OpenSSH-GUI/)

![Converting a PuTTY key to the OpenSSH format in the key details](docs/images/demo.gif)

## Install

| Platform | Command or download |
|---|---|
| **Windows** | `winget install frequency403.OpenSSHGUI` or the [setup file](https://github.com/frequency403/OpenSSH-GUI/releases/latest/download/OpenSSH-GUI-Setup.exe) |
| **Arch Linux** | `yay -S openssh-gui-bin` |
| **Linux** | `OpenSSH-GUI-x86_64.AppImage` from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest) |
| **macOS** | `.app.zip` from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest) (`osx-arm64` for Apple Silicon, `osx-x64` for Intel) |

The Windows setup is not code-signed and the macOS app is not notarized, so both systems show a warning. See the [installation notes](docs/usage.md#installation-notes). You can [check that a download was built from this repository](docs/usage.md#verify-a-download).

## Features

- **Keys:** generate RSA, ECDSA and ED25519 keys, change passphrases, rename, delete and export
- **PuTTY:** convert keys between OpenSSH and `.ppk` (v2 and v3)
- **SSH config:** edit `~/.ssh/config` with a form for new hosts, a syntax check and a backup
- **SSH agent:** see which keys the agent holds, add and remove them
- **Known hosts and authorized keys:** edit both files locally or on a connected server

![Editor for the SSH config with a form for new hosts](docs/images/ssh-config-editor.png)

More screenshots and all options are in the [user guide](docs/usage.md).

## Contributing

Bug reports and pull requests are welcome, see [CONTRIBUTING.md](CONTRIBUTING.md) and the [development notes](docs/development.md). Ask questions in the [discussions](https://github.com/frequency403/OpenSSH-GUI/discussions), and report vulnerabilities as described in [SECURITY.md](SECURITY.md).

If OpenSSH GUI is useful to you, a star helps others find it.

## Authors

Created by [Oliver Schantz](https://github.com/frequency403), with help from these [contributors](https://github.com/frequency403/OpenSSH-GUI/contributors). Licensed under the [MIT License](LICENSE).
