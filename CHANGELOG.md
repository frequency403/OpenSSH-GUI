# Changelog

## [3.6.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.5.0...v3.6.0) (2026-12-29)


### Features

* add an error report to the error dialog ([b13b25c](https://github.com/frequency403/OpenSSH-GUI/commit/b13b25c25105cd07de70c1193ab53d037a867184))
* add an error report to the error dialog ([7a5232e](https://github.com/frequency403/OpenSSH-GUI/commit/7a5232e49beccbe5b30e72e72b3e6703b5924c34))


### Bug Fixes

* find keys of other users in IdentityFile ~user paths ([2a43066](https://github.com/frequency403/OpenSSH-GUI/commit/2a43066f637251b638671981284a2f2db9c0719e))
* keep authorized_keys on the server when saving is interrupted ([5a3f4d0](https://github.com/frequency403/OpenSSH-GUI/commit/5a3f4d0de09abdce220580156fe782b4388c3cef))
* keep private keys when several key operations run at the same time ([a6e861e](https://github.com/frequency403/OpenSSH-GUI/commit/a6e861e789c09af4e7b875f2016fbacc0ac63e99))
* open windows with a key list while the first key is locked ([4d2fc2d](https://github.com/frequency403/OpenSSH-GUI/commit/4d2fc2d84d23ab184ad0441e14bd4cb01f379425))
* treat only files ending in .ppk as PuTTY keys ([c5a9eb6](https://github.com/frequency403/OpenSSH-GUI/commit/c5a9eb69d885cc70aeb9a7b9b83023130ea936e0))

## [3.5.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.4.2...v3.5.0) (2026-12-29)


### Features

* add a window for the SSH agent ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* support key names with dots and find keys by their content ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))


### Bug Fixes

* accept pasted passphrases instead of ignoring them ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* add missing dependencies and the complete desktop entry to the AUR packages ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* keep the font size, theme and log level settings ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* link the website in the application, the installer and all packages ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* rename PuTTY keys, and change keys that have no public key file ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* restore all files when renaming or converting a key fails ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* save changes to known_hosts and authorized_keys, and keep all other lines ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* show the fingerprint of keys without a public key file ([#70](https://github.com/frequency403/OpenSSH-GUI/issues/70)) ([e3156c2](https://github.com/frequency403/OpenSSH-GUI/commit/e3156c294c6622320aaf39f7d69afb16af5d2b51))
* show unexpected errors instead of closing the application ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* start on Fedora and RHEL, with any SSH config and with damaged settings ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* start on Linux systems without fonts ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))
* use port, user and alias from the SSH config when connecting ([d39e6ed](https://github.com/frequency403/OpenSSH-GUI/commit/d39e6ede10ca3c5e514d93ef180a83e3308ec4db))

## [3.4.2](https://github.com/frequency403/OpenSSH-GUI/compare/v3.4.1...v3.4.2) (2026-12-29)


### Bug Fixes

* repair upgrades and shortcuts of the Windows installer ([#68](https://github.com/frequency403/OpenSSH-GUI/issues/68)) ([3bb450b](https://github.com/frequency403/OpenSSH-GUI/commit/3bb450bd90e0cdaf05a522b9508133cd38e48e7d))

## [3.4.1](https://github.com/frequency403/OpenSSH-GUI/compare/v3.4.0...v3.4.1) (2026-12-29)


### Bug Fixes

* keep existing keys when converting to another format ([#63](https://github.com/frequency403/OpenSSH-GUI/issues/63)) ([beae67c](https://github.com/frequency403/OpenSSH-GUI/commit/beae67c12821d502a9dd2f8e1e52847520c8ef28))
