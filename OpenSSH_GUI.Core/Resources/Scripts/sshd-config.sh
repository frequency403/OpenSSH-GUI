# Runs with root rights. All data comes from the standard input, nothing is inserted into this text.
# It must not contain an apostrophe, because the shell of the server receives it as one quoted argument.
umask 077
PATH=/usr/sbin:/sbin:/usr/bin:/bin:/usr/local/sbin:/usr/local/bin
LC_ALL=C
export PATH LC_ALL
# Skips the password if sudo did not need it.
while IFS= read -r line && [ "$line" != BEGIN ]; do :; done
IFS= read -r operation
IFS= read -r main
sshd=$(command -v sshd) || exit 103
[ -e "$main" ] || exit 104

quote=$(printf "\042")

encode() { base64 | tr -d "[:space:]"; }
decode() { printf %s "$1" | base64 -d; }
field() { printf %s "$1" | encode; }
backup() { printf %s "${1%/*}/.${1##*/}.openssh-gui.bak"; }
temporary() { printf %s "${1%/*}/.${1##*/}.openssh-gui.new"; }
effective() { "$sshd" -T -f "$main" 2>/dev/null || "$sshd" -G -f "$main" 2>/dev/null; }

files() {
  printf "%s\n" "$main"
  while read -r keyword patterns; do
    case $keyword in
      [Ii][Nn][Cc][Ll][Uu][Dd][Ee])
        set -f
        for pattern in $patterns; do
          pattern=${pattern#"$quote"}
          pattern=${pattern%"$quote"}
          case $pattern in /*) ;; *) pattern="${main%/*}/$pattern" ;; esac
          set +f
          ( IFS=; for file in $pattern; do [ -f "$file" ] && printf "%s\n" "$file"; done )
          set -f
        done
        set +f ;;
    esac
  done < "$main"
}

is_sshd() {
  case $1 in ""|*[!0-9]*) return 1 ;; esac
  case $(ps -p "$1" -o comm= 2>/dev/null) in *sshd*) return 0 ;; esac
  return 1
}

# The unit is only used for the configuration that it belongs to.
unit() {
  [ "$main" = /etc/ssh/sshd_config ] || return 1
  for name in sshd ssh; do
    systemctl is-active --quiet "$name.service" 2>/dev/null && { printf %s "$name.service"; return 0; }
  done
  return 1
}

# systemd can open the port in place of sshd.
socket() {
  [ "$main" = /etc/ssh/sshd_config ] || return 1
  for name in ssh sshd; do
    systemctl is-active --quiet "$name.socket" 2>/dev/null && { printf %s "$name.socket"; return 0; }
  done
  return 1
}

listen() { systemctl show -p Listen "$socket"; }

reload() {
  if [ -n "$socket" ]; then
    # Ubuntu creates the addresses of the socket from the ports in the configuration. Other systems keep them.
    before=$(listen)
    systemctl daemon-reload || return 1
    if [ "$before" != "$(listen)" ] || ! systemctl is-active --quiet "$socket"; then
      # Several attempts in a row reach the start limit of systemd.
      systemctl reset-failed "$socket" 2>/dev/null
      systemctl restart "$socket" || return 1
      sleep 1
      return 0
    fi
    # The next connection starts sshd with the new configuration.
    unit >/dev/null || return 0
  fi
  if name=$(unit); then
    systemctl reload "$name" || return 1
    # sshd ends after the reload if it cannot open its port.
    sleep 1
    systemctl is-active --quiet "$name"
    return
  elif [ -n "$pidfile" ] && [ -f "$pidfile" ] && IFS= read -r pid < "$pidfile" && is_sshd "$pid"; then
    kill -HUP "$pid" || return 1
  elif [ "$(uname -s)" = Darwin ]; then
    # launchd starts sshd for every connection.
    return 0
  else
    return 1
  fi
  # The signal is asynchronous. The old process must not answer the login test.
  sleep 1
}

# The unit fails if sshd cannot open its port. Then a reload is not enough.
start() {
  systemctl reset-failed "$1" 2>/dev/null
  systemctl start "$1" 2>/dev/null
}

restore() {
  for file in "$@"; do
    cp -p "$(backup "$file")" "$(temporary "$file")" && mv -f "$(temporary "$file")" "$file"
  done
}

read_pidfile() {
  effective | while read -r keyword value; do
    if [ "$keyword" = pidfile ]; then printf %s "$value"; fi
  done
}

socket=$(socket)
service=$(unit)

case $operation in
  read)
    list=$(files)
    printf "%s\n" "$list" | while IFS= read -r file; do
      [ -r "$file" ] || exit 108
      printf "file %s %s\n" "$(field "$file")" "$(encode < "$file")"
    done || exit 108
    printf "effective %s\n" "$(effective | encode)"
    ;;
  apply)
    IFS= read -r reloading
    pidfile=$(read_pidfile)
    before=$("$sshd" -t -f "$main" 2>&1)
    broken=$?
    set --
    # The colon keeps an empty file apart from a missing field.
    while read -r path old new && [ "$path" != END ]; do
      file=$(decode "$path")
      # The target of a symbolic link is replaced, the link stays.
      file=$(readlink -f "$file" 2>/dev/null || printf %s "$file")
      if [ "$(encode < "$file")" != "${old#:}" ]; then rm -f "$(temporary "$file")"; exit 105; fi
      set -- "$@" "$file"
      cp -p "$file" "$(backup "$file")" && cp -p "$file" "$(temporary "$file")" && decode "${new#:}" > "$(temporary "$file")" || exit 109
    done
    [ "$path" = END ] || exit 109
    for file in "$@"; do
      mv -f "$(temporary "$file")" "$file" || { restore "$@"; exit 109; }
    done
    if ! after=$("$sshd" -t -f "$main" 2>&1); then
      # Without a running service, sshd can complain about more than the configuration.
      if [ "$broken" -eq 0 ] || [ "$before" != "$after" ] || ! "$sshd" -G -f "$main" >/dev/null 2>&1; then
        restore "$@"
        printf "%s\n" "$after" >&2
        exit 106
      fi
    fi
    if ! message=$(reload 2>&1) && [ -n "$reloading$service$socket" ]; then
      restore "$@"
      reload >/dev/null 2>&1 || { [ -n "$service" ] && start "$service"; }
      printf "%s\n" "$message" >&2
      exit 107
    fi
    printf "effective %s\n" "$(effective | encode)"
    ;;
  restore)
    set --
    while read -r path && [ "$path" != END ]; do
      file=$(decode "$path")
      set -- "$@" "$(readlink -f "$file" 2>/dev/null || printf %s "$file")"
    done
    changed=$(read_pidfile)
    restore "$@"
    pidfile=$(read_pidfile)
    # A changed PidFile line: the running process still uses the changed path.
    [ -f "$pidfile" ] || pidfile=$changed
    if ! reload 2>/dev/null; then
      # sshd ends if it cannot open its port, so it has to be started again.
      if [ "$main" = /etc/ssh/sshd_config ] && command -v systemctl >/dev/null; then
        for name in sshd.service ssh.service; do
          start "$name" && exit 0
        done
      fi
      ( umask 022; "$sshd" -f "$main" ) || exit 107
    fi
    ;;
  *) exit 109 ;;
esac
exit 0
