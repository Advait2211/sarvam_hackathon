#!/bin/zsh
# Downloads the body-tracking models (Google's MediaPipe BlazePose, Apache-2.0, as converted by Unity) once after cloning.
set -e
cd "$(dirname "$0")/.."
BASE=https://huggingface.co/unity/inference-engine-blaze-pose/resolve/main
mkdir -p Assets/Resources/Models
for f in models/pose_detection.onnx models/pose_landmarks_detector_lite.onnx models/pose_landmarks_detector_full.onnx data/anchors.csv; do
  out=Assets/Resources/Models/${f:t}
  if [ -s "$out" ]; then echo "have $out"; continue; fi
  curl -fL --retry 3 -o "$out.part" "$BASE/$f" && mv "$out.part" "$out"
done
