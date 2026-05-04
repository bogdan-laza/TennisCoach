using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using NativeGalleryNamespace;

public class VideoUploader : MonoBehaviour
{
    public RawImage videoDisplay;
    public VideoPlayer videoPlayer;

    // --- CHANGE 1: Add a link to your Analysis Controller ---
    public TennisAnalysisController analyzer;

    public void OnUploadButtonClick()
    {
        PickVideoAndAnalyze();
    }

    /// <summary>Opens the gallery and runs analysis on the selected video (same as the upload button).</summary>
    public void PickVideoAndAnalyze()
    {
        NativeGallery.GetVideoFromGallery((path) =>
        {
            Debug.Log("Video picked path: " + path);

            if (path != null)
            {
                PlaySelectedVideo(path);
            }
        }, "Select a Tennis Video", "video/*");
    }

    void PlaySelectedVideo(string path)
    {
        if (videoPlayer == null || analyzer == null)
        {
            Debug.LogError("[VideoUploader] VideoPlayer or analyzer is not assigned.");
            return;
        }

        // Required when switching clips: without Stop(), Prepare often never completes for the new URL.
        videoPlayer.Stop();
        videoPlayer.source = VideoSource.Url;
        videoPlayer.url = path;

        videoPlayer.audioOutputMode = VideoAudioOutputMode.Direct;
        videoPlayer.EnableAudioTrack(0, true);

        // Do not Prepare() here — TennisAnalysisController.ProcessVideoFrameByFrame does a full Stop/Prepare
        // sequence. A second Prepare from this callback can race and block analysis on some devices.

        // --- CHANGE 2: Don't just Play(). Start the Analysis instead! ---
        // videoPlayer.Play();  <-- DELETE THIS LINE

        // Triggers the frame-by-frame slow motion extraction
        analyzer.StartAnalysis();
    }
}