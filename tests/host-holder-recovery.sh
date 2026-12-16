#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
MODE=docker NET=martlet-host-net SERVICE=martlet-host-gateway IMAGE=martlet-host:test
HOLD_READY="Network holder ready." CONF=unused GW_CONF_DIR=unused
source deploy/host/lib/service.sh
source deploy/host/lib/docker.sh
note() { echo "$*"; }
sleep() { :; }
lock_patience() { echo 0; }
docker() {
  case "$*" in
    run*) echo "bind: address already in use" >&2; return 125 ;;
    "container inspect -f {{.Id}} $NET") echo new ;;
    "container inspect -f {{.Config.Image}} $NET") echo "$IMAGE" ;;
    "container inspect -f {{.HostConfig.NetworkMode}} $SERVICE") echo "container:$attached" ;;
    "logs "*) echo "$HOLD_READY" ;;
    "rm -f $NET") return 0 ;;
    *) return 1 ;;
  esac
}

# follow_home invokes ensure_holder in a conditional, which disables Bash errexit.
if output=$(ensure_holder 192.168.1.2 9743 0 999 2>&1); then
  echo "Reported success for a busy port: $output" >&2
  exit 1
fi
[[ $output == *9743* && $output == *"already in use"* && $output != *"is published"* ]]

stat() { echo 999; }
calls=0
start_home_engine() { calls=$((calls+1)); }
holder_engines() { printf '%s' "${busy:-}"; }
attached=old
busy=setup
recover_holder
[[ $calls == 0 ]]
busy=""
recover_holder
[[ $calls == 1 ]]
attached=new
recover_holder
[[ $calls == 1 ]]
holder_binding() { echo 192.168.1.1:9743; }
ip() { :; }
home_address() { echo "$address"; }
ensure_holder() { echo "moved to $1"; }
address=192.168.1.2
follow_home
[[ $pending_home == "$address" && $calls == 1 ]]
address=192.168.1.1
follow_home
[[ -z $pending_home ]]
address=192.168.1.2
follow_home
[[ $(follow_home) == *"moved to $address"* ]]
echo "Holder recovery passed."
