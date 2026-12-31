#!/bin/bash
# one-off check, never part of main
mkdir -p shots /tmp/t; swiftc -O tmp-mac/ui.swift -o /tmp/ui 2>&1 | grep error
u(){ /tmp/ui "$@"; }
n=0; shot(){ n=$((n+1)); screencapture -x "shots/$(printf %02d $n)-$1.png"; echo "[$n $1] $(u wins)"; }
sw_vers; uname -m; u trusted
S=~/.ssh; rm -rf $S; mkdir -m700 $S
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
u dump > shots/main.txt
u click OptionsButton; sleep 2; shot options; u dump > shots/options.txt; u key 53; sleep 1
u click ImportKeyButton; sleep 3; shot import; u dump > shots/import.txt; u key 53; sleep 1
u click ConnectionButton; sleep 2; u key 125; u key 36; sleep 3; shot connect; u dump > shots/connect.txt
find ~/Library/Application\ Support/OpenSSH_GUI ~/.config/OpenSSH_GUI -type f 2>/dev/null
cat /tmp/t/sshd.log
