using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// After analysis: completion banner + right-edge nav drawer (Analyze another, Shot report, See your shot).
/// The old three in-panel buttons are hidden — actions are only in the drawer.
/// </summary>
public class PostAnalysisFlowController : MonoBehaviour
{
    [Header("Sources")]
    public TennisAnalysisController analysisController;
    public ARShotReplayController arReplay;
    public VideoUploader videoUploader;

    [Header("Completion popup (message only — drawer replaces these buttons)")]
    public GameObject analysisCompletePopup;
    [Tooltip("Unused UI; kept for compatibility. Hidden when analysis completes.")]
    public Button analyzeAgainButton;
    [Tooltip("Unused UI; kept for compatibility. Hidden when analysis completes.")]
    public Button visualizeShotButton;
    [Tooltip("Unused UI; kept for compatibility. Hidden when analysis completes.")]
    public Button seeShotReportButton;

    [Header("Built at runtime if null")]
    public Canvas hostCanvas;
    public ShotReportViewController shotReportView;
    public PostAnalysisNavigationDrawer navigationDrawer;

    GameObject _shotReportRoot;
    GameObject _navRoot;

    void Start()
    {
        if (hostCanvas == null)
            hostCanvas = GetComponentInParent<Canvas>();
        if (hostCanvas == null)
            hostCanvas = FindObjectOfType<Canvas>();

        EnsureShotReportScreen();
        EnsureNavigationDrawer();
        HidePopupActionButtons();

        if (_shotReportRoot != null)
            _shotReportRoot.SetActive(false);
        if (analysisCompletePopup != null)
            analysisCompletePopup.SetActive(false);
    }

    /// <summary>Called from ARShotReplayController when analysis finishes (data already applied there).</summary>
    public void ShowPostAnalysisEntry()
    {
        HideTakebackStripIfAny(arReplay);
        if (analysisCompletePopup != null)
            analysisCompletePopup.SetActive(true);
        if (_shotReportRoot != null)
            _shotReportRoot.SetActive(false);
        if (shotReportView != null && analysisController != null)
            shotReportView.BindFromAnalysis(analysisController.LastForehandElbowAnalysis);

        HidePopupActionButtons();
        LayoutCompletionMessageOnly();
        BringNavToFront();

        if (navigationDrawer != null)
            navigationDrawer.SetInteractable(true);
        if (_navRoot != null)
            _navRoot.SetActive(true);
    }

    /// <summary>Hides the analysis choice popup and shot report overlay (nav drawer stays unless you hide it).</summary>
    public void HidePostAnalysisEntry()
    {
        if (analysisCompletePopup != null)
            analysisCompletePopup.SetActive(false);
        if (_shotReportRoot != null)
            _shotReportRoot.SetActive(false);
    }

    void OnAnalyzeAgainClicked()
    {
        HidePostAnalysisEntry();
        SetNavigationDrawerVisible(false);
        if (arReplay != null)
            arReplay.RunAnalyzeAgainFromPostAnalysis();
    }

    void OnSeeShotReportClicked()
    {
        HideTakebackStripIfAny(arReplay);
        if (analysisCompletePopup != null)
            analysisCompletePopup.SetActive(false);
        if (_shotReportRoot != null)
        {
            _shotReportRoot.SetActive(true);
            if (shotReportView != null && analysisController != null)
                shotReportView.BindFromAnalysis(analysisController.LastForehandElbowAnalysis);
            _shotReportRoot.transform.SetAsLastSibling();
        }

        BringNavToFront();
    }

    void OnVisualizeShotClicked()
    {
        if (arReplay != null)
            arReplay.StartArFlowFromPostAnalysis();
    }

    public void BringNavToFront()
    {
        if (_navRoot != null)
            _navRoot.transform.SetAsLastSibling();
    }

