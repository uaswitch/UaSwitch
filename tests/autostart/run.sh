#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
REPO_ROOT=$(cd "$SCRIPT_DIR/../.." && pwd)

if [[ -z "${REFS:-}" ]]; then
  REFS=${NET48_REFS:-/usr/lib/mono/4.8-api}
fi
if [[ ! -f "$REFS/mscorlib.dll" ]]; then
  echo "Missing .NET Framework 4.8 reference assemblies at: $REFS" >&2
  echo "Set REFS or NET48_REFS to the reference assembly directory." >&2
  exit 2
fi

DOTNET_PATH=$(command -v dotnet || true)
if [[ -z "$DOTNET_PATH" ]]; then
  echo ".NET SDK is required (Roslyn csc.dll)." >&2
  exit 2
fi
DOTNET_DIR=$(dirname "$(readlink -f "$DOTNET_PATH")")
CSC=$(find "$DOTNET_DIR/sdk" -path '*/Roslyn/bincore/csc.dll' -type f | sort -V | tail -n 1)
if [[ -z "$CSC" ]]; then
  echo "Roslyn csc.dll was not found under the .NET SDK." >&2
  exit 2
fi

BUILD_DIR=$(mktemp -d "${TMPDIR:-/tmp}/uaswitch-autostart-tests.XXXXXX")
OUTPUT="$BUILD_DIR/AutostartTests.exe"
SOURCES=()
while IFS= read -r -d '' source; do
  SOURCES+=("$source")
done < <(find "$REPO_ROOT/src" -maxdepth 1 -type f -name '*.cs' ! -name 'Program.cs' -print0 | sort -z)

dotnet "$CSC" -nologo -noconfig -nostdlib+ -target:exe -langversion:latest -nullable:enable \
  -optimize+ \
  "-out:$OUTPUT" \
  "-r:$REFS/mscorlib.dll" \
  "-r:$REFS/System.dll" \
  "-r:$REFS/System.Core.dll" \
  "-r:$REFS/System.Drawing.dll" \
  "-r:$REFS/System.Windows.Forms.dll" \
  "-r:$REFS/Accessibility.dll" \
  "-r:$REFS/Facades/System.Runtime.dll" \
  "-r:$REFS/Facades/System.ValueTuple.dll" \
  "${SOURCES[@]}" "$SCRIPT_DIR/AutostartTests.cs"

echo "Test executable: $OUTPUT"
case "$(uname -s)" in
  MINGW*|MSYS*|CYGWIN*) "$OUTPUT" ;;
  *) mono "$OUTPUT" ;;
esac
