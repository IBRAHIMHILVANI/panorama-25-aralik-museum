#!/bin/bash
# Downloads and extracts the binary Unity asset packs for Release v0.2.0
# (baked hall meshes, PBR surface packs, exhibit photography, and animated characters)
# so the project opens cleanly in Unity 6 (6000.3.28f1) without Git LFS quota limits.
set -euo pipefail

REPO="IBRAHIMHILVANI/panorama-25-aralik-museum"
TAG="${ANTEP_ASSET_TAG:-v0.2.0}"
ROOT="$(cd -- "$(dirname "$0")/../.." && pwd)"
PACKS=(
  "Unity_AssetPack_Meshes_and_Characters_v0.2.0.zip"
  "Unity_AssetPack_Exhibits_and_Surfaces_v0.2.0.zip"
)

mkdir -p "$ROOT/tmp/asset-packs"
echo "Fetching Unity binary asset packs from GitHub Release $TAG ($REPO)..."

for pack in "${PACKS[@]}"; do
  dest="$ROOT/tmp/asset-packs/$pack"
  url="https://github.com/$REPO/releases/download/$TAG/$pack"
  echo "  -> Downloading $pack"
  if command -v gh >/dev/null 2>&1 && gh auth status >/dev/null 2>&1; then
    gh release download "$TAG" --repo "$REPO" --pattern "$pack" --dir "$ROOT/tmp/asset-packs" --clobber
  else
    curl -fL --retry 3 -o "$dest" "$url"
  fi
  echo "  -> Extracting $pack into unity/"
  unzip -oq "$dest" -d "$ROOT"
done

echo "Done. Open '$ROOT/unity' in Unity 6000.3.28f1 (URP) and open Assets/Scenes/Campaign/Memory.unity."
