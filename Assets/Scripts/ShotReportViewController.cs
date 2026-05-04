using UnityEngine;
using UnityEngine.UI;

/// <summary>Expandable backswing section for the shot report screen.</summary>
public class ShotReportViewController : MonoBehaviour
{
    const string LowBody =
        "During your backswing you lowered your wrist too much (below the hips). " +
        "When taking back the racket, try to take it back in front of your eyes.";

    const string HighBody =
        "Your backswing was above your hips. Great!";

    [SerializeField] Button backswingHeaderButton;
    [SerializeField] Image arrowImage;
    [SerializeField] GameObject expandedContentRoot;
    [SerializeField] Text detailBodyText;
    [SerializeField] Image backswingHeaderBackground;
    [SerializeField] Text backswingHeaderTitle;
    [SerializeField] Image expandedPanelBackground;

    static readonly Color HeaderOk = new Color(0.14f, 0.48f, 0.28f, 1f);
    static readonly Color HeaderLow = new Color(0.55f, 0.19f, 0.19f, 1f);
    static readonly Color HeaderUnknown = new Color(0.28f, 0.30f, 0.34f, 1f);
    static readonly Color ExpandedOk = new Color(0.10f, 0.20f, 0.14f, 1f);
    static readonly Color ExpandedLow = new Color(0.20f, 0.10f, 0.10f, 1f);
    static readonly Color ExpandedUnknown = new Color(0.12f, 0.14f, 0.18f, 1f);

    bool _expanded;
    bool _wired;

    /// <summary>Assign UI from code (runtime-built hierarchy).</summary>
    public void AttachRuntime(
        Button headerButton,
        Image arrow,
        GameObject expandedRoot,
        Text bodyText,
        Image headerBackground,
        Text headerTitle,
        Image expandedBackground)
    {
        if (_wired && backswingHeaderButton != null)
            backswingHeaderButton.onClick.RemoveListener(ToggleExpanded);

        backswingHeaderButton = headerButton;
        arrowImage = arrow;
        expandedContentRoot = expandedRoot;
        detailBodyText = bodyText;
        backswingHeaderBackground = headerBackground;
        backswingHeaderTitle = headerTitle;
        expandedPanelBackground = expandedBackground;
        _wired = true;

        if (backswingHeaderButton != null)
            backswingHeaderButton.onClick.AddListener(ToggleExpanded);

        SetExpanded(false, true);
    }

    private void Awake()
    {
        if (backswingHeaderButton != null && !_wired)
            backswingHeaderButton.onClick.AddListener(ToggleExpanded);
        SetExpanded(false, true);
    }

    public void BindFromAnalysis(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        bool analyzed = result.TakebackHeightAnalyzed;
        bool ok = analyzed && result.TakebackHeightOk;

        if (detailBodyText != null)
        {
            if (!analyzed)
                detailBodyText.text = "Take-back height could not be scored for this clip.";
            else
                detailBodyText.text = ok ? HighBody : LowBody;
        }

        Color headerBg;
        Color expandBg;
        Color titleCol = Color.white;
        Color arrowCol = new Color(0.95f, 0.96f, 0.98f, 1f);

        if (!analyzed)
        {
            headerBg = HeaderUnknown;
            expandBg = ExpandedUnknown;
        }
        else if (ok)
        {
            headerBg = HeaderOk;
            expandBg = ExpandedOk;
        }
        else
        {
            headerBg = HeaderLow;
            expandBg = ExpandedLow;
        }

        if (backswingHeaderBackground != null)
            backswingHeaderBackground.color = headerBg;
        if (expandedPanelBackground != null)
            expandedPanelBackground.color = expandBg;
        if (backswingHeaderTitle != null)
            backswingHeaderTitle.color = titleCol;
        if (arrowImage != null)
            arrowImage.color = arrowCol;

        SetExpanded(false, true);
    }

    public void ToggleExpanded()
    {
        SetExpanded(!_expanded, false);
    }

    public void SetExpanded(bool expanded, bool instant)
    {
        _expanded = expanded;
        if (expandedContentRoot != null)
            expandedContentRoot.SetActive(expanded);

        if (arrowImage != null)
        {
            var r = expanded ? 180f : 0f;
            arrowImage.rectTransform.localEulerAngles = new Vector3(0f, 0f, r);
        }
    }
}
