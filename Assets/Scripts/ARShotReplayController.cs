using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using UnityEngine.SceneManagement;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

public class ARShotReplayController : MonoBehaviour
{
    [Header("Analysis Source")]
    public TennisAnalysisController analysisController;
    [Tooltip("Optional: new post-analysis UI (3 buttons, shot report, nav drawer). If set, Continue/Analyze wiring moves there.")]
    public PostAnalysisFlowController postAnalysisFlow;

    [Header("AR Setup")]
    public Camera arCamera;
    public Camera nonArCamera;
    public ARRaycastManager arRaycastManager;
    [Tooltip("Optional: assign XR Origin's AR Plane Manager so horizontal floors are detected.")]
    public ARPlaneManager arPlaneManager;
    public GameObject arRootToEnable;
    public Canvas popupCanvas;

    [Header("Popups")]
    public GameObject analysisCompletePopup;
    public Button analysisCompleteContinueButton;
    [Tooltip("Optional: pick another video and run analysis again without continuing to AR.")]
    public Button analysisCompleteAnalyzeAgainButton;
    [Tooltip("Assign AppManager's VideoUploader so Analyze again can open the gallery.")]
    public VideoUploader videoUploader;
    public GameObject aimAtSurfacePopup;
    public Button aimYesButton;
    public Button aimCancelButton;

    [Header("Take-back AR feedback (after backswing ends)")]
    [Tooltip("Panel anchored to top of screen; shown when replay reaches end of backswing.")]
    public GameObject takebackFeedbackPanel;
    [Tooltip("Message text (e.g. Legacy Text on the panel).")]
    public Text takebackFeedbackText;
    [Tooltip("Optional panel background image to tint green/red.")]
    public Image takebackFeedbackPanelImage;
    public Button takebackFeedbackContinueButton;
    public Color takebackGreatPanelColor = new Color(0.2f, 0.72f, 0.35f, 0.92f);
    public Color takebackLowPanelColor = new Color(0.82f, 0.18f, 0.18f, 0.92f);
    public Color takebackGreatHandColor = new Color(0.35f, 0.9f, 0.45f);
    public Color takebackLowHandColor = new Color(0.95f, 0.25f, 0.25f);
    [Min(8)]
    [Tooltip("Ensures feedback message is readable if Inspector font size is too small.")]
    public int takebackFeedbackMinFontSize = 28;

    [Header("Replay UI (after stickman is placed)")]
    [Tooltip("Parent panel for replay + speed controls; hidden until placement succeeds.")]
    public GameObject replayControlsRoot;
    [Tooltip("Restarts the stickman animation from the first frame.")]
    public Button replayButton;
    [Tooltip("Optional: decreases replayPlaybackSpeed (slower motion).")]
    public Button replaySlowerButton;
    [Tooltip("Optional: increases replayPlaybackSpeed (faster motion).")]
    public Button replayFasterButton;
    [Tooltip("Optional: pauses/resumes replay so user can inspect pose.")]
    public Button replayPauseButton;
    [Tooltip("Optional: label for pause button; toggles Pause/Resume.")]
    public Text replayPauseButtonLabel;
    [Tooltip("Optional: shows current speed multiplier, e.g. 0.50x")]
    public Text replaySpeedLabel;
    [Tooltip("Optional: drag left = slower, right = faster. Uses replaySpeedMin / replaySpeedMax.")]
    public Slider replaySpeedSlider;

    [Tooltip("Drag VideoDisplay here, OR drag a parent object that contains the video + upload UI. Hidden when AR starts.")]
    public List<GameObject> hideWhenArStarts;
    public List<GameObject> hideWhenAnalysisCompleted;

    [Header("Recovery")]
    [Tooltip("If true, 'Analyze another video' reloads the scene, then opens gallery. This gives a truly fresh AR/XR state.")]
    public bool reloadSceneOnAnalyzeAgain = true;

    [Header("Stickman Rendering")]
    public Material lineMaterial;
    public float lineWidth = 0.01f;
    public float landmarkSize = 0.03f;
    public float replayScale = 1.4f;
    public bool autoPlayOnPlace = true;

    [Header("Real-world size & placement")]
    [Tooltip("Scale the recorded pose so its vertical span matches this height in meters (typical adult ~1.7–1.85).")]
    public float targetStickmanHeightMeters = 1.8f;
    [Tooltip("If true, replayScale is computed from the first analyzed frame so the figure matches targetStickmanHeightMeters.")]
    public bool autoScaleToTargetHeight = true;
    [Tooltip("Place the figure this many meters along the horizontal forward direction from the camera (tilt-stable).")]
    public float placementForwardDistance = 1.5f;
    [Tooltip("If true, floor position uses horizontal forward + floor height from a ray hit — phone pitch/tilt does not slide the figure left/right.")]
    public bool useTiltStableHorizontalPlacement = true;

    [Tooltip("If ARCore never finds a floor plane, still place the stickman ~1m in front of the camera.")]
    public bool allowPlacementWithoutDetectedPlane = true;

    [Tooltip("Extra rotation on stickman root if still wrong after upright placement. Try (180,0,0) or (0,180,0).")]
    public Vector3 stickmanRootEulerCorrection = Vector3.zero;

    [Range(0.05f, 1f)]
    [Tooltip("Higher = smoother replay but more lag. Reduces MediaPipe landmark jitter.")]
    public float replaySmoothing = 0.42f;

    [Range(0.05f, 2f)]
    [Tooltip("Playback speed: 1 = match original timing, 0.5 = half speed (slower swing).")]
    public float replayPlaybackSpeed = 0.5f;

    [Tooltip("Minimum / maximum when using Slower / Faster buttons.")]
    public float replaySpeedMin = 0.1f;
    public float replaySpeedMax = 2f;
    [Tooltip("How much one tap on Slower/Faster changes speed.")]
    public float replaySpeedStep = 0.1f;

    private readonly List<ARRaycastHit> _raycastHits = new List<ARRaycastHit>();
    private readonly List<GameObject> _landmarkDots = new List<GameObject>();
    private readonly List<LineRenderer> _bones = new List<LineRenderer>();

    private Vector3[] _smoothedWorld;
    private bool _smoothingPrimed;

    private Transform _stickmanRoot;
    private IReadOnlyList<TennisAnalysisController.PoseFrameSample> _frames;
    private Coroutine _replayCoroutine;
    private bool _isReplayPaused;
    private bool _wasAnalyzing;
    private bool _analysisHandled;
    private bool _isArFlowStarting;
    private Coroutine _autoPlaceCoroutine;
    private static bool _pickVideoAfterSceneReload;

    private ForehandElbowAnalyzer.ForehandElbowAnalysisResult _replayForehand;
    private int[] _hittingHandIndices;
    private bool[] _boneTouchesHand;
    private Color[] _dotDefaultColors;
    private Color[] _boneDefaultStart;
    private Color[] _boneDefaultEnd;
    private bool _stickmanDefaultColorsCached;
    private bool _takebackContinueClicked;

