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
u click "Provide Password"; w; u type geheim; sleep 1; u key 36; w 3
u click 'Export private key'; w 3; u click SubmitButton AXButton; w 1; pbpaste > /tmp/t/exp; chmod 600 /tmp/t/exp; end
wc -c /tmp/t/exp $S/id_ed25519; od -c /tmp/t/exp | tail -3; od -c $S/id_ed25519 | tail -3; diff <(tr -d '\r\n' < /tmp/t/exp) <(tr -d '\r\n' < $S/id_ed25519) > /dev/null && echo 'same apart from line ends'
ok 'exported key has the same public key' '[ "$(ssh-keygen -y -f /tmp/t/exp | cut -d" " -f1,2)" = "$(cut -d" " -f1,2 $S/id_ed25519.pub)" ]'
echo '## connect through the jump host'
menu ConnectionButton Connect; u click SelectConnectionFromConfig; w; shot hosts; u key 125; w 1; u key 36; w 3; shot tofu-1; u click PART_YesButton; w 4; shot tofu-2; u click PART_YesButton; w 5; shot connected; u texts | tr ';' '\n' | grep -i status; ok 'connected' "u texts | grep -q 'Status: success'"; u click SubmitButton AXButton; w; u close
grep -E 'Accepted|direct-tcpip|error' /tmp/t/sshd.log | tail -5; cut -c1-40 $S/known_hosts
echo '## upload'
sleep 2; shot before-upload; for i in 1 2; do u click 'Upload the public key*' AXButton 1; w 3; shot upload-try-$i; u wins | grep -q 'Upload public key' && break; done
u dump > shots/upload.txt; u click PART_YesButton; w 5; shot uploaded; u texts | tr ';' '\n' | grep -i login; wc -l $S/authorized_keys
find "$A" -name '*.log' -exec cat {} +
exit 0
