---
title: Remove a host from known_hosts
description: Fix the SSH warning that the remote host identification has changed. Check the server first, then remove its old key from known_hosts.
permalink: /remove-host-from-known-hosts/
guide: true
order: 6
summary: What to do when the host identification has changed.
---

# Remove a host from known_hosts

SSH remembers the key of every server you connect to in the file `known_hosts`. If a server later shows a different key, SSH stops with this warning:

```
WARNING: REMOTE HOST IDENTIFICATION HAS CHANGED!
```

## Check the server first

The key changes when a server is reinstalled or when another machine takes over its address. It also changes when someone intercepts your connection. Do not remove the old key before you know the reason.

Ask the administrator for the new fingerprint, or read it on the server itself, for example in the web console of your hosting provider:

```
ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub
```

Compare it with the fingerprint in the warning.

## With OpenSSH GUI

Use a version after 3.4.2. Older versions do not save this change.

1. Click the blue button with the file in the main window to open `known_hosts`.
2. Find the server in the list. Expand it if you want to remove only one of its keys.
3. Click the trash can (a green check mark before version 4.0.0) of the host or key to mark it for deletion.
4. Click the green save button.

![Editor for known_hosts with a list of servers]({{ '/assets/known-hosts-editor.png' | relative_url }}){: width="800" height="600"}

If you are connected to a server, the "Remote" tab shows the `known_hosts` file of that server.

## With the command line

```
ssh-keygen -R server.example.com
```

For a port other than 22, include the port:

```
ssh-keygen -R "[server.example.com]:2222"
```

The previous version is kept as `known_hosts.old`. Some systems store the host names as hashes that begin with `|1|`. The command finds them too.

## Connect again

At the next connection SSH shows the new fingerprint and asks whether to trust it. Compare it with the one you checked, then answer `yes`.

## Where the file is

| System | Path |
|---|---|
| Linux and macOS | `~/.ssh/known_hosts` |
| Windows | `C:\Users\<your name>\.ssh\known_hosts` |
