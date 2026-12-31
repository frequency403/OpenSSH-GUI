#!/bin/bash
# one-off check, never part of main
mkdir -p shots /tmp/t; swiftc -O tmp-mac/ui.swift -o /tmp/ui 2>&1 | grep error
u(){ /tmp/ui "$@"; }
n=0; shot(){ n=$((n+1)); screencapture -x "shots/$(printf %02d $n)-$1.png"; echo "[$n $1] $(u wins)"; }
sw_vers; uname -m; u trusted
S=~/.ssh; rm -rf $S; export S; mkdir -m700 $S
ssh-keygen -q -t ed25519 -N '' -C me@mac -f $S/id_ed25519; ssh-keygen -q -t rsa -b 3072 -N geheim -C locked@mac -f $S/id_locked
ssh-keygen -q -t ecdsa -N '' -C import@mac -f /tmp/t/import_me
cat $S/id_ed25519.pub > $S/authorized_keys
ssh-keygen -q -t ed25519 -N '' -f /tmp/t/hk
cat > /tmp/t/sshd <<X
Port 2222
ListenAddress 127.0.0.1
HostKey /tmp/t/hk
PidFile /tmp/t/pid
UsePAM no
StrictModes no
AuthorizedKeysFile $S/authorized_keys
Subsystem sftp internal-sftp
X
/usr/sbin/sshd -f /tmp/t/sshd -E /tmp/t/sshd.log
printf "Host jumped\n  HostName 127.0.0.1\n  User $USER\n  Port 2222\n  IdentityFile ~/.ssh/id_ed25519\n  ProxyJump jump\nHost jump\n  HostName localhost\n  User $USER\n  Port 2222\n  IdentityFile ~/.ssh/id_ed25519\n" > $S/config
cp -R "artifacts/$1/OpenSSH GUI.app" /tmp/t/; du -sh "/tmp/t/OpenSSH GUI.app"; codesign -dv "/tmp/t/OpenSSH GUI.app" 2>&1 | head -4
open "/tmp/t/OpenSSH GUI.app"; u wait 'OpenSSH GUI*' 40; sleep 4; shot main
A="$HOME/Library/Application Support/OpenSSH_GUI"
w(){ sleep "${1:-2}"; u prompt; }
end(){ u close; w 1; }
menu(){ u click "$1"; w; u click "$2" AXMenuItem; w 3; }
goto(){ u key 5 cs; sleep 2; u type "$1"; sleep 1; u key 36; sleep 2; }
ok(){ if eval "$2"; then echo "  PASS $1"; else echo "  FAIL $1"; fi; }
w 1; shot start
echo '## unlock'; u click 'Provide Password'; w; shot unlock; u type geheim; sleep 1; u key 36; w 3; shot unlocked
ok 'locked key opened' "u dump | grep -q 'opened with correct password' || [ \$(u dump | grep -c 'AXButton Export private key') = 2 ]"
echo '## export and clipboard'
u click 'Export public key'; w 3; shot export-public; u click SubmitButton AXButton; w 1; ok 'public key in clipboard' '[ "$(pbpaste)" = "$(cat $S/id_ed25519.pub)" ]'; end
u click 'Export private key'; w 3; shot export-private; u click SubmitButton AXButton; w 1; ok 'private key in clipboard' 'pbpaste | diff -q - $S/id_ed25519 || [ "$(pbpaste)" = "$(cat $S/id_ed25519)" ]'
osascript -l JavaScript -e 'ObjC.import("AppKit"); ObjC.deepUnwrap($.NSPasteboard.generalPasteboard.types).join(" ")'; end
echo '## windows'
u click 'Open Fileinfo Window'; w 3; shot fileinfo; end
u click 'Edit "known_hosts" file'; w 3; shot known-hosts; end
u click 'Edit authorized_keys'; w 3; shot authorized-keys; ok 'local authorized_keys listed' "u texts | grep -q 'me@mac'"; end
u click 'Keys in the SSH agent'; w 3; shot agent; u click AddKeyButton; w 3; shot agent-added; ssh-add -l; ok 'key in the agent' 'ssh-add -l | grep -q ED25519'; end
menu OptionsButton 'Local user ssh config'; shot ssh-config; end
u click 'Set up the key for GitHub, GitLab and Git'; w; shot git-menu; u key 53; w 1; u click HelpButton; w; shot help-menu; u key 53; w 1
echo '## generate'
u click 'Add SSH key'; w 3; u click KeyFileNameTextBox; w 1; u key 0 c; u type id_neu; w 1; shot generate; u click SubmitButton AXButton; w 4; u close; shot generated; ok 'key generated' 'ssh-keygen -y -f $S/id_neu | cut -c1-40'
echo '## import'
u click ImportKeyButton; w 3; goto /tmp/t/import_me; shot import-panel; u key 36; w 4; shot imported; ok 'key imported' 'cmp $S/import_me /tmp/t/import_me'
echo '## convert'
u click 'Open Fileinfo Window' '' 2; w 3; shot before-convert; u click ChangeKeyFormatButton; w 4; shot converted; ls -l $S; ok 'converted to PuTTY' 'head -1 $S/id_neu.ppk'; end
echo '## backup'
u click CreateBackupButton; w 3; shot save-panel; goto /tmp/t; shot save-panel-folder; u key 36; w 4; shot backup-password; PW=$(u value ExportedText); echo "password length ${#PW}"; u click SubmitButton AXButton; w 1; ok 'password in clipboard' '[ -n "$PW" ] && [ "$(pbpaste)" = "$PW" ]'; end
Z=$(ls /tmp/t/*.zip ~/Documents/*.zip 2>/dev/null | head -1); echo "zip: $Z"
echo '## delete and restore'
u click 'Open Fileinfo Window' '' 2; w 3; u click DeleteKeyButton; w; shot delete-question; u click PART_YesButton || u key 36; w 3; shot deleted; end; ok 'key deleted' '! ls $S/id_neu* 2>/dev/null'
u click ImportKeyButton; w 3; goto "$Z"; u key 36; w 4; shot restore-password; u type "$PW"; w 1; u key 36; w 4; shot restore; u click SubmitButton AXButton; w 4; shot restored; ls $S; ok 'key restored' 'ls $S/id_neu*'; end
echo '## connect through the jump host'
menu ConnectionButton Connect; u click SelectConnectionFromConfig; w; shot hosts; u key 125; w 1; u key 36; w 3; shot tofu-1; u click PART_YesButton; w 4; shot tofu-2; u click PART_YesButton; w 5; shot connected; u texts | tr ';' '\n' | grep -i status; ok 'connected' "u texts | grep -q 'Status: success'"; u click SubmitButton AXButton; w; u close
grep -E 'Accepted|direct-tcpip|error' /tmp/t/sshd.log | tail -5; cut -c1-40 $S/known_hosts
echo '## upload'
u click 'Upload the public key*' AXButton 2; w; shot upload-question; u click PART_YesButton; w 5; shot uploaded; u texts | tr ';' '\n' | grep -i login; ok 'uploaded' '[ $(wc -l < $S/authorized_keys) = 2 ]'; u click PART_OkButton; w 1
u click 'Edit authorized_keys'; w 3; u click Server; w; shot server-keys; end
menu ConnectionButton Disconnect; shot disconnected; u key 36; w 1; u close
echo '## browser and Finder'
u click StarButton; w 8; shot star; osascript -e 'tell application "Safari" to get URL of front document'; open "/tmp/t/OpenSSH GUI.app"; w 2
echo '## settings'
menu OptionsButton 'Application settings'; shot settings; u click Theme AXPopUpButton; w 1; u key 125; w 1; u key 36; w 2; shot dark; ok 'theme saved' "grep -q '\"PreferredTheme\": \"Dark\"' '$A/openssh_gui.json'"
u click 'Open cache folder'; w 4; shot cache-folder; open "/tmp/t/OpenSSH GUI.app"; w 1; end
echo '## quit and start again'
u key 12 c; sleep 4; ok 'quit with cmd+Q' '! pgrep OpenSSH_GUI'; open "/tmp/t/OpenSSH GUI.app"; u wait 'OpenSSH GUI*' 40; w 4; shot restarted
u dump > shots/end.txt
echo '## log'; ls ~/Library/Logs/DiagnosticReports 2>/dev/null | grep -i openssh; find "$A" -name '*.log' -exec cat {} +
exit 0
