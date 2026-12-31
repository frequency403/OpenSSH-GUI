---
title: Fix "Could not open a connection to your authentication agent"
description: ssh-add does not find a running SSH agent. How to start the agent in Linux, macOS, Git Bash and on Windows, and why the error comes back.
permalink: /ssh-agent-connection-error/
guide: true
order: 9
summary: What to do when ssh-add does not find the SSH agent.
---

# Fix "Could not open a connection to your authentication agent"

`ssh-add` hands a key to the SSH agent, a program that keeps unlocked keys in memory. The error means that `ssh-add` found no agent. Your key is not the problem.

On Windows, the message in PowerShell is often a different one:

```
Error connecting to agent: No such file or directory
```

## Windows, in PowerShell

The agent is a Windows service, which is disabled by default. Open PowerShell as administrator and run:

```
Set-Service ssh-agent -StartupType Automatic
Start-Service ssh-agent
```

Then add your key in a normal PowerShell window:

```
ssh-add $env:USERPROFILE\.ssh\id_ed25519
```

You do this only once. The service starts with Windows and keeps its keys after a restart.

## Git Bash on Windows

Git Bash comes with its own SSH programs, and these do not use the Windows service. Start an agent for the current window:

```
eval "$(ssh-agent -s)"
ssh-add ~/.ssh/id_ed25519
```

To use the Windows service with Git instead, let Git call the SSH client of Windows:

```
git config --global core.sshCommand C:/Windows/System32/OpenSSH/ssh.exe
```

## Linux and macOS

Check whether the terminal knows an agent:

```
echo "$SSH_AUTH_SOCK"
```

If the line is empty, start one:

```
eval "$(ssh-agent -s)"
ssh-add ~/.ssh/id_ed25519
```

Running `ssh-agent` without `eval` is not enough. It only prints the variables that the terminal needs.

## If the error comes back

- **In every new terminal.** An agent that you start by hand is known only to that terminal. Most Linux desktops and macOS start an agent when you log in. Log in again before you add your own start command to `~/.bashrc`.
- **With `sudo`.** `sudo ssh-add` does not see the agent of your account. Run `ssh-add` without `sudo`.
- **On a server that you are connected to.** The agent runs on your computer, not on the server. Connect with `ssh -A` to forward it, but only to servers that you trust. Their administrators can use your keys while you are connected.

## Check and manage the agent

`ssh-add -l` lists the keys in the agent. "The agent has no identities" means that the agent works, but holds no key yet.

OpenSSH GUI shows the same list in a window, where you add and remove keys with a click:

![SSH agent window with one key and a list to add more keys]({{ '/assets/ssh-agent.png' | relative_url }}){: width="720" height="450"}

It uses the Windows service or the agent in `SSH_AUTH_SOCK`, so an agent has to be running.
