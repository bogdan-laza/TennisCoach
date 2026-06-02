using UnityEngine;
using UnityEngine.UI;

/// <summary>Shot report with expandable Backswing and Forward swing sections.</summary>
public class ShotReportViewController : MonoBehaviour
{
    const string LowBody =
        "During your backswing you lowered your wrist too much (below the hips). " +
        "When taking back the racket, try to take it back in front of your eyes.";

    const string HighBody =
        "Your backswing was above your hips. Great!";

    const string SeqHipsLead =
        "Hips start the forward motion before the hitting arm — good kinetic chain.";

    const string SeqArmLeads =
        "The hitting arm accelerates forward before the hips. Try initiating more from the hips right after the takeaway.";

    const string SeqSimultaneous =
        "Hips and arm start forward together within the measurement tolerance. Generally fine.";

    const string SeqUnknown =
        "Could not score hips vs arm lead for this clip (visibility or motion in the forward window).";

    const string WtGood =
        "Your weight moves forward into the shot — pelvis and lead knee advance through the forward swing.";

    const string WtStaysBack =
        "Your body mass stays back during the forward swing. Drive forward from the legs and hips, not just the arm.";

    const string WtDriftsTooEarly =
        "Your hips move forward too early relative to the arm. Load the back leg, then transfer — avoid rushing forward.";

    const string WtUnknown =
        "Weight transfer could not be scored for this clip (hip or knee visibility in the forward window).";

    struct ExpandableSection
    {
        public Button HeaderButton;
        public Image Arrow;
        public GameObject ExpandedRoot;
        public Text BodyText;
        public Image HeaderBackground;
        public Text HeaderTitle;
        public Image ExpandedBackground;
        public bool Expanded;
    }

    struct ForwardMetricRow
    {
        public Image RowBackground;
        public Text TitleText;
        public Text BodyText;
    }

    ExpandableSection _backswing;
    ExpandableSection _forwardSwing;
    ForwardMetricRow _sequenceLeadRow;
    ForwardMetricRow _weightTransferRow;
    bool _wired;

    public bool HasForwardSwingSection { get; private set; }

    /// <summary>Forward swing uses per-metric rows instead of one colored block.</summary>
    public bool HasForwardSwingMetricRows { get; private set; }

    /// <summary>Bump when row layout changes so runtime UI rebuilds.</summary>
    public bool HasForwardSwingMetricRowsV2 { get; private set; }

    public void AttachRuntime(
        Button backswingHeader,
        Image backswingArrow,
        GameObject backswingExpanded,
        Text backswingBody,
        Image backswingHeaderBg,
        Text backswingTitle,
        Image backswingExpandedBg,
        Button forwardHeader,
        Image forwardArrow,
        GameObject forwardExpanded,
        Text forwardBody,
        Image forwardHeaderBg,
        Text forwardTitle,
        Image forwardExpandedBg)
    {
        AttachRuntime(
            backswingHeader, backswingArrow, backswingExpanded, backswingBody, backswingHeaderBg, backswingTitle, backswingExpandedBg,
            forwardHeader, forwardArrow, forwardExpanded, forwardBody, forwardHeaderBg, forwardTitle, forwardExpandedBg,
            null, null, null, null, null, null);
    }

    public void AttachRuntime(
        Button backswingHeader,
        Image backswingArrow,
        GameObject backswingExpanded,
        Text backswingBody,
        Image backswingHeaderBg,
        Text backswingTitle,
        Image backswingExpandedBg,
        Button forwardHeader,
        Image forwardArrow,
        GameObject forwardExpanded,
        Text forwardBody,
        Image forwardHeaderBg,
        Text forwardTitle,
        Image forwardExpandedBg,
        Image sequenceLeadRowBg,
        Text sequenceLeadTitle,
        Text sequenceLeadBody,
        Image weightTransferRowBg,
        Text weightTransferTitle,
        Text weightTransferBody)
    {
        Unwire();

        _backswing = new ExpandableSection
        {
            HeaderButton = backswingHeader,
            Arrow = backswingArrow,
            ExpandedRoot = backswingExpanded,
            BodyText = backswingBody,
            HeaderBackground = backswingHeaderBg,
            HeaderTitle = backswingTitle,
            ExpandedBackground = backswingExpandedBg
        };

        _forwardSwing = new ExpandableSection
        {
            HeaderButton = forwardHeader,
            Arrow = forwardArrow,
            ExpandedRoot = forwardExpanded,
            BodyText = forwardBody,
            HeaderBackground = forwardHeaderBg,
            HeaderTitle = forwardTitle,
            ExpandedBackground = forwardExpandedBg
        };

        HasForwardSwingMetricRows = sequenceLeadRowBg != null && sequenceLeadBody != null &&
                                    weightTransferRowBg != null && weightTransferBody != null;
        HasForwardSwingMetricRowsV2 = HasForwardSwingMetricRows;
        _sequenceLeadRow = new ForwardMetricRow
        {
            RowBackground = sequenceLeadRowBg,
            TitleText = sequenceLeadTitle,
            BodyText = sequenceLeadBody
        };
        _weightTransferRow = new ForwardMetricRow
        {
            RowBackground = weightTransferRowBg,
            TitleText = weightTransferTitle,
            BodyText = weightTransferBody
        };

        if (_backswing.HeaderButton != null)
            _backswing.HeaderButton.onClick.AddListener(ToggleBackswing);
        if (_forwardSwing.HeaderButton != null)
            _forwardSwing.HeaderButton.onClick.AddListener(ToggleForwardSwing);

        _wired = true;
        HasForwardSwingSection = forwardHeader != null;
        SetSectionExpanded(ref _backswing, false, true);
        SetSectionExpanded(ref _forwardSwing, false, true);
    }

