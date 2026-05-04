# Third-party packages

## MediaPipe Unity Plugin (`com.github.homuler.mediapipe`)

This project expects the official release tarball beside this file:

- **File name:** `com.github.homuler.mediapipe-0.16.3.tgz`
- **Source:** [MediaPipeUnityPlugin releases](https://github.com/homuler/MediaPipeUnityPlugin/releases) (download the `.tgz` matching the version in `Packages/manifest.json`).

After placing the file in this folder, open the project in Unity. Package Manager will resolve the local tarball automatically.

**Note:** The tarball is large (~hundreds of MB). It is listed in `.gitignore` so it is not committed to Git. To share it inside a team, use Git LFS, an internal artifact store, or each developer downloads it once from the release page.
