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

    [Header("Forward swing AR feedback (hips vs arm lead)")]
    public Color swingSequenceGreatColor = new Color(0.35f, 0.9f, 0.45f);
    public Color swingSequenceBadColor = new Color(0.95f, 0.25f, 0.25f);
    public Color swingSequenceOkColor = new Color(0.35f, 0.82f, 0.95f);
    public Color swingSequenceGreatPanelColor = new Color(0.2f, 0.72f, 0.35f, 0.92f);
    public Color swingSequenceBadPanelColor = new Color(0.82f, 0.18f, 0.18f, 0.92f);
    public Color swingSequenceOkPanelColor = new Color(0.18f, 0.45f, 0.55f, 0.92f);

    [Header("Weight transfer AR feedback")]
    public Color weightTransferGoodColor = new Color(0.35f, 0.9f, 0.45f);
    public Color weightTransferBadColor = new Color(0.95f, 0.25f, 0.25f);
    public Color weightTransferEarlyColor = new Color(0.98f, 0.78f, 0.22f);
    public Color weightTransferGoodPanelColor = new Color(0.2f, 0.72f, 0.35f, 0.92f);
    public Color weightTransferBadPanelColor = new Color(0.82f, 0.18f, 0.18f, 0.92f);
    public Color weightTransferEarlyPanelColor = new Color(0.72f, 0.52f, 0.1f, 0.92f);
    [Tooltip("Continue for the weight-transfer step at replay end. Reuses takeback Continue if unset.")]
    public Button weightTransferContinueButton;
    [Tooltip("Shift forward-swing feedback text downward on screen (centimeters).")]
    public float forwardSwingFeedbackDownOffsetCm = 2f;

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
    [Tooltip("If true, replayScale is computed from pose height in the clip so the figure matches targetStickmanHeightMeters.")]
    public bool autoScaleToTargetHeight = true;
    [Tooltip("Compress MediaPipe x by video aspect (height/width) so landscape clips do not look too wide in AR.")]
    public bool useVideoAspectHorizontalCorrection = true;
    [Range(0f, 1f)]
    [Tooltip("MediaPipe z is noisy; reduce for AR so depth does not inflate apparent size.")]
    public float depthScaleFactor = 0.15f;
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
    private static readonly int[] HipLandmarkIndices = { 23, 24 };
    private bool[] _boneTouchesHand;
    private bool[] _boneTouchesHip;
    private Color[] _dotDefaultColors;
    private Color[] _boneDefaultStart;
    private Color[] _boneDefaultEnd;
    private bool _stickmanDefaultColorsCached;
    private bool _takebackContinueClicked;
    private bool _applySwingSequenceVisuals;
    private bool _applyWeightTransferVisuals;

    private static readonly int[] LegLandmarkIndices = { 25, 26, 27, 28, 29, 30, 31, 32 };
    private bool[] _boneTouchesLeg;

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

    /// <summary>Head / upper body for standing height (exclude swinging wrist y).</summary>
    private static readonly int[] HeightTopLandmarkIndices = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 };

    private float _horizontalReplayScale = 1f;

    private void Awake()
    {
        if (analysisCompletePopup != null) analysisCompletePopup.SetActive(false);
        if (aimAtSurfacePopup != null) aimAtSurfacePopup.SetActive(false);
        if (arRootToEnable != null) arRootToEnable.SetActive(false);
        if (replayControlsRoot != null) replayControlsRoot.SetActive(false);
        if (takebackFeedbackPanel != null) takebackFeedbackPanel.SetActive(false);
        EnsureWeightTransferContinueButton();
    }

    void EnsureWeightTransferContinueButton()
    {
        if (weightTransferContinueButton != null || takebackFeedbackContinueButton == null)
            return;

        var cloneGo = Instantiate(takebackFeedbackContinueButton.gameObject, takebackFeedbackContinueButton.transform.parent);
        cloneGo.name = "WeightTransferContinueButton";
        weightTransferContinueButton = cloneGo.GetComponent<Button>();
        if (weightTransferContinueButton == null)
            return;

        var cloneRt = cloneGo.GetComponent<RectTransform>();
        var srcRt = takebackFeedbackContinueButton.GetComponent<RectTransform>();
        if (cloneRt != null && srcRt != null)
        {
            cloneRt.anchorMin = srcRt.anchorMin;
            cloneRt.anchorMax = srcRt.anchorMax;
            cloneRt.pivot = srcRt.pivot;
            cloneRt.sizeDelta = srcRt.sizeDelta;
            cloneRt.anchoredPosition = srcRt.anchoredPosition + new Vector2(0f, -120f);
        }

        cloneGo.SetActive(false);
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
        if (weightTransferContinueButton != null)
            weightTransferContinueButton.onClick.AddListener(OnTakebackFeedbackContinueClicked);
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
        if (weightTransferContinueButton != null)
            weightTransferContinueButton.onClick.RemoveListener(OnTakebackFeedbackContinueClicked);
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

        RefreshForehandReplayCache();
        ApplyTargetHeightScale(ChooseScaleReferenceFrame());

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
        AlignFeetToFloorPlane(floorY, ChooseScaleReferenceFrame());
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
        UpdateHorizontalReplayScale();

        if (!autoScaleToTargetHeight || _frames == null || _frames.Count == 0)
        {
            UpdateStickmanVisualSizesForHeight();
            return;
        }

        float extent = ComputeRobustStandingHeightNorm(_frames, referenceFrame);
        extent = Mathf.Max(0.12f, extent);
        float target = Mathf.Max(0.5f, targetStickmanHeightMeters);
        replayScale = Mathf.Clamp(target / extent, 0.45f, 3.5f);
        UpdateHorizontalReplayScale();
        UpdateStickmanVisualSizesForHeight();

        Debug.Log(
            $"[ARShotReplay] Stickman scale: heightNorm={extent:F3}, replayScale={replayScale:F3}, " +
            $"horizontalScale={_horizontalReplayScale:F3}, targetM={target:F2}, " +
            $"estHeightM={extent * replayScale:F2}.");
    }

    void UpdateHorizontalReplayScale()
    {
        if (!useVideoAspectHorizontalCorrection)
        {
            _horizontalReplayScale = replayScale;
            return;
        }

        float aspectHeightOverWidth = GetSourceVideoAspectHeightOverWidth();
        _horizontalReplayScale = replayScale * aspectHeightOverWidth;
    }

    static float GetSourceVideoAspectHeightOverWidthFromController(TennisAnalysisController controller)
    {
        if (controller == null || controller.videoPlayer == null)
            return 9f / 16f;

        int w = (int)controller.videoPlayer.width;
        int h = (int)controller.videoPlayer.height;
        if (w <= 0 || h <= 0)
            return 9f / 16f;

        return (float)h / w;
    }

    float GetSourceVideoAspectHeightOverWidth()
    {
        return GetSourceVideoAspectHeightOverWidthFromController(analysisController);
    }

    /// <summary>Median standing height in normalized image y (head high, feet low) across sampled frames.</summary>
    static float ComputeRobustStandingHeightNorm(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        TennisAnalysisController.PoseFrameSample fallbackFrame)
    {
        var samples = new List<float>(24);
        int n = frames.Count;
        int step = Mathf.Max(1, n / 16);
        for (int i = 0; i < n; i += step)
        {
            if (TryStandingHeightNormY(frames[i], out float h))
                samples.Add(h);
        }

        if (fallbackFrame != null && TryStandingHeightNormY(fallbackFrame, out float hf))
            samples.Add(hf);

        if (samples.Count == 0)
            return 0.65f;

        samples.Sort();
        return samples[samples.Count / 2];
    }

    /// <summary>MediaPipe y grows downward: height = max foot y − min head y.</summary>
    static bool TryStandingHeightNormY(TennisAnalysisController.PoseFrameSample frame, out float heightNorm)
    {
        heightNorm = 0f;
        if (frame?.landmarks == null || frame.landmarks.Length < 33)
            return false;

        float minHeadY = float.MaxValue;
        for (int i = 0; i < HeightTopLandmarkIndices.Length; i++)
        {
            int idx = HeightTopLandmarkIndices[i];
            var lm = frame.landmarks[idx];
            if (lm.visibility < 0.35f)
                continue;
            minHeadY = Mathf.Min(minHeadY, lm.y);
        }

        float maxFootY = float.MinValue;
        for (int i = 0; i < FootLandmarkIndices.Length; i++)
        {
            int idx = FootLandmarkIndices[i];
            var lm = frame.landmarks[idx];
            if (lm.visibility < 0.35f)
                continue;
            maxFootY = Mathf.Max(maxFootY, lm.y);
        }

        if (minHeadY >= float.MaxValue - 1f || maxFootY <= float.MinValue + 1f)
            return false;

        heightNorm = maxFootY - minHeadY;
        return heightNorm > 0.08f;
    }

    /// <summary>Vertical span of pose in meters at replayScale (legacy helper).</summary>
    private float ComputeVerticalExtentWithUnitScale(TennisAnalysisController.PoseFrameSample frame)
    {
        if (TryStandingHeightNormY(frame, out float h))
            return h;
        return 0.65f;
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
        _applySwingSequenceVisuals = false;
        _applyWeightTransferVisuals = false;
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
        _applySwingSequenceVisuals = false;
        _applyWeightTransferVisuals = false;
        if (!_replayForehand.HasEnoughData)
        {
            _hittingHandIndices = null;
            _boneTouchesHand = null;
            _boneTouchesHip = null;
            _boneTouchesLeg = null;
            return;
        }

        int w = _replayForehand.HittingWristIndex;
        _hittingHandIndices = w == 16
            ? new[] { 16, 18, 20, 22 }
            : new[] { 15, 17, 19, 21 };

        RebuildHandBoneTouchMask();
        RebuildHipBoneTouchMask();
        RebuildLegBoneTouchMask();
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

    private void RebuildHipBoneTouchMask()
    {
        if (_bones.Count == 0)
        {
            _boneTouchesHip = null;
            return;
        }

        _boneTouchesHip = new bool[_bones.Count];
        for (int bi = 0; bi < _bones.Count; bi++)
        {
            int a = BonePairs[bi, 0];
            int b = BonePairs[bi, 1];
            _boneTouchesHip[bi] = LandmarkIndexInHipSet(a) || LandmarkIndexInHipSet(b);
        }
    }

    private void RebuildLegBoneTouchMask()
    {
        if (_bones.Count == 0)
        {
            _boneTouchesLeg = null;
            return;
        }

        _boneTouchesLeg = new bool[_bones.Count];
        for (int bi = 0; bi < _bones.Count; bi++)
        {
            int a = BonePairs[bi, 0];
            int b = BonePairs[bi, 1];
            if (a == 23 && b == 24)
            {
                _boneTouchesLeg[bi] = false;
                continue;
            }

            _boneTouchesLeg[bi] = LandmarkIndexInLegSet(a) || LandmarkIndexInLegSet(b);
        }
    }

    private bool LandmarkIndexInLegSet(int idx)
    {
        for (int i = 0; i < LegLandmarkIndices.Length; i++)
        {
            if (LegLandmarkIndices[i] == idx)
                return true;
        }

        return false;
    }

    private bool LandmarkIndexInHipSet(int idx)
    {
        for (int i = 0; i < HipLandmarkIndices.Length; i++)
        {
            if (HipLandmarkIndices[i] == idx)
                return true;
        }
        return false;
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
                _applySwingSequenceVisuals = _replayForehand.SwingSequenceLeadAnalyzed;
                _applyWeightTransferVisuals = _replayForehand.WeightTransferAnalyzed;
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

        if (_replayForehand.SwingSequenceLeadAnalyzed)
            yield return SwingSequenceEndFeedbackRoutine();

        if (_replayForehand.WeightTransferAnalyzed)
            yield return WeightTransferEndFeedbackRoutine();

        _applySwingSequenceVisuals = false;
        _applyWeightTransferVisuals = false;
        RestoreSwingSequenceVisualsToDefault();
        RestoreWeightTransferVisualsToDefault();
        RestoreHittingHandVisualsToDefault();

        _replayCoroutine = null;
        _isReplayPaused = false;
        RefreshPauseButtonLabel();
    }

    private IEnumerator TakebackFeedbackPauseRoutine()
    {
        string msg = _replayForehand.TakebackHeightOk
            ? "Your takeback was great!"
            : "Your takeback was too low!";
        Color panelColor = _replayForehand.TakebackHeightOk ? takebackGreatPanelColor : takebackLowPanelColor;
        yield return ShowArFeedbackPauseRoutine(msg, panelColor, takebackFeedbackContinueButton, centerText: false, pauseReplay: false);
    }

    private IEnumerator SwingSequenceEndFeedbackRoutine()
    {
        GetSwingSequenceFeedback(out string msg, out Color panelColor);
        yield return ShowArFeedbackPauseRoutine(msg, panelColor, takebackFeedbackContinueButton, centerText: true, pauseReplay: true);
    }

    private IEnumerator WeightTransferEndFeedbackRoutine()
    {
        GetWeightTransferFeedback(out string msg, out Color panelColor);
        EnsureWeightTransferContinueButton();
        Button continueBtn = weightTransferContinueButton != null
            ? weightTransferContinueButton
            : takebackFeedbackContinueButton;
        yield return ShowArFeedbackPauseRoutine(msg, panelColor, continueBtn, centerText: true, pauseReplay: true);
    }

    private IEnumerator ShowArFeedbackPauseRoutine(string msg, Color panelColor, Button continueButton, bool centerText, bool pauseReplay)
    {
        if (takebackFeedbackPanel == null && takebackFeedbackText == null && continueButton == null)
        {
            yield return new WaitForSecondsRealtime(2.5f);
            yield break;
        }

        if (takebackFeedbackPanel != null)
        {
            takebackFeedbackPanel.SetActive(true);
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
            takebackFeedbackPanelImage.color = panelColor;
        }

        ConfigureTakebackMessageText(msg, centerInPanel: centerText);

        if (takebackFeedbackContinueButton != null)
            takebackFeedbackContinueButton.gameObject.SetActive(continueButton == takebackFeedbackContinueButton);
        if (weightTransferContinueButton != null)
            weightTransferContinueButton.gameObject.SetActive(continueButton == weightTransferContinueButton);

        if (continueButton != null)
        {
            continueButton.interactable = true;
            continueButton.transform.SetAsLastSibling();
        }

        Canvas.ForceUpdateCanvases();

        if (pauseReplay)
        {
            _isReplayPaused = true;
            RefreshPauseButtonLabel();
        }

        _takebackContinueClicked = false;
        if (continueButton != null)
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

        if (takebackFeedbackPanel != null)
            takebackFeedbackPanel.SetActive(false);

        if (takebackFeedbackContinueButton != null)
            takebackFeedbackContinueButton.gameObject.SetActive(true);
        if (weightTransferContinueButton != null)
            weightTransferContinueButton.gameObject.SetActive(true);
    }

    void GetWeightTransferFeedback(out string message, out Color panelColor)
    {
        switch (_replayForehand.WeightTransfer)
        {
            case ForehandElbowAnalyzer.WeightTransferKind.Good:
                message = "Good weight transfer — you moved into the shot.";
                panelColor = weightTransferGoodPanelColor;
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.StaysBack:
                message = "Stay on the back foot — drive forward from the legs and hips.";
                panelColor = weightTransferBadPanelColor;
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.DriftsTooEarly:
                message = "You moved forward too early — load, then transfer.";
                panelColor = weightTransferEarlyPanelColor;
                break;
            default:
                message = "Weight transfer could not be scored for this clip.";
                panelColor = takebackLowPanelColor;
                break;
        }
    }

    void GetSwingSequenceFeedback(out string message, out Color panelColor)
    {
        switch (_replayForehand.SwingSequenceLead)
        {
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.HipsLead:
                message = "Great, hips are leading!";
                panelColor = swingSequenceGreatPanelColor;
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.ArmLeads:
                message = "Bad, arms are leading.";
                panelColor = swingSequenceBadPanelColor;
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.Simultaneous:
                message = "OK, hips and arms start simultaneously.";
                panelColor = swingSequenceOkPanelColor;
                break;
            default:
                message = "Forward swing sequence could not be scored.";
                panelColor = takebackLowPanelColor;
                break;
        }
    }

    private void ConfigureTakebackMessageText(string msg, bool centerInPanel = false)
    {
        if (takebackFeedbackText != null)
        {
            takebackFeedbackText.gameObject.SetActive(true);
            takebackFeedbackText.enabled = true;
            takebackFeedbackText.text = msg;
            takebackFeedbackText.color = Color.white;
            takebackFeedbackText.raycastTarget = false;
            takebackFeedbackText.horizontalOverflow = centerInPanel
                ? HorizontalWrapMode.Wrap
                : HorizontalWrapMode.Overflow;
            takebackFeedbackText.verticalOverflow = VerticalWrapMode.Overflow;
            takebackFeedbackText.supportRichText = true;
            takebackFeedbackText.resizeTextForBestFit = false;
            takebackFeedbackText.alignment = centerInPanel ? TextAnchor.MiddleCenter : TextAnchor.UpperLeft;
            if (takebackFeedbackText.fontSize < takebackFeedbackMinFontSize)
                takebackFeedbackText.fontSize = takebackFeedbackMinFontSize;
            var outline = takebackFeedbackText.GetComponent<Outline>();
            if (outline == null)
                outline = takebackFeedbackText.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.88f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);
            outline.useGraphicAlpha = true;
            var rt = takebackFeedbackText.rectTransform;
            if (centerInPanel && takebackFeedbackPanel != null)
            {
                float downPx = CentimetersToScreenPixels(forwardSwingFeedbackDownOffsetCm);
                rt.anchorMin = new Vector2(0.06f, 0.22f);
                rt.anchorMax = new Vector2(0.94f, 0.88f);
                rt.offsetMin = new Vector2(0f, -downPx);
                rt.offsetMax = new Vector2(0f, -downPx);
                rt.anchoredPosition = Vector2.zero;
                rt.pivot = new Vector2(0.5f, 0.5f);
            }
            else
            {
                const float minW = 880f;
                const float minH = 140f;
                if (rt.sizeDelta.x < minW || rt.sizeDelta.y < minH)
                    rt.sizeDelta = new Vector2(Mathf.Max(rt.sizeDelta.x, minW), Mathf.Max(rt.sizeDelta.y, minH));
            }

            takebackFeedbackText.transform.SetAsLastSibling();
        }
    }

    static float CentimetersToScreenPixels(float cm)
    {
        float dpi = Screen.dpi > 1f ? Screen.dpi : 160f;
        return cm * (dpi / 2.54f);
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
        RebuildHipBoneTouchMask();
        RebuildLegBoneTouchMask();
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
        UpdateSwingSequenceVisuals(sampleIndex);
        UpdateWeightTransferVisuals(sampleIndex);
    }

    private void UpdateWeightTransferVisuals(int sampleIndex)
    {
        if (!_applyWeightTransferVisuals || !_replayForehand.WeightTransferAnalyzed)
            return;

        CacheStickmanDefaultColorsIfNeeded();
        if (_boneTouchesLeg == null || !_stickmanDefaultColorsCached || _landmarkDots.Count < 33)
            return;

        int tt = _replayForehand.BackswingTurnaroundIndex;
        if (sampleIndex <= tt)
        {
            RestoreWeightTransferVisualsToDefault();
            return;
        }

        Color legColor;
        switch (_replayForehand.WeightTransfer)
        {
            case ForehandElbowAnalyzer.WeightTransferKind.Good:
                legColor = weightTransferGoodColor;
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.StaysBack:
                legColor = weightTransferBadColor;
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.DriftsTooEarly:
                legColor = weightTransferEarlyColor;
                break;
            default:
                return;
        }

        int leadKnee = _replayForehand.WeightTransferLeadKneeIndex;
        Color leadKneeColor = Color.Lerp(legColor, Color.white, 0.35f);

        foreach (int idx in LegLandmarkIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count)
                continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend == null)
                continue;
            rend.material.color = idx == leadKnee ? leadKneeColor : legColor;
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (_boneTouchesLeg == null || !_boneTouchesLeg[bi])
                continue;
            _bones[bi].startColor = legColor;
            _bones[bi].endColor = legColor;
        }
    }

    private void RestoreWeightTransferVisualsToDefault()
    {
        if (!_stickmanDefaultColorsCached || _landmarkDots.Count < 33)
            return;

        foreach (int idx in LegLandmarkIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count)
                continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend != null && _dotDefaultColors != null && idx < _dotDefaultColors.Length)
                rend.material.color = _dotDefaultColors[idx];
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (_boneTouchesLeg == null || !_boneTouchesLeg[bi])
                continue;
            if (_boneDefaultStart != null && bi < _boneDefaultStart.Length)
                _bones[bi].startColor = _boneDefaultStart[bi];
            if (_boneDefaultEnd != null && bi < _boneDefaultEnd.Length)
                _bones[bi].endColor = _boneDefaultEnd[bi];
        }
    }

    private void UpdateSwingSequenceVisuals(int sampleIndex)
    {
        if (!_applySwingSequenceVisuals || !_replayForehand.SwingSequenceLeadAnalyzed)
            return;

        CacheStickmanDefaultColorsIfNeeded();
        if (_hittingHandIndices == null || _boneTouchesHand == null || _boneTouchesHip == null ||
            !_stickmanDefaultColorsCached || _landmarkDots.Count < 33)
            return;

        int tt = _replayForehand.BackswingTurnaroundIndex;
        int winEnd = tt + ForehandElbowAnalyzer.SwingSequenceLeadWindowPastTurnaround;
        if (sampleIndex <= tt)
            return;

        Color hipColor;
        Color armColor;
        switch (_replayForehand.SwingSequenceLead)
        {
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.HipsLead:
                hipColor = swingSequenceGreatColor;
                armColor = swingSequenceGreatColor;
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.ArmLeads:
                hipColor = swingSequenceBadColor;
                armColor = swingSequenceBadColor;
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.Simultaneous:
                hipColor = swingSequenceOkColor;
                armColor = swingSequenceOkColor;
                break;
            default:
                return;
        }

        foreach (int idx in HipLandmarkIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count) continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend != null) rend.material.color = hipColor;
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (_boneTouchesHip[bi])
            {
                _bones[bi].startColor = hipColor;
                _bones[bi].endColor = hipColor;
            }
        }

        if (sampleIndex <= winEnd)
        {
            foreach (int idx in _hittingHandIndices)
            {
                if (idx < 0 || idx >= _landmarkDots.Count) continue;
                var rend = _landmarkDots[idx].GetComponent<Renderer>();
                if (rend != null) rend.material.color = armColor;
            }

            for (int bi = 0; bi < _bones.Count; bi++)
            {
                if (_boneTouchesHand[bi])
                {
                    _bones[bi].startColor = armColor;
                    _bones[bi].endColor = armColor;
                }
            }
        }
        else
        {
            RestoreSwingSequenceArmVisualsToDefault();
        }
    }

    private void RestoreSwingSequenceArmVisualsToDefault()
    {
        if (!_stickmanDefaultColorsCached || _landmarkDots.Count < 33 ||
            _hittingHandIndices == null || _boneTouchesHand == null)
            return;

        foreach (int idx in _hittingHandIndices)
        {
            if (idx < 0 || idx >= _landmarkDots.Count)
                continue;
            var rend = _landmarkDots[idx].GetComponent<Renderer>();
            if (rend != null && _dotDefaultColors != null && idx < _dotDefaultColors.Length)
                rend.material.color = _dotDefaultColors[idx];
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (!_boneTouchesHand[bi])
                continue;
            if (_boneDefaultStart != null && bi < _boneDefaultStart.Length)
                _bones[bi].startColor = _boneDefaultStart[bi];
            if (_boneDefaultEnd != null && bi < _boneDefaultEnd.Length)
                _bones[bi].endColor = _boneDefaultEnd[bi];
        }
    }

    private void RestoreSwingSequenceVisualsToDefault()
    {
        if (!_stickmanDefaultColorsCached || _landmarkDots.Count < 33)
            return;

        for (int i = 0; i < _landmarkDots.Count; i++)
        {
            var rend = _landmarkDots[i].GetComponent<Renderer>();
            if (rend != null && _dotDefaultColors != null && i < _dotDefaultColors.Length)
                rend.material.color = _dotDefaultColors[i];
        }

        for (int bi = 0; bi < _bones.Count; bi++)
        {
            if (_boneDefaultStart != null && bi < _boneDefaultStart.Length)
                _bones[bi].startColor = _boneDefaultStart[bi];
            if (_boneDefaultEnd != null && bi < _boneDefaultEnd.Length)
                _bones[bi].endColor = _boneDefaultEnd[bi];
        }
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

    TennisAnalysisController.PoseFrameSample ChooseScaleReferenceFrame()
    {
        if (_frames == null || _frames.Count == 0)
            return null;

        if (_replayForehand.HasEnoughData)
        {
            int t = Mathf.Clamp(_replayForehand.BackswingTurnaroundIndex, 0, _frames.Count - 1);
            return _frames[t];
        }

        return _frames[Mathf.Clamp(_frames.Count / 2, 0, _frames.Count - 1)];
    }

    private Vector3 ToLocalPoint(TennisAnalysisController.PoseLandmarkSample lm, float verticalScale)
    {
        float x = (lm.x - 0.5f) * _horizontalReplayScale;
        float y = (0.5f - lm.y) * verticalScale;
        float z = -lm.z * verticalScale * depthScaleFactor;
        return new Vector3(x, y, z);
    }
}
