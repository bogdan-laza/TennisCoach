using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using Mediapipe.Unity.Sample.PoseLandmarkDetection;

public class TennisAnalysisController : MonoBehaviour
{
    [Serializable]
    public struct PoseLandmarkSample
    {
        public float x;
        public float y;
        public float z;
        public float visibility;
        public float presence;
    }

    [Serializable]
    public class PoseFrameSample
    {
        public int frame;
        public long timestampMs;
        public PoseLandmarkSample[] landmarks;
    }

    [Header("The Connections")]
    public VideoPlayer videoPlayer;
    public PoseLandmarkerRunner aiBrain;
    public RawImage debugScreen;

    [Header("Status")]
    public bool isAnalyzing = false;
    public int currentFrame = 0;

    [Header("Export")]
    public bool enableExport = true;
    public string exportFilePrefix = "pose_export";

    [Header("Forehand elbow analysis (no AR)")]
    [Tooltip("Run ForehandElbowAnalyzer after pose capture completes; results go to the console.")]
    public bool analyzeForehandElbowOnComplete = true;
    [Tooltip("If true, hitting arm is right (12/14/16); if false, left (11/13/15).")]
    public bool rightHandedForehand = true;
    [Tooltip("Save a PNG snapshot of the exact backswing frame selected by analysis.")]
    public bool exportBackswingFrameSnapshot = true;
    public string backswingFramePrefix = "backswing_frame";
    [Tooltip("Also export the raw detector turnaround frame (pre-shift), i.e. end of backswing before forward starts.")]
    public bool exportExactBackswingEndSnapshot = true;
    public string exactBackswingEndFolderName = "backswing_end_exact_frames";
    public string exactBackswingEndPrefix = "backswing_end_exact";
    [Tooltip("When backswing detection fails, export wrist kinematics CSV for debugging.")]
    public bool exportBackswingDebugOnFailure = true;
    [Tooltip("Report turnaround this many frames earlier.")]
    [Min(0)]
    public int backswingTurnaroundEarlyShift = 3;
    [Tooltip("Bias detector to pick an earlier turnaround. Try 0.001–0.002 if timing is still late.")]
    [Min(0f)]
    public float backswingPreferEarlierBias = 0.0012f;

    public event Action<IReadOnlyList<PoseFrameSample>> AnalysisCompleted;
    public IReadOnlyList<PoseFrameSample> RecordedFrames => _recordedFrames;

    /// <summary>Latest forehand/backswing analysis after the last completed run (for AR replay feedback).</summary>
    public ForehandElbowAnalyzer.ForehandElbowAnalysisResult LastForehandElbowAnalysis { get; private set; }

    // We use this "virtual screen" to pass images from Video -> AI
    private RenderTexture renderTexture;

    private StringBuilder _csvBuilder;
    private readonly List<PoseFrameSample> _recordedFrames = new List<PoseFrameSample>(2048);

    /// <summary>
    /// MediaPipe VIDEO mode keeps internal state; timestamps must never decrease across calls to the same graph.
    /// Resetting per analysis caused the next video to start at 0ms and trigger error 605. This cursor persists across runs.
    /// </summary>
    private static long _globalMonotonicTimestampMs = -1;

    private static readonly string[] LandmarkNames =
    {
        "nose",                // 0
        "left_eye_inner",      // 1
        "left_eye",            // 2
        "left_eye_outer",      // 3
        "right_eye_inner",     // 4
        "right_eye",           // 5
        "right_eye_outer",     // 6
        "left_ear",            // 7
        "right_ear",           // 8
        "mouth_left",          // 9
        "mouth_right",         // 10
        "left_shoulder",       // 11
        "right_shoulder",      // 12
        "left_elbow",          // 13
        "right_elbow",         // 14
        "left_wrist",          // 15
        "right_wrist",         // 16
        "left_pinky",          // 17
        "right_pinky",         // 18
        "left_index",          // 19
        "right_index",         // 20
        "left_thumb",          // 21
        "right_thumb",         // 22
        "left_hip",            // 23
        "right_hip",           // 24
        "left_knee",           // 25
        "right_knee",          // 26
        "left_ankle",          // 27
        "right_ankle",         // 28
        "left_heel",           // 29
        "right_heel",          // 30
        "left_foot_index",     // 31
        "right_foot_index"     // 32
    };

    public void StartAnalysis()
    {
        // Cancel snapshot export or any stray run so a new video can prepare and analyze cleanly.
        StopAllCoroutines();
        StartCoroutine(ProcessVideoFrameByFrame());
    }

