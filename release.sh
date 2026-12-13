#!/usr/bin/env bash
# Make a release zip locally (it uploads nothing): a fresh release build (never a DEV one), checked for dev-only code, packed as
#
#   release/JetCurveGrapher-<version>.zip
#     GameData/JetCurveGrapher/Plugins/JetCurveGrapher.dll
#     GameData/JetCurveGrapher/LICENSE
#     GameData/JetCurveGrapher/README.md
#
# The version comes from AssemblyVersion in src/AssemblyInfo.cs. KSP_DIR as for build.sh.
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
VERSION="$(sed -n 's/.*AssemblyVersion("\([0-9]*\.[0-9]*\.[0-9]*\).*/\1/p' "$ROOT/src/AssemblyInfo.cs")"
[[ -n "$VERSION" ]] || { echo "error: no AssemblyVersion in src/AssemblyInfo.cs" >&2; exit 1; }

env -u DEV -u DEPLOY "$ROOT/build.sh"
DLL="$ROOT/GameData/JetCurveGrapher/Plugins/JetCurveGrapher.dll"
if grep -qa -e "AgentBridge" -e "DebugPointer" "$DLL"; then
    echo "error: $DLL contains dev-only code (a DEV build?)" >&2
    exit 1
fi

ZIP="$ROOT/release/JetCurveGrapher-$VERSION.zip"
mkdir -p "$ROOT/release"
rm -f "$ZIP"
python3 - "$ZIP" "$DLL" "$ROOT/LICENSE" "$ROOT/README.md" <<'EOF'
import sys, zipfile
zip_path, dll, lic, readme = sys.argv[1:]
with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
    z.write(dll, "GameData/JetCurveGrapher/Plugins/JetCurveGrapher.dll")
    z.write(lic, "GameData/JetCurveGrapher/LICENSE")
    z.write(readme, "GameData/JetCurveGrapher/README.md")
EOF
echo "Wrote $ZIP (local file only; nothing is uploaded)"
