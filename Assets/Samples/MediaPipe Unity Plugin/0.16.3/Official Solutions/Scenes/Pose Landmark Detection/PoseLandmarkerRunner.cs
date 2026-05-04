// Copyright (c) 2023 homuler
// Use of this source code is governed by an MIT-style license.

using System.Collections;
using System.Collections.Generic;
using Mediapipe; // <--- Added this to fix 'Image' type errors
using Mediapipe.Tasks.Components.Containers;
using Mediapipe.Tasks.Vision.PoseLandmarker;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mediapipe.Unity.Sample.PoseLandmarkDetection
{
    public class PoseLandmarkerRunner : VisionTaskApiRunner<PoseLandmarker>
    {
        [SerializeField] private PoseLandmarkerResultAnnotationController _poseLandmarkerResultAnnotationController;

        private Experimental.TextureFramePool _textureFramePool;
        private readonly List<Mediapipe.Tasks.Components.Containers.NormalizedLandmark> _latestPoseLandmarks = new List<Mediapipe.Tasks.Components.Containers.NormalizedLandmark>(33);

        public IReadOnlyList<Mediapipe.Tasks.Components.Containers.NormalizedLandmark> LatestPoseLandmarks => _latestPoseLandmarks;

        public readonly PoseLandmarkDetectionConfig config = new PoseLandmarkDetectionConfig();

        public bool IsInitialized => taskApi != null;
        public bool LastSuccess { get; private set; }
        public int LastBodiesFound { get; private set; }
        public long LastTimestampMs { get; private set; }
        public float LastMeanVisibility { get; private set; }
        public float LastMeanPresence { get; private set; }

        // 1. CLEANUP: Stop the pool when done
        public override void Stop()
        {
            base.Stop();
            _textureFramePool?.Dispose();
            _textureFramePool = null;
            LastSuccess = false;
            LastBodiesFound = 0;
            LastTimestampMs = 0;
            LastMeanVisibility = 0;
            LastMeanPresence = 0;
            _latestPoseLandmarks.Clear();
        }

        // ============================================================================
        // 2. THE START FIX: Properly Override the Base Start
        // ============================================================================
        protected override IEnumerator Start()
        {
            // We override the Base Start so it NEVER looks for the Bootstrap/Camera.
            // We go straight to our custom Run method.
            yield return Run();
        }

        // ============================================================================
        // 3. THE RUN FIX: Load Model Manually (No Camera)
        // ============================================================================
        protected override IEnumerator Run()
        {
            Debug.Log("[MediaPipe] Starting Manual Initialization...");

            // A. Load from Resources (The Nuclear Fix)
            // Tries to load "Assets/Resources/pose_landmarker_full.bytes"
            var assetBlob = Resources.Load<TextAsset>("pose_landmarker_full");
            if (assetBlob == null) assetBlob = Resources.Load<TextAsset>("pose_landmarker_full.bytes");

            if (assetBlob == null)
            {
                Debug.LogError("[MediaPipe] CRITICAL ERROR: Could not find 'pose_landmarker_full' in the Resources folder!");
                yield break;
            }

            Debug.Log("[MediaPipe] Model Found! Loading...");

            // B. Setup Options
            var baseOptions = new Mediapipe.Tasks.Core.BaseOptions(modelAssetBuffer: assetBlob.bytes);

            var options = new Mediapipe.Tasks.Vision.PoseLandmarker.PoseLandmarkerOptions(
                baseOptions,
                runningMode: Mediapipe.Tasks.Vision.Core.RunningMode.VIDEO,
                numPoses: 1,
                minPoseDetectionConfidence: 0.5f,
                minPosePresenceConfidence: 0.5f,
                minTrackingConfidence: 0.5f,
                outputSegmentationMasks: false
            );

            // C. Create the Brain
            taskApi = PoseLandmarker.CreateFromOptions(options, GpuManager.GpuResources);
            Debug.Log("[MediaPipe] Brain Successfully Initialized!");

            // D. Initialize Visualizer
            if (_poseLandmarkerResultAnnotationController != null)
            {
                _poseLandmarkerResultAnnotationController.InitScreen(1080, 1920);
            }

            // E. Stay Alive Loop
            while (true)
            {
                yield return null;
            }
        }

        // ==============================================================================
        // 4. MANUAL DETECT: The Bridge for your Video Player
        // ==============================================================================
        public void ManualDetect(Texture texture, long timestamp)
        {
            if (taskApi == null)
            {
                return;
            }

            if (_poseLandmarkerResultAnnotationController != null)
            {
                _poseLandmarkerResultAnnotationController.InitScreen(texture.width, texture.height);
            }
            // A. Create TextureFrame
            using var textureFrame = new Mediapipe.Unity.Experimental.TextureFrame(texture.width, texture.height, TextureFormat.RGBA32);
            textureFrame.ReadTextureOnCPU(texture, false, false);

            // B. Build Image
            var image = textureFrame.BuildCPUImage();

            // C. Detect
            var imageProcessingOptions = new Mediapipe.Tasks.Vision.Core.ImageProcessingOptions(rotationDegrees: 0);
            var result = PoseLandmarkerResult.Alloc(config.NumPoses, config.OutputSegmentationMasks);

            bool success = taskApi.TryDetectForVideo(image, timestamp, imageProcessingOptions, ref result);

            int bodiesFound = (result.poseLandmarks != null) ? result.poseLandmarks.Count : 0;
            LastSuccess = success;
            LastBodiesFound = bodiesFound;
            LastTimestampMs = timestamp;
            UpdateLatestPoseCache(success, bodiesFound, result);
            Debug.Log($"[AI Vision] Success: {success} | Bodies Found: {bodiesFound}");

            // D. Draw
            if (_poseLandmarkerResultAnnotationController != null)
            {
                _poseLandmarkerResultAnnotationController.DrawNow(success ? result : default);
            }

            // E. Cleanup
            DisposeAllMasks(result);
            image.Dispose();
        }

        private void UpdateLatestPoseCache(bool success, int bodiesFound, in PoseLandmarkerResult result)
        {
            _latestPoseLandmarks.Clear();
            LastMeanVisibility = 0;
            LastMeanPresence = 0;

            if (!success || bodiesFound <= 0 || result.poseLandmarks == null)
            {
                return;
            }

            // Use the first detected pose.
            var pose0 = result.poseLandmarks[0].landmarks;
            if (pose0 == null || pose0.Count == 0) return;

            _latestPoseLandmarks.AddRange(pose0);

            float visSum = 0, presSum = 0;
            int visN = 0, presN = 0;
            for (int i = 0; i < pose0.Count; i++)
            {
                var lm = pose0[i];
                if (lm.visibility.HasValue) { visSum += Mathf.Clamp01(lm.visibility.Value); visN++; }
                if (lm.presence.HasValue) { presSum += Mathf.Clamp01(lm.presence.Value); presN++; }
            }
            LastMeanVisibility = visN > 0 ? (visSum / visN) : 0f;
            LastMeanPresence = presN > 0 ? (presSum / presN) : 0f;
        }

        // 5. HELPER: Cleanup Masks
        private void DisposeAllMasks(PoseLandmarkerResult result)
        {
            if (result.segmentationMasks != null)
            {
                foreach (var mask in result.segmentationMasks)
                {
                    mask.Dispose();
                }
            }
        }
    }
}