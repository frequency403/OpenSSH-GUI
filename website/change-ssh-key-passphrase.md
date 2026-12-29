---
title: Change or remove the passphrase of an SSH key
description: Add, change or remove the passphrase of an existing SSH key with a GUI or with ssh-keygen. The key stays the same, so servers need no change.
permalink: /change-ssh-key-passphrase/
guide: true
order: 6
summary: With a GUI or with ssh-keygen, without creating a new key.
---

# Change or remove the passphrase of an SSH key

The passphrase protects the private key file on your computer. Changing it only encrypts this file again. The key pair and its fingerprint stay the same, so you do not have to change anything on your servers.

## With OpenSSH GUI

1. If the key already has a passphrase, click "Provide Password" in its row and enter the current one.
2. Open the key details with the "…" button at the end of the row and "Key details". Up to version 3.7.0 it is the purple button.
3. Click the button with the key and the exclamation mark at the top.
4. Enter the new passphrase and confirm with OK. Leave the field empty to remove the passphrase.

![Key details with the buttons to change the passphrase, rename and delete the key]({{ '/assets/key-details.png' | relative_url }}){: width="400" height="375"}

This also works for PuTTY `.ppk` files. The buttons are disabled for keys that OpenSSH GUI found through your SSH config.

## With ssh-keygen

```
ssh-keygen -p -f ~/.ssh/id_ed25519
```

The command asks for the old passphrase and then twice for the new one. Press Enter both times to remove the passphrase.

Do not pass the passphrase with `-P` or `-N`. It would end up in your shell history.

## If you forgot the passphrase

There is no way to reset it. Create a new key, add its public key to your servers and accounts, and remove the old one there.

## If someone else had the file

A new passphrase does not help if somebody copied the private key. The copy keeps the old passphrase. Create a new key and remove the old public key from `authorized_keys` on every server.

## Should a key have a passphrase?

Yes, if a person uses it. Without a passphrase, anyone who gets the file can use it. An SSH agent remembers the passphrase, so you do not have to enter it for every connection. Keys for automated jobs often have none. Limit what such a key may do on the server.
