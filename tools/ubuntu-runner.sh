#!/usr/bin/env bash
# Run under a dedicated unprivileged user. --configure reads a temporary token from stdin.
set -euo pipefail
umask 077
[[ "$(uname -sm)" == "Linux x86_64" && "$EUID" != 0 ]] || { echo 'Use a non-root account on Linux x64.' >&2; exit 1; }
for cmd in curl tar git sha256sum; do command -v "$cmd" >/dev/null || { echo "Missing $cmd" >&2; exit 1; }; done
repo=arifdemirel/Evil-Overlord
version=2.339.1
archive="actions-runner-linux-x64-$version.tar.gz"
expected=54f810059f43463d2caf9d57fec2fc04fab8f57fd207c6d77be57ff7f07ba11f
folder="$HOME/evil-pet-runner"
mkdir -p "$folder"
cd "$folder"
if [[ -f .runner ]]; then
    echo 'A runner is already configured here. Use ./run.sh to start it.'
    exit 0
fi
if [[ ${1:-} == --configure ]]; then
    IFS= read -r registration
    registration=${registration%$'\r'}
    [[ -n $registration ]] || { echo 'Registration token missing.' >&2; exit 1; }
elif (( $# )); then
    echo 'Expected no arguments or --configure.' >&2
    exit 2
fi
curl --proto '=https' --proto-redir '=https' -fLsS --retry 3 -o "$archive" "https://github.com/actions/runner/releases/download/v$version/$archive"
printf '%s  %s\n' "$expected" "$archive" | sha256sum --check -
tar xzf "$archive"
args=(--url "https://github.com/$repo" --name evil-pet-ubuntu --labels evil-pet --work _work)
if [[ ${1:-} == --configure ]]; then
    ACTIONS_RUNNER_INPUT_TOKEN="$registration" ./config.sh --unattended "${args[@]}" </dev/null
    exit 0
fi
echo "Open https://github.com/$repo/settings/actions/runners/new and select Linux x64."
echo 'Paste only the temporary registration token when prompted. Never use a personal access token here.'
./config.sh "${args[@]}"
echo 'Runner registered. Press Ctrl+C to stop. You can later use ./svc.sh to run as a service.'
exec ./run.sh
