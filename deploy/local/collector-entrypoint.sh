#!/bin/sh
set -eu

CONFIG_DIR=/etc/otelcol/dynamic
CONFIG_FILE="$CONFIG_DIR/config.yaml"
BOOTSTRAP_FILE=/etc/otelcol/bootstrap.yaml

mkdir -p "$CONFIG_DIR" /var/lib/otelcol/queue /var/lib/otelcol/quarantine
if [ ! -s "$CONFIG_FILE" ]; then
  cp "$BOOTSTRAP_FILE" "$CONFIG_FILE"
fi

while true; do
  checksum=$(cksum "$CONFIG_FILE")
  /otelcol-contrib --config="$CONFIG_FILE" &
  collector_pid=$!
  reload=0

  while kill -0 "$collector_pid" 2>/dev/null; do
    sleep 2
    current=$(cksum "$CONFIG_FILE")
    if [ "$current" != "$checksum" ]; then
      reload=1
      kill -TERM "$collector_pid" 2>/dev/null || true
      break
    fi
  done

  wait "$collector_pid" || exit_code=$?
  exit_code=${exit_code:-0}
  if [ "$reload" -eq 1 ]; then
    echo "Collector config changed; restarting."
    continue
  fi

  echo "Collector exited with status $exit_code; restarting in 5 seconds."
  sleep 5
done