    IEnumerator ProcessVideoFrameByFrame()
    {
        isAnalyzing = true;
        _recordedFrames.Clear();
        BeginExport();

        // After gallery pick + new URL, one frame helps VideoPlayer accept the clip on some Android builds.
        yield return null;

        // 1. Prepare Video FIRST so we can ask for its true size
        videoPlayer.Pause();
        videoPlayer.frame = 0;
        currentFrame = 0;

        videoPlayer.Prepare();
        while (!videoPlayer.isPrepared) yield return null;

        // 2. NOW create a perfect 1:1 Virtual Screen based on the original video
        int trueWidth = (int)videoPlayer.width;
        int trueHeight = (int)videoPlayer.height;

        if (renderTexture != null) renderTexture.Release();
        renderTexture = new RenderTexture(trueWidth, trueHeight, 24);

        videoPlayer.targetTexture = renderTexture;
        debugScreen.texture = renderTexture;

        // Also tell the visualizer the true size so the lines match!
        if (aiBrain != null)
        {
            // Note: We might need to ensure the visualizer script knows this new size,
            // but MediaPipe's internal math will now be 100% accurate.
        }

        Debug.Log($"Starting Analysis. Original Video Size: {trueWidth}x{trueHeight}");

        // 2. Prepare Video
        videoPlayer.Pause();
        videoPlayer.frame = 0;
        currentFrame = 0;

        videoPlayer.Prepare();
        while (!videoPlayer.isPrepared) yield return null;

        Debug.Log($"Starting Analysis on {videoPlayer.frameCount} frames.");

        // Fallback to 30fps if the video doesn't report its framerate
        double fps = videoPlayer.frameRate > 0 ? videoPlayer.frameRate : 30.0;

        // 3. The Slow-Motion Loop
        while (currentFrame < (int)videoPlayer.frameCount)
        {
            videoPlayer.frame = currentFrame;
            videoPlayer.StepForward();

            yield return new WaitForEndOfFrame();

            if (renderTexture != null)
            {
                // A. Calculate perfect mathematical time in milliseconds
                long timestamp = (long)((currentFrame / fps) * 1000.0);

                // B. Must increase vs previous frame AND vs any prior analysis on this PoseLandmarker instance (error 605).
                if (timestamp <= _globalMonotonicTimestampMs)
                {
                    timestamp = _globalMonotonicTimestampMs + 1;
                }
                _globalMonotonicTimestampMs = timestamp;

                // C. Send to AI
                int presentedFrame = (int)videoPlayer.frame;
                aiBrain.ManualDetect(renderTexture, timestamp);
                Debug.Log($"Processed Frame(loop): {currentFrame} | SourceFrame(video): {presentedFrame} | Time: {timestamp}ms");
                RecordFrame(timestamp, presentedFrame);
            }

            yield return null;
            currentFrame++;
        }

        Debug.Log("Analysis Complete!");
        FlushExport();
        isAnalyzing = false;

        if (analyzeForehandElbowOnComplete)
        {
            var forehandOpts = new ForehandElbowAnalyzer.ForehandElbowOptions
            {
                turnaroundEarlyShiftFrames = backswingTurnaroundEarlyShift,
                turnaroundPreferEarlierPerFrame = backswingPreferEarlierBias
            };
            var elbow = ForehandElbowAnalyzer.Analyze(_recordedFrames, rightHandedForehand, forehandOpts);
            LastForehandElbowAnalysis = elbow;
            ForehandElbowAnalyzer.LogResult(elbow);
            if (!elbow.HasEnoughData && exportBackswingDebugOnFailure)
            {
                ExportBackswingDebugCsv(forehandOpts);
            }
            if (elbow.HasEnoughData)
            {
                if (exportBackswingFrameSnapshot)
                {
                    Debug.Log($"[ForehandElbow] Starting snapshot export for frame {elbow.BackswingTurnaroundIndex}.");
                    // Run before AnalysisCompleted event because UI flow disables VideoDisplay/VideoPlayer.
                    yield return ExportBackswingFrameSnapshot(
                        elbow.BackswingTurnaroundIndex,
                        "backswing_frames",
                        backswingFramePrefix,
                        "selected-shifted");
                }
                else
                {
                    Debug.Log("[ForehandElbow] Shifted snapshot export disabled (exportBackswingFrameSnapshot=false).");
                }

                if (exportExactBackswingEndSnapshot)
                {
                    int rawTurn = Mathf.Clamp(elbow.RawBackswingTurnaroundIndex, 0, Mathf.Max(0, _recordedFrames.Count - 1));
                    Debug.Log($"[ForehandElbow] Starting exact backswing-end snapshot export for RAW frame {rawTurn}.");
                    yield return ExportBackswingFrameSnapshot(
                        rawTurn,
                        string.IsNullOrWhiteSpace(exactBackswingEndFolderName) ? "backswing_end_exact_frames" : exactBackswingEndFolderName,
                        string.IsNullOrWhiteSpace(exactBackswingEndPrefix) ? "backswing_end_exact" : exactBackswingEndPrefix,
                        "raw-detector-turnaround");
                }
                else
                {
                    Debug.Log("[ForehandElbow] Exact backswing-end snapshot export disabled (exportExactBackswingEndSnapshot=false).");
                }
            }
        }
        else
        {
            LastForehandElbowAnalysis = default;
        }

        AnalysisCompleted?.Invoke(_recordedFrames);
    }

