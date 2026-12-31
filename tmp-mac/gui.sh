#!/bin/bash
# one-off check, never part of main
mkdir -p shots; swiftc -O tmp-mac/ui.swift -o /tmp/ui 2>&1 | grep error
sw_vers; uname -m
open "artifacts/$1/OpenSSH GUI.app"; /tmp/ui wait 'OpenSSH GUI*' 40; sleep 4; /tmp/ui prompt; sleep 2
/tmp/ui menubar | tee shots/menubar.txt; sleep 2; screencapture -x shots/menu.png
/tmp/ui about; sleep 15; /tmp/ui front; screencapture -x shots/about.png; open "artifacts/$1/OpenSSH GUI.app"; sleep 3; /tmp/ui front; /tmp/ui key 12 c; sleep 4; pgrep -l OpenSSH_GUI && echo 'FAIL still running after Cmd+Q' || echo 'PASS Cmd+Q'
grep -q "AXMenuBarItem 'OpenSSH GUI'" shots/menubar.txt && ! grep -q 'Avalonia' shots/menubar.txt && echo 'PASS name' || { echo 'FAIL name'; exit 1; }
