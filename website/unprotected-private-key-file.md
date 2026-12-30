---
title: Fix "UNPROTECTED PRIVATE KEY FILE" on Windows, Linux and macOS
description: SSH ignores a private key when other users can read the file. Fix the permissions with icacls on Windows, chmod on Linux and macOS, and in WSL.
permalink: /unprotected-private-key-file/
guide: true
order: 8
summary: What to do when SSH says that the permissions of a key are too open.
---

# Fix "UNPROTECTED PRIVATE KEY FILE"

```
@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
@         WARNING: UNPROTECTED PRIVATE KEY FILE!          @
@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
Permissions for 'server.pem' are too open.
This private key will be ignored.
```

Other users of your computer may read the private key, so SSH does not use it. The key itself is fine. Usually it was downloaded or copied from another drive and took over the permissions of that folder.

## Windows

Open PowerShell and enter the path of your key in the first line:

```
$key = "$env:USERPROFILE\.ssh\server.pem"
icacls $key /reset
icacls $key /inheritance:r
icacls $key /grant "$(whoami):F"
```

The commands remove all special permissions, stop the file from taking over permissions of its folder, and give access only to your account. Check the result:

```
icacls $key
```

Your account should be the only one in the list.

If you get "Access is denied", the file belongs to another account. Open PowerShell as administrator and run `takeown /F` with the path of the key. Then repeat the commands above.

### Without the command line

1. Right-click the key file, open "Properties", then "Security" and "Advanced".
2. Click "Disable inheritance" and choose to convert the inherited permissions.
3. Remove every entry except your account, SYSTEM and Administrators.

## Linux and macOS

```
chmod 700 ~/.ssh
chmod 600 ~/.ssh/server.pem
```

If the file belongs to another user, for example after copying it with `sudo`, change the owner first:

```
sudo chown "$USER" ~/.ssh/server.pem
```

## WSL

`chmod` normally has no effect on files under `/mnt/c`. Copy the key into the Linux file system and set the permissions there:

```
mkdir -p ~/.ssh
cp /mnt/c/Users/<your name>/.ssh/server.pem ~/.ssh/
chmod 700 ~/.ssh
chmod 600 ~/.ssh/server.pem
```

## Avoid the problem

Keep your keys in the `.ssh` folder of your user account. On Windows, a file that you create there gets suitable permissions. A file that you move there from the same drive keeps its old ones.

OpenSSH GUI creates new keys on Linux and macOS with the permissions that SSH expects. From version 3.9.0, it shows a shield next to a key that other accounts can access. Click it to correct the permissions.

## If other people could read the key

New permissions do not help if somebody already copied the file. On a computer that you share with others, create a new key and remove the old public key from your servers and accounts. If the key has no passphrase, [add one]({{ '/change-ssh-key-passphrase/' | relative_url }}).