    private static readonly int[,] BonePairs =
    {
        {11, 12}, {11, 13}, {13, 15}, {15, 17}, {15, 19}, {15, 21},
        {12, 14}, {14, 16}, {16, 18}, {16, 20}, {16, 22},
        {11, 23}, {12, 24}, {23, 24},
        {23, 25}, {25, 27}, {27, 29}, {27, 31},
        {24, 26}, {26, 28}, {28, 30}, {28, 32}
    };

    /// <summary>Ankles + feet — lowest point for initial placement on the floor.</summary>
    private static readonly int[] FootLandmarkIndices = { 27, 28, 29, 30, 31, 32 };

    private void Awake()
    {
        if (analysisCompletePopup != null) analysisCompletePopup.SetActive(false);
        if (aimAtSurfacePopup != null) aimAtSurfacePopup.SetActive(false);
        if (arRootToEnable != null) arRootToEnable.SetActive(false);
        if (replayControlsRoot != null) replayControlsRoot.SetActive(false);
        if (takebackFeedbackPanel != null) takebackFeedbackPanel.SetActive(false);
    }

    private void Start()
    {
        if (analysisController == null)
        {
            Debug.LogError("[ARShotReplay] Analysis Controller is not assigned.");
        }
        else
        {
            _wasAnalyzing = analysisController.isAnalyzing;
        }

        if (popupCanvas != null && popupCanvas.renderMode == RenderMode.ScreenSpaceCamera && popupCanvas.worldCamera == null && nonArCamera != null)
        {
            popupCanvas.worldCamera = nonArCamera;
        }

        SyncReplaySpeedUi();

        if (_pickVideoAfterSceneReload)
        {
            _pickVideoAfterSceneReload = false;
            StartCoroutine(PickVideoAfterReloadRoutine());
        }
    }

    private IEnumerator PickVideoAfterReloadRoutine()
    {
        // Let scene/UI wiring settle before opening gallery plugin.
        yield return null;
        yield return null;

        if (videoUploader != null)
            videoUploader.PickVideoAndAnalyze();
        else
            Debug.LogWarning("[ARShotReplay] videoUploader missing after reload; cannot auto-pick video.");
    }

    private void Update()
    {
        if (analysisController == null) return;

        if (_wasAnalyzing && !analysisController.isAnalyzing && !_analysisHandled)
        {
            var recorded = analysisController.RecordedFrames;
            Debug.Log($"[ARShotReplay] Fallback finish detected. Frames: {(recorded != null ? recorded.Count : 0)}");
            OnAnalysisCompleted(recorded);
        }

        if (!_wasAnalyzing && analysisController.isAnalyzing)
        {
            _analysisHandled = false;
        }

        _wasAnalyzing = analysisController.isAnalyzing;
    }

    private void OnEnable()
    {
        if (analysisController != null) analysisController.AnalysisCompleted += OnAnalysisCompleted;
        if (postAnalysisFlow == null)
        {
            if (analysisCompleteContinueButton != null)
                analysisCompleteContinueButton.onClick.AddListener(OnAnalysisContinuePressed);
            if (analysisCompleteAnalyzeAgainButton != null)
                analysisCompleteAnalyzeAgainButton.onClick.AddListener(OnAnalysisAnalyzeAgainPressed);
        }
        if (aimYesButton != null) aimYesButton.onClick.AddListener(OnAimYesButtonClicked);
        if (aimCancelButton != null) aimCancelButton.onClick.AddListener(OnAimCancelPressed);
        if (replayButton != null) replayButton.onClick.AddListener(PlayReplay);
        if (replaySlowerButton != null) replaySlowerButton.onClick.AddListener(OnReplaySlowerClicked);
        if (replayFasterButton != null) replayFasterButton.onClick.AddListener(OnReplayFasterClicked);
        if (replayPauseButton != null) replayPauseButton.onClick.AddListener(ToggleReplayPause);
        if (replaySpeedSlider != null) replaySpeedSlider.onValueChanged.AddListener(OnReplaySpeedSliderChanged);
        if (takebackFeedbackContinueButton != null)
            takebackFeedbackContinueButton.onClick.AddListener(OnTakebackFeedbackContinueClicked);
    }

    private void OnDisable()
    {
        if (analysisController != null) analysisController.AnalysisCompleted -= OnAnalysisCompleted;
        if (postAnalysisFlow == null)
        {
            if (analysisCompleteContinueButton != null)
                analysisCompleteContinueButton.onClick.RemoveListener(OnAnalysisContinuePressed);
            if (analysisCompleteAnalyzeAgainButton != null)
                analysisCompleteAnalyzeAgainButton.onClick.RemoveListener(OnAnalysisAnalyzeAgainPressed);
        }
        if (aimYesButton != null) aimYesButton.onClick.RemoveListener(OnAimYesButtonClicked);
        if (aimCancelButton != null) aimCancelButton.onClick.RemoveListener(OnAimCancelPressed);
        if (replayButton != null) replayButton.onClick.RemoveListener(PlayReplay);
        if (replaySlowerButton != null) replaySlowerButton.onClick.RemoveListener(OnReplaySlowerClicked);
        if (replayFasterButton != null) replayFasterButton.onClick.RemoveListener(OnReplayFasterClicked);
        if (replayPauseButton != null) replayPauseButton.onClick.RemoveListener(ToggleReplayPause);
        if (replaySpeedSlider != null) replaySpeedSlider.onValueChanged.RemoveListener(OnReplaySpeedSliderChanged);
        if (takebackFeedbackContinueButton != null)
            takebackFeedbackContinueButton.onClick.RemoveListener(OnTakebackFeedbackContinueClicked);
    }

    private void OnAnalysisCompleted(IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames)
    {
        RefreshForehandReplayCache();
        foreach(var obj in hideWhenAnalysisCompleted)
        {
            if (obj != null)
            {
                obj.SetActive(false);
            }
        }
        _frames = frames;
        _analysisHandled = true;
        Debug.Log($"[ARShotReplay] Analysis completed callback received. Frames: {(frames != null ? frames.Count : 0)}");
        if (postAnalysisFlow != null)
        {
            postAnalysisFlow.ShowPostAnalysisEntry();
            Debug.Log("[ARShotReplay] Post-analysis flow UI shown.");
        }
        else if (analysisCompletePopup != null)
        {
            analysisCompletePopup.SetActive(true);
            Debug.Log("[ARShotReplay] Showing AnalysisCompletePopup.");
        }
        else
        {
            Debug.LogWarning("[ARShotReplay] Analysis popup is not assigned.");
        }
    }

