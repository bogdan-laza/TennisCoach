MediaPipe Android – libc++_shared.so required
==============================================

The MediaPipe native libs (libopencv_java4.so, libmediapipe_jni.so) depend on the
Android NDK C++ runtime: libc++_shared.so. This file must be in the APK.

One-time setup (do this once, then build as usual):

1. In Unity menu: Tools > MediaPipe > Copy libc++_shared.so from NDK
2. If it succeeds, you’re done. Rebuild your Android APK.
3. If it fails (NDK not found or file not found):
   - Set your Android NDK in: Edit > Preferences > External Tools > Android NDK
   - Or copy libc++_shared.so manually from your NDK into this folder:
     Assets/Plugins/Android/libs/arm64-v8a/
   - NDK path to the file is usually:
     <NDK>/sources/cxx-stl/llvm-libc++/libs/arm64-v8a/libc++_shared.so
     or
     <NDK>/toolchains/llvm/prebuilt/windows-x86_64/sysroot/usr/lib/aarch64-linux-android/libc++_shared.so

After copying, the folder should contain:
- libc++_shared.so
- libopencv_java4.so
- libmediapipe_jni.so
