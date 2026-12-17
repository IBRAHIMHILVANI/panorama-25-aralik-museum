#!/bin/bash
# Downloads and extracts the binary Unity asset packs for Panorama 25 Aralik Museum (v1.0.0)
# — base hall meshes, PBR surfaces, exhibits & characters (v0.2.0) plus the v1.0.0 exterior
# district meshes, updated route/textures, story portraits, cinema clips, and Turkish voiceovers —
# so the full project opens cleanly in Unity 6 (6000.3.28f1) without Git LFS quota limits.
set -euo pipefail

REPO="IBRAHIMHILVANI/panorama-25-aralik-museum"
BASE_TAG="${ANTEP_BASE_TAG:-v0.2.0}"
FINAL_TAG="${ANTEP_ASSET_TAG:-v1.0.0}"
ROOT="$(cd -- "$(dirname "$0")/../.." && pwd)"

mkdir -p "$ROOT/tmp/asset-packs"

fetch_pack() {
  local tag="$1"
  local pack="$2"
  local dest="$ROOT/tmp/asset-packs/$pack"
  local url="https://github.com/$REPO/releases/download/$tag/$pack"
  echo "  -> Downloading $pack ($tag)"
  if command -v gh >/dev/null 2>&1 && gh auth status >/dev/null 2>&1; then
    gh release download "$tag" --repo "$REPO" --pattern "$pack" --dir "$ROOT/tmp/asset-packs" --clobber
  else
    curl -fL --retry 3 -o "$dest" "$url"
  fi
  echo "  -> Extracting $pack into unity/"
  unzip -oq "$dest" -d "$ROOT"
}

echo "Fetching Unity binary asset packs from $REPO..."
fetch_pack "$BASE_TAG"  "Unity_AssetPack_Meshes_and_Characters_v0.2.0.zip"
fetch_pack "$BASE_TAG"  "Unity_AssetPack_Exhibits_and_Surfaces_v0.2.0.zip"
fetch_pack "$FINAL_TAG" "Unity_AssetPack_Exterior_and_Story_v1.0.0.zip"

echo "Done. Open '$ROOT/unity' in Unity 6000.3.28f1 (URP) and open Assets/Scenes/Campaign/Memory.unity."
