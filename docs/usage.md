# User guide

- [Installation notes](#installation-notes)
- [Windows and features](#windows-and-features)
- [Settings file](#settings-file)
- [Known limitations](#known-limitations)

## Installation notes

All downloads are self-contained, so no .NET runtime is required.

### Windows

```powershell
winget install frequency403.OpenSSHGUI

# or with Chocolatey, in a shell with administrator rights
choco install openssh-gui
```

You can also run the setup file. It is not code-signed, so Windows SmartScreen may show a warning. New versions can arrive later at winget and Chocolatey, because both check them first.

### Linux

```bash
# Debian 12 or later, Ubuntu 24.04 or later
curl -1sLf https://dl.cloudsmith.io/public/frequency403/opensshgui/setup.deb.sh | sudo -E bash
sudo apt install openssh-gui

# Fedora
curl -1sLf https://dl.cloudsmith.io/public/frequency403/opensshgui/setup.rpm.sh | sudo -E bash
sudo dnf install openssh-gui

# Arch Linux
yay -S openssh-gui-bin
```

The first command for Debian, Ubuntu and Fedora adds the [package repository](https://broadcasts.cloudsmith.com/frequency403/opensshgui), so updates arrive with those of the system. The packages add the application to the menu, the command is `openssh-gui`.

To install without the repository, download the package from the [latest release](https://github.com/frequency403/OpenSSH-GUI/releases/latest). You then install each new version the same way:

```bash
sudo apt install ./OpenSSH-GUI-x86_64.deb
sudo dnf install ./OpenSSH-GUI-x86_64.rpm
```

These files run without an installation:

```bash
# AppImage
chmod +x OpenSSH-GUI-x86_64.AppImage
./OpenSSH-GUI-x86_64.AppImage

# Plain binary
chmod +x OpenSSH-GUI-linux-x64
./OpenSSH-GUI-linux-x64
```

From version 4.0.0, the application runs natively on Wayland and uses X11 when there is no suitable Wayland compositor. Avalonia, the UI framework, calls its Wayland support an early stage. If something does not work, start the application with X11:

```bash
WAYLAND_DISPLAY= openssh-gui
```

The Flatpak version runs in a sandbox and only has access to `~/.ssh`. If the SSH config names a key in another folder, an icon appears next to the number of keys, and its tooltip shows the file. Dragging keys from a file manager into the window only works if the Flatpak has access to their folder; the import button always works. [Flatseal](https://flathub.org/apps/com.github.tchx84.Flatseal) or this command gives the application access to a folder:

```bash
flatpak override --user --filesystem=~/keys io.github.frequency403.OpenSSH-GUI
```

### macOS

Download the app for your Mac, unzip it and move it to `/Applications`:

- Apple Silicon: `OpenSSH-GUI-osx-arm64.app.zip`
- Intel: `OpenSSH-GUI-osx-x64.app.zip`

The app is not notarized, so macOS blocks it after the download until you remove the quarantine attribute:

```bash
xattr -dr com.apple.quarantine "/Applications/OpenSSH GUI.app"
```

### Verify a download

The files of all releases after 3.5.0 have a signed [build attestation](https://docs.github.com/en/actions/concepts/security/artifact-attestations). It proves that GitHub Actions built the file from this repository and that nobody changed it afterwards. Check it with the [GitHub CLI](https://cli.github.com):

```bash
gh attestation verify OpenSSH-GUI-Setup.exe --repo frequency403/OpenSSH-GUI
```

The attestation does not replace a code signature, so Windows and macOS still show their warnings.

### Files created on first launch

The application creates these paths if they do not exist:

- `~/.ssh/` (mode 700 on Unix)
- `~/.ssh/known_hosts`, `~/.ssh/authorized_keys` and `~/.ssh/config`
- `~/.config/OpenSSH_GUI/` or `%APPDATA%\OpenSSH_GUI\` for the settings and log files

## Windows and features

All windows can be used with the keyboard, and buttons and fields have names for screen readers. In the windows for a new key, the server connection and the export, Enter confirms and Escape cancels. Windows that edit a file ignore both keys, so that nothing is saved by accident; in the SSH config editor, Enter in the fields for a new host adds it. If such a window is closed with unsaved changes, the application asks before it discards them.

Windows that can be resized open with the size they had when you closed them.

### Main window

![Main window](images/main-window.png)

The main window lists all discovered SSH keys in a table. Each row shows:

- Status icons at the start of the row. A shield and a colored row mean that [other accounts can access the file](#restrict-file-permissions). A crossed-out lock marks a key without a passphrase. The blue button with the lock asks for the passphrase and unlocks the key. After that, the purple button at the same place forgets the passphrase and locks the key again. A green USB stick marks a key on a [security key](#security-keys-fido2). A warning sign marks RSA keys with less than 3072 bits, the default of `ssh-keygen`
- Key algorithm (RSA, ECDSA, ED25519) and format (OpenSSH / PuTTY)
- File name; the tooltip shows the complete path
- SHA-256 fingerprint
- Comment
- Action buttons: a menu for the public key, export private key, set up the key for GitHub, GitLab and Git, open FileInfo window

The menu of the green button with the key copies the public key, shows it, exports it to a `.pub` file or [exports it to the connected server](#upload-a-key-to-a-server). The file is useful for keys in the PuTTY format, which have none. Up to version 4.0, there are separate buttons to copy, show and upload the public key, and no export to a file.

![Menu for the public key](images/public-key-menu.png)

From version 4.1.0, the line at the bottom shows what the application is doing and the last result. A click on it opens the history with the time of each entry. It contains no passphrases, passwords or keys. It is only in memory and is gone when you close the application.

The search field in the toolbar shows only the keys whose type, file name, fingerprint or comment contains the text. Escape clears it.

A double click on a key opens its details, and a right click opens a menu with its actions. The keyboard shortcuts:

| Shortcut | Action |
|---|---|
| Ctrl+N | New key |
| Ctrl+F | Search |
| F5 | Reload the keys from disk |
| Ctrl+C | Copy the public key of the selected key |
| Del | Delete the selected key, after a question |

On macOS, use Cmd instead of Ctrl.

The fingerprint is also shown for locked keys. The exception is a locked key in an older PEM format without a `.pub` file. The buttons for the public and the private key work after you unlocked the key. The clipboard history of Windows and KDE does not keep a copied private key.

Keys are recognized by their content, so names with dots such as `server.example.com` work. Backup copies (`.bak`, `.old`) are left out.

Hosts from `~/.ssh/config` are offered for a quick connection.

From version 3.10.0, the star in the toolbar opens the repository on GitHub, where you can give the project a star. The application itself sends nothing.

### Import keys

This works from version 3.9.0. Drag one or more private keys from the file manager into the main window, or choose them with the yellow button with an arrow. `.ppk`, OpenSSH and PEM files work, and a key with a passphrase does not have to be unlocked.

The keys are copied to the first directory in the lookup paths, normally `~/.ssh`. The original files stay where they are, and the copies can only be read by your user account on Linux and macOS. A `.pub` file next to an OpenSSH key is copied too. The format does not change; convert the key in the [key details](#key-details).

Existing files are never overwritten. If the name is already used, the application asks for another one.

### Back up and restore keys

This works from version 3.10.0. **Create backup** in the options menu (gear) saves these files in one ZIP file, encrypted with AES-256:

- all keys of the main window with their `.pub` files, and from version 4.0.0 with their certificates (`<key>-cert.pub`). Locked keys are included and keep their passphrase
- `config`, `known_hosts` and `authorized_keys` from `~/.ssh`
- from version 4.0.0, the files below `~/.ssh` that `config` includes, also those in subdirectories and those that included files include

Included files in other places, such as `/etc/ssh`, are not in the backup, because they belong to the system or to other programs. The same applies to `Include` paths with tokens (`%h`) or variables (`${NAME}`). The application lists these `Include` lines together with the password. In the Flatpak it also lists lines with a path outside of `~/.ssh` whose files it cannot see.

The application then shows the password of the backup **once**. It is random, because the ZIP format protects short passwords badly. Store it in a password manager: the application does not save it, and nobody can open the backup without it. The names of the files in the backup are readable without the password.

To restore a backup, choose **Restore backup** in the same menu or drag the file into the main window, also on another computer. After you entered the password, you select the files:

![Selection of the files that are restored from a backup](images/restore-backup.png)

- **Keys** are copied to the first directory in the lookup paths, like [imported keys](#import-keys), together with the certificate. An existing certificate is kept. If a name is already used by another key, the application asks for a new one.
- **`config`, `known_hosts` and `authorized_keys`** are only restored if the existing file is missing or empty. The last two are not selected at first, because an old copy can allow a login or trust a server again that you removed since then.
- **Included files** are restored to the same place below `~/.ssh`, also only if the existing file is missing or empty.

Version 3.10.0 can open these backups too, but it leaves out certificates and included files.

You can also open the backup without the application, for example with 7-Zip.

### Restrict file permissions

![Warning next to a key that other accounts can access](images/restrict-permissions.png)

This works from version 3.9.0. SSH ignores a private key that other accounts can access ("UNPROTECTED PRIVATE KEY FILE"). The main window then colors the row of this key and shows a shield at its start. Click it and confirm:

- **Linux and macOS:** group and others lose their rights, for example `644` becomes `600`.
- **Windows:** only your account, SYSTEM and Administrators keep access, and the file no longer inherits permissions from its folder.

This also works for locked keys and keys from `~/.ssh/config`. Nothing changes without your click. PuTTY keys are not checked, because OpenSSH does not read them.

If the file belongs to another account, the application asks whether it should be transferred to your account. Your system then asks for administrator rights: UAC on Windows, the password dialog of macOS, or polkit on Linux. Linux needs `pkexec` and a desktop with a polkit agent, such as KDE Plasma or GNOME.

The Flatpak version cannot ask for administrator rights. Change the owner in a terminal instead: `sudo chown $USER ~/.ssh/id_ed25519`.

### Upload a key to a server

![Question before a key is uploaded to the connected server](images/upload-key.png)

This works from version 3.8.0. [Connect to the server](#connect-to-server) first. Then choose "Export to server" in the menu of the green button with the key. Up to version 4.0, use the green button with a cloud instead. A key with a passphrase must be unlocked before. After a confirmation, the public key is added to `~/.ssh/authorized_keys` on the connected server, like with `ssh-copy-id`. Existing lines are kept, and the entry is disabled for a key that is already there. The application reads the file again when you return to its main window from another application, so it also notices changes that were made elsewhere.

Afterwards the application logs in with the key as a test and shows the result. The open connection stays as it is.

On Windows servers, OpenSSH reads the keys of administrators from `C:\ProgramData\ssh\administrators_authorized_keys`. The application does not change this file and shows a note if the login fails.

### Set up a key for GitHub, GitLab or your own Git server

![Menu that sets a key up for Git hosts and Git](images/git-setup.png)

This works from version 3.9.0. Each key has a blue button with the Git symbol. A key with a passphrase must be unlocked before. The menu has these entries for github.com, gitlab.com and [your own Git hosts](#git-hosts):

- **Copy the public key and open the page:** the public key is in the clipboard, and the browser opens the page of your account where you paste it. The application does not sign in to your account and needs no access token.
- **Add a host to the SSH config:** opens the SSH config editor with a new block for the key. Nothing is written before you save. If the config already has a host `github.com`, for example for a private account, the block gets an alias such as `github.com-id_work`. Use this alias in the address of the repository: `git clone git@github.com-id_work:company/project.git`.
- **Test the login:** logs in like `ssh -T git@github.com`, directly and without the `ProxyJump` of the SSH config, and shows the answer of the server, which names the account. On the first connection, compare the fingerprint with the ones that [GitHub](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/githubs-ssh-key-fingerprints) and [GitLab](https://docs.gitlab.com/user/gitlab_com/) publish.

**Manage Git hosts** opens the list of these hosts in the settings (from version 4.0.0).

**Sign commits with this key** changes the global configuration of Git after a confirmation that lists every change with its previous value:

```bash
git config --global user.signingkey ~/.ssh/id_ed25519.pub
git config --global gpg.format ssh
git config --global commit.gpgsign true
```

This needs Git 2.34 or later. GitHub shows commits as verified after you added the public key a second time with the key type "Signing Key". On GitLab, the default usage type covers both. To stop signing, run `git config --global --unset commit.gpgsign`.

Keys in the PuTTY format must be [converted](#key-details) for the SSH config and for signing.

The Flatpak version cannot start Git. There, the menu entry copies the three commands above with the path of your key, and you run them in a terminal. It cannot show the previous values. `git config --global --list` lists them.

### SSH config editor

![SSH config editor](images/ssh-config-editor.png)

Open it from the settings icon in the main window. It edits the local `~/.ssh/config` as text with line numbers and syntax colors, so `Include` lines, comments and formatting stay as they are.

- **Add host:** the plus sign opens the fields for alias, host name, user, port and key. The block is placed before the first `Match` or wildcard `Host` block, because OpenSSH uses the first value it finds.
- **Search (from version 3.9.0):** the magnifier or `Ctrl+F` (`Cmd+F` on macOS) opens the search in the text. The arrow on its left side adds a field for the replacement.
- **Save:** the syntax is checked first. On an error the window shows the position and the file is not changed. Unknown keywords are not detected.
- **Backup:** the previous version is kept as `config.bak`. Saving stops if another program changed the file in the meantime.

### SSH server config editor

![SSH server config editor](images/sshd-config-editor.png)

From version 4.0.0. Open it from the settings icon in the main window. It edits `sshd_config` and the files that it includes, on this computer or on the connected server. The list at the top selects the computer. The two icons next to it switch between the form and the text; both show the same files.

- **Form:** the settings that are changed most often. "In use" shows the value of the running version of `sshd`, including its defaults. The tooltip of a field names the file that sets it. Only the line of the setting changes, everything else in the file stays. The arrow removes a setting, so that the default is used. `Match` blocks are only shown in the text.
- **Text:** every file with line numbers, syntax colors and search.
- **Save:** the installed `sshd` checks the files. If it reports an error, the window shows the message with the line, and the previous files stay active. Otherwise the service is reloaded. Saving stops if another program changed a file in the meantime.
- **Protection against locking yourself out:** on a server, the application logs in a second time with the same credentials, while the first connection stays open. If this fails, the previous files are restored and the service is reloaded again. This also works for a changed port, even if systemd opens it (`ssh.socket`, the default on Ubuntu since 24.04). The next connection to a new port asks you to confirm the host key again.
- **Rights:** the operating system asks for them when you save, or already when you open files that only administrators can read. On a server you need to be `root` or be allowed to use `sudo`. The password is only kept while the window is open.
- **Backup:** the previous version is next to the file, as `.sshd_config.openssh-gui.bak` (Linux and macOS) or `sshd_config.openssh-gui.bak` (Windows).

Limits: the configuration of a Windows server can only be edited on that computer. The Flatpak version only edits the configuration of the connected server. On macOS the system opens the port of `sshd`, so a different `Port` has no effect there.

### Health check

![Health check with problems and recommendations](images/health-check.png)

This works from version 4.1.0. Open it with the green button with the stethoscope in the main window. It checks the keys of the key list and the files in `~/.ssh` on this computer, and changes nothing by itself. Every correction has a button, and the application asks before it changes or deletes a file.

**Problems** are keys and entries that SSH ignores:

| Finding | Correction |
|---|---|
| Other accounts can access a private key | [Restrict the file permissions](#restrict-file-permissions) |
| A DSA key. OpenSSH [removed DSA in version 10.0](https://www.openssh.org/txt/release-10.0) | Create a new key |
| A private key that the application cannot read | None. Restore the file from a backup |
| An `IdentityFile` in the SSH config that does not exist | Opens the editor at this line. Included files have to be changed with a text editor |

**Recommendations** are keys and entries that are insecure or no longer needed:

| Finding | Correction |
|---|---|
| A private key without a passphrase | Set a passphrase. The application does not change keys that the SSH config uses, so it shows the command for the terminal |
| An RSA key with less than 3072 bits | [Replace it on all servers](#replace-a-key-on-all-servers) |
| A key whose replacement is not finished | Continue the replacement |
| A public key whose private key is neither next to it nor in the SSH agent, and that the SSH config does not use | Delete the file. Keep it if the private key is on a security key or a smart card |
| Entries with DSA keys in `authorized_keys` or `known_hosts` | Remove them. The previous file is kept as `.bak` |

`IdentityFile` paths with tokens (`%h`), variables (`${NAME}`) or without a directory are not checked, because only `ssh` knows their meaning. In the Flatpak, this also applies to paths outside of `~/.ssh`.

### SSH agent

![SSH agent window](images/ssh-agent.png)

Open it with the purple button in the main window. The window lists the keys that the running SSH agent holds. Every change takes effect immediately, and the key files are never changed.

- **Add:** choose a key at the bottom and click the green button. A key with a passphrase appears there after you unlocked it in the main window with the blue button with the lock. A [security key](#security-keys-fido2) needs no unlocking, the application asks for its passphrase when you add it.
- **Remove:** remove a single key with the button in its row, or all keys with the button at the top.

| System | Which agent is used |
|---|---|
| Linux and macOS | The agent in the environment variable `SSH_AUTH_SOCK` |
| Windows | The agent in `SSH_AUTH_SOCK` if it is set, otherwise the Windows service "OpenSSH Authentication Agent". The service is disabled by default. To enable it, run `Set-Service ssh-agent -StartupType Automatic -Status Running` in PowerShell as administrator. |

The Windows service stores its keys permanently, so they are still there after a restart. The agents on Linux and macOS forget them when they end. PuTTY's Pageant is not supported.

### Map of keys and servers

![Map of keys and servers](images/key-map.png)

From version 4.1.0. Open it with the button with the connected dots in the main window. Lines connect every key with the servers that have it in `authorized_keys`. Point to a key or a server to highlight its connections, or click it to keep them highlighted.

- **Where the information comes from:** when you connect to a server, and when the application reads or changes `authorized_keys` during the connection, it remembers the keys in this file and the time. Servers that you never connected to are missing, and changes since the last connection are not visible. Dashed lines and the clock mark information that is older than 30 days.
- **Git hosts:** GitHub, GitLab and your other Git hosts appear after a successful **Test the login** in the Git menu of a key. They do not tell which keys an account has, so the map only shows keys that you tested. If the host rejects the key in a later test, the line disappears. Keys of several accounts at the same host are on one card.
- **Not seen on any known server:** none of the servers on the map had the key. It can still be in use elsewhere, for example at a Git host that you did not test.
- **Number on a server:** how many of its keys are not on this computer. The tooltip lists them.
- **Forget server:** the red button removes a server from the map. Nothing changes on the server, and the next connection adds it again.

The information is in `server-keys.json` next to the [settings file](#settings-file) and never leaves your computer. It contains the names of servers and accounts and the fingerprints, types and comments of public keys, no private keys.

### Replace a key on all servers

![Replacing a key on all servers](images/replace-key.png)

From version 4.1.0. Use it when a key is too short or too old, or when someone else could have it. Right-click the key in the main window and choose "Replace on all servers", or use the button in the [key details](#key-details) or in the [health check](#health-check). A key with a passphrase must be unlocked before.

1. Choose the new key, or create one with the button next to the list.
2. The green button adds the new key to `~/.ssh/authorized_keys` of each selected server and logs in with it as a test. The old key stays. The new entry gets the same options as the old one, for example `from="..."`.
3. The red button removes the old key, after a question that lists the servers. It only works for servers on which the login with the new key was tested before. The application logs in with the new key to do this, and tests the login once more afterwards. If that fails, it restores the old key.

- **Which servers are listed:** only those on which the application has seen the old key, see the [map](#map-of-keys-and-servers). If one is missing, connect to it once.
- **A server cannot be reached or rejects the new key:** it keeps the old key, and the others continue. You can stop and close the window at any time. When you open it again, the new key is already selected, and only the servers that still have the old key are listed. The health check reminds you of them.
- **Git hosts:** their keys can only be changed on their website. One button copies the new public key and opens the page, the other one checks which of both keys the host accepts.
- **On this computer:** the files of the old key are not deleted. If the SSH config still names the old key, a button opens the editor at this line. When all servers are done, the new key can take over the file name of the old one, so that `ssh` and other programs find it there. This is not offered for keys that are only listed because the SSH config names them.
- **Windows servers:** the keys of administrators are in `administrators_authorized_keys`, which the application does not change. It tells you if a server still accepts the old key from such a file.

### Add new SSH key

![Window for a new key](images/add-key.png)

Fields:

| Field | Notes |
|---|---|
| Key filename | Directory dropdown (from lookup paths) + filename text box |
| Keytype | ED25519 (default) / ECDSA / RSA — default name updates automatically |
| Bitsize | Populated from the cryptographic legal key sizes for the chosen type; fixed for ED25519, 4096 is preselected for RSA |
| Password | Optional; leave blank for an unencrypted key. The text is hidden, the eye button shows it |
| Repeat password | Must match the password |
| Comment | Defaults to `user@hostname` |
| Key Format | OpenSSH or PuTTY v2/v3 |

The **Add** button stays disabled until the filename passes validation (non-empty and not already on disk) and both passwords match.

### Security keys (FIDO2)

![Window for a new key on a security key](images/security-key.png)

This works from version 4.1.0 with devices such as a YubiKey. The private key stays on the device, and every login needs a touch. The file in `~/.ssh` only contains a reference that is useless without the device.

**Create a key:** open the window for a new key and turn on "Store on a security key (FIDO2)". The type is ED25519 or ECDSA; older devices only support ECDSA. The application asks for the PIN if the device needs it, and then waits until you touch the device. Cancel ends the attempt.

| Option | Meaning |
|---|---|
| Key can be loaded from the device (resident) | `ssh-keygen -K` creates the files for this key on another computer. It uses storage on the device and needs its PIN |
| Ask for the PIN at every login | The device signs only after its PIN. The SSH agent must be able to ask for it, for example with a program in `SSH_ASKPASS` |

**Use the key:** add it to the [SSH agent](#ssh-agent), because only the agent can sign with it. After that, you can choose it like any other key when you [connect to a server](#connect-to-server). The device waits for two touches, one for the commands and one for the files. Without a touch, the attempt ends after one minute.

The private key cannot be exported or converted, and its passphrase cannot be changed in the application. The server needs OpenSSH 8.2 or later.

| System | What it needs |
|---|---|
| Linux | The OpenSSH client 8.4 or later |
| Windows | The OpenSSH client 8.9 or later. Windows shows its own dialogs for the PIN and the touch |
| macOS | OpenSSH from Homebrew (`brew install openssh`), because the one of macOS does not support security keys. The SSH agent must come from Homebrew too |
| Flatpak | Not available, because the sandbox has no access to the devices |

### Smart cards and tokens

![Keys of a smart card](images/smart-cards.png)

From version 4.1.0. Open it with the blue card in the main window. The window shows the keys on smart cards and tokens with a PKCS#11 driver, for example PIV cards and a YubiKey with PIV. The private keys never leave the card.

1. Install the driver: [OpenSC](https://github.com/OpenSC/OpenSC/wiki) for most cards, or the library of the manufacturer. The application finds OpenSC and the library of Yubico by itself. Choose any other library with the folder button; the application remembers it.
2. Connect the card. Its keys appear without the PIN. The copy button of a key copies its public key, which belongs into `authorized_keys` on the server.
3. Click the green button and enter the PIN. The [SSH agent](#ssh-agent) can then use all keys of the card. The application uses the PIN once and does not store it. After a wrong PIN it does not try again by itself, because a card locks itself after a few wrong attempts.
4. [Connect to a server](#connect-to-server) with "Use the keys of the SSH agent". Other programs that use the agent, such as `ssh` and `git`, can use the keys too.

After the card was removed, add its keys again with the green button. The red button removes them from the agent; the card is not changed.

| System | What it needs |
|---|---|
| Linux | The OpenSSH client and the service `pcscd` for the card reader. The agent only loads drivers below `/usr/lib*` and `/usr/local/lib*` |
| Windows | The OpenSSH client 8.9 or later. The agent only loads drivers below `C:\Program Files` |
| macOS | The agent only loads drivers below `/usr/lib*` and `/usr/local/lib*`, so choose the copy of the driver in `/usr/local/lib` |
| Flatpak | Not available, because the sandbox cannot start OpenSSH |

Use the PIV key for authentication (slot 9a). The SSH agent cannot use the key for signatures (slot 9c), because that key needs the PIN for every signature. Creating keys on a card is not possible in the application; use the program of the manufacturer.

### Key details

![Key details](images/key-details.png)

Shows all files associated with the key (e.g. `id_ed25519` + `id_ed25519.pub`). From here you can:

- **Change password** — prompts for the new passphrase via a secure input dialog
- **Rename** — moves both halves, prompts for overwrite if a conflict is detected
- **Delete** — removes all associated files from disk, after a question with the name of the key
- **Convert format** — the SplitButton converts to the default target; the dropdown allows choosing any other available format
- **Last seen on** — from version 4.1.0, the servers that had the key at the last connection or login test, see the [map](#map-of-keys-and-servers). The button next to them [replaces the key on all servers](#replace-a-key-on-all-servers)
- **Password field** — shows masked passphrase with a toggle-visibility eye button and a copy-to-clipboard button. The clipboard history of Windows and KDE does not keep a copied passphrase

### Application settings

![Application settings](images/settings.png)

The window has these sections from version 4.0.0. Changes take effect immediately.

| Section | Options |
|---|---|
| Appearance | Theme: like the system, dark or light. Font size of all windows, dialogs, menus and tooltips: the arrow restores the default |
| Lookup Paths | Add or remove folders that are searched for keys. `~/.ssh` cannot be removed |
| Git hosts | The entries in the menu of the Git button, see below |
| Logs and cache | Log level (Verbose, Debug, Information, Warning, Error, Fatal); delete log files older than 7, 14, 21 or 28 days; open the cache folder or clear it completely |

#### Git hosts

From version 4.0.0. The list contains GitHub and GitLab. You can add other websites, for example the GitLab server of your company, and change or remove every entry. The application needs no access token and does not sign in to the website. A server in a VPN works while your computer is connected to the VPN.

![Input for a Git host](images/git-host.png)

Choose the provider and enter the web address. The other fields are filled in, and you can change them:

| Provider | Page for SSH keys | SSH port |
|---|---|---|
| GitHub, also Enterprise Server | `/settings/ssh/new` | 22 |
| GitLab, also self-managed | `/-/user_settings/ssh_keys` | 22 |
| Gitea / Forgejo, for example Codeberg | `/user/settings/keys` | 22 |
| Bitbucket Cloud | `/account/settings/ssh-keys/` | 22 |
| Bitbucket Data Center | `/plugins/servlet/ssh/account/keys` | 7999 |
| Other provider | Copy the address from your browser | 22 |

- **SSH host, port and user** are in the SSH address that the website shows for cloning: `ssh://git@gitlab.example.com:2222/group/project.git` means the host `gitlab.example.com`, the port 2222 and the user `git`. The port is also written to the SSH config, so that the short form `git@gitlab.example.com:group/project.git` works too.
- An older version of a server can have another page for SSH keys. In this case, copy its address from your browser.
- Azure DevOps works as "Other provider", but [only accepts RSA keys](https://learn.microsoft.com/en-us/azure/devops/repos/git/use-ssh-keys-to-authenticate).

### Connect to server

![Connect to server](images/connect.png)

The connection window supports:

- **Preconfigured connections** — the hosts from `~/.ssh/config`. The application connects as soon as you choose one. Like `ssh`, a host without `IdentityFile` uses all unlocked keys and, from version 4.1.0, those of the SSH agent, and a host without `User` uses your user name. From version 3.10.0, values from other matching `Host` blocks such as `Host *` count too, and the first value wins
- Manual entry of hostname (with a port as `host:2222`), username, and either a password or a public key from the recognised key list
- **Keys of the SSH agent** — from version 4.1.0, also for keys that are on a [smart card](#smart-cards-and-tokens). The switch appears if the agent holds keys. "Use all keys" includes them

The window closes once the connection is established. While the application connects, the window shows the server, and Cancel ends the attempt. After a failure, the window stays open and shows the reason, so that you can correct the login.

If `known_hosts` does not contain the key of the server, the application shows its fingerprint and asks. A warning at the top means that another key type is already known for this host.

#### Connect through a jump host

This works from version 3.10.0. If the SSH config contains `ProxyJump` for a host, the application connects through these servers, also with several of them (`ProxyJump first,second`):

```
Host bastion
    HostName bastion.example.com
    User ops

Host internal
    HostName 10.0.0.5
    ProxyJump bastion
```

- Choose the host under the preconfigured connections, or enter an address that a `Host` line with `ProxyJump` matches. While the application connects, the window names the jump hosts.
- User, port and key of a jump host come from its own `Host` block. The login there needs an unlocked key; a password only works for the last server.
- The host key of every server on the way is checked, each under its own name in `known_hosts`.
- If `ProxyJump` is in `Host *`, add `ProxyJump none` to the block of the jump host above it. Like `ssh`, the application stops at a loop otherwise.
- While the connection is open, a random port on `127.0.0.1` leads to the server through the jump host. Other computers cannot reach it.

`ProxyCommand` and `Match` blocks are not evaluated.

Servers that only support outdated algorithms (key exchange with SHA-1, CBC ciphers or host key signatures with SHA-1) cannot be reached. The OpenSSH client does not offer them either. The error message names the algorithm.

### Edit known_hosts

![Edit known_hosts](images/known-hosts.png)

Displays every known host in a collapsible list. Each host shows its keys with type and SHA-256 fingerprint. The trash can marks a single key or an entire host for deletion on save, and the arrow in its place takes the mark back. The **Remote** tab does the same on the connected server. The search field finds hosts, key types and fingerprints. A hashed host name can only be found by its complete name.

- Only the marked entries are removed. Comments and all other lines stay unchanged.
- Entries with a marker such as `@revoked` or `@cert-authority` are not listed, and they are kept.
- The previous version of the local file is kept as `known_hosts.bak`.

### Edit authorized_keys

![Edit authorized_keys](images/authorized-keys.png)

Works in the same way for the keys that may log in, locally and on the connected server. On a server you can also add one of your own keys, after you unlocked it in the main window. Options such as `command="..."` are kept, and the tooltip of the comment shows the complete entry.

### Error report

If an error occurs that the application did not expect, a dialog shows the error message and a report for the issue tracker. The application stays open.

- The report contains the application version, the operating system, the architecture, the installation type if it is known, the types of the errors and the stack trace with method names. It does not contain the error message, paths, host names, user names, fingerprints, key comments or logs.
- **Copy** puts the report into the clipboard.
- **Open GitHub issue** opens the bug report form in the browser with the report filled in. If the report is too long for the address, the form gets a shortened stack trace. In that case, copy the report and paste it into the form.
- Nothing is sent without one of these buttons.

## Settings file

Application settings are stored as JSON at:

- **Linux / macOS:** `~/.config/OpenSSH_GUI/openssh_gui.json`
- **Windows:** `%APPDATA%\OpenSSH_GUI\openssh_gui.json`

The file is created automatically on first run. You can also edit it by hand, and changes take effect immediately. If the file cannot be read at the start, it is kept as `openssh_gui.json.invalid` and replaced by the default settings.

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

## Known limitations

- Editing the SSH config (`~/.ssh/config`) of a server is not possible, and neither is editing `sshd_config` of a Windows server over the connection.
- Remote server operations require the connecting user to have read/write access to `~/.ssh/known_hosts` and `~/.ssh/authorized_keys` on the remote machine.
