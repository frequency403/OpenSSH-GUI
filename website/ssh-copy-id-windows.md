---
title: Use ssh-copy-id on Windows
description: Windows has no ssh-copy-id. Three ways to add your public SSH key to a server from Windows, with a GUI, with PowerShell or with Git Bash.
permalink: /ssh-copy-id-windows/
guide: true
order: 4
summary: Add your public key to a server without ssh-copy-id.
---

# Use ssh-copy-id on Windows

On Linux and macOS, `ssh-copy-id` adds your public key to a server, so that you can log in without the password of the account. The OpenSSH client of Windows does not include this command. These three ways do the same.

You need an SSH key and a login that already works, for example with a password.

## With OpenSSH GUI

This works from version 3.8.0, on Windows, Linux and macOS.

1. Click the connection icon and choose "Connect".
2. Enter the host name, the user and the password, or choose a host from your SSH config. Add a port with a colon, such as `web.example.com:2222`. On the first connection, compare the fingerprint of the server and confirm it.
3. Click the green button with the key in the row of the key and choose "Export to server". Up to version 4.0, click the green button with the cloud instead, which is visible only while you are connected. If the key has a passphrase, unlock it first with the blue button with the lock ("Provide Password" before version 3.9.0).
4. Confirm the question.

![Question before a key is uploaded to the connected server]({{ '/assets/upload-key.png' | relative_url }}){: width="436" height="152"}

OpenSSH GUI adds the key and then logs in with it as a test.

## With PowerShell

Replace the key file, the user and the server:

```
Get-Content $env:USERPROFILE\.ssh\id_ed25519.pub | ssh deploy@web.example.com "umask 077; mkdir -p ~/.ssh; tr -d '\r' >> ~/.ssh/authorized_keys"
```

- `umask 077` gives only you access to a new folder and file. The server ignores the key if others can change them.
- `tr -d '\r'` removes the Windows line ending.
- `>>` keeps the keys that are already in the file. With a single `>` you would delete them.

This is for servers with Linux, macOS or BSD. The command adds the key again each time you run it.

## With Git Bash

Git for Windows includes `ssh-copy-id`. Open Git Bash and run:

```
ssh-copy-id -i ~/.ssh/id_ed25519.pub deploy@web.example.com
```

## Test the login

```
ssh -i $env:USERPROFILE\.ssh\id_ed25519 deploy@web.example.com
```

If the key has a passphrase, `ssh` asks for it. That is not the password of the server.

## The server still asks for the password

- **Wrong permissions on the server.** Only you may be able to write to your home folder, `~/.ssh` and `authorized_keys`. Run `chmod 700 ~/.ssh` and `chmod 600 ~/.ssh/authorized_keys` there.
- **Another key is used.** `ssh -v` shows which keys are offered. [Add the key to your SSH config]({{ '/ssh-config-windows/' | relative_url }}).
- **The server does not allow keys.** Check `PubkeyAuthentication` in `/etc/ssh/sshd_config` on the server.
- **The server runs Windows and the user is an administrator.** OpenSSH then reads `C:\ProgramData\ssh\administrators_authorized_keys`, not the file in the user folder. Microsoft describes [how to create this file with the right permissions](https://learn.microsoft.com/windows-server/administration/openssh/openssh_keymanagement).
