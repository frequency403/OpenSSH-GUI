# Changelog

## [4.1.0](https://github.com/frequency403/OpenSSH-GUI/compare/v4.0.0...v4.1.0) (2027-01-01)


### Features

* check keys and SSH files for problems and correct them ([55012dd](https://github.com/frequency403/OpenSSH-GUI/commit/55012dd2933df04a1bee71c7c27bb70a46df3075))
* create keys on FIDO2 security keys and log in with them ([f444bfb](https://github.com/frequency403/OpenSSH-GUI/commit/f444bfb89be374ec7fdce5f031c969d3130fd77a))
* replace a key on all servers that have it ([8bf4e2d](https://github.com/frequency403/OpenSSH-GUI/commit/8bf4e2d1bec25bb1519ea9a4b33ab1adfe891697))
* show a map of keys and the servers that have them ([f13625f](https://github.com/frequency403/OpenSSH-GUI/commit/f13625f942ebd68a4e57632e8822c18580568c94))
* show Git hosts on the map of keys and servers ([221f2c3](https://github.com/frequency403/OpenSSH-GUI/commit/221f2c342de410d8a1d310949ff83455a33c9545))
* use the keys of smart cards and tokens through the SSH agent ([b817ee5](https://github.com/frequency403/OpenSSH-GUI/commit/b817ee5293885ec63f109046dd5614b77c9a16a9))


### Bug Fixes

* end the application on SIGTERM ([afa4697](https://github.com/frequency403/OpenSSH-GUI/commit/afa469727ec124a6ddf2749b9b508418108d4d04))
* give dialogs the keyboard focus on X11 ([3eb2ded](https://github.com/frequency403/OpenSSH-GUI/commit/3eb2ded5a683b71993f1236b200044cdd3d9c0c4))
* read the names of servers and hosts in lists with screen readers ([f8d6f33](https://github.com/frequency403/OpenSSH-GUI/commit/f8d6f33fa4d3e2cb7b8cb9b5d0f367a2e17bb129))

## [4.0.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.10.0...v4.0.0) (2026-12-31)


### Features

* add your own Git hosts to the Git menu ([b0317eb](https://github.com/frequency403/OpenSSH-GUI/commit/b0317eb9a5acd95baa6a23a700e503d63b5c944f))
* ask before unsaved changes are discarded and before a key is deleted ([8a5f1f7](https://github.com/frequency403/OpenSSH-GUI/commit/8a5f1f77c52650ced720c22bc9c5a9dee01df581))
* back up certificates and the files that the SSH config includes ([be84fe2](https://github.com/frequency403/OpenSSH-GUI/commit/be84fe21d280b3088abdfc063cc49cce2976b3d6))
* connect to a server in one step and show the progress ([81b562d](https://github.com/frequency403/OpenSSH-GUI/commit/81b562db1a398cb315f5ee602cf728332ac7a192))
* edit the sshd_config of this computer and of a connected server ([#150](https://github.com/frequency403/OpenSSH-GUI/issues/150)) ([9df3a24](https://github.com/frequency403/OpenSSH-GUI/commit/9df3a24cec12df81d53b53fdec44903c2d5a9180))
* offer to sign commits in the Flatpak too ([891f942](https://github.com/frequency403/OpenSSH-GUI/commit/891f9422e545ca32bc63f1237247254cdda3106e))
* remember the size of the windows ([acd7fb2](https://github.com/frequency403/OpenSSH-GUI/commit/acd7fb2c27c1fafb236d840b2c5b6693b0f0adf7))
* run natively on Wayland ([42e7fd2](https://github.com/frequency403/OpenSSH-GUI/commit/42e7fd2e91e53315cc999f67bd248b97b9883718))
* search keys, copy public keys and use shortcuts in the main window ([c1447c0](https://github.com/frequency403/OpenSSH-GUI/commit/c1447c0dada53c0dc750fb5b6a11bfdd421fdd44))
* search the known hosts, also hashed ones by their complete name ([1177725](https://github.com/frequency403/OpenSSH-GUI/commit/1177725d4fed3ffd9d246e4d832db53f5bbcab04))
* show a text in empty lists of keys and servers ([4ff50db](https://github.com/frequency403/OpenSSH-GUI/commit/4ff50db5a5d622900008a4665a8eb50e992f94b4))
* show all settings in a modern layout on one page ([9f967a3](https://github.com/frequency403/OpenSSH-GUI/commit/9f967a3a3a6f50e7435148984be2b6bb5b8b1b73))
* show all windows and dialogs in the new design ([f995234](https://github.com/frequency403/OpenSSH-GUI/commit/f995234f39f186ad0aa98d5d6d9cf60b20064a88))
* show short explanations below the headings instead of in tooltips ([bd90ba4](https://github.com/frequency403/OpenSSH-GUI/commit/bd90ba4e8159b59ed11e5d7f8cfcf0c82964dbb9))


### Bug Fixes

* apply the font size setting to dialogs, menus and tooltips ([d3b7c2d](https://github.com/frequency403/OpenSSH-GUI/commit/d3b7c2d0277c2ba8b17c49516cef1f300087dd5d))
* ask before a value of the sshd_config form is lost when the window is closed ([4ef59bd](https://github.com/frequency403/OpenSSH-GUI/commit/4ef59bd754bc757af696f8094c21bc2b98a1021c))
* disable the upload of keys that the server already has ([0f3398c](https://github.com/frequency403/OpenSSH-GUI/commit/0f3398cdd549ae22af2df8fac1feedd9868003a2))
* notice keys that others add to the server or remove from it ([6e4ffaf](https://github.com/frequency403/OpenSSH-GUI/commit/6e4ffaf89fbd1c062bc1574e93eb96edd3c62ffa))
* release keys and the server connection when the application ends ([bd785e6](https://github.com/frequency403/OpenSSH-GUI/commit/bd785e65fd70fcd25356cc35e1f104f1e32f8842))
* show the complete key type after the keys were reloaded ([f0a3e6f](https://github.com/frequency403/OpenSSH-GUI/commit/f0a3e6f4d9ffa04d8c24fb9477123f146306e6d4))
* show the errors of key operations in the language of the user ([eeaefeb](https://github.com/frequency403/OpenSSH-GUI/commit/eeaefeb9f469a44a05090f4edc1ac8e7e45eb3aa))
* show the result of the login test when a Git host keeps the session open ([6551431](https://github.com/frequency403/OpenSSH-GUI/commit/65514316d6545f98aeb793d19b49aea73d8f5d28))
* use the same file names in every language of the system ([f91ec93](https://github.com/frequency403/OpenSSH-GUI/commit/f91ec9313f7a3c7989bf2d7fb3e0e5ddf6a50ee8))
* write the class name and the full duration to the log ([2c972c9](https://github.com/frequency403/OpenSSH-GUI/commit/2c972c9ded535609dde0f91db982a20ed7834e0e))

## [3.10.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.9.0...v3.10.0) (2026-12-31)


### Features

* adapt the application to the sandbox of Flatpak ([a08f4c4](https://github.com/frequency403/OpenSSH-GUI/commit/a08f4c49b69c6b6754f1f6662d849b54e855f046))
* add an icon that opens the repository on GitHub to give it a star ([#138](https://github.com/frequency403/OpenSSH-GUI/issues/138)) ([4a47c87](https://github.com/frequency403/OpenSSH-GUI/commit/4a47c87cda0ab53add35d3808fca0a4f524f4f1e))
* connect to servers through the jump hosts of ProxyJump ([#139](https://github.com/frequency403/OpenSSH-GUI/issues/139)) ([5d53db5](https://github.com/frequency403/OpenSSH-GUI/commit/5d53db5c255abb948af280431081a1ad2eb70bc9))
* move the backup from the main window to the options menu ([e339e37](https://github.com/frequency403/OpenSSH-GUI/commit/e339e379fe67cb9ff9ffef527bcd83cb18494aff))
* save keys and SSH files in an encrypted backup and restore them ([#134](https://github.com/frequency403/OpenSSH-GUI/issues/134)) ([bed0ac0](https://github.com/frequency403/OpenSSH-GUI/commit/bed0ac0bb1f3cdf3bc118d8310a86432df180190))
* show the status of a key in one place at the start of its row ([980896e](https://github.com/frequency403/OpenSSH-GUI/commit/980896e1f14e3dc06190b48daca87ac241c6b0ea))


### Bug Fixes

* keep an exported private key out of the clipboard history ([#136](https://github.com/frequency403/OpenSSH-GUI/issues/136)) ([c4ad5d2](https://github.com/frequency403/OpenSSH-GUI/commit/c4ad5d2c2a4b1f62fc2edefd4c2bc07b0b02b888))
* show every tooltip of the key list on the whole area it belongs to ([09ba84c](https://github.com/frequency403/OpenSSH-GUI/commit/09ba84c4ed6e477827968902173b8f8ff14be56b))
* show no error when the user declines to overwrite a key file while renaming ([#137](https://github.com/frequency403/OpenSSH-GUI/issues/137)) ([fbd73c4](https://github.com/frequency403/OpenSSH-GUI/commit/fbd73c4db122d61b20ce78e3aa821fea843075f1))
* show the app name in the macOS menu bar and its About entry ([#149](https://github.com/frequency403/OpenSSH-GUI/issues/149)) ([7174642](https://github.com/frequency403/OpenSSH-GUI/commit/71746421157602a9a237fb2e149367663d7baeab))
* show the fingerprint and the comment again after the window was narrow ([effdeb9](https://github.com/frequency403/OpenSSH-GUI/commit/effdeb9d8d547a6781dd5ae5973c634606db9bc4))


### Performance Improvements

* reduce the download size by about 40 percent ([#141](https://github.com/frequency403/OpenSSH-GUI/issues/141)) ([08a26c3](https://github.com/frequency403/OpenSSH-GUI/commit/08a26c3a04b366711d890ff7867430a1cb6914ac))

## [3.9.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.8.0...v3.9.0) (2026-12-30)


### Features

* adapt all windows to their size, the font size and the screen ([#131](https://github.com/frequency403/OpenSSH-GUI/issues/131)) ([cc43353](https://github.com/frequency403/OpenSSH-GUI/commit/cc43353b70d5c8618a877a268b25325bfefc905c))
* add syntax colors, line numbers and search to the SSH config editor ([9fd2d9b](https://github.com/frequency403/OpenSSH-GUI/commit/9fd2d9b340b0e4c4e0f9ce0a177f4ae51e5e470b))
* import private keys from files or by drag and drop ([#122](https://github.com/frequency403/OpenSSH-GUI/issues/122)) ([9c4a444](https://github.com/frequency403/OpenSSH-GUI/commit/9c4a4445a41de1a9a46e29224bfc08482971e830))
* set a key up for GitHub and GitLab and sign commits with it ([#123](https://github.com/frequency403/OpenSSH-GUI/issues/123)) ([1454024](https://github.com/frequency403/OpenSSH-GUI/commit/14540245fe688a1d3657050ce9845578d38c7dc5))
* unlock keys with the lock in the key list ([#128](https://github.com/frequency403/OpenSSH-GUI/issues/128)) ([bdbbc8f](https://github.com/frequency403/OpenSSH-GUI/commit/bdbbc8fe7eae8a782309d933efeb7bfcdb2da0b6))
* warn about unsafe keys and correct file permissions on click ([#121](https://github.com/frequency403/OpenSSH-GUI/issues/121)) ([738b96f](https://github.com/frequency403/OpenSSH-GUI/commit/738b96f00ff72f8d9b07837f6948762a27bec663))


### Bug Fixes

* explain that the administrator rights were not granted ([#130](https://github.com/frequency403/OpenSSH-GUI/issues/130)) ([4dbcddd](https://github.com/frequency403/OpenSSH-GUI/commit/4dbcdddcc0d95648f5c97b9bb38c5d1aadeac203))

## [3.8.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.7.0...v3.8.0) (2026-12-29)


### Features

* upload a public key to the connected server ([#110](https://github.com/frequency403/OpenSSH-GUI/issues/110)) ([9209127](https://github.com/frequency403/OpenSSH-GUI/commit/920912731aee005038eb0479a9d56b31cbb201d5))

## [3.7.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.6.0...v3.7.0) (2026-12-29)


### Features

* hide the passphrase of a new key and preselect Ed25519 ([a4ee00c](https://github.com/frequency403/OpenSSH-GUI/commit/a4ee00cc0590e4582ff289e363f9b075522632e5))
* make all windows usable with the keyboard and screen readers ([90c2e69](https://github.com/frequency403/OpenSSH-GUI/commit/90c2e691e5c55afeaeedd0834aadde65cc1303a4))
* name the deletion buttons of the known hosts window for screen readers ([bb14743](https://github.com/frequency403/OpenSSH-GUI/commit/bb1474383e845b260e80df6f8bbdf54ee64610ee))
* provide .deb and .rpm packages for Debian, Ubuntu and Fedora ([9128303](https://github.com/frequency403/OpenSSH-GUI/commit/9128303fc9ed7f79d288ebb5e6f83f9872abc8f0))
* show the file name of all keys and the fingerprint of locked keys in the key list ([432bef9](https://github.com/frequency403/OpenSSH-GUI/commit/432bef9a2c3f64aa13e273e24be2126b7ab540f3))


### Bug Fixes

* ask servers for the known host key type first and drop outdated algorithms ([b35d1f6](https://github.com/frequency403/OpenSSH-GUI/commit/b35d1f699c878a2c6788905e974e62ba84f8036e))
* clear the passphrases of keys that left the key list ([98b8e13](https://github.com/frequency403/OpenSSH-GUI/commit/98b8e13c38d595730f9824b5ce9ba3f05f99e139))
* keep copied passphrases out of the clipboard history ([f1e4fa0](https://github.com/frequency403/OpenSSH-GUI/commit/f1e4fa00f679496534fef24237e4c3e72ff9d7cc))
* keep settings and logs independent of the working directory ([65c5a95](https://github.com/frequency403/OpenSSH-GUI/commit/65c5a95dcacafab41ae0c35af0f0c8d14464d48e))
* keep the old private key until the new one is written completely ([a1a9691](https://github.com/frequency403/OpenSSH-GUI/commit/a1a9691752a38dcd0a5fcd470bf33b9bfd89a2b7))
* notice lost connections and limit the time for remote files ([b166592](https://github.com/frequency403/OpenSSH-GUI/commit/b1665923bd71382abfa825e050bfe28a9c6e280e))
* restore a key when not all of its files can be deleted ([986d00f](https://github.com/frequency403/OpenSSH-GUI/commit/986d00f7b6ac826dfbfc21ab90f33c8ec3435ad6))
* show encrypted PKCS#8 keys as locked instead of leaving them out ([24e4612](https://github.com/frequency403/OpenSSH-GUI/commit/24e4612aa92fbada8fac81e35a1ccc63ff7ca7a1))
* stop the endless loop when logging in an async lambda ([ffc1ccc](https://github.com/frequency403/OpenSSH-GUI/commit/ffc1ccc6a40c99d9d73190cdd261b177fd07fc68))
* translate all dialogs and remove menu items without a function ([abd999c](https://github.com/frequency403/OpenSSH-GUI/commit/abd999cc6016f2501989a294bdefe81a7739aa1f))
* warn before removing the own key from a server and keep bytes that are not UTF-8 ([e694c8b](https://github.com/frequency403/OpenSSH-GUI/commit/e694c8bf493a6ab22d94a893e1775c6a146f1221))


### Performance Improvements

* keep the window responsive during key operations ([e10fc1c](https://github.com/frequency403/OpenSSH-GUI/commit/e10fc1cf220f6beea23a96e9fe1f5ff0ebe6324a))
* load the window icons from ico files ([2ec9fed](https://github.com/frequency403/OpenSSH-GUI/commit/2ec9fed42f9f22b0e15d45494ec112d91ad07754))
* open known_hosts files with many hosts faster ([f95a509](https://github.com/frequency403/OpenSSH-GUI/commit/f95a509ba1553940ce66ec995dcfc8b703a86207))

## [3.6.0](https://github.com/frequency403/OpenSSH-GUI/compare/v3.5.0...v3.6.0) (2026-12-29)


### Features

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
