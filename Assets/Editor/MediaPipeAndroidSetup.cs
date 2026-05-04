// Copies libc++_shared.so from the Android NDK into the project so MediaPipe native libs can load on Android.
// Menu: Tools > MediaPipe > Copy libc++_shared.so from NDK

#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

public static class MediaPipeAndroidSetup
{
    private const string DestDir = "Assets/Plugins/Android/libs/arm64-v8a";
    private const string DestFile = "libc++_shared.so";

    [MenuItem("Tools/MediaPipe/Copy libc++_shared.so from NDK")]
    public static void CopyLibCxxShared()
    {
        string ndkRoot = GetNdkPath();
        if (string.IsNullOrEmpty(ndkRoot))
        {
            EditorUtility.DisplayDialog("MediaPipe Android", "Could not find Android NDK path. Set it in Edit > Preferences > External Tools > Android NDK.", "OK");
            return;
        }

        string[] possiblePaths = new[]
        {
            Path.Combine(ndkRoot, "sources", "cxx-stl", "llvm-libc++", "libs", "arm64-v8a", DestFile),
            Path.Combine(ndkRoot, "toolchains", "llvm", "prebuilt", "windows-x86_64", "sysroot", "usr", "lib", "aarch64-linux-android", DestFile),
            Path.Combine(ndkRoot, "toolchains", "llvm", "prebuilt", "windows", "sysroot", "usr", "lib", "aarch64-linux-android", DestFile),
        };

        string sourcePath = null;
        foreach (var p in possiblePaths)
        {
            if (File.Exists(p))
            {
                sourcePath = p;
                break;
            }
        }

        if (string.IsNullOrEmpty(sourcePath))
        {
            EditorUtility.DisplayDialog("MediaPipe Android",
                "libc++_shared.so not found in NDK at:\n" + ndkRoot +
                "\n\nSearched in sources/cxx-stl/llvm-libc++/libs/arm64-v8a/ and toolchains/llvm/.../sysroot/usr/lib/aarch64-linux-android/.\n" +
                "You can copy libc++_shared.so manually from your NDK into Assets/Plugins/Android/libs/arm64-v8a/", "OK");
            return;
        }

        string destPath = Path.Combine(DestDir, DestFile);
        Directory.CreateDirectory(DestDir);
        File.Copy(sourcePath, destPath, overwrite: true);
        CreateMetaFile(destPath);
        AssetDatabase.Refresh();
        EditorUtility.DisplayDialog("MediaPipe Android", "Copied libc++_shared.so to " + DestDir, "OK");
    }

    private static string GetNdkPath()
    {
#if UNITY_EDITOR_WIN || UNITY_EDITOR_OSX || UNITY_EDITOR_LINUX
        try
        {
            var android = UnityEditor.Android.AndroidExternalToolsSettings.ndkRootPath;
            if (!string.IsNullOrEmpty(android))
                return android;
        }
        catch { }
#endif
        try
        {
            string playbackEngine = BuildPipeline.GetPlaybackEngineDirectory(BuildTarget.Android, BuildOptions.None);
            if (!string.IsNullOrEmpty(playbackEngine))
            {
                string ndk = Path.Combine(playbackEngine, "NDK");
                if (Directory.Exists(ndk))
                    return Path.GetFullPath(ndk);
            }
        }
        catch { }
        return null;
    }

    private static void CreateMetaFile(string soPath)
    {
        string metaPath = soPath + ".meta";
        if (File.Exists(metaPath))
            return;
        string guid = System.Guid.NewGuid().ToString("N");
        string content = @"fileFormatVersion: 2
guid: " + guid + @"
PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      : Any
    second:
      enabled: 0
      settings:
        Exclude Android: 0
        Exclude Editor: 1
        Exclude Linux64: 1
        Exclude OSXUniversal: 1
        Exclude Win: 1
        Exclude Win64: 1
  - first:
      Android: Android
    second:
      enabled: 1
      settings:
        AndroidSharedLibraryType: Executable
        CPU: ARM64
        Is16KbAligned: false
  - first:
      Any: 
    second:
      enabled: 0
      settings: {}
  - first:
      Editor: Editor
    second:
      enabled: 0
      settings:
        CPU: AnyCPU
        DefaultValueInitialized: true
        OS: AnyOS
  - first:
      Standalone: Linux64
    second:
      enabled: 0
      settings:
        CPU: None
  - first:
      Standalone: OSXUniversal
    second:
      enabled: 0
      settings:
        CPU: None
  - first:
      Standalone: Win
    second:
      enabled: 0
      settings:
        CPU: x86
  - first:
      Standalone: Win64
    second:
      enabled: 0
      settings:
        CPU: x86_64
  userData: 
  assetBundleName: 
  assetBundleVariant: 
";
        File.WriteAllText(metaPath, content);
    }
}
#endif
