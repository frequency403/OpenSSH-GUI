---
title: Privacy policy
description: OpenSSH GUI does not collect or send personal data. It works with the SSH files on your computer.
permalink: /privacy/
text: true
---

# Privacy policy

This policy applies to the desktop application OpenSSH GUI. Last change: 1 January 2027.

**OpenSSH GUI does not collect personal data and does not send any data to the developer.** It has no account, no advertising and no telemetry.

## Files on your computer

The application reads and changes your SSH keys, SSH config, `known_hosts` and `authorized_keys`. It stores its settings and log files on your computer. Log files can contain file paths, host names and user names. They stay on your computer unless you share them yourself.

For the map of keys and servers, the application remembers which public keys a server had when you connected to it, and which keys a Git host accepted in a login test: the name of the server, your user name there, the time, and the fingerprints, types and comments of the keys. This file stays on your computer, and you can remove each server from the map.

While you replace a key on your servers, the settings contain the fingerprints of the old and the new key.

The application does not write passphrases to a file.

## Connections

The application connects only to servers that you choose, and only when you start the connection. It sends them what SSH needs, such as your user name and your public key or password. The login test for GitHub and GitLab connects to github.com or gitlab.com. Links in the application open in your web browser.

## Error reports

If an unexpected error occurs, the application shows a report about it. **It never sends the report on its own.** You can read the full report before you decide what to do with it:

- **Copy** puts the report into your clipboard.
- **Open GitHub issue** opens the bug report form on GitHub in your web browser. The address contains the report, so GitHub receives it when the page opens, together with the usual data of a page view. The report becomes public only when you submit the form. GitHub's privacy policy applies.

The report contains the version of the application, the name and version of your operating system, the processor architecture, how you installed the application if it can tell, the types of the errors, and the names of the program methods that ran.

The report does not contain file paths, host names, user names, fingerprints, key comments, log files or error messages. The dialog also shows the error message, but it is not part of the report.

## Stores and download sites

GitHub, the Microsoft Store and other sources process data when you download or install the application. Their own privacy policies apply.

## Contact

If you have a question, open an [issue on GitHub]({{ site.repo }}/issues).
