#!/usr/bin/env bash
# Build JetCurveGrapher.dll against a KSP install's own assemblies and (optionally) deploy it.
#
#   ./build.sh                 release build -> build/ and the GameData/JetCurveGrapher package
#   DEV=1 ./build.sh           also compiles the KSP Agent Bridge extension (src/DevBridge.cs)
#   DEPLOY=1 ./build.sh        copy the DLL into $KSP_DIR/GameData/JetCurveGrapher/Plugins
#   KSP_DIR=/path ./build.sh   the KSP install to build against (default: the path in .ksp_dir,
#                              a one-line local file that git ignores)
#
# A DEV build is for the dev instance only: never ship it (the package under GameData/ is
# only refreshed by release builds).
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
KSP="${KSP_DIR:-}"
if [[ -z "$KSP" && -f "$ROOT/.ksp_dir" ]]; then KSP="$(head -n1 "$ROOT/.ksp_dir")"; fi
if [[ -z "$KSP" ]]; then
    echo "error: set KSP_DIR to your KSP install (or put its path in .ksp_dir)" >&2
    exit 1
fi
MANAGED="$KSP/KSP_x64_Data/Managed"
OUT="$ROOT/build"
PKG="$ROOT/GameData/JetCurveGrapher"

if [[ ! -f "$MANAGED/Assembly-CSharp.dll" ]]; then
    echo "error: no KSP assemblies at $MANAGED (set KSP_DIR)" >&2
    exit 1
fi
mkdir -p "$OUT" "$PKG/Plugins"

refs=(mscorlib System System.Core Assembly-CSharp Assembly-CSharp-firstpass
      UnityEngine UnityEngine.CoreModule UnityEngine.UI UnityEngine.UIModule
      UnityEngine.TextRenderingModule UnityEngine.InputLegacyModule UnityEngine.IMGUIModule)
args=()
for r in "${refs[@]}"; do args+=("-r:$MANAGED/$r.dll"); done

defs=()
[[ -n "${DEV:-}" ]] && defs+=("-define:JCG_AGENT_BRIDGE")

csc -nologo -nostdlib -noconfig -target:library -optimize+ -debug:portable -langversion:7.3 \
    -warnaserror- -nowarn:1701,1702 "${defs[@]}" \
    -out:"$OUT/JetCurveGrapher.dll" "${args[@]}" "$ROOT"/src/*.cs
echo "Built $OUT/JetCurveGrapher.dll${DEV:+ (dev: agent bridge extension included)}"

if [[ -z "${DEV:-}" ]]; then
    cp "$OUT/JetCurveGrapher.dll" "$PKG/Plugins/JetCurveGrapher.dll"
    echo "Packaged $PKG/Plugins/JetCurveGrapher.dll"
fi

if [[ -n "${DEPLOY:-}" ]]; then
    DST="$KSP/GameData/JetCurveGrapher/Plugins"
    mkdir -p "$DST"
    # Copy then rename: Mono memory-maps loaded DLLs, so overwriting one in place while KSP
    # runs corrupts it ("Method has zero rva"). The new DLL is live after a restart.
    for f in JetCurveGrapher.dll JetCurveGrapher.pdb; do
        [[ -f "$OUT/$f" ]] || continue
        cp "$OUT/$f" "$DST/.$f.tmp"
        mv -f "$DST/.$f.tmp" "$DST/$f"
    done
    echo "Deployed to $DST"
    if pgrep -f '[K]SP_x64\.exe' > /dev/null 2>&1; then
        echo "Note: KSP is running; restart it to load the new build."
    fi
fi