    void Unwire()
    {
        if (!_wired) return;
        if (_backswing.HeaderButton != null)
            _backswing.HeaderButton.onClick.RemoveListener(ToggleBackswing);
        if (_forwardSwing.HeaderButton != null)
            _forwardSwing.HeaderButton.onClick.RemoveListener(ToggleForwardSwing);
        _wired = false;
    }

    private void OnDestroy()
    {
        Unwire();
    }

    public void BindFromAnalysis(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        BindBackswing(result);
        BindForwardSwing(result);
        SetSectionExpanded(ref _backswing, false, true);
        SetSectionExpanded(ref _forwardSwing, false, true);
    }

    void BindBackswing(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        bool analyzed = result.TakebackHeightAnalyzed;
        bool ok = analyzed && result.TakebackHeightOk;

        if (_backswing.BodyText != null)
        {
            if (!analyzed)
                _backswing.BodyText.text = "Take-back height could not be scored for this clip.";
            else
                _backswing.BodyText.text = ok ? HighBody : LowBody;
        }

        Color headerBg;
        Color expandBg;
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

        ApplySectionColors(ref _backswing, headerBg, expandBg);
    }

    void BindForwardSwing(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        if (HasForwardSwingMetricRows)
        {
            if (_forwardSwing.BodyText != null)
                _forwardSwing.BodyText.gameObject.SetActive(false);

            BindSequenceLeadRow(result);
            BindWeightTransferRow(result);
            ApplyForwardSwingSectionColors(result);
            return;
        }

        if (_forwardSwing.BodyText == null)
            return;

        _forwardSwing.BodyText.gameObject.SetActive(true);
        if (!result.SwingSequenceLeadAnalyzed)
        {
            _forwardSwing.BodyText.text = SeqUnknown;
            ApplySectionColors(ref _forwardSwing, HeaderUnknown, ExpandedUnknown);
            return;
        }

        switch (result.SwingSequenceLead)
        {
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.HipsLead:
                _forwardSwing.BodyText.text = SeqHipsLead;
                ApplySectionColors(ref _forwardSwing, HeaderOk, ExpandedOk);
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.ArmLeads:
                _forwardSwing.BodyText.text = SeqArmLeads;
                ApplySectionColors(ref _forwardSwing, HeaderLow, ExpandedLow);
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.Simultaneous:
                _forwardSwing.BodyText.text = SeqSimultaneous;
                ApplySectionColors(ref _forwardSwing, HeaderOkNeutral, ExpandedOkNeutral);
                break;
            default:
                _forwardSwing.BodyText.text = SeqUnknown;
                ApplySectionColors(ref _forwardSwing, HeaderUnknown, ExpandedUnknown);
                break;
        }
    }

    static bool IsSequenceLeadGood(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        if (!result.SwingSequenceLeadAnalyzed)
            return false;
        return result.SwingSequenceLead == ForehandElbowAnalyzer.SwingSequenceLeadKind.HipsLead ||
               result.SwingSequenceLead == ForehandElbowAnalyzer.SwingSequenceLeadKind.Simultaneous;
    }

    static bool IsSequenceLeadBad(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        return result.SwingSequenceLeadAnalyzed &&
               result.SwingSequenceLead == ForehandElbowAnalyzer.SwingSequenceLeadKind.ArmLeads;
    }

    static bool IsWeightTransferGood(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        return result.WeightTransferAnalyzed &&
               result.WeightTransfer == ForehandElbowAnalyzer.WeightTransferKind.Good;
    }

    static bool IsWeightTransferBad(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        if (!result.WeightTransferAnalyzed)
            return false;
        return result.WeightTransfer == ForehandElbowAnalyzer.WeightTransferKind.StaysBack ||
               result.WeightTransfer == ForehandElbowAnalyzer.WeightTransferKind.DriftsTooEarly;
    }

    void ApplyForwardSwingSectionColors(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        bool seqGood = IsSequenceLeadGood(result);
        bool seqBad = IsSequenceLeadBad(result);
        bool wtGood = IsWeightTransferGood(result);
        bool wtBad = IsWeightTransferBad(result);

        Color headerBg;
        Color expandBg;
        if (seqGood && wtGood)
        {
            headerBg = HeaderOk;
            expandBg = ExpandedOk;
        }
        else if (seqBad && wtBad)
        {
            headerBg = HeaderLow;
            expandBg = ExpandedLow;
        }
        else
        {
            headerBg = HeaderMixed;
            expandBg = ExpandedMixed;
        }

        ApplySectionColors(ref _forwardSwing, headerBg, expandBg);
    }

