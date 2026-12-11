GESTURE CONTROL — WINDOWS DESKTOP

Press Play in scene1. The English startup screen offers:
  Enable Gesture Recognition — start the selected webcam and local inference.
  Continue Without Gestures — keep the webcam off and use the free camera.

Control mode reopens the selector. Stop camera releases the webcam and stops
gesture commands while keeping free observation available.

GESTURES
  Open palm: hold position
  Fist: close gripper
  One finger: approach the configured target pose
  Two fingers: return to the initial pose
  Thumb: open gripper

Hold each gesture steadily. Recognition requires five confident frames; the
existing arm controller additionally requires 0.4 seconds of a stable command.
The confidence threshold is GestureReceiver.minConfidence (default 0.75).
No hand, low confidence, or lost packets causes the controller to hold position.
GestureReceiver joint references, pose offsets, limits, and speeds are retained.

FILES
  GestureSessionController.cs: mode selection, Unity webcam, preview, process ownership.
  ../GestureReceiver.cs: loopback UDP reception and calibrated arm control.
  ../StreamingAssets/GestureRecognition/: inference worker and trained model files.
  ../../GestureRuntime/: private CPython 3.11 runtime and the original model's dependencies.
  Editor/GestureRuntimeBuild.cs: include the runtime in Windows x64 builds.

The trained model and MediaPipe landmark model were copied from Downloads/robot.
The original folder is not required at runtime and has not been modified.
Feature extraction is identical to predict_udp.py (39 geometry features).
Dependency versions are copied from the supplied Python 3.11 environment so the
scikit-learn 1.9.1 model loads with its matching version. The portable interpreter
comes from the official CPython 3.11.9 Windows x64 embedded distribution.

Unity owns the webcam and sends temporary JPEG frames through a local process pipe.
The Python worker performs inference and sends gesture JSON to 127.0.0.1:5005.
Images are processed in memory; this feature does not save or upload camera images.
The model runs locally. No recognition service or Python system installation is needed.
Exit, Stop camera, or disabling the controller releases the webcam and worker.

BUILDING
Keep GestureRuntime alongside Assets in the project. For a Windows x64 build,
the build hook copies it to <Game>_Data/StreamingAssets/GestureRecognition/runtime.
Distribute the entire build folder. Other platforms are not supported by this runtime.

TROUBLESHOOTING
Select the physical webcam by name (e.g. Brio 100), not an inactive virtual camera.
If no new frames arrive, close other camera apps, check Windows camera permissions,
and reconnect the USB webcam. Recognition stays disabled until frames are received.
If Windows Camera shows a live picture but an already-open Unity Editor still shows
black frames after a USB reconnect, save the project and reopen Unity through Unity Hub.
This cleared the stale capture state during integration testing.
If UDP port 5005 is occupied, close robot_receiver_test.py or another receiver.
Do not run a physical robot controller that also binds port 5005 alongside this app.

RESTORE POINT
The previous scene and scripts are in Temp/restore/gesture-integration/.