    /// <summary>Used by PostAnalysisFlowController for "Visualize your shot".</summary>
    public void StartArFlowFromPostAnalysis()
    {
        if (_isArFlowStarting)
        {
            Debug.Log("[ARShotReplay] AR flow start ignored: already starting.");
            return;
        }
        StartCoroutine(ContinueToArFlow());
    }

    /// <summary>Used by PostAnalysisFlowController for "Analyze again" / drawer.</summary>
    public void RunAnalyzeAgainFromPostAnalysis()
    {
        OnAnalysisAnalyzeAgainPressed();
    }

    void ExitArIfActiveForMenu()
    {
        ForceFreshArShutdown();
    }

    /// <summary>
    /// Fully tears down AR/XR and restores non-AR UI/camera so the next AR entry starts like first launch.
    /// </summary>
    void ForceFreshArShutdown()
    {
        _isArFlowStarting = false;

        if (aimAtSurfacePopup != null)
            aimAtSurfacePopup.SetActive(false);
        if (takebackFeedbackPanel != null)
            takebackFeedbackPanel.SetActive(false);
        if (replayControlsRoot != null)
            replayControlsRoot.SetActive(false);
        if (_autoPlaceCoroutine != null)
        {
            StopCoroutine(_autoPlaceCoroutine);
            _autoPlaceCoroutine = null;
        }

        StopAllCoroutines();
        _replayCoroutine = null;
        _isReplayPaused = false;
        RefreshPauseButtonLabel();

        if (_stickmanRoot != null)
            _stickmanRoot.gameObject.SetActive(false);

        if (arRootToEnable != null)
            arRootToEnable.SetActive(false);
        foreach (var o in hideWhenArStarts)
        {
            if (o != null)
                o.SetActive(true);
        }

        if (arCamera != null)
            arCamera.gameObject.SetActive(false);
        if (nonArCamera != null)
            nonArCamera.gameObject.SetActive(true);
        if (popupCanvas != null &&
            popupCanvas.renderMode == RenderMode.ScreenSpaceCamera &&
            nonArCamera != null)
        {
            popupCanvas.worldCamera = nonArCamera;
        }

        // Force ARSession component through a disabled state before next start.
        if (arRootToEnable != null)
        {
            var session = arRootToEnable.GetComponentInChildren<ARSession>(true);
            if (session != null)
                session.enabled = false;
        }

        var xr = XRGeneralSettings.Instance;
        if (xr != null && xr.Manager != null)
        {
            try
            {
                if (xr.Manager.activeLoader != null)
                {
                    xr.Manager.StopSubsystems();
                    xr.Manager.DeinitializeLoader();
                    TryResetArSessionStaticStateToNone();
                    Debug.Log("[ARShotReplay] XR subsystems stopped and loader deinitialized for clean re-entry.");
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ARShotReplay] XR teardown: {e.Message}");
            }
        }

        if (arRootToEnable != null)
        {
            var session = arRootToEnable.GetComponentInChildren<ARSession>(true);
            if (session != null)
                session.enabled = true;
        }
    }

    private void OnAnalysisContinuePressed()
    {
        StartCoroutine(ContinueToArFlow());
    }

    private void OnAnalysisAnalyzeAgainPressed()
    {
        if (reloadSceneOnAnalyzeAgain)
        {
            _pickVideoAfterSceneReload = true;
            var active = SceneManager.GetActiveScene();
            if (active.IsValid())
            {
                SceneManager.LoadScene(active.buildIndex);
                return;
            }
            Debug.LogWarning("[ARShotReplay] Active scene invalid; falling back to in-place AR reset.");
        }

        ForceFreshArShutdown();

        if (analysisCompletePopup != null) analysisCompletePopup.SetActive(false);
        foreach (var obj in hideWhenAnalysisCompleted)
        {
            if (obj != null) obj.SetActive(true);
        }
        _analysisHandled = false;

        if (videoUploader != null)
            videoUploader.PickVideoAndAnalyze();
        else
            Debug.LogWarning("[ARShotReplay] VideoUploader is not assigned; cannot analyze again.");
    }


    private IEnumerator ContinueToArFlow()
    {
        if (_isArFlowStarting)
            yield break;
        _isArFlowStarting = true;

        Debug.Log("[ARShotReplay] Continue pressed — starting AR flow.");
        if (postAnalysisFlow != null)
            postAnalysisFlow.HidePostAnalysisEntry();
        else if (analysisCompletePopup != null)
            analysisCompletePopup.SetActive(false);

#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
        {
            Debug.Log("[ARShotReplay] Requesting CAMERA permission (wait for Allow)...");
            Permission.RequestUserPermission(Permission.Camera);
            float waited = 0f;
            while (!Permission.HasUserAuthorizedPermission(Permission.Camera) && waited < 120f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                Debug.LogError("[ARShotReplay] Camera permission denied — AR cannot start.");
                _isArFlowStarting = false;
                yield break;
            }
            Debug.Log("[ARShotReplay] Camera permission granted.");
        }
#endif
        yield return EnsureXrLoaderAndSessionAvailability();

        if (ARSession.state == ARSessionState.CheckingAvailability)
        {
            Debug.LogError("[ARShotReplay] ARSession stuck in CheckingAvailability after recovery. Update Google Play Services for AR.");
        }

        if (arRootToEnable != null) arRootToEnable.SetActive(true);

        if (nonArCamera != null && nonArCamera != arCamera)
        {
            nonArCamera.gameObject.SetActive(false);
        }
        DisableAllCamerasExcept(arCamera);

        ConfigureArCameraForDevice();
        ConfigurePlaneDetection();

        yield return WaitForArSessionReady();

        var sessionState = ARSession.state;
        bool arReady = sessionState == ARSessionState.Ready || sessionState >= ARSessionState.SessionInitializing;
        if (!arReady)
        {
            Debug.LogWarning($"[ARShotReplay] AR session did not become ready ({sessionState}). Restoring non-AR UI.");
            RestoreToNonArUiStateAfterArStartFailure();
            _isArFlowStarting = false;
            yield break;
        }

        foreach (var obj in hideWhenArStarts)
        {
            if (obj != null)
            {
                obj.SetActive(false);
            }
        }

        if (popupCanvas != null && popupCanvas.renderMode == RenderMode.ScreenSpaceCamera && arCamera != null)
        {
            popupCanvas.worldCamera = arCamera;
            popupCanvas.planeDistance = Mathf.Clamp(popupCanvas.planeDistance, 0.3f, 2f);
        }

        if (popupCanvas != null)
        {
            popupCanvas.sortingOrder = Mathf.Max(popupCanvas.sortingOrder, 100);
        }

        if (_autoPlaceCoroutine != null)
        {
            StopCoroutine(_autoPlaceCoroutine);
            _autoPlaceCoroutine = null;
        }
        _autoPlaceCoroutine = StartCoroutine(AutoPlaceStickmanAfterArReady());

        if (postAnalysisFlow != null)
        {
            postAnalysisFlow.SetNavigationDrawerVisible(true);
            postAnalysisFlow.BringNavToFront();
        }

        _isArFlowStarting = false;
    }

