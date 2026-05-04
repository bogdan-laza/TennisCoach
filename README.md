# Tennis Coach (AR)

Unity **Android AR** project for tennis coaching: capture, analysis, and feedback using **AR Foundation** (ARCore) and pose-related tooling via **[MediaPipe Unity Plugin](https://github.com/homuler/MediaPipeUnityPlugin)**.

## Requirements

- **Unity:** `2022.3.62f3` (LTS) — see `ProjectSettings/ProjectVersion.txt`
- **Target:** Android (ARCore-capable device)
- **MediaPipe package:** place `com.github.homuler.mediapipe-0.16.3.tgz` in [`ThirdParty/`](ThirdParty/README.md) before opening the project (see link below)

## Getting started

1. Clone this repository.
2. Download **`com.github.homuler.mediapipe-0.16.3.tgz`** from the [MediaPipeUnityPlugin releases](https://github.com/homuler/MediaPipeUnityPlugin/releases) and copy it into **`ThirdParty/`** (exact filename — see [`ThirdParty/README.md`](ThirdParty/README.md)).
3. Open the project folder in Unity Hub and allow Package Manager to resolve packages.
4. Open the main scene (e.g. `Assets/TennisCoach_Main.unity` if present) and build for Android per your usual signing/setup.

## Repository layout

| Path | Purpose |
|------|---------|
| `Assets/` | Scenes, scripts, prefabs, resources |
| `Packages/` | `manifest.json` / lockfile for UPM dependencies |
| `ProjectSettings/` | Unity project configuration |
| `ThirdParty/` | Local tarball(s) for MediaPipe (not committed; see README there) |

Generated folders such as `Library/`, `Temp/`, and `Logs/` are ignored by Git.

## Remote

Upstream Git repository: [github.com/bogdan-laza/TennisCoach](https://github.com/bogdan-laza/TennisCoach)

## License

Project license not specified in this repository; add a `LICENSE` file when you choose terms.
