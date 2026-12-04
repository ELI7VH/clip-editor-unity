#!/bin/sh
# Compiles Editor/Wav.cs + Tests/Editor/WavChecks.cs with Unity's own Roslyn and runs them on Unity's .NET runtime.
# UNITY defaults to the 6000.3.28f1 editor's Data folder.
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$HERE/../.."
UNITY="${UNITY:-/c/Program Files/Unity/Hub/Editor/6000.3.28f1/Editor/Data}"
DOTNET="$UNITY/NetCoreRuntime/dotnet.exe"
FX="$(ls -d "$UNITY"/NetCoreRuntime/shared/Microsoft.NETCore.App/* | head -1)"
FXV="$(basename "$FX")"
OUT="$HERE/bin"
mkdir -p "$OUT"
m() { cygpath -m "$1" 2>/dev/null || echo "$1"; }
RSP="$OUT/csc.rsp"
{
  echo "-nologo -nostdlib -langversion:9 -nullable:disable"
  for r in System.Runtime System.Private.CoreLib System.Console System.Collections System.Linq System.Runtime.Extensions; do
    [ -f "$FX/$r.dll" ] && echo "\"-r:$(m "$FX/$r.dll")\""
  done
  echo "\"-out:$(m "$OUT/wavtest.dll")\""
  for f in "$ROOT/Editor/Wav.cs" "$ROOT/Editor/Spectrogram.cs" "$ROOT/Tests/Editor/WavChecks.cs" "$HERE/Program.cs"; do echo "\"$(m "$f")\""; done
} > "$RSP"
"$DOTNET" "$(m "$UNITY/DotNetSdkRoslyn/csc.dll")" "@$(m "$RSP")"
cat > "$OUT/wavtest.runtimeconfig.json" <<JSON
{ "runtimeOptions": { "tfm": "net6.0", "framework": { "name": "Microsoft.NETCore.App", "version": "$FXV" } } }
JSON
"$DOTNET" "$(m "$OUT/wavtest.dll")"
