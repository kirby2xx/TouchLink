#!/bin/bash
# start host in wine, print admin token
cd "$(dirname "$0")"; pkill -f 'TouchLink.exe --headless' ; sleep 1; rm -rf /tmp/tldata
(setsid ./run-host.sh /tmp/tlw /tmp/tldata > /tmp/host.log 2>&1 &); for i in $(seq 40); do grep -aq ADMIN /tmp/host.log && break; sleep 0.5; done; grep -a ADMIN /tmp/host.log | tr -d '\r' | sed 's/.*k=//'
