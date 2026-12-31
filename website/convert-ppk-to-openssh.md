---
title: Convert a PuTTY .ppk key to OpenSSH
description: Convert a .ppk private key to the OpenSSH format on Windows, Linux and macOS, with a GUI or with puttygen on the command line.
permalink: /convert-ppk-to-openssh/
guide: true
order: 1
summary: With a GUI on Windows, Linux and macOS, or with puttygen.
---

# Convert a PuTTY .ppk key to OpenSSH

PuTTY and WinSCP store private keys as `.ppk` files. The `ssh` command, Git and VS Code need the OpenSSH format. Converting changes only the file format. The key stays the same, so you do not have to change anything on your servers.

## With OpenSSH GUI

These steps are the same on Windows, Linux and macOS.

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="{{ '/assets/key-details.png' | relative_url }}" width="480" height="237">
  <img src="{{ '/assets/convert-ppk-to-openssh.gif' | relative_url }}" width="1000" height="360" alt="Opening the details of a .ppk key and converting it to OpenSSH with one click">
</picture>

1. **Drag the `.ppk` file into the window of OpenSSH GUI.** You can also choose it with the yellow button with an arrow. The application copies the file to your `.ssh` folder, and the original stays where it is. Before version 3.9.0, copy the file to your `.ssh` folder yourself and start OpenSSH GUI.
2. **Keep the original file** if you still use PuTTY or WinSCP. The conversion replaces the `.ppk` file in your `.ssh` folder.
3. **Check for a key with the same name.** `server.ppk` becomes `server` and `server.pub`. Version 3.4.0 and earlier overwrite existing files with these names without asking.
4. **Enter the passphrase**, if the key has one. Click the blue button with the lock ("Provide Password" before version 3.9.0) in its row.
5. **Open the key details** with the purple button at the end of the row.
6. **Click the wide button next to the key format "PuTTYv3".** It converts the key to OpenSSH. The arrow beside it lists the other formats.

![Key details of a .ppk file with the convert button next to the current format]({{ '/assets/key-details.png' | relative_url }}){: width="480" height="237"}

The passphrase stays the same.

## With puttygen on Linux or macOS

Install the command-line version of puttygen. On Debian and Ubuntu:

```
sudo apt install putty-tools
```

On macOS with Homebrew:

```
brew install putty
```

Then create the private and the public key:

```
puttygen server.ppk -O private-openssh -o ~/.ssh/server
puttygen server.ppk -O public-openssh -o ~/.ssh/server.pub
chmod 600 ~/.ssh/server
```

This keeps the `.ppk` file.

## With PuTTYgen on Windows

1. Start PuTTYgen, click "Load" and select the `.ppk` file.
2. Open the "Conversions" menu and choose "Export OpenSSH key".
3. Save the file without an extension in `C:\Users\<your name>\.ssh`.

## Test the converted key

```
ssh -i ~/.ssh/server user@example.com
```

If `ssh` reports "Load key: invalid format", it is reading the `.ppk` file or a public key. Select the converted private key, which has no extension.

To use the key without `-i`, [add the server to your SSH config]({{ '/ssh-config-windows/' | relative_url }}).