    void HidePopupActionButtons()
    {
        if (analyzeAgainButton != null)
            analyzeAgainButton.gameObject.SetActive(false);
        if (visualizeShotButton != null)
            visualizeShotButton.gameObject.SetActive(false);
        if (seeShotReportButton != null)
            seeShotReportButton.gameObject.SetActive(false);

        if (analysisCompletePopup != null)
        {
            var legacyClone = analysisCompletePopup.transform.Find("SeeShotReportButton");
            if (legacyClone != null)
                legacyClone.gameObject.SetActive(false);
        }
    }

    void LayoutCompletionMessageOnly()
    {
        if (analysisCompletePopup == null) return;
        var msgTf = analysisCompletePopup.transform.Find("MessageText");
        if (msgTf != null)
        {
            var mrt = msgTf.GetComponent<RectTransform>();
            if (mrt != null)
                mrt.anchoredPosition = new Vector2(mrt.anchoredPosition.x, 0f);
        }
    }

    static void HideTakebackStripIfAny(ARShotReplayController ar)
    {
        if (ar != null && ar.takebackFeedbackPanel != null)
            ar.takebackFeedbackPanel.SetActive(false);
    }

    void EnsureShotReportScreen()
    {
        if (shotReportView != null && _shotReportRoot != null)
        {
            if (shotReportView.HasForwardSwingMetricRowsV2)
                return;
            Destroy(_shotReportRoot);
            _shotReportRoot = null;
            shotReportView = null;
        }
        if (hostCanvas == null) return;

        _shotReportRoot = new GameObject("ShotReportScreen", typeof(RectTransform));
        _shotReportRoot.transform.SetParent(hostCanvas.transform, false);
        var rootRt = _shotReportRoot.GetComponent<RectTransform>();
        StretchFull(rootRt);
        rootRt.SetAsLastSibling();

        var bg = _shotReportRoot.AddComponent<Image>();
        bg.color = new Color(0.08f, 0.1f, 0.12f, 0.97f);
        bg.raycastTarget = true;

        var titleGo = CreateTextTransform(_shotReportRoot.transform, "ShotReportTitle", "Shot report",
            36, FontStyle.Bold, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -96f),
            new Vector2(900f, 56f));

        BuildExpandableReportSection(
            _shotReportRoot.transform,
            "Backswing",
            -228f,
            -296f,
            200f,
            out var bsHeaderBtn,
            out var bsArrow,
            out var bsExpanded,
            out var bsBody,
            out var bsHeaderImg,
            out var bsTitle,
            out var bsExpBg);

        BuildExpandableReportSection(
            _shotReportRoot.transform,
            "Forward swing",
            -532f,
            -600f,
            300f,
            out var fsHeaderBtn,
            out var fsArrow,
            out var fsExpanded,
            out var fsBody,
            out var fsHeaderImg,
            out var fsTitle,
            out var fsExpBg);

        BuildForwardSwingMetricRow(
            fsExpanded.transform,
            "Hips vs arm",
            0f,
            out var seqRowBg,
            out var seqTitle,
            out var seqBody);

        BuildForwardSwingMetricRow(
            fsExpanded.transform,
            "Weight transfer",
            -136f,
            out var wtRowBg,
            out var wtTitle,
            out var wtBody);

        if (fsBody != null)
            fsBody.gameObject.SetActive(false);

