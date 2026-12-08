#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export AVALONIA_TELEMETRY_OPTOUT=1
export DOTNET_CLI_HOME="${DOTNET_CLI_HOME:-$PWD/artifacts/dotnet-home}"
# Optional project-local prerequisites for minimal Ubuntu/WSL images.
for library_dir in "$PWD"/artifacts/linux-deps/root/usr/lib/*; do
  if [[ -d "$library_dir" ]]; then export LD_LIBRARY_PATH="$library_dir${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"; fi
done
case "${1:-run}" in
  setup-linux)
    mkdir -p artifacts/linux-deps/debs artifacts/linux-deps/root
    (cd artifacts/linux-deps/debs && apt-get download libice6 libsm6)
    for package in artifacts/linux-deps/debs/*.deb; do dpkg-deb -x "$package" artifacts/linux-deps/root; done
    echo 'Linux GUI prerequisites extracted under artifacts/linux-deps. No system packages installed.'
    ;;
  check)
    dotnet restore MozzCatSlideshow.sln
    dotnet test MozzCatSlideshow.sln --no-restore -m:1 -p:UseSharedCompilation=false
    ;;
  run)
    shift || true
    dotnet run --project src/Slideshow.Desktop -- "$@"
    ;;
  *) echo 'Usage: scripts/dev.sh [setup-linux | check | run [application arguments]]' >&2; exit 2 ;;
esac