    void BindSequenceLeadRow(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        if (_sequenceLeadRow.BodyText == null)
            return;

        if (!result.SwingSequenceLeadAnalyzed)
        {
            SetMetricRow(ref _sequenceLeadRow, SeqUnknown, HeaderUnknown);
            return;
        }

        switch (result.SwingSequenceLead)
        {
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.HipsLead:
                SetMetricRow(ref _sequenceLeadRow, SeqHipsLead, HeaderOk);
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.ArmLeads:
                SetMetricRow(ref _sequenceLeadRow, SeqArmLeads, HeaderLow);
                break;
            case ForehandElbowAnalyzer.SwingSequenceLeadKind.Simultaneous:
                SetMetricRow(ref _sequenceLeadRow, SeqSimultaneous, HeaderOkNeutral);
                break;
            default:
                SetMetricRow(ref _sequenceLeadRow, SeqUnknown, HeaderUnknown);
                break;
        }
    }

    void BindWeightTransferRow(ForehandElbowAnalyzer.ForehandElbowAnalysisResult result)
    {
        if (_weightTransferRow.BodyText == null)
            return;

        if (!result.WeightTransferAnalyzed)
        {
            SetMetricRow(ref _weightTransferRow, WtUnknown, HeaderUnknown);
            return;
        }

        switch (result.WeightTransfer)
        {
            case ForehandElbowAnalyzer.WeightTransferKind.Good:
                SetMetricRow(ref _weightTransferRow, WtGood, HeaderOk);
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.StaysBack:
                SetMetricRow(ref _weightTransferRow, WtStaysBack, HeaderLow);
                break;
            case ForehandElbowAnalyzer.WeightTransferKind.DriftsTooEarly:
                SetMetricRow(ref _weightTransferRow, WtDriftsTooEarly, HeaderLow);
                break;
            default:
                SetMetricRow(ref _weightTransferRow, WtUnknown, HeaderUnknown);
                break;
        }
    }

    static void SetMetricRow(ref ForwardMetricRow row, string body, Color rowBg)
    {
        if (row.BodyText != null)
        {
            row.BodyText.text = body;
            row.BodyText.color = MetricBodyTextColor;
            row.BodyText.gameObject.SetActive(true);
        }
        if (row.RowBackground != null)
            row.RowBackground.color = rowBg;
        if (row.TitleText != null)
        {
            row.TitleText.color = Color.white;
            row.TitleText.gameObject.SetActive(true);
        }
    }

    static readonly Color MetricBodyTextColor = new Color(0.95f, 0.96f, 0.98f, 1f);

    static readonly Color HeaderOk = new Color(0.14f, 0.48f, 0.28f, 1f);
    static readonly Color HeaderLow = new Color(0.55f, 0.19f, 0.19f, 1f);
    static readonly Color HeaderUnknown = new Color(0.28f, 0.30f, 0.34f, 1f);
    static readonly Color HeaderOkNeutral = new Color(0.22f, 0.42f, 0.48f, 1f);
    static readonly Color HeaderMixed = new Color(0.58f, 0.46f, 0.12f, 1f);
    static readonly Color ExpandedOk = new Color(0.10f, 0.20f, 0.14f, 1f);
    static readonly Color ExpandedLow = new Color(0.20f, 0.10f, 0.10f, 1f);
    static readonly Color ExpandedUnknown = new Color(0.12f, 0.14f, 0.18f, 1f);
    static readonly Color ExpandedOkNeutral = new Color(0.10f, 0.16f, 0.20f, 1f);
    static readonly Color ExpandedMixed = new Color(0.22f, 0.18f, 0.06f, 1f);

    static void ApplySectionColors(ref ExpandableSection section, Color headerBg, Color expandBg)
    {
        if (section.HeaderBackground != null)
            section.HeaderBackground.color = headerBg;
        if (section.ExpandedBackground != null)
            section.ExpandedBackground.color = expandBg;
        if (section.HeaderTitle != null)
            section.HeaderTitle.color = Color.white;
        if (section.Arrow != null)
            section.Arrow.color = new Color(0.95f, 0.96f, 0.98f, 1f);
    }

    public void ToggleBackswing()
    {
        SetSectionExpanded(ref _backswing, !_backswing.Expanded, false);
    }

    public void ToggleForwardSwing()
    {
        SetSectionExpanded(ref _forwardSwing, !_forwardSwing.Expanded, false);
    }

    static void SetSectionExpanded(ref ExpandableSection section, bool expanded, bool instant)
    {
        section.Expanded = expanded;
        if (section.ExpandedRoot != null)
            section.ExpandedRoot.SetActive(expanded);
        if (section.Arrow != null)
        {
            float r = expanded ? 180f : 0f;
            section.Arrow.rectTransform.localEulerAngles = new Vector3(0f, 0f, r);
        }
    }
}
