"""
hand_tracker.py — VR Rock Band / Air Drums (IMDM 327)

Webcam -> MediaPipe Hand Landmarker -> UDP -> Unity (HandReceiver.cs)

Every camera frame sends one line of text:
    t;L,x,y;R,x,y
  t    = when the frame was captured, in seconds
  L/R  = which hand (from the player's point of view)
  x, y = palm position from 0 to 1 across the image; y is measured UP from the bottom
Hands that aren't visible are left out of the line.

Run:  python3 hand_tracker.py      (press q in the preview window to quit)
"""

import os
import socket
import time
import urllib.request

import cv2
import mediapipe as mp
from mediapipe.tasks import python as mp_tasks
from mediapipe.tasks.python import vision

UNITY_IP = "127.0.0.1"
UNITY_PORT = 5065          # must match HandReceiver.port in Unity
CAMERA_INDEX = 0           # try 1 if the wrong camera opens

# Landmark 9 is the knuckle of the middle finger: the steadiest point near the
# center of the palm, so it jitters less than a fingertip.
PALM = 9

HERE = os.path.dirname(os.path.abspath(__file__))
MODEL_PATH = os.path.join(HERE, "hand_landmarker.task")
MODEL_URL = ("https://storage.googleapis.com/mediapipe-models/"
             "hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task")


def ensure_model():
    """Download MediaPipe's hand model the first time the script runs."""
    if os.path.exists(MODEL_PATH):
        return
    print("Downloading the hand model (one time only)...")
    try:
        urllib.request.urlretrieve(MODEL_URL, MODEL_PATH)
    except Exception as e:
        raise SystemExit(
            f"Couldn't download the model ({e}).\n"
            f"Download it yourself from:\n  {MODEL_URL}\n"
            f"and save it as:\n  {MODEL_PATH}"
        )


def main():
    ensure_model()

    options = vision.HandLandmarkerOptions(
        base_options=mp_tasks.BaseOptions(model_asset_path=MODEL_PATH),
        running_mode=vision.RunningMode.VIDEO,
        num_hands=2,
        min_hand_detection_confidence=0.5,
        min_hand_presence_confidence=0.5,
        min_tracking_confidence=0.5,
    )
    landmarker = vision.HandLandmarker.create_from_options(options)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    cap = cv2.VideoCapture(CAMERA_INDEX)
    if not cap.isOpened():
        raise SystemExit(
            "Couldn't open the webcam. On a Mac, allow camera access for Terminal "
            "in System Settings > Privacy & Security > Camera, then run this again."
        )

    start = time.perf_counter()
    last_ms = -1
    print(f"Sending hands to Unity at {UNITY_IP}:{UNITY_PORT}. Press q in the preview window to quit.")

    while True:
        ok, frame = cap.read()
        if not ok:
            break
        t = time.perf_counter() - start

        # Mirror the image so moving your right hand right moves it right on screen.
        # MediaPipe expects mirrored (selfie) images, so this also makes Left/Right correct.
        frame = cv2.flip(frame, 1)
        rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)

        timestamp_ms = max(int(t * 1000), last_ms + 1)   # VIDEO mode needs increasing timestamps
        last_ms = timestamp_ms
        result = landmarker.detect_for_video(
            mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), timestamp_ms)

        parts = [f"{t:.4f}"]
        seen = set()
        h, w = frame.shape[:2]
        for landmarks, handedness in zip(result.hand_landmarks, result.handedness):
            side = "L" if handedness[0].category_name == "Left" else "R"
            if side in seen:          # MediaPipe occasionally labels both hands the same
                continue
            seen.add(side)
            p = landmarks[PALM]
            wrist = landmarks[0]
            dx = (p.x - wrist.x) * w
            dy = (p.y - wrist.y) * h
            palm_size = ((dx * dx + dy * dy) ** 0.5) / h
            parts.append(f"{side},{p.x:.4f},{1.0 - p.y:.4f},{palm_size:.4f}")
            color = (255, 0, 255) if side == "L" else (0, 255, 255)
            cv2.circle(frame, (int(p.x * w), int(p.y * h)), 12, color, -1)

        sock.sendto(";".join(parts).encode("ascii"), (UNITY_IP, UNITY_PORT))

        cv2.imshow("Air Drums hand tracker (q to quit)", frame)
        if cv2.waitKey(1) & 0xFF == ord("q"):
            break

    cap.release()
    cv2.destroyAllWindows()
    landmarker.close()


if __name__ == "__main__":
    main()