    private void ExportBackswingDebugCsv(ForehandElbowAnalyzer.ForehandElbowOptions options)
    {
        try
        {
            var csv = ForehandElbowAnalyzer.BuildBackswingDebugCsv(_recordedFrames, rightHandedForehand, options, out var summary);
            var dir = Path.Combine(Application.persistentDataPath, "backswing_debug");
            Directory.CreateDirectory(dir);
            var fileName = $"backswing_debug_{System.DateTime.UtcNow:yyyyMMdd_HHmmss}.csv";
            var path = Path.Combine(dir, fileName);
            File.WriteAllText(path, csv);
            Debug.Log($"[ForehandElbow] Exported backswing debug CSV: {path}");
            Debug.Log($"[ForehandElbow] Debug summary: {summary}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[ForehandElbow] Failed to export backswing debug CSV: {e}");
        }
    }

    private IEnumerator ExportBackswingFrameSnapshot(
        int analyzedFrame,
        string folderName,
        string filePrefix,
        string tag)
    {
        if (videoPlayer == null)
        {
            Debug.LogWarning("[ForehandElbow] Snapshot export skipped: videoPlayer is null.");
            yield break;
        }

        if (renderTexture == null)
        {
            Debug.LogWarning("[ForehandElbow] Snapshot export skipped: renderTexture is null.");
            yield break;
        }

        int frameCount = _recordedFrames != null ? _recordedFrames.Count : 0;
        if (frameCount <= 0)
        {
            Debug.LogWarning("[ForehandElbow] Snapshot export skipped: no recorded frames.");
            yield break;
        }

        int sampleIndex = Mathf.Clamp(analyzedFrame, 0, frameCount - 1);
        int sourceFrame = _recordedFrames[sampleIndex].frame;
        long vpCount = videoPlayer.frameCount > 0 ? (long)videoPlayer.frameCount : frameCount;
        int maxVpFrame = (int)Mathf.Max(0, (int)vpCount - 1);
        int targetFrame = Mathf.Clamp(sourceFrame, 0, maxVpFrame);

        Debug.Log($"[ForehandElbow] Snapshot mapping ({tag}): analyzed index {sampleIndex} -> source video frame {sourceFrame} (clamped {targetFrame}).");

        if (!videoPlayer.isPrepared)
        {
            videoPlayer.Prepare();
            while (!videoPlayer.isPrepared) yield return null;
        }

        bool frameReady = false;
        long deliveredFrame = -1;
        void OnFrameReady(VideoPlayer _, long frameIdx)
        {
            deliveredFrame = frameIdx;
            if (frameIdx >= targetFrame) frameReady = true;
        }

        bool prevSendFrameReady = videoPlayer.sendFrameReadyEvents;
        videoPlayer.sendFrameReadyEvents = true;
        videoPlayer.frameReady += OnFrameReady;

        // Android can keep stale targetTexture when paused+seeked. Nudge decode to requested frame.
        videoPlayer.Pause();
        int seekBase = Mathf.Max(0, targetFrame - 1);
        videoPlayer.frame = seekBase;
        videoPlayer.StepForward();

        float startRt = Time.realtimeSinceStartup;
        while (!frameReady && (Time.realtimeSinceStartup - startRt) < 0.75f)
        {
            yield return null;
        }

        if (!frameReady)
        {
            // Fallback path: brief play to force decode flush, then pause again.
            videoPlayer.Play();
            startRt = Time.realtimeSinceStartup;
            while (!frameReady && (Time.realtimeSinceStartup - startRt) < 0.75f)
            {
                yield return null;
            }
            videoPlayer.Pause();
        }

        videoPlayer.frameReady -= OnFrameReady;
        videoPlayer.sendFrameReadyEvents = prevSendFrameReady;

        if (!frameReady)
        {
            Debug.LogWarning($"[ForehandElbow] Snapshot frameReady timeout ({tag}). Proceeding with current frame {(long)videoPlayer.frame}; target was {targetFrame}.");
        }
        Debug.Log($"[ForehandElbow] Snapshot capture ({tag}) using VideoPlayer frame {(long)videoPlayer.frame}, last frameReady={deliveredFrame}, target={targetFrame}.");
        yield return new WaitForEndOfFrame();

        var prevActive = RenderTexture.active;
        RenderTexture.active = renderTexture;

        var tex = new Texture2D(renderTexture.width, renderTexture.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, renderTexture.width, renderTexture.height), 0, 0);
        tex.Apply();

