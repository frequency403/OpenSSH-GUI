---
title: Create an SSH key on Windows
description: Create an Ed25519 SSH key on Windows 10 or 11, with a GUI or with ssh-keygen in PowerShell. Where the files are and which of them you may share.
permalink: /create-ssh-key-windows/
guide: true
order: 2
summary: With a GUI or with ssh-keygen in PowerShell.
---

# Create an SSH key on Windows

An SSH key consists of two files. The private key stays on your computer. The public key, which ends in `.pub`, goes to every server or service that you want to log in to.

## With OpenSSH GUI

1. [Install OpenSSH GUI]({{ '/#install' | relative_url }}) and start it.
2. Click the green button with the key and the plus sign.
3. Keep the file name `id_ed25519` and the type ED25519, unless a server requires RSA. The SSH client tries a key with this name automatically.
4. Enter a passphrase twice. It protects the private key if somebody gets the file.
5. Change the comment if you like. It helps you to recognize the key later.
6. Click the green button.

![Window for a new key with file name, type, passphrase and comment]({{ '/assets/add-key.png' | relative_url }}){: width="580" height="376"}

The new key appears in the list. The green button with the key in its row opens a menu with "Copy" for the public key. Up to version 4.0, use the red button with the key, which opens a window with the public key. If the button is disabled, unlock the key first with the blue button with the lock ("Provide Password" before version 3.9.0). The orange button with the shield exports the private key, so do not use that one here.

## With PowerShell

Windows 10 and 11 include the OpenSSH client. Open PowerShell and run:

```
ssh-keygen -t ed25519 -C "laptop"
```

Press Enter to accept the suggested file, then enter a passphrase twice. The text after `-C` is the comment.

If `ssh-keygen` asks whether it should overwrite a file, answer `n`. You already have a key with this name, and overwriting it would delete it. Choose another file name instead.

Copy the public key to the clipboard:

```
Get-Content $env:USERPROFILE\.ssh\id_ed25519.pub | Set-Clipboard
```

If PowerShell does not find `ssh-keygen`, add the "OpenSSH Client" under the optional features in the Windows settings.

## Where the files are

| File | Content |
|---|---|
| `C:\Users\<your name>\.ssh\id_ed25519` | Private key. Never send it to anybody. |
| `C:\Users\<your name>\.ssh\id_ed25519.pub` | Public key. You can share it. |

## Use the key

- **Your own server:** [add the public key to the server]({{ '/ssh-copy-id-windows/' | relative_url }}).
- **GitHub:** paste the public key under [Settings, SSH and GPG keys](https://github.com/settings/keys). GitLab has a similar page in the user settings. For more than one account, see [Use several SSH keys for GitHub or GitLab]({{ '/multiple-ssh-keys-github/' | relative_url }}).
- **PuTTY:** it needs the key in its own format. Choose PuTTY as the format when you create the key, or convert the key later in the key details.

## Ed25519 or RSA?

Ed25519 keys are short, fast and supported by OpenSSH since 2014. Use RSA with 4096 bits only for old devices and servers that do not accept Ed25519.
