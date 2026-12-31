---
title: Use several SSH keys for GitHub or GitLab
description: Use separate SSH keys for a private and a work account on GitHub or GitLab. Set up host aliases in the SSH config and fix "Permission denied (publickey)".
permalink: /multiple-ssh-keys-github/
guide: true
order: 5
summary: Separate keys for a private and a work account on one computer.
---

# Use several SSH keys for GitHub or GitLab

GitHub and GitLab recognize your account by the SSH key, and a key can belong to only one account. If you have a private and a work account, you need a key for each and a rule that tells SSH which one to use. The rule goes into your SSH config.

## 1. Create a key for each account

In OpenSSH GUI, click the green button with the key and the plus sign in the main window. Choose ED25519 and a name such as `id_work`.

Or use the command line:

```
ssh-keygen -t ed25519 -f ~/.ssh/id_work -C "work"
```

Add the content of `id_work.pub` to your work account. On GitHub this is under "Settings", "SSH and GPG keys". On GitLab it is under "SSH Keys" in your user settings. In OpenSSH GUI, "Copy the public key and open the page" in the menu of the blue Git button does both steps. From version 4.0.0, the menu also shows [your own Git servers](https://github.com/frequency403/OpenSSH-GUI/blob/main/docs/usage.md#git-hosts), for example the GitLab of your company.

## 2. Add an alias to the SSH config

Your private account keeps the normal name `github.com`. The work account gets an alias:

```
Host github.com
    User git
    IdentityFile ~/.ssh/id_ed25519
    IdentitiesOnly yes

Host github-work
    HostName github.com
    User git
    IdentityFile ~/.ssh/id_work
    IdentitiesOnly yes
```

`IdentitiesOnly yes` is important. Without it, SSH may first offer another key from your SSH agent, and you end up in the wrong account.

In OpenSSH GUI (version 3.9.0 or later), click the blue Git button of a key, then "GitHub" or "GitLab" and "Add a host to the SSH config". The first key gets `github.com`, every other key an alias such as `github.com-id_work`. You can change the alias in the text before you save. In older versions, use the form in the [SSH config editor]({{ '/ssh-config-windows/' | relative_url }}) and add the `IdentitiesOnly` lines in the text below it.

## 3. Test both accounts

```
ssh -T git@github.com
ssh -T git@github-work
```

GitHub answers with the name of the account that the key belongs to. In OpenSSH GUI, "Test the login" in the same menu shows this answer.

## 4. Use the alias in Git

Replace `github.com` with the alias when you clone a work repository:

```
git clone git@github-work:company/project.git
```

For a repository that you already have:

```
git remote set-url origin git@github-work:company/project.git
```

SSH chooses the key. The name and email address in your commits are separate, so set them in the work repository:

```
git config user.name "Your Name"
git config user.email "you@company.example"
```

## Permission denied (publickey)

This command shows which keys SSH offers to the server:

```
ssh -vT git@github-work
```

Look for the lines with "Offering public key".

- **The wrong key is offered.** Check `IdentityFile` and `IdentitiesOnly` in the config.
- **The right key is offered but rejected.** Its public key is not in your account, or it is in the other one.
- **The key file is not found or has an invalid format.** A `.ppk` file must be [converted to OpenSSH]({{ '/convert-ppk-to-openssh/' | relative_url }}) first.