        RenderTexture.active = prevActive;

        try
        {
            var safeFolder = string.IsNullOrWhiteSpace(folderName) ? "backswing_frames" : folderName;
            var safePrefix = string.IsNullOrWhiteSpace(filePrefix) ? "backswing_frame" : filePrefix;
            var dir = Path.Combine(Application.persistentDataPath, safeFolder);
            Directory.CreateDirectory(dir);
            var fileName = $"{safePrefix}_{targetFrame}_{System.DateTime.UtcNow:yyyyMMdd_HHmmss}.png";
            var path = Path.Combine(dir, fileName);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log($"[ForehandElbow] Exported backswing frame PNG ({tag}): {path}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[ForehandElbow] Failed to export backswing frame PNG: {e}");
        }
        finally
        {
            Destroy(tex);
        }
    }

    private void BeginExport()
    {
        if (!enableExport)
        {
            _csvBuilder = null;
            return;
        }

        _csvBuilder = new StringBuilder(64 * 1024);
        _csvBuilder.AppendLine("# TennisCoach pose export (MediaPipe)");
        if (videoPlayer != null)
        {
            _csvBuilder.AppendLine($"# video_url,{videoPlayer.url}");
            _csvBuilder.AppendLine($"# total_frames,{videoPlayer.frameCount}");
        }
        _csvBuilder.AppendLine("frame,time_ms,landmark_index,landmark_name,x,y,z,visibility,presence");
    }

    private void FlushExport()
    {
        if (!enableExport || _csvBuilder == null || _csvBuilder.Length == 0)
        {
            return;
        }

        try
        {
            var dir = Path.Combine(Application.persistentDataPath, "pose_exports");
            Directory.CreateDirectory(dir);

            var fileName = $"{exportFilePrefix}_{System.DateTime.UtcNow:yyyyMMdd_HHmmss}.csv";
            var path = Path.Combine(dir, fileName);

            File.WriteAllText(path, _csvBuilder.ToString());
            Debug.Log($"[TennisAnalysis] Exported pose CSV to: {path}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[TennisAnalysis] Failed to write pose CSV: {e}");
        }
        finally
        {
            _csvBuilder = null;
        }
    }

    private void RecordFrame(long timestampMs, int sourceFrame)
    {
        if (aiBrain == null || !aiBrain.LastSuccess) return;

        var landmarks = aiBrain.LatestPoseLandmarks;
        if (landmarks == null || landmarks.Count == 0) return;

        var frameSample = new PoseFrameSample
        {
            frame = sourceFrame >= 0 ? sourceFrame : currentFrame,
            timestampMs = timestampMs,
            landmarks = new PoseLandmarkSample[landmarks.Count]
        };

        for (int i = 0; i < landmarks.Count; i++)
        {
            var lm = landmarks[i];
            var name = (i >= 0 && i < LandmarkNames.Length) ? LandmarkNames[i] : $"L{i}";
            var vis = lm.visibility.HasValue ? lm.visibility.Value.ToString("0.###") : "";
            var pres = lm.presence.HasValue ? lm.presence.Value.ToString("0.###") : "";

            frameSample.landmarks[i] = new PoseLandmarkSample
            {
                x = lm.x,
                y = lm.y,
                z = lm.z,
                visibility = lm.visibility ?? 0f,
                presence = lm.presence ?? 0f
            };

            if (enableExport && _csvBuilder != null)
            {
                _csvBuilder.Append(currentFrame);
                _csvBuilder.Append(',');
                _csvBuilder.Append(timestampMs);
                _csvBuilder.Append(',');
                _csvBuilder.Append(i);
                _csvBuilder.Append(',');
                _csvBuilder.Append(name);
                _csvBuilder.Append(',');
                _csvBuilder.Append(lm.x.ToString("0.######"));
                _csvBuilder.Append(',');
                _csvBuilder.Append(lm.y.ToString("0.######"));
                _csvBuilder.Append(',');
                _csvBuilder.Append(lm.z.ToString("0.######"));
                _csvBuilder.Append(',');
                _csvBuilder.Append(vis);
                _csvBuilder.Append(',');
                _csvBuilder.Append(pres);
                _csvBuilder.Append('\n');
            }
        }

        _recordedFrames.Add(frameSample);
    }
}