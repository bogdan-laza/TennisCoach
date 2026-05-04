using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Edge tab + sliding menu (Analyze another video, Shot report, See your shot).</summary>
public class PostAnalysisNavigationDrawer : MonoBehaviour
{
    [SerializeField] RectTransform drawerRoot;
    [SerializeField] Button tabToggleButton;
    [SerializeField] RectTransform arrowGraphic;
    [SerializeField] float expandedAnchoredX;
    [SerializeField] float collapsedAnchoredX = 260f;
    [SerializeField] Button menuAnalyzeAnother;
    [SerializeField] Button menuShotReport;
    [SerializeField] Button menuSeeYourShot;

    bool _expanded = true;
    Action _onAnalyzeAnother;
    Action _onShotReport;
    Action _onSeeYourShot;
    bool _wired;

    public void AttachRuntime(
        RectTransform drawer,
        Button tab,
        RectTransform arrow,
        float expandedX,
        float collapsedX,
        Button analyzeAnother,
        Button shotReport,
        Button seeYourShot,
        Action onAnalyzeAnother,
        Action onShotReport,
        Action onSeeYourShot)
    {
        ClearListeners();

        drawerRoot = drawer;
        tabToggleButton = tab;
        arrowGraphic = arrow;
        expandedAnchoredX = expandedX;
        collapsedAnchoredX = collapsedX;
        menuAnalyzeAnother = analyzeAnother;
        menuShotReport = shotReport;
        menuSeeYourShot = seeYourShot;
        _onAnalyzeAnother = onAnalyzeAnother;
        _onShotReport = onShotReport;
        _onSeeYourShot = onSeeYourShot;
        _wired = true;

        if (tabToggleButton != null)
            tabToggleButton.onClick.AddListener(Toggle);
        if (menuAnalyzeAnother != null)
            menuAnalyzeAnother.onClick.AddListener(() => _onAnalyzeAnother?.Invoke());
        if (menuShotReport != null)
            menuShotReport.onClick.AddListener(() => _onShotReport?.Invoke());
        if (menuSeeYourShot != null)
            menuSeeYourShot.onClick.AddListener(() => _onSeeYourShot?.Invoke());

        _expanded = true;
        ApplyVisual();
    }

    private void ClearListeners()
    {
        if (tabToggleButton != null) tabToggleButton.onClick.RemoveListener(Toggle);
        if (menuAnalyzeAnother != null) menuAnalyzeAnother.onClick.RemoveAllListeners();
        if (menuShotReport != null) menuShotReport.onClick.RemoveAllListeners();
        if (menuSeeYourShot != null) menuSeeYourShot.onClick.RemoveAllListeners();
    }

    private void Awake()
    {
        if (_wired || drawerRoot == null)
            return;

        if (tabToggleButton != null)
            tabToggleButton.onClick.AddListener(Toggle);
        if (menuAnalyzeAnother != null)
            menuAnalyzeAnother.onClick.AddListener(() => _onAnalyzeAnother?.Invoke());
        if (menuShotReport != null)
            menuShotReport.onClick.AddListener(() => _onShotReport?.Invoke());
        if (menuSeeYourShot != null)
            menuSeeYourShot.onClick.AddListener(() => _onSeeYourShot?.Invoke());

        ApplyVisual();
    }

    public void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        ApplyVisual();
    }

    public void Toggle()
    {
        _expanded = !_expanded;
        ApplyVisual();
    }

    private void ApplyVisual()
    {
        if (drawerRoot == null)
            return;

        var p = drawerRoot.anchoredPosition;
        p.x = _expanded ? expandedAnchoredX : collapsedAnchoredX;
        drawerRoot.anchoredPosition = p;

        if (arrowGraphic != null)
        {
            float z = _expanded ? 90f : -90f;
            arrowGraphic.localEulerAngles = new Vector3(0f, 0f, z);
        }
    }

    public void SetInteractable(bool interactable)
    {
        if (tabToggleButton != null) tabToggleButton.interactable = interactable;
        if (menuAnalyzeAnother != null) menuAnalyzeAnother.interactable = interactable;
        if (menuShotReport != null) menuShotReport.interactable = interactable;
        if (menuSeeYourShot != null) menuSeeYourShot.interactable = interactable;
    }
}
