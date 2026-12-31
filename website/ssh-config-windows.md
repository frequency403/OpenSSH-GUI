---
title: Create and edit the SSH config file on Windows
description: Where the SSH config file is on Windows, how to add a host with user, port and key, and how to fix a config file that is ignored.
permalink: /ssh-config-windows/
guide: true
order: 3
summary: Where the file is, what goes into it and why it is ignored.
---

# Create and edit the SSH config file on Windows

The SSH config file stores the address, user, port and key of your servers. After that, `ssh web` is enough to connect. Git and the Remote SSH extension of VS Code use the same file.

## Where the file is

```
C:\Users\<your name>\.ssh\config
```

The file is called `config`, without an extension. It does not exist until you or a program creates it. Settings for all users are in `C:\ProgramData\ssh\ssh_config`.

## Add a host with OpenSSH GUI

1. Start OpenSSH GUI and click the window icon with the gear.
2. Choose "Local user ssh config".
3. Click the plus sign at the top right, fill in the alias, host name, user, port and key, and confirm with the green check mark. Before version 4.0.0, the fields are always visible and the plus button adds the host.
4. Click the green button at the bottom. It checks the syntax and saves the file.

![SSH config editor with a form for new hosts above the config text]({{ '/assets/ssh-config-editor.png' | relative_url }}){: width="900" height="650"}

From version 3.9.0, the magnifier or Ctrl+F searches and replaces in the text. If the check finds an error, the file is not changed. The previous version is kept as `config.bak`.

## Add a host with a text editor

Open the file in PowerShell. Notepad offers to create it if it does not exist:

```
notepad $env:USERPROFILE\.ssh\config.
```

The dot at the end stops Notepad from adding `.txt`. Add an entry like this:

```
Host web
    HostName web.example.com
    User deploy
    Port 2222
    IdentityFile ~/.ssh/id_ed25519
```

Connect with `ssh web`.

## The order matters

SSH uses the first value it finds for each option. Put specific hosts first and `Host *` with your defaults at the end. If `Host *` comes first, its values win.

## The config file is ignored

- **Wrong name.** Notepad may have saved `config.txt`. Turn on file name extensions in Explorer and rename the file to `config`.
- **Wrong encoding.** Windows PowerShell 5 writes UTF-16 when you use `>`. SSH cannot read that. Save the file as UTF-8.
- **"Bad owner or permissions".** Other users may write to the file. In its properties under "Security", allow access only for your account, SYSTEM and Administrators. The commands for a [key file with too open permissions]({{ '/unprotected-private-key-file/' | relative_url }}) also work for this file.
- **Another SSH client.** PuTTY does not read this file. Git for Windows has its own `ssh`, which does.

This command shows which values SSH uses for a host:

```
ssh -G web
```