        shotReportView = _shotReportRoot.AddComponent<ShotReportViewController>();
        shotReportView.AttachRuntime(
            bsHeaderBtn, bsArrow, bsExpanded, bsBody, bsHeaderImg, bsTitle, bsExpBg,
            fsHeaderBtn, fsArrow, fsExpanded, fsBody, fsHeaderImg, fsTitle, fsExpBg,
            seqRowBg, seqTitle, seqBody, wtRowBg, wtTitle, wtBody);
        _shotReportRoot.SetActive(false);
    }

    static void BuildExpandableReportSection(
        Transform parent,
        string title,
        float headerY,
        float expandedY,
        float expandedHeight,
        out Button headerBtn,
        out Image arrowImg,
        out GameObject expandedRoot,
        out Text bodyText,
        out Image headerImg,
        out Text headerTitle,
        out Image expandedBg)
    {
        var headerRow = new GameObject(title.Replace(" ", "") + "HeaderRow", typeof(RectTransform));
        headerRow.transform.SetParent(parent, false);
        var headerRt = headerRow.GetComponent<RectTransform>();
        headerRt.anchorMin = new Vector2(0f, 1f);
        headerRt.anchorMax = new Vector2(1f, 1f);
        headerRt.pivot = new Vector2(0.5f, 1f);
        headerRt.anchoredPosition = new Vector2(0f, headerY);
        headerRt.sizeDelta = new Vector2(-80f, 56f);

        headerBtn = headerRow.AddComponent<Button>();
        headerImg = headerRow.AddComponent<Image>();
        headerImg.color = new Color(0.2f, 0.22f, 0.26f, 1f);
        headerBtn.targetGraphic = headerImg;

        var headerTextGo = CreateTextTransform(headerRow.transform, "Title", title,
            26, FontStyle.Bold, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(24f, 0f),
            new Vector2(280f, 44f));
        headerTitle = headerTextGo.GetComponent<Text>();
        headerTitle.alignment = TextAnchor.MiddleLeft;

        var arrowGo = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
        arrowGo.transform.SetParent(headerRow.transform, false);
        var arrowRt = arrowGo.GetComponent<RectTransform>();
        arrowRt.anchorMin = new Vector2(0f, 0.5f);
        arrowRt.anchorMax = new Vector2(0f, 0.5f);
        arrowRt.pivot = new Vector2(0.5f, 0.5f);
        arrowRt.anchoredPosition = new Vector2(200f, 0f);
        arrowRt.sizeDelta = new Vector2(32f, 32f);
        arrowImg = arrowGo.GetComponent<Image>();
        arrowImg.color = new Color(0.85f, 0.9f, 0.95f, 1f);

        expandedRoot = new GameObject(title.Replace(" ", "") + "Expanded", typeof(RectTransform));
        expandedRoot.transform.SetParent(parent, false);
        var expRt = expandedRoot.GetComponent<RectTransform>();
        expRt.anchorMin = new Vector2(0f, 1f);
        expRt.anchorMax = new Vector2(1f, 1f);
        expRt.pivot = new Vector2(0.5f, 1f);
        expRt.anchoredPosition = new Vector2(0f, expandedY);
        expRt.sizeDelta = new Vector2(-80f, expandedHeight);
        expandedBg = expandedRoot.AddComponent<Image>();
        expandedBg.color = new Color(0.12f, 0.14f, 0.18f, 1f);

        var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        bodyGo.transform.SetParent(expandedRoot.transform, false);
        var bodyRt = bodyGo.GetComponent<RectTransform>();
        bodyRt.anchorMin = Vector2.zero;
        bodyRt.anchorMax = Vector2.one;
        bodyRt.offsetMin = new Vector2(18f, 18f);
        bodyRt.offsetMax = new Vector2(-18f, -18f);
        bodyText = bodyGo.GetComponent<Text>();
        bodyText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bodyText.font == null)
            bodyText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        bodyText.text = "";
        bodyText.fontSize = 22;
        bodyText.fontStyle = FontStyle.Normal;
        bodyText.color = new Color(0.95f, 0.96f, 0.98f, 1f);
        bodyText.alignment = TextAnchor.UpperLeft;
        bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
        bodyText.verticalOverflow = VerticalWrapMode.Overflow;
        bodyText.raycastTarget = false;
    }

    static void BuildForwardSwingMetricRow(
        Transform expandedParent,
        string metricTitle,
        float anchoredY,
        out Image rowBg,
        out Text titleText,
        out Text bodyText)
    {
        var row = new GameObject(metricTitle.Replace(" ", "") + "MetricRow", typeof(RectTransform), typeof(Image));
        row.transform.SetParent(expandedParent, false);
        var rowRt = row.GetComponent<RectTransform>();
        rowRt.anchorMin = new Vector2(0f, 1f);
        rowRt.anchorMax = new Vector2(1f, 1f);
        rowRt.pivot = new Vector2(0.5f, 1f);
        rowRt.anchoredPosition = new Vector2(0f, anchoredY);
        rowRt.sizeDelta = new Vector2(-24f, 128f);
        rowBg = row.GetComponent<Image>();
        rowBg.color = HeaderUnknownColor;

        var titleGo = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        titleGo.transform.SetParent(row.transform, false);
        var titleRt = titleGo.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0f, 1f);
        titleRt.anchorMax = new Vector2(1f, 1f);
        titleRt.pivot = new Vector2(0.5f, 1f);
        titleRt.anchoredPosition = new Vector2(0f, -10f);
        titleRt.sizeDelta = new Vector2(-28f, 26f);
        titleText = titleGo.GetComponent<Text>();
        titleText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (titleText.font == null)
            titleText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        titleText.text = metricTitle;
        titleText.fontSize = 20;
        titleText.fontStyle = FontStyle.Bold;
        titleText.color = Color.white;
        titleText.alignment = TextAnchor.UpperLeft;
        titleText.raycastTarget = false;

        var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        bodyGo.transform.SetParent(row.transform, false);
        var bodyRt = bodyGo.GetComponent<RectTransform>();
        bodyRt.anchorMin = Vector2.zero;
        bodyRt.anchorMax = Vector2.one;
        bodyRt.offsetMin = new Vector2(14f, 10f);
        bodyRt.offsetMax = new Vector2(-14f, -36f);
        bodyText = bodyGo.GetComponent<Text>();
        bodyText.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (bodyText.font == null)
            bodyText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        bodyText.text = "";
        bodyText.fontSize = 19;
        bodyText.fontStyle = FontStyle.Normal;
        bodyText.color = new Color(0.95f, 0.96f, 0.98f, 1f);
        bodyText.alignment = TextAnchor.UpperLeft;
        bodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
        bodyText.verticalOverflow = VerticalWrapMode.Overflow;
        bodyText.raycastTarget = false;
    }

    static readonly Color HeaderUnknownColor = new Color(0.28f, 0.30f, 0.34f, 1f);

    void EnsureNavigationDrawer()
    {
        if (navigationDrawer != null && _navRoot != null)
            return;
        if (hostCanvas == null) return;

        _navRoot = new GameObject("PostAnalysisNavDrawer", typeof(RectTransform));
        _navRoot.transform.SetParent(hostCanvas.transform, false);
        var rootRt = _navRoot.GetComponent<RectTransform>();
        StretchFull(rootRt);
        rootRt.SetAsLastSibling();

        var drawer = new GameObject("DrawerPanel", typeof(RectTransform), typeof(Image));
        drawer.transform.SetParent(_navRoot.transform, false);
        var dRt = drawer.GetComponent<RectTransform>();
        dRt.anchorMin = new Vector2(1f, 0f);
        dRt.anchorMax = new Vector2(1f, 1f);
        dRt.pivot = new Vector2(1f, 0.5f);
        dRt.sizeDelta = new Vector2(280f, 0f);
        dRt.anchoredPosition = Vector2.zero;
        var dImg = drawer.GetComponent<Image>();
        dImg.color = new Color(0.12f, 0.14f, 0.18f, 0.96f);
        dImg.raycastTarget = true;

        var menuStack = new GameObject("DrawerMenuStack", typeof(RectTransform));
        menuStack.transform.SetParent(drawer.transform, false);
        var msRt = menuStack.GetComponent<RectTransform>();
        msRt.anchorMin = msRt.anchorMax = new Vector2(0.5f, 0.5f);
        msRt.pivot = new Vector2(0.5f, 0.5f);
        msRt.anchoredPosition = new Vector2(-14f, 0f);
        msRt.sizeDelta = new Vector2(256f, 200f);

        var b1 = CreateDrawerMenuButton(menuStack.transform, "MenuAnalyzeAnother", "Analyze another video",
            new Vector2(0f, 58f));
        var b2 = CreateDrawerMenuButton(menuStack.transform, "MenuShotReport", "Shot report", new Vector2(0f, 0f));
        var b3 = CreateDrawerMenuButton(menuStack.transform, "MenuSeeYourShot", "See your shot",
            new Vector2(0f, -58f));

        var tab = new GameObject("DrawerTab", typeof(RectTransform), typeof(Image), typeof(Button));
        tab.transform.SetParent(drawer.transform, false);
        var tabRt = tab.GetComponent<RectTransform>();
        tabRt.anchorMin = new Vector2(0f, 0.5f);
        tabRt.anchorMax = new Vector2(0f, 0.5f);
        tabRt.pivot = new Vector2(1f, 0.5f);
        tabRt.anchoredPosition = new Vector2(0f, 0f);
        tabRt.sizeDelta = new Vector2(36f, 120f);
        var tabImg = tab.GetComponent<Image>();
        tabImg.color = new Color(0.18f, 0.2f, 0.25f, 1f);
        var tabBtn = tab.GetComponent<Button>();
        tabBtn.targetGraphic = tabImg;

        var tabArrow = new GameObject("TabArrow", typeof(RectTransform), typeof(Image));
        tabArrow.transform.SetParent(tab.transform, false);
        var taRt = tabArrow.GetComponent<RectTransform>();
        taRt.anchorMin = new Vector2(0.5f, 0.5f);
        taRt.anchorMax = new Vector2(0.5f, 0.5f);
        taRt.sizeDelta = new Vector2(20f, 20f);
        taRt.anchoredPosition = Vector2.zero;
        var taImg = tabArrow.GetComponent<Image>();
        taImg.color = Color.white;

        navigationDrawer = _navRoot.AddComponent<PostAnalysisNavigationDrawer>();
        navigationDrawer.AttachRuntime(
            dRt,
            tabBtn,
            taRt,
            0f,
            240f,
            b1,
            b2,
            b3,
            OnAnalyzeAgainClicked,
            OnSeeShotReportClicked,
            OnVisualizeShotClicked);

        _navRoot.SetActive(false);
    }

    /// <summary>Buttons anchored to center of parent stack — vertically centered group in the drawer.</summary>
    static Button CreateDrawerMenuButton(Transform parent, string name, string label, Vector2 anchoredPos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = new Vector2(248f, 48f);
        var img = go.GetComponent<Image>();
        img.color = new Color(0.22f, 0.25f, 0.3f, 1f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;

        var textGo = CreateTextTransform(go.transform, "Label", label, 20, FontStyle.Normal,
            new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 0f), new Vector2(-8f, 0f));
        textGo.GetComponent<Text>().alignment = TextAnchor.MiddleCenter;
        return btn;
    }

    static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        rt.localScale = Vector3.one;
    }

    static GameObject CreateTextTransform(
        Transform parent,
        string name,
        string copy,
        int fontSize,
        FontStyle style,
        Vector2 anchorMin,
        Vector2 anchorMax,
        Vector2 anchored,
        Vector2 size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = new Vector2(anchorMin.x, anchorMax.y);
        rt.anchoredPosition = anchored;
        rt.sizeDelta = size;
        var t = go.GetComponent<Text>();
        t.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        if (t.font == null)
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.text = copy;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.color = new Color(0.92f, 0.94f, 0.96f, 1f);
        t.raycastTarget = false;
        return go;
    }

    /// <summary>Show drawer whenever post-analysis or AR overlay is relevant.</summary>
    public void SetNavigationDrawerVisible(bool visible)
    {
        if (_navRoot != null)
            _navRoot.SetActive(visible);
        if (visible)
            BringNavToFront();
    }
}