    private IEnumerator AutoPlaceStickmanAfterArReady()
    {
        // Give AR raycasts a short warm-up window before placement attempts.
        yield return null;
        yield return null;

        const int autoAttempts = 180;
        for (int i = 0; i < autoAttempts; i++)
        {
            if (TryPlaceStickman())
            {
                if (aimAtSurfacePopup != null)
                    aimAtSurfacePopup.SetActive(false);
                ShowReplayControlsIfNeeded();
                if (autoPlayOnPlace)
                    PlayReplay();
                _autoPlaceCoroutine = null;
                yield break;
            }
            yield return null;
        }

        Debug.LogWarning("[ARShotReplay] Auto-placement timed out; showing manual placement popup.");
        ShowManualPlacementPopup();
        _autoPlaceCoroutine = null;
    }

    private void ShowManualPlacementPopup()
    {
        if (aimAtSurfacePopup == null) return;

        MakeAimPopupSeeThrough();
        var group = aimAtSurfacePopup.GetComponent<CanvasGroup>();
        if (group != null)
        {
            group.alpha = 1f;
            group.interactable = true;
            group.blocksRaycasts = true;
        }

        aimAtSurfacePopup.SetActive(true);
        aimAtSurfacePopup.transform.SetAsLastSibling();
    }

    private void RestoreToNonArUiStateAfterArStartFailure()
    {
        if (aimAtSurfacePopup != null)
            aimAtSurfacePopup.SetActive(false);
        if (replayControlsRoot != null)
            replayControlsRoot.SetActive(false);
        if (arRootToEnable != null)
            arRootToEnable.SetActive(false);

        foreach (var obj in hideWhenArStarts)
        {
            if (obj != null)
                obj.SetActive(true);
        }

        if (arCamera != null)
            arCamera.gameObject.SetActive(false);
        if (nonArCamera != null)
            nonArCamera.gameObject.SetActive(true);

        if (popupCanvas != null &&
            popupCanvas.renderMode == RenderMode.ScreenSpaceCamera &&
            nonArCamera != null)
        {
            popupCanvas.worldCamera = nonArCamera;
        }

        if (postAnalysisFlow != null)
        {
            postAnalysisFlow.ShowPostAnalysisEntry();
            postAnalysisFlow.SetNavigationDrawerVisible(true);
            postAnalysisFlow.BringNavToFront();
        }
        else if (analysisCompletePopup != null)
        {
            analysisCompletePopup.SetActive(true);
        }

        if (_autoPlaceCoroutine != null)
        {
            StopCoroutine(_autoPlaceCoroutine);
            _autoPlaceCoroutine = null;
        }
    }

    private void MakeAimPopupSeeThrough()
    {
        var img = aimAtSurfacePopup.GetComponent<Image>();
        if (img != null)
        {
            var c = img.color;
            c.a = 0f;
            img.color = c;
            img.raycastTarget = false;
        }
    }

    private void ConfigurePlaneDetection()
    {
        if (arPlaneManager == null && arRootToEnable != null)
        {
            arPlaneManager = arRootToEnable.GetComponentInChildren<ARPlaneManager>(true);
        }
        if (arPlaneManager != null)
        {
            arPlaneManager.enabled = true;
            arPlaneManager.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            Debug.Log("[ARShotReplay] ARPlaneManager: horizontal plane detection requested.");
        }
    }

    private IEnumerator WaitForArSessionReady()
    {
        float t = 0f;
        float lastLog = 0f;
        const float timeout = 30f;

        while (t < timeout)
        {
            var s = ARSession.state;
            if (s == ARSessionState.Unsupported || s == ARSessionState.NeedsInstall)
            {
                Debug.LogError($"[ARShotReplay] AR not available on this device: {s}");
                yield break;
            }

            if (s == ARSessionState.Ready || s >= ARSessionState.SessionInitializing)
            {
                Debug.Log($"[ARShotReplay] ARSession.state = {s} (OK to use AR).");
                yield break;
            }

            if (t - lastLog >= 2f)
            {
                Debug.Log($"[ARShotReplay] ARSession.state = {s} (waiting for session to start...)");
                lastLog = t;
            }

            t += Time.unscaledDeltaTime;
            yield return null;
        }

        Debug.LogWarning($"[ARShotReplay] ARSession still not SessionInitializing after {timeout}s: {ARSession.state}");
    }

    private IEnumerator EnsureXrLoaderAndSessionAvailability()
    {
        var xr = XRGeneralSettings.Instance;
        if (xr == null || xr.Manager == null)
        {
            Debug.LogError("[ARShotReplay] XR General Settings / Manager missing.");
            yield break;
        }

        var mgr = xr.Manager;
        if (mgr.activeLoader == null)
        {
            Debug.Log("[ARShotReplay] Initializing XR loader (ARCore)...");
            mgr.InitializeLoaderSync();
        }

        if (mgr.activeLoader == null)
        {
            Debug.LogError("[ARShotReplay] XR activeLoader is null after InitializeLoaderSync.");
            yield break;
        }

        Debug.Log($"[ARShotReplay] XR active loader: {mgr.activeLoader.name}");

        mgr.StartSubsystems();
        yield return null;
        yield return null;

        Debug.Log($"[ARShotReplay] Before availability handling: ARSession.state = {ARSession.state}");

        if (ARSession.state == ARSessionState.None)
        {
            yield return ARSession.CheckAvailability();
            Debug.Log($"[ARShotReplay] After CheckAvailability: ARSession.state = {ARSession.state}");
        }
        else if (ARSession.state == ARSessionState.CheckingAvailability)
        {
            Debug.LogWarning("[ARShotReplay] ARSession already CheckingAvailability — waiting 15s...");
            float t = 0f;
            while (ARSession.state == ARSessionState.CheckingAvailability && t < 15f)
            {
                t += Time.unscaledDeltaTime;
                yield return null;
            }
            Debug.Log($"[ARShotReplay] After 15s wait: ARSession.state = {ARSession.state}");

            if (ARSession.state == ARSessionState.CheckingAvailability)
            {
                yield return RecoverStuckArAvailability(mgr);
            }
        }
        else if (ARSession.state == ARSessionState.Ready ||
                 ARSession.state >= ARSessionState.SessionInitializing)
        {
            Debug.Log($"[ARShotReplay] AR availability already resolved: {ARSession.state}");
        }

        if (ARSession.state == ARSessionState.NeedsInstall)
        {
            Debug.LogWarning("[ARShotReplay] Google Play Services for AR may need update.");
        }

        if (ARSession.state == ARSessionState.Unsupported)
        {
            Debug.LogError("[ARShotReplay] AR is not supported on this device.");
            yield break;
        }
    }

