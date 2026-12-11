"""Local camera inference for Unity. stdout is a JSON-lines status/preview stream."""
import argparse
import base64
from collections import deque
import json
from pathlib import Path
import socket
import sys
import threading
import time

import cv2
import joblib
import mediapipe as mp
import numpy as np

IDS = {"palm": 0, "fist": 1, "one": 2, "two": 3, "thumb": 4}


def emit(**message):
    print(json.dumps(message, separators=(",", ":")), flush=True)


def normalize_landmarks(raw):
    points = raw.reshape(-1, 21, 3).copy()
    points -= points[:, 0:1, :]
    scale = np.maximum(np.linalg.norm(points[:, 9, :2], axis=1), 1e-6)
    return points / scale[:, None, None]


def extract_geometry_features(points):
    features = []
    for a, b, c in [(1,2,3),(2,3,4),(0,1,2),(0,5,6),(5,6,7),(6,7,8),
                    (0,9,10),(9,10,11),(10,11,12),(0,13,14),(13,14,15),
                    (14,15,16),(0,17,18),(17,18,19),(18,19,20)]:
        v1, v2 = points[:, a] - points[:, b], points[:, c] - points[:, b]
        denominator = np.maximum(np.linalg.norm(v1, axis=1) * np.linalg.norm(v2, axis=1), 1e-8)
        features.append(np.clip(np.sum(v1 * v2, axis=1) / denominator, -1, 1))
    for tip, root in [(4,2),(8,5),(12,9),(16,13),(20,17)]:
        for base in (root, 0, 9):
            features.append(np.linalg.norm(points[:, tip] - points[:, base], axis=1))
    for a, b in [(4,8),(4,12),(4,5),(4,9),(8,12),(12,16),(16,20),(5,17),(4,20)]:
        features.append(np.linalg.norm(points[:, a] - points[:, b], axis=1))
    return np.column_stack(features)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=5005)
    parser.add_argument("--threshold", type=float, default=0.75)
    parser.add_argument("--self-check", action="store_true")
    args = parser.parse_args()
    root = Path(__file__).resolve().parent
    stop = threading.Event()
    frame_ready = threading.Event()
    frame_lock = threading.Lock()
    latest_frame = [None]
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)

    def send(gesture=0, confidence=0.0):
        sock.sendto(json.dumps({"gesture": int(gesture), "confidence": float(confidence)}).encode(),
                    ("127.0.0.1", args.port))

    def watch_owner():
        # EOF also stops inference if the Unity process exits unexpectedly.
        try:
            for line in sys.stdin:
                if line.strip() == "stop":
                    break
                try:
                    packet = json.loads(line)
                    if "frame" in packet:
                        with frame_lock:
                            latest_frame[0] = packet
                        frame_ready.set()
                except (ValueError, TypeError):
                    continue
        finally:
            stop.set()

    try:
        emit(state="loading", message="Loading gesture recognition...")
        artifact = joblib.load(root / "trained_models" / "gesture_model_improved.pkl")
        model = artifact["model"]
        if artifact.get("feature_type") != "geometry_39" or model.n_features_in_ != 39:
            raise ValueError("The gesture model does not contain the expected 39 geometry features.")
        options = mp.tasks.vision.HandLandmarkerOptions(
            base_options=mp.tasks.BaseOptions(model_asset_path=str(root / "models" / "hand_landmarker.task")),
            running_mode=mp.tasks.vision.RunningMode.VIDEO, num_hands=1,
            min_hand_detection_confidence=0.5, min_tracking_confidence=0.5)
        emit(state="tracking", message="Starting hand tracking...")
        with mp.tasks.vision.HandLandmarker.create_from_options(options) as landmarker:
            if args.self_check:
                image = mp.Image(image_format=mp.ImageFormat.SRGB, data=np.zeros((240, 320, 3), dtype=np.uint8))
                landmarker.detect_for_video(image, 0)
                features = extract_geometry_features(normalize_landmarks(np.zeros((1, 63))))
                model.predict_proba(features)
                emit(state="checked", features=int(features.shape[1]), classes=list(model.classes_))
                return 0

            threading.Thread(target=watch_owner, daemon=True).start()
            history = deque(maxlen=5)
            started = time.monotonic()
            last_timestamp = -1
            last_send = 0.0
            last_id = None
            last_preview = 0.0
            emit(state="ready")

            while not stop.is_set():
                if not frame_ready.wait(0.1):
                    continue
                with frame_lock:
                    packet = latest_frame[0]
                    latest_frame[0] = None
                    frame_ready.clear()
                if packet is None:
                    continue
                frame = cv2.imdecode(np.frombuffer(base64.b64decode(packet["frame"]), dtype=np.uint8), cv2.IMREAD_COLOR)
                if frame is None:
                    continue
                if packet.get("flip", False):
                    frame = cv2.flip(frame, 0)
                rotation = packet.get("rotation", 0)
                if rotation == 90:
                    frame = cv2.rotate(frame, cv2.ROTATE_90_CLOCKWISE)
                elif rotation == 180:
                    frame = cv2.rotate(frame, cv2.ROTATE_180)
                elif rotation == 270:
                    frame = cv2.rotate(frame, cv2.ROTATE_90_COUNTERCLOCKWISE)
                frame = cv2.flip(frame, 1)
                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                timestamp = max(int((time.monotonic() - started) * 1000), last_timestamp + 1)
                last_timestamp = timestamp
                result = landmarker.detect_for_video(mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb.copy()), timestamp)
                predicted, confidence, stable = "none", 0.0, None
                if result.hand_landmarks:
                    landmarks = result.hand_landmarks[0]
                    raw = np.array([[v for p in landmarks for v in (p.x, p.y, p.z)]], dtype=float)
                    probabilities = model.predict_proba(extract_geometry_features(normalize_landmarks(raw)))[0]
                    index = int(np.argmax(probabilities))
                    predicted = str(model.classes_[index])
                    confidence = float(probabilities[index])
                    if confidence >= args.threshold:
                        history.append(predicted)
                    else:
                        history.clear()
                    if len(history) == 5 and len(set(history)) == 1:
                        stable = predicted
                else:
                    history.clear()

                gesture_id = IDS.get(stable, 0)
                output_confidence = confidence if stable is not None else 0.0
                now = time.monotonic()
                if gesture_id != last_id or now - last_send >= 0.1:
                    send(gesture_id, output_confidence)
                    last_send, last_id = now, gesture_id
                if now - last_preview >= 0.1:
                    emit(state="frame", gesture=gesture_id, label=predicted,
                         confidence=confidence, hand=bool(result.hand_landmarks), stable=stable is not None)
                    last_preview = now
                stop.wait(0.005)
        return 0
    except Exception as error:
        emit(state="error", message=str(error))
        return 1
    finally:
        try:
            if not args.self_check:
                send()
        except OSError:
            pass
        sock.close()


if __name__ == "__main__":
    raise SystemExit(main())
