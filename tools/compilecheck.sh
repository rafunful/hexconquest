#!/bin/bash
# Fast C# compile-check for HexConquest WITHOUT launching the Unity editor.
# Uses Unity's bundled Roslyn (mono csc) + the reference DLLs from the generated
# .csproj files. Compiles the GAME assembly (Assets/**/*.cs minus Editor dirs) and the
# EDITOR assembly (Assets/**/Editor/**/*.cs) SEPARATELY, each with its own reference set —
# matching how Unity splits Assembly-CSharp vs Assembly-CSharp-Editor, and avoiding the
# duplicate-facade CS1703 errors you get if you union both ref sets. Globs sources fresh so
# brand-new files are checked even before Unity regenerates the csproj. Runs in ~1-2s.
# Ground-truth remains a full Unity headless compile; this is the fast inner-loop check.
#
# Usage: tools/compilecheck.sh   -> prints CS errors, exits non-zero on any error.
set -u
PROJ="/Users/nikusha/hexconquestNika"
U="/Applications/Unity/Hub/Editor/6000.0.72f1/Unity.app/Contents"
MONO="$U/MonoBleedingEdge/bin/mono"
CSC="$U/MonoBleedingEdge/lib/mono/4.5/csc.exe"
DEFINES="UNITY_2023_1_OR_NEWER;UNITY_6000_0_OR_NEWER;UNITY_EDITOR;UNITY_STANDALONE_OSX;UNITY_STANDALONE"
cd "$PROJ" || exit 3

refs_of () { grep -hoE "<HintPath>[^<]+</HintPath>" "$1" 2>/dev/null | sed -E 's:</?HintPath>::g' | sort -u; }

compile () { # $1=label $2=csproj $3=out.dll $4=sources(newline) $5=extra-ref(optional)
  local label="$1" csproj="$2" out="$3" srcs="$4" extra="${5:-}" rsp="/tmp/hxc_${1}.rsp"
  {
    echo "-target:library"; echo "-nologo"; echo "-nostdlib+"; echo "-langversion:9.0"
    echo "-define:$DEFINES"; echo "-out:$out"
    [ -n "$extra" ] && echo "-r:\"$extra\""
    while IFS= read -r r; do [ -n "$r" ] && echo "-r:\"$r\""; done <<< "$(refs_of "$csproj")"
    while IFS= read -r s; do [ -n "$s" ] && echo "\"$s\""; done <<< "$srcs"
  } > "$rsp"
  local n; n=$(grep -c '\.cs"$' "$rsp")
  local errs; errs=$("$MONO" "$CSC" "@$rsp" 2>&1 | grep -E "error CS[0-9]{4}")
  local ne; ne=$(printf '%s\n' "$errs" | grep -cE "error CS[0-9]{4}")
  echo "── $label: $n sources, $ne error(s)"
  [ "$ne" -gt 0 ] && printf '%s\n' "$errs" | head -40
  return "$ne"
}

game_srcs=$(find Assets -name '*.cs' -not -path '*/Editor/*' 2>/dev/null)
edit_srcs=$(find Assets -path '*/Editor/*' -name '*.cs' 2>/dev/null)

compile game Assembly-CSharp.csproj /tmp/hxc_game.dll "$game_srcs"; g=$?
compile editor Assembly-CSharp-Editor.csproj /tmp/hxc_editor.dll "$edit_srcs" /tmp/hxc_game.dll; e=$?

tot=$((g + e))
echo "════ compilecheck: $tot total error(s) (game=$g editor=$e)"
[ "$tot" -eq 0 ]