    private IEnumerator RecoverStuckArAvailability(XRManagerSettings mgr)
    {
        Debug.LogWarning("[ARShotReplay] Recovering stuck AR availability (deinit XR, reset session state, re-init)...");

        try
        {
            mgr.StopSubsystems();
            mgr.DeinitializeLoader();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ARShotReplay] XR deinit: {e.Message}");
        }

        yield return null;

        TryResetArSessionStaticStateToNone();

        mgr.InitializeLoaderSync();
        if (mgr.activeLoader == null)
        {
            Debug.LogError("[ARShotReplay] Recovery failed: no XR loader after re-init.");
            yield break;
        }

        mgr.StartSubsystems();
        yield return null;
        yield return null;

        Debug.Log($"[ARShotReplay] After recovery, before CheckAvailability: ARSession.state = {ARSession.state}");

        if (ARSession.state == ARSessionState.None)
        {
            yield return ARSession.CheckAvailability();
        }

        Debug.Log($"[ARShotReplay] After recovery CheckAvailability: ARSession.state = {ARSession.state}");
    }

    private static void TryResetArSessionStaticStateToNone()
    {
        try
        {
            var field = typeof(ARSession).GetField("s_State", BindingFlags.Static | BindingFlags.NonPublic);
            if (field != null)
            {
                field.SetValue(null, ARSessionState.None);
                Debug.Log("[ARShotReplay] Reset ARSession static state to None.");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[ARShotReplay] Could not reset ARSession state: {e.Message}");
        }
    }

    private static void DisableAllCamerasExcept(Camera keep)
    {
        if (keep == null) return;
        var all = FindObjectsOfType<Camera>(true);
        foreach (var cam in all)
        {
            if (cam != null && cam != keep)
            {
                cam.gameObject.SetActive(false);
            }
        }
    }

    private void ConfigureArCameraForDevice()
    {
        if (arCamera == null) return;

        var arCamMgr = arCamera.GetComponent<ARCameraManager>();
        if (arCamMgr != null)
        {
            arCamMgr.requestedFacingDirection = CameraFacingDirection.World;
            Debug.Log($"[ARShotReplay] ARCameraManager facing = {arCamMgr.requestedFacingDirection}");
        }
        else
        {
            Debug.LogError("[ARShotReplay] AR Camera has no ARCameraManager.");
        }

        var bg = arCamera.GetComponent<ARCameraBackground>();
        if (bg != null)
        {
            bg.enabled = true;
            Debug.Log("[ARShotReplay] ARCameraBackground enabled.");
        }
        else
        {
            Debug.LogError("[ARShotReplay] AR Camera has no ARCameraBackground.");
        }
    }

    private void OnAimYesButtonClicked()
    {
        StartCoroutine(OnAimYesPressedRoutine());
    }

    private IEnumerator OnAimYesPressedRoutine()
    {
        if (_frames == null || _frames.Count == 0)
        {
            Debug.LogWarning("[ARShotReplay] No analyzed frames available for replay.");
            yield break;
        }

        for (int attempt = 0; attempt < 60; attempt++)
        {
            if (TryPlaceStickman())
            {
                if (aimAtSurfacePopup != null) aimAtSurfacePopup.SetActive(false);
                ShowReplayControlsIfNeeded();
                if (autoPlayOnPlace) PlayReplay();
                yield break;
            }
            yield return null;
        }

        Debug.LogWarning("[ARShotReplay] Could not find a floor plane. Tilt phone down, wait 2–3s, then tap Yes again.");
    }

    private void OnAimCancelPressed()
    {
        if (aimAtSurfacePopup != null) aimAtSurfacePopup.SetActive(false);
    }

    private bool TryPlaceStickman()
    {
        if (_frames == null || _frames.Count == 0)
        {
            Debug.LogWarning("[ARShotReplay] No frames to size / place stickman.");
            return false;
        }

        if (arCamera == null || arRaycastManager == null)
        {
            Debug.LogWarning("[ARShotReplay] Assign arCamera and arRaycastManager.");
            return false;
        }

        ApplyTargetHeightScale(_frames[0]);

        var mask = TrackableType.PlaneWithinPolygon | TrackableType.PlaneWithinBounds | TrackableType.PlaneEstimated;
        Vector2[] probePoints =
        {
            new Vector2(Screen.width * 0.5f, Screen.height * 0.45f),
            new Vector2(Screen.width * 0.5f, Screen.height * 0.35f),
            new Vector2(Screen.width * 0.5f, Screen.height * 0.25f),
            new Vector2(Screen.width * 0.5f, Screen.height * 0.55f),
            new Vector2(Screen.width * 0.45f, Screen.height * 0.4f),
            new Vector2(Screen.width * 0.55f, Screen.height * 0.4f)
        };

        float floorY = 0f;
        bool haveFloorSample = false;
        Pose floorHitPose = default;

        foreach (var p in probePoints)
        {
            if (!arRaycastManager.Raycast(p, _raycastHits, mask) || _raycastHits.Count == 0)
            {
                continue;
            }

            floorHitPose = _raycastHits[0].pose;
            floorY = floorHitPose.position.y;
            haveFloorSample = true;
            break;
        }

        if (!haveFloorSample && allowPlacementWithoutDetectedPlane)
        {
            var c = arCamera.transform;
            floorY = c.position.y - 1.55f;
            haveFloorSample = true;
            floorHitPose.position = new Vector3(c.position.x, floorY, c.position.z);
            floorHitPose.rotation = Quaternion.identity;
            Debug.Log("[ARShotReplay] No plane ray hit — estimating floor height from camera (fallback).");
        }

        if (!haveFloorSample)
        {
            return false;
        }

        CreateStickmanIfNeeded();
        RefreshStickmanVisualSizes();

        Vector3 flatForward = Vector3.forward;
        if (arCamera != null)
        {
            flatForward = Vector3.ProjectOnPlane(arCamera.transform.forward, Vector3.up).normalized;
            if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;
        }

        Vector3 placePosition;
        if (useTiltStableHorizontalPlacement)
        {
            var camPos = arCamera.transform.position;
            placePosition = camPos + flatForward * Mathf.Max(0.3f, placementForwardDistance);
            placePosition.y = floorY;
        }
        else
        {
            placePosition = floorHitPose.position;
        }

        SetStickmanRootOnFloor(placePosition, flatForward);
        AlignFeetToFloorPlane(floorY, _frames[0]);
        _smoothingPrimed = false;

        _stickmanRoot.gameObject.SetActive(true);
        return true;
    }

    /// <summary>
    /// Sets root position and yaw so the character stands on the horizontal plane; feet are adjusted separately.
    /// </summary>
    private void SetStickmanRootOnFloor(Vector3 floorPosition, Vector3 worldFlatForward)
    {
        Vector3 up = Vector3.up;
        Vector3 flatFwd = worldFlatForward;
        if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;

        Quaternion rot = Quaternion.LookRotation(flatFwd, up);
        rot *= Quaternion.Euler(stickmanRootEulerCorrection);
        _stickmanRoot.SetPositionAndRotation(floorPosition, rot);
    }

    /// <summary>
    /// Root was hip-centered; shift Y so the lowest foot landmark lies on the floor plane (world up).
    /// </summary>
    private void AlignFeetToFloorPlane(float floorY, TennisAnalysisController.PoseFrameSample frame)
    {
        if (_stickmanRoot == null || frame?.landmarks == null || frame.landmarks.Length < 33)
        {
            return;
        }

        Vector3 leftHip = ToLocalPoint(frame.landmarks[23]);
        Vector3 rightHip = ToLocalPoint(frame.landmarks[24]);
        Vector3 hipCenter = (leftHip + rightHip) * 0.5f;

        float minFootWorldY = float.MaxValue;
        foreach (int idx in FootLandmarkIndices)
        {
            Vector3 local = ToLocalPoint(frame.landmarks[idx]) - hipCenter;
            Vector3 footWorld = _stickmanRoot.TransformPoint(local);
            minFootWorldY = Mathf.Min(minFootWorldY, footWorld.y);
        }

        if (minFootWorldY >= float.MaxValue - 1f)
        {
            return;
        }

        float delta = floorY - minFootWorldY;
        var p = _stickmanRoot.position;
        p.y += delta;
        _stickmanRoot.position = p;
    }

    private void ApplyTargetHeightScale(TennisAnalysisController.PoseFrameSample referenceFrame)
    {
        if (!autoScaleToTargetHeight || referenceFrame?.landmarks == null || referenceFrame.landmarks.Length < 33)
        {
            UpdateStickmanVisualSizesForHeight();
            return;
        }

        float extent = ComputeVerticalExtentWithUnitScale(referenceFrame);
        extent = Mathf.Max(0.0008f, extent);
        float target = Mathf.Max(0.5f, targetStickmanHeightMeters);
        replayScale = Mathf.Clamp(target / extent, 0.4f, 12f);
        UpdateStickmanVisualSizesForHeight();
    }

    /// <summary>Vertical span of pose in meters if scale were 1 (before applying replayScale).</summary>
    private float ComputeVerticalExtentWithUnitScale(TennisAnalysisController.PoseFrameSample frame)
    {
        const float s = 1f;
        Vector3 leftHip = ToLocalPoint(frame.landmarks[23], s);
        Vector3 rightHip = ToLocalPoint(frame.landmarks[24], s);
        Vector3 hipCenter = (leftHip + rightHip) * 0.5f;

        float minY = float.MaxValue;
        float maxY = float.MinValue;
        for (int i = 0; i < 33; i++)
        {
            Vector3 lp = ToLocalPoint(frame.landmarks[i], s) - hipCenter;
            minY = Mathf.Min(minY, lp.y);
            maxY = Mathf.Max(maxY, lp.y);
        }

        return Mathf.Max(0.0008f, maxY - minY);
    }

    private void UpdateStickmanVisualSizesForHeight()
    {
        float h = autoScaleToTargetHeight
            ? Mathf.Max(0.5f, targetStickmanHeightMeters)
            : Mathf.Clamp(replayScale * 0.65f, 0.8f, 2.5f);
        landmarkSize = Mathf.Clamp(h * 0.012f, 0.012f, 0.09f);
        lineWidth = Mathf.Clamp(h * 0.0024f, 0.004f, 0.045f);
    }

    private void RefreshStickmanVisualSizes()
    {
        for (int i = 0; i < _landmarkDots.Count; i++)
        {
            if (_landmarkDots[i] != null)
            {
                _landmarkDots[i].transform.localScale = Vector3.one * landmarkSize;
            }
        }

        foreach (var lr in _bones)
        {
            if (lr == null) continue;
            lr.startWidth = lineWidth;
            lr.endWidth = lineWidth;
        }
    }

    /// <summary>Call from UI or script to replay the stickman animation.</summary>
    public void PlayReplay()
    {
        if (_frames == null || _frames.Count == 0) return;
        if (_replayCoroutine != null) StopCoroutine(_replayCoroutine);
        RefreshForehandReplayCache();
        _smoothingPrimed = false;
        _isReplayPaused = false;
        RefreshPauseButtonLabel();
        _replayCoroutine = StartCoroutine(ReplayRoutine());
    }

    private void RefreshForehandReplayCache()
    {
        if (analysisController == null)
        {
            _replayForehand = default;
            _hittingHandIndices = null;
            _boneTouchesHand = null;
            return;
        }

        _replayForehand = analysisController.LastForehandElbowAnalysis;
        if (!_replayForehand.HasEnoughData)
        {
            _hittingHandIndices = null;
            _boneTouchesHand = null;
            return;
        }

        int w = _replayForehand.HittingWristIndex;
        _hittingHandIndices = w == 16
            ? new[] { 16, 18, 20, 22 }
            : new[] { 15, 17, 19, 21 };

        RebuildHandBoneTouchMask();
    }

    private void RebuildHandBoneTouchMask()
    {
        if (_hittingHandIndices == null || _bones.Count == 0)
        {
            _boneTouchesHand = null;
            return;
        }

        _boneTouchesHand = new bool[_bones.Count];
        for (int bi = 0; bi < _bones.Count; bi++)
        {
            int a = BonePairs[bi, 0];
            int b = BonePairs[bi, 1];
            _boneTouchesHand[bi] = LandmarkIndexInHandSet(a) || LandmarkIndexInHandSet(b);
        }
    }

    private bool LandmarkIndexInHandSet(int idx)
    {
        if (_hittingHandIndices == null) return false;
        for (int i = 0; i < _hittingHandIndices.Length; i++)
        {
            if (_hittingHandIndices[i] == idx) return true;
        }
        return false;
    }

    private void OnTakebackFeedbackContinueClicked()
    {
        _takebackContinueClicked = true;
    }

    private void ShowReplayControlsIfNeeded()
    {
        if (replayControlsRoot != null)
        {
            replayControlsRoot.SetActive(true);
            SyncReplaySpeedUi();
        }
    }

    private void OnReplaySlowerClicked()
    {
        float step = Mathf.Max(0.01f, replaySpeedStep);
        replayPlaybackSpeed = Mathf.Clamp(replayPlaybackSpeed - step, replaySpeedMin, replaySpeedMax);
        SyncReplaySpeedUi();
    }

    private void OnReplayFasterClicked()
    {
        float step = Mathf.Max(0.01f, replaySpeedStep);
        replayPlaybackSpeed = Mathf.Clamp(replayPlaybackSpeed + step, replaySpeedMin, replaySpeedMax);
        SyncReplaySpeedUi();
    }

    public void ToggleReplayPause()
    {
        if (_replayCoroutine == null) return;
        _isReplayPaused = !_isReplayPaused;
        RefreshPauseButtonLabel();
    }

    private void OnReplaySpeedSliderChanged(float value)
    {
        replayPlaybackSpeed = Mathf.Clamp(value, replaySpeedMin, replaySpeedMax);
        RefreshReplaySpeedLabel();
    }

    private void SyncReplaySpeedUi()
    {
        if (replaySpeedSlider != null)
        {
            replaySpeedSlider.minValue = replaySpeedMin;
            replaySpeedSlider.maxValue = replaySpeedMax;
            replaySpeedSlider.SetValueWithoutNotify(Mathf.Clamp(replayPlaybackSpeed, replaySpeedMin, replaySpeedMax));
        }
        RefreshReplaySpeedLabel();
        RefreshPauseButtonLabel();
    }

    private void RefreshReplaySpeedLabel()
    {
        if (replaySpeedLabel != null)
        {
            replaySpeedLabel.text = $"Speed: {replayPlaybackSpeed:0.00}x";
        }
    }

    private void RefreshPauseButtonLabel()
    {
        if (replayPauseButtonLabel != null)
        {
            replayPauseButtonLabel.text = _isReplayPaused ? "Resume" : "Pause";
        }
    }

    private IEnumerator ReplayRoutine()
    {
        float speed = Mathf.Max(0.05f, replayPlaybackSpeed);
        for (int i = 0; i < _frames.Count; i++)
        {
            while (_isReplayPaused)
            {
                yield return null;
            }

            var frame = _frames[i];
            ApplyFrame(frame, i);

            if (_replayForehand.HasEnoughData && i == _replayForehand.BackswingTurnaroundIndex)
            {
                yield return TakebackFeedbackPauseRoutine();
                RestoreHittingHandVisualsToDefault();
            }

            if (i < _frames.Count - 1)
            {
                long dtMs = _frames[i + 1].timestampMs - frame.timestampMs;
                if (dtMs < 1) dtMs = 33;
                float waitSec = (dtMs / 1000f) / speed;
                float elapsed = 0f;
                while (elapsed < waitSec)
                {
                    while (_isReplayPaused)
                    {
                        yield return null;
                    }
                    elapsed += Time.deltaTime;
                    yield return null;
                }
            }
            else
            {
                yield return null;
            }
        }

        RestoreHittingHandVisualsToDefault();

        _replayCoroutine = null;
        _isReplayPaused = false;
        RefreshPauseButtonLabel();
    }

    private IEnumerator TakebackFeedbackPauseRoutine()
    {
        if (takebackFeedbackPanel == null && takebackFeedbackText == null && takebackFeedbackContinueButton == null)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            yield break;
        }

        if (takebackFeedbackPanel != null)
        {
            takebackFeedbackPanel.SetActive(true);
            // IMPORTANT: Never call SetAsFirstSibling() on panelImage.transform when the Image lives on the
            // panel root — that moves the whole panel behind other Canvas children and blocks taps + text.
            takebackFeedbackPanel.transform.SetAsLastSibling();
            var grp = takebackFeedbackPanel.GetComponent<CanvasGroup>();
            if (grp != null)
            {
                grp.alpha = 1f;
                grp.interactable = true;
                grp.blocksRaycasts = true;
            }
        }

        if (takebackFeedbackPanelImage != null)
        {
            bool imageIsSeparateChild =
                takebackFeedbackPanel != null &&
                takebackFeedbackPanelImage.transform != takebackFeedbackPanel.transform &&
                takebackFeedbackPanelImage.transform.parent == takebackFeedbackPanel.transform;
            if (imageIsSeparateChild)
                takebackFeedbackPanelImage.transform.SetAsFirstSibling();
            takebackFeedbackPanelImage.color = _replayForehand.TakebackHeightOk
                ? takebackGreatPanelColor
                : takebackLowPanelColor;
        }

        string msg = _replayForehand.TakebackHeightOk
            ? "Your takeback was great!"
            : "Your takeback was too low!";
        ConfigureTakebackMessageText(msg);

        if (takebackFeedbackContinueButton != null)
        {
            takebackFeedbackContinueButton.interactable = true;
            takebackFeedbackContinueButton.transform.SetAsLastSibling();
        }

        Canvas.ForceUpdateCanvases();

        _takebackContinueClicked = false;
        if (takebackFeedbackContinueButton != null)
        {
            float waited = 0f;
            while (!_takebackContinueClicked && waited < 300f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
        }
        else
        {
            yield return new WaitForSecondsRealtime(2.5f);
        }

        if (takebackFeedbackPanel != null) takebackFeedbackPanel.SetActive(false);
    }

    private void ConfigureTakebackMessageText(string msg)
    {
        if (takebackFeedbackText != null)
        {
            takebackFeedbackText.gameObject.SetActive(true);
            takebackFeedbackText.enabled = true;
            takebackFeedbackText.text = msg;
            takebackFeedbackText.color = Color.white;
            takebackFeedbackText.raycastTarget = false;
            takebackFeedbackText.horizontalOverflow = HorizontalWrapMode.Overflow;
            takebackFeedbackText.verticalOverflow = VerticalWrapMode.Overflow;
            takebackFeedbackText.supportRichText = true;
            takebackFeedbackText.resizeTextForBestFit = false;
            if (takebackFeedbackText.fontSize < takebackFeedbackMinFontSize)
                takebackFeedbackText.fontSize = takebackFeedbackMinFontSize;
            var outline = takebackFeedbackText.GetComponent<Outline>();
            if (outline == null)
                outline = takebackFeedbackText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.88f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            outline.useGraphicAlpha = true;
            var rt = takebackFeedbackText.rectTransform;
            const float minW = 880f;
            const float minH = 140f;
            if (rt.sizeDelta.x < minW || rt.sizeDelta.y < minH)
                rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x, minW), Mathf.Max(rt.sizeDelta.y, minH));
            takebackFeedbackText.transform.SetAsLastSibling();
        }
    }

    private void CreateStickmanIfNeeded()
    {
        if (_stickmanRoot != null) return;

        var root = new GameObject("ARStickmanReplayRoot");
        _stickmanRoot = root.transform;

        _smoothedWorld = new Vector3[33];

        for (int i = 0; i < 33; i++)
        {
            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = $"L{i}";
            dot.transform.SetParent(_stickmanRoot, false);
            dot.transform.localScale = Vector3.one * landmarkSize;
            _landmarkDots.Add(dot);
        }

        for (int i = 0; i < BonePairs.GetLength(0); i++)
        {
            var boneObj = new GameObject($"Bone_{BonePairs[i, 0]}_{BonePairs[i, 1]}");
            boneObj.transform.SetParent(_stickmanRoot, false);
            var lr = boneObj.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.startWidth = lineWidth;
            lr.endWidth = lineWidth;
            lr.useWorldSpace = true;
            lr.material = lineMaterial != null ? lineMaterial : new Material(Shader.Find("Sprites/Default"));
            _bones.Add(lr);
        }

        _stickmanRoot.gameObject.SetActive(false);
        CacheStickmanDefaultColorsIfNeeded();
        RebuildHandBoneTouchMask();
    }

    private void CacheStickmanDefaultColorsIfNeeded()
    {
        if (_stickmanDefaultColorsCached || _landmarkDots.Count < 33 || _bones.Count == 0) return;

        _dotDefaultColors = new Color[33];
        for (int i = 0; i < 33; i++)
        {
            var r = _landmarkDots[i].GetComponent<Renderer>();
            if (r != null) _dotDefaultColors[i] = r.material.color;
            else _dotDefaultColors[i] = Color.white;
        }

        _boneDefaultStart = new Color[_bones.Count];
        _boneDefaultEnd = new Color[_bones.Count];
        for (int i = 0; i < _bones.Count; i++)
        {
            _boneDefaultStart[i] = _bones[i].startColor;
            _boneDefaultEnd[i] = _bones[i].endColor;
        }

        _stickmanDefaultColorsCached = true;
    }

    private void ApplyFrame(TennisAnalysisController.PoseFrameSample frame, int sampleIndex)
    {
        if (frame.landmarks == null || frame.landmarks.Length < 33) return;

        Vector3 leftHip = ToLocalPoint(frame.landmarks[23]);
        Vector3 rightHip = ToLocalPoint(frame.landmarks[24]);
        Vector3 hipCenter = (leftHip + rightHip) * 0.5f;

        float alpha = Mathf.Clamp01(replaySmoothing);
        for (int i = 0; i < 33; i++)
        {
            Vector3 local = ToLocalPoint(frame.landmarks[i]) - hipCenter;
            Vector3 worldTarget = _stickmanRoot.TransformPoint(local);

            if (_smoothedWorld == null || _smoothedWorld.Length < 33)
            {
                _smoothedWorld = new Vector3[33];
            }

            if (!_smoothingPrimed)
            {
                _smoothedWorld[i] = worldTarget;
            }
            else
            {
                _smoothedWorld[i] = Vector3.Lerp(_smoothedWorld[i], worldTarget, alpha);
            }

            _landmarkDots[i].transform.position = _smoothedWorld[i];
        }

        _smoothingPrimed = true;

        for (int i = 0; i < _bones.Count; i++)
        {
            int a = BonePairs[i, 0];
            int b = BonePairs[i, 1];
            _bones[i].SetPosition(0, _landmarkDots[a].transform.position);
            _bones[i].SetPosition(1, _landmarkDots[b].transform.position);
        }

        UpdateTakebackHandVisuals(sampleIndex);
    }

    private void UpdateTakebackHandVisuals(int sampleIndex)
    {
        CacheStickmanDefaultColorsIfNeeded();
        if (_boneTouchesHand == null && _bones.Count > 0 && _hittingHandIndices != null)
            RebuildHandBoneTouchMask();

        if (!_replayForehand.HasEnoughData || _hittingHandIndices == null || _boneTouchesHand == null ||
            !_stickmanDefaultColorsCached || _landmarkDots.Count < 33)
        {
            return;
        }

        int a0 = _replayForehand.ActivityStartIndex;
        int tt = _replayForehand.BackswingTurnaroundIndex;
        // OK: solid green through turnaround (holds through pause); LOW: per-frame red only while wrist
        // is below hip, default/white when not — outside backswing window or after Continue, restore.
        if (sampleIndex < a0 || sampleIndex > tt)
        {
            RestoreHittingHandVisualsToDefault();
            return;
        }

        if (_replayForehand.TakebackHeightOk)
        {
            foreach (int idx in _hittingHandIndices)
            {
                if (idx < 0 || idx >= _landmarkDots.Count) continue;
                var rend = _landmarkDots[idx].GetComponent<Renderer>();
                if (rend != null) rend.material.color = takebackGreatHandColor;
            }

            for (int bi = 0; bi < _bones.Count; bi++)
            {
                if (!_boneTouchesHand[bi]) continue;
                _bones[bi].startColor = takebackGreatHandColor;
                _bones[bi].endColor = takebackGreatHandColor;
            }
            return;
        }

        bool lowThisFrame = _replayForehand.BackswingFrameWristBelowHip != null &&
                            sampleIndex >= 0 &&
                            sampleIndex < _replayForehand.BackswingFrameWristBelowHip.Length &&
                            _replayForehand.BackswingFrameWristBelowHip[sampleIndex];

        foreach (int idx in _hittingHandIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count) continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend == null) continue;
            if (lowThisFrame)
                rend.material.color = takebackLowHandColor;
            else if (_dotDefaultColors != null && idx < _dotDefaultColors.Length)
                rend.material.color = _dotDefaultColors[idx];
            else
                rend.material.color = Color.white;
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (!_boneTouchesHand[bi]) continue;
            if (lowThisFrame)
            {
                _bones[bi].startColor = takebackLowHandColor;
                _bones[bi].endColor = takebackLowHandColor;
            }
            else if (_boneDefaultStart != null && _boneDefaultEnd != null &&
                     bi < _boneDefaultStart.Length && bi < _boneDefaultEnd.Length)
            {
                _bones[bi].startColor = _boneDefaultStart[bi];
                _bones[bi].endColor = _boneDefaultEnd[bi];
            }
        }
    }

    private void RestoreHittingHandVisualsToDefault()
    {
        if (!_stickmanDefaultColorsCached || _hittingHandIndices == null || _boneTouchesHand == null ||
            _landmarkDots.Count < 33)
        {
            return;
        }

        foreach (int idx in _hittingHandIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count) continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend != null && _dotDefaultColors != null && idx < _dotDefaultColors.Length)
                rend.material.color = _dotDefaultColors[idx];
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (!_boneTouchesHand[bi]) continue;
            if (_boneDefaultStart != null && bi < _boneDefaultStart.Length)
                _bones[bi].startColor = _boneDefaultStart[bi];
            if (_boneDefaultEnd != null && bi < _boneDefaultEnd.Length)
                _bones[bi].endColor = _boneDefaultEnd[bi];
        }
    }

    private Vector3 ToLocalPoint(TennisAnalysisController.PoseLandmarkSample lm)
    {
        return ToLocalPoint(lm, replayScale);
    }

    private Vector3 ToLocalPoint(TennisAnalysisController.PoseLandmarkSample lm, float scale)
    {
        float x = (lm.x - 0.5f) * scale;
        float y = (0.5f - lm.y) * scale;
        float z = -lm.z * scale;
        return new Vector3(x, y, z);
    }
}
