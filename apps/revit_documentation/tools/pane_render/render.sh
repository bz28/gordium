#!/bin/sh
# render.sh <script.json> <out dir> [python.exe]: builds if anything changed, then draws
# with the Python given, else $GORDIUM_PYTHON, else the repo's .venv
here=$(cd "$(dirname "$0")" && pwd)
dotnet build "$here/PaneRender.csproj" -c Release -v q -nologo | grep -E "error|warning CS" | sort -u
"$LOCALAPPDATA/GordiumDocs/build/render/GordiumDocs.exe" "$1" "$2" "$(cygpath -w "$here/../../../..")" ${3:+"$3"}
