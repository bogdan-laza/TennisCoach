using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Forehand backswing analysis (no AR): 3D elbow angle at turnaround, take-back path height vs hip,
/// and debounced take-back end from wrist forward x-displacement (not single-frame velocity).
/// </summary>
public static class ForehandElbowAnalyzer
{
    public enum SwingSequenceLeadKind
    {
        NotAnalyzed = 0,
        HipsLead = 1,
        Simultaneous = 2,
        ArmLeads = 3
    }

    public enum WeightTransferKind
    {
        NotAnalyzed = 0,
        Good = 1,
        StaysBack = 2,
        DriftsTooEarly = 3
    }

    [Serializable]
    public struct ForehandElbowOptions
    {
        [Tooltip("Move reported turnaround this many frames earlier (toward true end of backswing).")]
        [Min(0)]
        public int turnaroundEarlyShiftFrames;

        [Tooltip("Larger = prefer earlier turnaround when multiple candidates score similarly. Try 0.0008–0.002.")]
        [Min(0f)]
        public float turnaroundPreferEarlierPerFrame;

        public static ForehandElbowOptions Default => new ForehandElbowOptions
        {
            turnaroundEarlyShiftFrames = 0,
            turnaroundPreferEarlierPerFrame = 0f
        };
    }

    [Serializable]
    public struct ForehandElbowAnalysisResult
    {
        public bool HasEnoughData;
        public string FailureReason;

        public int HittingShoulderIndex;
        public int HittingElbowIndex;
        public int HittingWristIndex;

        public int ActivityStartIndex;
        public int ActivityEndIndex;
        /// <summary>Raw turnaround frame picked by detector before any early-shift bias is applied.</summary>
        public int RawBackswingTurnaroundIndex;
        public int BackswingTurnaroundIndex;

        public float BackswingElbowAngleDeg;
        public bool BackswingElbowOk;

        public int ValidFrameCount;
        public int TotalFrameCount;

        /// <summary>True if wrist (smoothed) never dropped clearly below same-side hip during take-back.</summary>
        public bool TakebackHeightOk;

        /// <summary>False if we could not compare wrist to hip (visibility).</summary>
        public bool TakebackHeightAnalyzed;

        /// <summary>Last frame from forward x-displacement (debounced); may be shorter than height window.</summary>
        public int TakebackEndFrame;

        /// <summary>Last frame used when scoring wrist vs hip (extended to turnaround if displacement segment was too short).</summary>
        public int TakebackHeightEvalEndFrame;

        /// <summary>Robust wrist−hip vertical metric (85th percentile when enough samples; else max).</summary>
        public float TakebackWristYMinusHipMetric;

        /// <summary>True if take-back end came from forward x-displacement threshold, not fallback.</summary>
        public bool TakebackEndByForwardDisplacement;

        /// <summary>Height window was extended past displacement end for stable scoring.</summary>
        public bool TakebackHeightUsedExtendedWindow;

        /// <summary>True when larger y means visually higher in the image for this run.</summary>
        public bool YAxisIsUp;

        /// <summary>How many analyzed take-back frames had wrist below mid-hip.</summary>
        public int TakebackFramesBelowHipCount;

        /// <summary>Total analyzed frames used for take-back wrist-vs-hip check.</summary>
        public int TakebackAnalyzedFrameCount;

        /// <summary>
        /// Per recorded sample index: true during backswing [ActivityStart, BackswingTurnaround] when wrist is below mid-hip.
        /// Null if analysis failed. Length matches frame count when present.
        /// </summary>
        public bool[] BackswingFrameWristBelowHip;

        /// <summary>Hips vs hitting-arm forward initiation after BackswingTurnaroundIndex (shot report only).</summary>
        public bool SwingSequenceLeadAnalyzed;

        /// <summary>First frame index of debounced forward hip-line motion (&lt;= arm if hips lead).</summary>
        public int SwingSequenceLeadHipCrossSampleIndex;

        /// <summary>First frame index of debounced forward wrist motion.</summary>
        public int SwingSequenceLeadArmCrossSampleIndex;

        public SwingSequenceLeadKind SwingSequenceLead;

        /// <summary>Pelvis / lead-knee forward shift after turnaround (shot report only).</summary>
        public bool WeightTransferAnalyzed;

        public WeightTransferKind WeightTransfer;

        /// <summary>Forward-axis hip travel in forward window / shoulder span.</summary>
        public float WeightTransferHipForwardNorm;

        /// <summary>(max knee forward travel − min) / shoulder span in forward window.</summary>
        public float WeightTransferLeadKneeAdvantageNorm;

        /// <summary>MediaPipe index of the knee that advanced forward more (25 or 26).</summary>
        public int WeightTransferLeadKneeIndex;
    }

    struct TurnaroundDiagnostics
    {
        public float dynFloor;
        public float pauseFloor;
        public int searchStart;
        public int searchEnd;
        public int candidatesChecked;
        public int passBackward;
        public int passPause;
        public int passForward;
        public int bestFrame;
    }

    const float MinLandmarkVisibility = 0.35f;
    const float WristSpeedActivityFraction = 0.12f;
    const float BackswingGoodMinDeg = 70f;
    const float BackswingGoodMaxDeg = 100f;
    const int SmoothWindow = 5;

    const float VelocityNoiseFloor = 0.01f;
    const int BackwardConfirmFrames = 3;
    const int PauseWindowFrames = 1;
    const int ForwardConfirmFrames = 3;
    const float BackwardGateScale = 0.6f;
    const float ForwardGateScale = 0.4f;

    /// <summary>Forward wrist x must exceed running extreme by at least this fraction of shoulder span (clamped).</summary>
    const float TakebackForwardDispMinAbs = 0.014f;
    const float TakebackForwardDispShoulderFraction = 0.11f;
    const int TakebackForwardConfirmFrames = 2;

    /// <summary>Do not accept forward-displacement end until this many frames from activity start.</summary>
    const int TakebackMinFramesBeforeForwardEnd = 8;

    /// <summary>Must move wrist x this far back from activity start before forward end can trigger.</summary>
    const float TakebackMinBackwardXTravelAbs = 0.014f;
    const float TakebackMinBackwardXTravelShoulderFrac = 0.06f;

    /// <summary>If displacement end is within this many frames of start, score height through elbow turnaround instead.</summary>
    const int TakebackMinSpanFramesForHeight = 7;

    /// <summary>MediaPipe y grows downward; wrist below hip ⇒ wrist.y &gt; hip.y.</summary>
    const int ForcedBackswingStartFrame = 8;
    const int TakebackLowMinFramesBelowHip = 5;

    /// <summary>Pose sample indices turnaround through turnaround + this offset (19 frames).</summary>
    public const int SwingSequenceLeadWindowPastTurnaround = 18;

    const int SwingSequenceLeadConfirmFrames = 2;

    /// <summary>Compared as |Δsample| ≤ tolerance ⇒ simultaneous.</summary>
    const int SwingSequenceLeadToleranceSamples = 1;

    /// <summary>Floor on axis velocity (normalized_x / second).</summary>
    const float SwingSequenceLeadMinAxisVelAbs = 0.04f;

    /// <summary>Scales velocity threshold vs shoulder-span and mean Δt in the scoring window.</summary>
    const float SwingSequenceLeadVelShoulderFrac = 0.1f;

    const float WeightTransferMinShoulderSpan = 0.08f;

    /// <summary>Below = weight stays on back foot (insufficient pelvis shift).</summary>
    const float WeightTransferMinHipForwardNorm = 0.10f;

    /// <summary>Lead knee must out-advance trail knee by at least this (normalized).</summary>
    const float WeightTransferMinKneeLeadAdvantageNorm = 0.30f;

    /// <summary>Hip forward onset within this many frames of turnaround ⇒ possibly too early.</summary>
    const int WeightTransferTooEarlyHipCrossMaxOffset = 3;

    /// <summary>Arm onset this many frames after hip onset ⇒ early drift pattern.</summary>
    const int WeightTransferTooEarlyArmLeadMinFrames = 4;

    public static ForehandElbowAnalysisResult Analyze(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        bool rightHandedForehand)
    {
        return Analyze(frames, rightHandedForehand, ForehandElbowOptions.Default);
    }

    public static ForehandElbowAnalysisResult Analyze(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        bool rightHandedForehand,
        ForehandElbowOptions options)
    {
        var result = new ForehandElbowAnalysisResult
        {
            TotalFrameCount = frames != null ? frames.Count : 0
        };

        if (frames == null || frames.Count < 8)
        {
            result.FailureReason = "Need at least 8 frames.";
            result.BackswingFrameWristBelowHip = null;
            return result;
        }

        if (rightHandedForehand)
        {
            result.HittingShoulderIndex = 12;
            result.HittingElbowIndex = 14;
            result.HittingWristIndex = 16;
        }
        else
        {
            result.HittingShoulderIndex = 11;
            result.HittingElbowIndex = 13;
            result.HittingWristIndex = 15;
        }

        int n = frames.Count;
        var angleRaw = new float[n];
        var weight = new float[n];
        var wristSpeed = new float[n];
        var wristX = new float[n];

        for (int i = 0; i < n; i++)
        {
            angleRaw[i] = float.NaN;
            weight[i] = 0f;
            wristSpeed[i] = 0f;
            wristX[i] = float.NaN;
        }

        for (int i = 0; i < n; i++)
        {
            var f = frames[i];
            if (f.landmarks == null || f.landmarks.Length <= result.HittingWristIndex)
                continue;

            var s = f.landmarks[result.HittingShoulderIndex];
            var e = f.landmarks[result.HittingElbowIndex];
            var w = f.landmarks[result.HittingWristIndex];
            // Kinematics should depend on wrist visibility only; don't gate it on elbow/shoulder.
            if (w.visibility >= MinLandmarkVisibility)
            {
                wristX[i] = w.x;
            }
            float vis = Mathf.Min(s.visibility, Mathf.Min(e.visibility, w.visibility));
            if (vis < MinLandmarkVisibility)
                continue;

            float ang = InteriorAngleAtElbowDeg3D(
                new Vector3(s.x, s.y, s.z),
                new Vector3(e.x, e.y, e.z),
                new Vector3(w.x, w.y, w.z));
            if (float.IsNaN(ang))
                continue;

            angleRaw[i] = ang;
            weight[i] = vis;
            wristX[i] = w.x;
        }

        for (int i = 1; i < n; i++)
        {
            var f = frames[i];
            var f0 = frames[i - 1];
            if (f.landmarks == null || f.landmarks.Length <= result.HittingWristIndex) continue;
            if (f0.landmarks == null || f0.landmarks.Length <= result.HittingWristIndex) continue;

            var w = f.landmarks[result.HittingWristIndex];
            var w0 = f0.landmarks[result.HittingWristIndex];
            if (w.visibility < MinLandmarkVisibility || w0.visibility < MinLandmarkVisibility) continue;
            float dtMs = f.timestampMs - f0.timestampMs;
            if (dtMs <= 0) dtMs = 1;
            wristSpeed[i] = (new Vector3(w.x, w.y, w.z) - new Vector3(w0.x, w0.y, w0.z)).magnitude / (dtMs / 1000f);
        }

        var wristY = new float[n];
        var hipY = new float[n];
        var hipX = new float[n];
        for (int i = 0; i < n; i++)
        {
            wristY[i] = float.NaN;
            hipY[i] = float.NaN;
            hipX[i] = float.NaN;
        }

        for (int i = 0; i < n; i++)
        {
            var f = frames[i];
            if (f.landmarks == null || f.landmarks.Length <= Mathf.Max(result.HittingWristIndex, 24))
                continue;
            var w = f.landmarks[result.HittingWristIndex];
            var lh = f.landmarks[23];
            var rh = f.landmarks[24];
            float vis = Mathf.Min(w.visibility, Mathf.Min(lh.visibility, rh.visibility));
            if (vis < MinLandmarkVisibility)
                continue;
            wristY[i] = w.y;
            hipY[i] = 0.5f * (lh.y + rh.y);
            hipX[i] = 0.5f * (lh.x + rh.x);
        }

        var angleSm = MovingAverageMasked(angleRaw, weight, SmoothWindow, out int validCount);
        var wristXSm = MovingAverageSimple(wristX, SmoothWindow);
        var hipXSm = MovingAverageSimple(hipX, SmoothWindow);
        var wristYSm = MovingAverageSimple(wristY, SmoothWindow);
        var hipYSm = MovingAverageSimple(hipY, SmoothWindow);
        result.ValidFrameCount = validCount;
        if (validCount < 6)
        {
            result.FailureReason = "Too few frames with visible hitting arm.";
            result.BackswingFrameWristBelowHip = null;
            return result;
        }

        FindActivityWindow(wristSpeed, out _, out int a1);
        // Product rule: backswing always starts at frame 8.
        int a0 = Mathf.Clamp(ForcedBackswingStartFrame, 0, n - 2);
        if (a1 <= a0 + 2)
        {
            a1 = n - 2;
        }
        if (!ClampWindowToValidWristSamples(wristXSm, ref a0, ref a1))
        {
            result.FailureReason = "No valid wrist samples in activity window.";
            result.BackswingFrameWristBelowHip = null;
            return result;
        }

        result.ActivityStartIndex = a0;
        result.ActivityEndIndex = a1;

        int backswingFrame = FindBackswingTurnaroundFrame(
            frames,
            wristXSm,
            a0,
            a1,
            rightHandedForehand,
            options.turnaroundPreferEarlierPerFrame,
            out var diag);

        if (backswingFrame < 0)
        {
            result.FailureReason =
                "Could not find wrist turnaround for backswing. " +
                $"search=[{diag.searchStart}-{diag.searchEnd}], checked={diag.candidatesChecked}, " +
                $"passBackward={diag.passBackward}, passPause={diag.passPause}, passForward={diag.passForward}, " +
                $"dynFloor={diag.dynFloor:0.####}, pauseFloor={diag.pauseFloor:0.####}.";
            result.BackswingFrameWristBelowHip = null;
            return result;
        }

        int shifted = backswingFrame - Mathf.Max(0, options.turnaroundEarlyShiftFrames);
        shifted = Mathf.Clamp(shifted, a0, n - 1);
        result.RawBackswingTurnaroundIndex = backswingFrame;
        result.BackswingTurnaroundIndex = shifted;
        float bsAngle = SampleAngleDeg(angleSm, angleRaw, shifted);
        result.BackswingElbowAngleDeg = bsAngle;
        result.BackswingElbowOk = !float.IsNaN(bsAngle) &&
                                  bsAngle >= BackswingGoodMinDeg &&
                                  bsAngle <= BackswingGoodMaxDeg;

        float shoulderSpan = SampleShoulderSpanX(frames, a0);
        float forwardDispThr = Mathf.Max(
            TakebackForwardDispMinAbs,
            shoulderSpan * TakebackForwardDispShoulderFraction);

        float minBackX = Mathf.Max(
            TakebackMinBackwardXTravelAbs,
            shoulderSpan * TakebackMinBackwardXTravelShoulderFrac);

        int takebackEndByDisp = FindTakebackEndByForwardDisplacement(
            wristXSm,
            a0,
            shifted,
            rightHandedForehand,
            forwardDispThr,
            TakebackForwardConfirmFrames,
            minBackX,
            TakebackMinFramesBeforeForwardEnd,
            out bool endByDisp);
        result.TakebackEndByForwardDisplacement = endByDisp;
        result.TakebackEndFrame = takebackEndByDisp;

        bool extended = takebackEndByDisp - a0 < TakebackMinSpanFramesForHeight;
        int heightEvalEnd = extended ? shifted : takebackEndByDisp;
        heightEvalEnd = Mathf.Clamp(heightEvalEnd, a0, n - 1);
        result.TakebackHeightUsedExtendedWindow = extended;
        result.TakebackHeightEvalEndFrame = heightEvalEnd;

        EvaluateTakebackHeight(
            frames,
            wristYSm,
            hipYSm,
            a0,
            heightEvalEnd,
            out bool yAxisIsUp,
            out int belowCount,
            out int analyzedCount,
            out bool heightOk,
            out bool heightAnalyzed,
            out float wristMinusHipMetric);
        result.YAxisIsUp = yAxisIsUp;
        result.TakebackFramesBelowHipCount = belowCount;
        result.TakebackAnalyzedFrameCount = analyzedCount;
        result.TakebackHeightOk = heightOk;
        result.TakebackHeightAnalyzed = heightAnalyzed;
        result.TakebackWristYMinusHipMetric = wristMinusHipMetric;

        var backswingLow = new bool[n];
        int t0 = Mathf.Clamp(a0, 0, n - 1);
        int t1 = Mathf.Clamp(shifted, t0, n - 1);
        for (int i = t0; i <= t1; i++)
        {
            if (float.IsNaN(wristYSm[i]) || float.IsNaN(hipYSm[i]))
                continue;
            float wristBelowHip = yAxisIsUp ? (hipYSm[i] - wristYSm[i]) : (wristYSm[i] - hipYSm[i]);
            backswingLow[i] = wristBelowHip > 0f;
        }
        result.BackswingFrameWristBelowHip = backswingLow;

        EvaluateSwingSequenceLead(
            frames,
            wristXSm,
            hipXSm,
            shifted,
            shoulderSpan,
            rightHandedForehand,
            ref result);

        EvaluateWeightTransfer(
            frames,
            wristXSm,
            hipXSm,
            shifted,
            shoulderSpan,
            rightHandedForehand,
            ref result);

        result.HasEnoughData = true;
        return result;
    }

    static float SampleShoulderSpanX(IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames, int frameIdx)
    {
        if (frames == null || frameIdx < 0 || frameIdx >= frames.Count)
            return 0.15f;
        var f = frames[frameIdx];
        if (f.landmarks == null || f.landmarks.Length <= 12)
            return 0.15f;
        var ls = f.landmarks[11];
        var rs = f.landmarks[12];
        if (ls.visibility < MinLandmarkVisibility || rs.visibility < MinLandmarkVisibility)
            return 0.15f;
        return Mathf.Abs(rs.x - ls.x);
    }

    /// <summary>
    /// End of take-back when wrist x has moved forward from running extreme by threshold for N consecutive frames.
    /// Righty: forward = increasing x; back = decreasing x. Search capped at searchEnd (e.g. elbow turnaround).
    /// </summary>
    static int FindTakebackEndByForwardDisplacement(
        float[] wristXSm,
        int a0,
        int searchEnd,
        bool rightHanded,
        float dispThreshold,
        int confirmFrames,
        float minBackwardTravelFromStart,
        int minFramesBeforeForwardEnd,
        out bool foundByDisplacement)
    {
        foundByDisplacement = false;
        int n = wristXSm.Length;
        searchEnd = Mathf.Clamp(searchEnd, a0, n - 1);
        if (searchEnd <= a0 || float.IsNaN(wristXSm[a0]))
            return searchEnd;

        float startX = wristXSm[a0];
        float extreme = startX;
        int streak = 0;

        for (int i = a0 + 1; i <= searchEnd; i++)
        {
            if (float.IsNaN(wristXSm[i]))
                continue;

            if (rightHanded)
            {
                if (wristXSm[i] < extreme)
                    extreme = wristXSm[i];
            }
            else
            {
                if (wristXSm[i] > extreme)
                    extreme = wristXSm[i];
            }

            float backTravel = rightHanded ? startX - extreme : extreme - startX;
            bool gatesOpen =
                i - a0 >= minFramesBeforeForwardEnd &&
                backTravel >= minBackwardTravelFromStart;

            if (rightHanded)
            {
                if (gatesOpen && wristXSm[i] >= extreme + dispThreshold)
                {
                    streak++;
                    if (streak >= confirmFrames)
                    {
                        foundByDisplacement = true;
                        return i - confirmFrames;
                    }
                }
                else
                    streak = 0;
            }
            else
            {
                if (gatesOpen && wristXSm[i] <= extreme - dispThreshold)
                {
                    streak++;
                    if (streak >= confirmFrames)
                    {
                        foundByDisplacement = true;
                        return i - confirmFrames;
                    }
                }
                else
                    streak = 0;
            }
        }

        return searchEnd;
    }

    static void EvaluateTakebackHeight(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristYSm,
        float[] hipYSm,
        int i0,
        int i1,
        out bool yAxisIsUp,
        out int belowCount,
        out int analyzedCount,
        out bool heightOk,
        out bool analyzed,
        out float wristMinusHipMetric)
    {
        yAxisIsUp = InferYAxisIsUp(frames, i0, i1);
        belowCount = 0;
        analyzedCount = 0;
        heightOk = true;
        analyzed = false;
        wristMinusHipMetric = 0f;
        if (i1 < i0)
        {
            heightOk = false;
            return;
        }

        var deltas = new List<float>(32);
        for (int i = i0; i <= i1; i++)
        {
            if (float.IsNaN(wristYSm[i]) || float.IsNaN(hipYSm[i]))
                continue;
            analyzed = true;
            analyzedCount++;
            float wristBelowHip = yAxisIsUp ? (hipYSm[i] - wristYSm[i]) : (wristYSm[i] - hipYSm[i]);
            deltas.Add(wristBelowHip);
        }

        if (!analyzed || deltas.Count == 0)
        {
            heightOk = false;
            return;
        }

        float maxBelow = float.MinValue;
        for (int i = 0; i < deltas.Count; i++)
        {
            float d = deltas[i];
            if (d > 0f) belowCount++;
            if (d > maxBelow) maxBelow = d;
        }
        wristMinusHipMetric = maxBelow;
        heightOk = belowCount < TakebackLowMinFramesBelowHip;
    }

    static bool InferYAxisIsUp(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        int i0,
        int i1)
    {
        if (frames == null || frames.Count == 0) return false; // default to y-down

        int start = Mathf.Clamp(i0, 0, frames.Count - 1);
        int end = Mathf.Clamp(i1, start, frames.Count - 1);
        float sumShoulderMinusHip = 0f;
        int n = 0;

        for (int i = start; i <= end; i++)
        {
            var f = frames[i];
            if (f.landmarks == null || f.landmarks.Length <= 24) continue;
            var ls = f.landmarks[11];
            var rs = f.landmarks[12];
            var lh = f.landmarks[23];
            var rh = f.landmarks[24];
            if (Mathf.Min(Mathf.Min(ls.visibility, rs.visibility), Mathf.Min(lh.visibility, rh.visibility)) < MinLandmarkVisibility)
                continue;

            float shoulderY = 0.5f * (ls.y + rs.y);
            float hipY = 0.5f * (lh.y + rh.y);
            sumShoulderMinusHip += (shoulderY - hipY);
            n++;
        }

        if (n == 0) return false;
        // Shoulders are visually above hips for upright pose.
        // If shoulderY > hipY numerically, then larger y is higher (y-up).
        return (sumShoulderMinusHip / n) > 0f;
    }

    static int FindBackswingTurnaroundFrame(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristXSm,
        int a0,
        int a1,
        bool rightHandedForehand,
        float preferEarlierPerFrame,
        out TurnaroundDiagnostics diag)
    {
        diag = new TurnaroundDiagnostics();
        int best = -1;
        float bestAdjustedScore = float.MinValue;
        int minNeeded = BackwardConfirmFrames + PauseWindowFrames + ForwardConfirmFrames + 2;
        if (a1 <= a0 + minNeeded)
        {
            diag.searchStart = a0;
            diag.searchEnd = a1;
            return -1;
        }

        float startX = wristXSm[a0];
        if (float.IsNaN(startX))
        {
            diag.searchStart = a0;
            diag.searchEnd = a1;
            return -1;
        }

        float axisMaxAbsVel = MaxAbsAxisVelocity(frames, wristXSm, a0, a1, rightHandedForehand);
        float dynFloor = Mathf.Max(VelocityNoiseFloor, axisMaxAbsVel * 0.06f);
        float pauseFloor = dynFloor * 0.35f;
        float backwardGate = dynFloor * BackwardGateScale;
        float forwardGate = dynFloor * ForwardGateScale;
        diag.dynFloor = dynFloor;
        diag.pauseFloor = pauseFloor;

        int searchEnd = Mathf.Max(a0 + minNeeded, a0 + Mathf.RoundToInt((a1 - a0) * 0.8f));
        int searchStart = a0 + BackwardConfirmFrames;
        int searchStop = searchEnd - (PauseWindowFrames + ForwardConfirmFrames);
        diag.searchStart = searchStart;
        diag.searchEnd = searchStop;

        for (int i = searchStart; i <= searchStop; i++)
        {
            diag.candidatesChecked++;

            bool hasBackwardRun = true;
            for (int k = BackwardConfirmFrames; k >= 1; k--)
            {
                float vBack = AxisVelocity(frames, wristXSm, i - k, i - k + 1, rightHandedForehand);
                if (float.IsNaN(vBack) || vBack >= -backwardGate)
                {
                    hasBackwardRun = false;
                    break;
                }
            }
            if (!hasBackwardRun)
                continue;
            diag.passBackward++;

            bool hasPause = true;
            for (int k = 0; k < PauseWindowFrames; k++)
            {
                float vPause = AxisVelocity(frames, wristXSm, i + k, i + k + 1, rightHandedForehand);
                if (float.IsNaN(vPause) || Mathf.Abs(vPause) > pauseFloor)
                {
                    hasPause = false;
                    break;
                }
            }

            if (!hasPause)
            {
                float vBefore = AxisVelocity(frames, wristXSm, i - 1, i, rightHandedForehand);
                float vAfter = AxisVelocity(frames, wristXSm, i, i + 1, rightHandedForehand);
                bool signFlipPause =
                    !float.IsNaN(vBefore) &&
                    !float.IsNaN(vAfter) &&
                    vBefore < -backwardGate &&
                    vAfter > forwardGate * 0.25f &&
                    (Mathf.Abs(vBefore) + Mathf.Abs(vAfter)) <= dynFloor * 2.2f;
                hasPause = signFlipPause;
            }
            if (!hasPause)
                continue;
            diag.passPause++;

            bool keepsForward = true;
            for (int k = 0; k < ForwardConfirmFrames; k++)
            {
                int s0 = i + PauseWindowFrames + k;
                int s1 = s0 + 1;
                float vFwd = AxisVelocity(frames, wristXSm, s0, s1, rightHandedForehand);
                if (float.IsNaN(vFwd) || vFwd <= forwardGate)
                {
                    keepsForward = false;
                    break;
                }
            }
            if (!keepsForward)
                continue;
            diag.passForward++;

            float backDistance = rightHandedForehand ? (startX - wristXSm[i]) : (wristXSm[i] - startX);
            float firstForward = AxisVelocity(
                frames,
                wristXSm,
                i + PauseWindowFrames,
                i + PauseWindowFrames + 1,
                rightHandedForehand);
            float rawScore = backDistance + Mathf.Max(0f, firstForward) * 0.08f;
            float adjusted = rawScore - i * Mathf.Max(0f, preferEarlierPerFrame);
            if (adjusted > bestAdjustedScore)
            {
                bestAdjustedScore = adjusted;
                best = i;
            }
        }

        diag.bestFrame = best;
        if (best >= 0)
            return best;

        // Fallback: if strict gate chain fails, pick the earliest wrist pivot where
        // velocity changes from backward to forward with minimal combined speed.
        int fallback = -1;
        float bestPivotScore = float.MaxValue;
        int fbStart = Mathf.Max(a0 + 1, searchStart - 2);
        int fbEnd = Mathf.Min(a1 - 2, searchEnd + 2);
        for (int i = fbStart; i <= fbEnd; i++)
        {
            float vBefore = AxisVelocity(frames, wristXSm, i - 1, i, rightHandedForehand);
            float vAfter = AxisVelocity(frames, wristXSm, i, i + 1, rightHandedForehand);
            if (float.IsNaN(vBefore) || float.IsNaN(vAfter))
                continue;

            bool signFlip = vBefore < 0f && vAfter > 0f;
            if (!signFlip)
                continue;

            float pivotScore = Mathf.Abs(vBefore) + Mathf.Abs(vAfter);
            if (pivotScore < bestPivotScore)
            {
                bestPivotScore = pivotScore;
                fallback = i;
            }
        }

        if (fallback >= 0)
        {
            diag.bestFrame = fallback;
            return fallback;
        }

        return -1;
    }

    public static string BuildBackswingDebugCsv(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        bool rightHandedForehand,
        out string summary)
    {
        return BuildBackswingDebugCsv(frames, rightHandedForehand, ForehandElbowOptions.Default, out summary);
    }

    public static string BuildBackswingDebugCsv(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        bool rightHandedForehand,
        ForehandElbowOptions options,
        out string summary)
    {
        summary = "No data";
        if (frames == null || frames.Count < 8)
            return "frame,time_ms,wrist_x,wrist_x_sm,axis_velocity,stage\n";

        int wristIdx = rightHandedForehand ? 16 : 15;
        int n = frames.Count;
        var wristX = new float[n];
        var wristSpeed = new float[n];
        for (int i = 0; i < n; i++)
        {
            wristX[i] = float.NaN;
            wristSpeed[i] = 0f;
            var f = frames[i];
            if (f.landmarks == null || f.landmarks.Length <= wristIdx)
                continue;
            var w = f.landmarks[wristIdx];
            if (w.visibility < MinLandmarkVisibility)
                continue;
            wristX[i] = w.x;
        }
        for (int i = 1; i < n; i++)
        {
            var f = frames[i];
            var f0 = frames[i - 1];
            if (f.landmarks == null || f.landmarks.Length <= wristIdx) continue;
            if (f0.landmarks == null || f0.landmarks.Length <= wristIdx) continue;
            var w = f.landmarks[wristIdx];
            var w0 = f0.landmarks[wristIdx];
            float dtMs = f.timestampMs - f0.timestampMs;
            if (dtMs <= 0) dtMs = 1;
            wristSpeed[i] = (new Vector3(w.x, w.y, w.z) - new Vector3(w0.x, w0.y, w0.z)).magnitude / (dtMs / 1000f);
        }

        var wristXSm = MovingAverageSimple(wristX, SmoothWindow);
        FindActivityWindow(wristSpeed, out int a0, out int a1);
        if (a1 <= a0 + 2)
        {
            a0 = 1;
            a1 = n - 2;
        }
        if (!ClampWindowToValidWristSamples(wristXSm, ref a0, ref a1))
        {
            summary = "No valid wrist samples in activity window.";
            return "frame,time_ms,wrist_x,wrist_x_sm,axis_velocity,stage\n";
        }

        int turnRaw = FindBackswingTurnaroundFrame(
            frames, wristXSm, a0, a1, rightHandedForehand, options.turnaroundPreferEarlierPerFrame, out var d);
        int turn = turnRaw < 0
            ? -1
            : Mathf.Clamp(turnRaw - Mathf.Max(0, options.turnaroundEarlyShiftFrames), a0, n - 1);
        summary =
            $"activity=[{a0}-{a1}] turnRaw={turnRaw} turn={turn} checked={d.candidatesChecked} " +
            $"back={d.passBackward} pause={d.passPause} fwd={d.passForward} " +
            $"dyn={d.dynFloor:0.####} pauseFloor={d.pauseFloor:0.####}";

        var sb = new StringBuilder(32 * 1024);
        sb.AppendLine("frame,time_ms,wrist_x,wrist_x_sm,axis_velocity,stage");
        for (int i = 0; i < n; i++)
        {
            float axisVel = float.NaN;
            if (i + 1 < n)
                axisVel = AxisVelocity(frames, wristXSm, i, i + 1, rightHandedForehand);

            string stage = "";
            if (i == a0) stage = "activity_start";
            else if (i == a1) stage = "activity_end";
            else if (i == turn) stage = "turnaround_selected";

            sb.Append(i);
            sb.Append(',');
            sb.Append(frames[i].timestampMs);
            sb.Append(',');
            sb.Append(float.IsNaN(wristX[i]) ? "" : wristX[i].ToString("0.######"));
            sb.Append(',');
            sb.Append(float.IsNaN(wristXSm[i]) ? "" : wristXSm[i].ToString("0.######"));
            sb.Append(',');
            sb.Append(float.IsNaN(axisVel) ? "" : axisVel.ToString("0.######"));
            sb.Append(',');
            sb.Append(stage);
            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Interior angle at elbow using shoulder, elbow, wrist as full 3D points (x, y, z).</summary>
    static float InteriorAngleAtElbowDeg3D(Vector3 shoulder, Vector3 elbow, Vector3 wrist)
    {
        Vector3 v1 = shoulder - elbow;
        Vector3 v2 = wrist - elbow;
        float m = v1.magnitude * v2.magnitude;
        if (m < 1e-8f)
            return float.NaN;
        float c = Vector3.Dot(v1, v2) / m;
        c = Mathf.Clamp(c, -1f, 1f);
        return Mathf.Acos(c) * Mathf.Rad2Deg;
    }

    static float[] MovingAverageMasked(float[] raw, float[] wgt, int window, out int validCount)
    {
        int n = raw.Length;
        var sm = new float[n];
        validCount = 0;
        int half = window / 2;
        for (int i = 0; i < n; i++)
        {
            float sum = 0f;
            float wsum = 0f;
            for (int k = -half; k <= half; k++)
            {
                int j = i + k;
                if (j < 0 || j >= n) continue;
                if (float.IsNaN(raw[j])) continue;
                float w = wgt[j] > 0f ? wgt[j] : 1f;
                sum += raw[j] * w;
                wsum += w;
            }

            if (wsum > 1e-6f)
            {
                sm[i] = sum / wsum;
                validCount++;
            }
            else
            {
                sm[i] = float.NaN;
            }
        }

        return sm;
    }

    static float[] MovingAverageSimple(float[] raw, int window)
    {
        int n = raw.Length;
        var sm = new float[n];
        int half = window / 2;
        for (int i = 0; i < n; i++)
        {
            float sum = 0f;
            int c = 0;
            for (int k = -half; k <= half; k++)
            {
                int j = i + k;
                if (j < 0 || j >= n || float.IsNaN(raw[j])) continue;
                sum += raw[j];
                c++;
            }
            sm[i] = c > 0 ? sum / c : float.NaN;
        }
        return sm;
    }

    static float ForwardAxisVelocityX(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] xSm,
        int i0,
        int i1,
        bool rightHandedForehand)
    {
        if (i0 < 0 || i1 <= i0 || i1 >= xSm.Length)
            return float.NaN;
        if (float.IsNaN(xSm[i0]) || float.IsNaN(xSm[i1]))
            return float.NaN;
        long dtMs = frames[i1].timestampMs - frames[i0].timestampMs;
        if (dtMs <= 0)
            return float.NaN;
        float dt = dtMs / 1000f;
        float dx = xSm[i1] - xSm[i0];
        float axis = rightHandedForehand ? -dx : dx;
        return axis / dt;
    }

    static float AxisVelocity(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristXSm,
        int i0,
        int i1,
        bool rightHandedForehand)
    {
        return ForwardAxisVelocityX(frames, wristXSm, i0, i1, rightHandedForehand);
    }

    static int FindDebouncedForwardAxisCrossing(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] xSm,
        int pairStart,
        int pairEnd,
        float thrVel,
        int confirmFrames,
        bool rightHandedForehand)
    {
        int streak = 0;
        for (int i = pairStart; i <= pairEnd; i++)
        {
            float v = ForwardAxisVelocityX(frames, xSm, i, i + 1, rightHandedForehand);
            if (!float.IsNaN(v) && v > thrVel)
            {
                streak++;
                if (streak >= confirmFrames)
                    return i - confirmFrames;
            }
            else
            {
                streak = 0;
            }
        }

        return -1;
    }

    static void EvaluateSwingSequenceLead(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristXSm,
        float[] hipXSm,
        int backswingTurnaroundIndex,
        float shoulderSpan,
        bool rightHandedForehand,
        ref ForehandElbowAnalysisResult result)
    {
        result.SwingSequenceLead = SwingSequenceLeadKind.NotAnalyzed;
        result.SwingSequenceLeadAnalyzed = false;
        result.SwingSequenceLeadHipCrossSampleIndex = -1;
        result.SwingSequenceLeadArmCrossSampleIndex = -1;

        int n = wristXSm.Length;
        int tStart = Mathf.Clamp(backswingTurnaroundIndex, 0, n - 1);
        int winEnd = Mathf.Min(backswingTurnaroundIndex + SwingSequenceLeadWindowPastTurnaround, n - 1);
        if (winEnd <= tStart)
            return;

        int pairEnd = winEnd - 1;
        if (pairEnd < tStart)
            return;

        float sumDt = 0f;
        int dtN = 0;
        for (int i = tStart; i < winEnd; i++)
        {
            long dm = frames[i + 1].timestampMs - frames[i].timestampMs;
            if (dm <= 0)
                continue;
            sumDt += dm / 1000f;
            dtN++;
        }

        float meanDt = dtN > 0 ? sumDt / dtN : (1f / 30f);
        float thr = Mathf.Max(
            SwingSequenceLeadMinAxisVelAbs,
            SwingSequenceLeadVelShoulderFrac * Mathf.Max(shoulderSpan, 1e-4f) / Mathf.Max(meanDt, 1e-4f));

        int hipEvt = FindDebouncedForwardAxisCrossing(
            frames,
            hipXSm,
            tStart,
            pairEnd,
            thr,
            SwingSequenceLeadConfirmFrames,
            rightHandedForehand);
        int armEvt = FindDebouncedForwardAxisCrossing(
            frames,
            wristXSm,
            tStart,
            pairEnd,
            thr,
            SwingSequenceLeadConfirmFrames,
            rightHandedForehand);

        if (hipEvt < 0 || armEvt < 0)
            return;

        result.SwingSequenceLeadAnalyzed = true;
        result.SwingSequenceLeadHipCrossSampleIndex = hipEvt;
        result.SwingSequenceLeadArmCrossSampleIndex = armEvt;

        int delta = armEvt - hipEvt;
        if (Mathf.Abs(delta) <= SwingSequenceLeadToleranceSamples)
            result.SwingSequenceLead = SwingSequenceLeadKind.Simultaneous;
        else if (hipEvt < armEvt)
            result.SwingSequenceLead = SwingSequenceLeadKind.HipsLead;
        else
            result.SwingSequenceLead = SwingSequenceLeadKind.ArmLeads;
    }

    static void EvaluateWeightTransfer(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristXSm,
        float[] hipXSm,
        int backswingTurnaroundIndex,
        float shoulderSpan,
        bool rightHandedForehand,
        ref ForehandElbowAnalysisResult result)
    {
        result.WeightTransferAnalyzed = false;
        result.WeightTransfer = WeightTransferKind.NotAnalyzed;
        result.WeightTransferHipForwardNorm = 0f;
        result.WeightTransferLeadKneeAdvantageNorm = 0f;
        result.WeightTransferLeadKneeIndex = -1;

        int n = frames != null ? frames.Count : 0;
        if (frames == null || n == 0 || hipXSm == null || wristXSm == null)
            return;

        int tStart = Mathf.Clamp(backswingTurnaroundIndex, 0, n - 1);
        int winEnd = Mathf.Min(backswingTurnaroundIndex + SwingSequenceLeadWindowPastTurnaround, n - 1);
        if (winEnd <= tStart)
            return;

        int pairEnd = winEnd - 1;
        if (pairEnd < tStart)
            return;

        var leftKneeX = BuildKneeSeries(frames, 25);
        var rightKneeX = BuildKneeSeries(frames, 26);
        var leftKneeXSm = MovingAverageSimple(leftKneeX, SmoothWindow);
        var rightKneeXSm = MovingAverageSimple(rightKneeX, SmoothWindow);

        if (!TryForwardAxisDisplacement(hipXSm, tStart, winEnd, rightHandedForehand, out float hipDisp))
            return;

        bool haveLeftKnee = TryForwardAxisDisplacement(leftKneeXSm, tStart, winEnd, rightHandedForehand, out float leftDisp);
        bool haveRightKnee = TryForwardAxisDisplacement(rightKneeXSm, tStart, winEnd, rightHandedForehand, out float rightDisp);
        if (!haveLeftKnee && !haveRightKnee)
            return;

        float span = Mathf.Max(shoulderSpan, WeightTransferMinShoulderSpan);
        float hipNorm = hipDisp / span;
        float kneeAdvNorm = 0f;
        int leadKneeIdx = -1;

        if (haveLeftKnee && haveRightKnee)
        {
            kneeAdvNorm = Mathf.Abs(leftDisp - rightDisp) / span;
            leadKneeIdx = leftDisp >= rightDisp ? 25 : 26;
        }
        else if (haveLeftKnee)
        {
            kneeAdvNorm = leftDisp / span;
            leadKneeIdx = 25;
        }
        else
        {
            kneeAdvNorm = rightDisp / span;
            leadKneeIdx = 26;
        }

        float sumDt = 0f;
        int dtN = 0;
        for (int i = tStart; i < winEnd; i++)
        {
            long dm = frames[i + 1].timestampMs - frames[i].timestampMs;
            if (dm <= 0)
                continue;
            sumDt += dm / 1000f;
            dtN++;
        }

        float meanDt = dtN > 0 ? sumDt / dtN : (1f / 30f);
        float thr = Mathf.Max(
            SwingSequenceLeadMinAxisVelAbs,
            SwingSequenceLeadVelShoulderFrac * span / Mathf.Max(meanDt, 1e-4f));

        int hipEvt = FindDebouncedForwardAxisCrossing(
            frames, hipXSm, tStart, pairEnd, thr, SwingSequenceLeadConfirmFrames, rightHandedForehand);

        int armEvt = result.SwingSequenceLeadArmCrossSampleIndex;
        if (armEvt < 0)
        {
            armEvt = FindDebouncedForwardAxisCrossing(
                frames, wristXSm, tStart, pairEnd, thr, SwingSequenceLeadConfirmFrames, rightHandedForehand);
        }

        bool driftsTooEarly = hipEvt >= 0 &&
                              armEvt >= 0 &&
                              hipEvt <= tStart + WeightTransferTooEarlyHipCrossMaxOffset &&
                              armEvt >= hipEvt + WeightTransferTooEarlyArmLeadMinFrames &&
                              hipNorm >= WeightTransferMinHipForwardNorm * 0.6f;

        bool bothKnees = haveLeftKnee && haveRightKnee;
        bool hipForwardEnough = hipNorm >= WeightTransferMinHipForwardNorm;
        bool kneeLeadEnough = kneeAdvNorm >= WeightTransferMinKneeLeadAdvantageNorm;

        WeightTransferKind kind;
        if (!hipForwardEnough)
            kind = WeightTransferKind.StaysBack;
        else if (driftsTooEarly)
            kind = WeightTransferKind.DriftsTooEarly;
        else if (bothKnees)
            kind = kneeLeadEnough ? WeightTransferKind.Good : WeightTransferKind.StaysBack;
        else
            kind = WeightTransferKind.Good;

        result.WeightTransferAnalyzed = true;
        result.WeightTransfer = kind;
        result.WeightTransferHipForwardNorm = hipNorm;
        result.WeightTransferLeadKneeAdvantageNorm = kneeAdvNorm;
        result.WeightTransferLeadKneeIndex = leadKneeIdx;
    }

    static float[] BuildKneeSeries(IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames, int kneeIdx)
    {
        int n = frames.Count;
        var kneeX = new float[n];
        for (int i = 0; i < n; i++)
            kneeX[i] = float.NaN;

        for (int i = 0; i < n; i++)
        {
            var f = frames[i];
            if (f.landmarks == null || f.landmarks.Length <= kneeIdx)
                continue;
            var lh = f.landmarks[23];
            var rh = f.landmarks[24];
            var knee = f.landmarks[kneeIdx];
            float vis = Mathf.Min(knee.visibility, Mathf.Min(lh.visibility, rh.visibility));
            if (vis < MinLandmarkVisibility)
                continue;
            kneeX[i] = knee.x;
        }

        return kneeX;
    }

    static float ForwardAxisPosition(float x, bool rightHandedForehand)
    {
        return rightHandedForehand ? -x : x;
    }

    static bool TryForwardAxisDisplacement(
        float[] xSm,
        int windowStart,
        int windowEnd,
        bool rightHandedForehand,
        out float displacement)
    {
        displacement = 0f;
        if (xSm == null || windowEnd <= windowStart)
            return false;

        int i0 = -1;
        int i1 = -1;
        for (int i = windowStart; i <= windowEnd; i++)
        {
            if (float.IsNaN(xSm[i]))
                continue;
            i0 = i;
            break;
        }

        for (int i = windowEnd; i >= windowStart; i--)
        {
            if (float.IsNaN(xSm[i]))
                continue;
            i1 = i;
            break;
        }

        if (i0 < 0 || i1 < 0 || i1 <= i0)
            return false;

        float p0 = ForwardAxisPosition(xSm[i0], rightHandedForehand);
        float p1 = ForwardAxisPosition(xSm[i1], rightHandedForehand);
        displacement = p1 - p0;
        return true;
    }

    static bool ClampWindowToValidWristSamples(float[] wristXSm, ref int a0, ref int a1)
    {
        int n = wristXSm.Length;
        a0 = Mathf.Clamp(a0, 0, n - 1);
        a1 = Mathf.Clamp(a1, 0, n - 1);
        if (a1 <= a0)
            return false;

        while (a0 < a1 && float.IsNaN(wristXSm[a0])) a0++;
        while (a1 > a0 && float.IsNaN(wristXSm[a1])) a1--;

        return a1 > a0 && !float.IsNaN(wristXSm[a0]) && !float.IsNaN(wristXSm[a1]);
    }

    static float MaxAbsAxisVelocity(
        IReadOnlyList<TennisAnalysisController.PoseFrameSample> frames,
        float[] wristXSm,
        int a0,
        int a1,
        bool rightHandedForehand)
    {
        float maxAbs = 0f;
        for (int i = a0; i < a1; i++)
        {
            float v = AxisVelocity(frames, wristXSm, i, i + 1, rightHandedForehand);
            if (float.IsNaN(v)) continue;
            float av = Mathf.Abs(v);
            if (av > maxAbs) maxAbs = av;
        }
        return maxAbs;
    }

    static void FindActivityWindow(float[] wristSpeed, out int a0, out int a1)
    {
        int n = wristSpeed.Length;
        float maxS = 0f;
        for (int i = 0; i < n; i++)
            if (wristSpeed[i] > maxS) maxS = wristSpeed[i];

        float thr = maxS * WristSpeedActivityFraction;
        if (thr <= 1e-8f)
        {
            a0 = 1;
            a1 = n - 2;
            return;
        }

        a0 = 1;
        a1 = n - 2;
        for (int i = 1; i < n - 1; i++)
        {
            if (wristSpeed[i] >= thr)
            {
                a0 = i;
                break;
            }
        }
        for (int i = n - 2; i >= 1; i--)
        {
            if (wristSpeed[i] >= thr)
            {
                a1 = i;
                break;
            }
        }
    }

    static float SampleAngleDeg(float[] sm, float[] raw, int idx)
    {
        if (idx < 0 || idx >= raw.Length) return float.NaN;
        if (!float.IsNaN(sm[idx])) return sm[idx];
        if (!float.IsNaN(raw[idx])) return raw[idx];
        return float.NaN;
    }

    public static void LogResult(ForehandElbowAnalysisResult r)
    {
        if (!r.HasEnoughData)
        {
            Debug.Log($"[ForehandElbow] Insufficient data: {r.FailureReason}");
            return;
        }

        Debug.Log(
            "[ForehandElbow] Backswing phase (pose frame indices): " + r.ActivityStartIndex + " → " +
            r.BackswingTurnaroundIndex +
            " (inclusive start through turnaround; turnaround is the last frame of the backswing motion).");

        Debug.Log(
            "[ForehandElbow] Backswing elbow OK: " + r.BackswingElbowOk +
            $" ({r.BackswingElbowAngleDeg:F1}°, 3D xyz). " +
            $"Good range: {BackswingGoodMinDeg:F0}°-{BackswingGoodMaxDeg:F0}°. " +
            $"Activity [{r.ActivityStartIndex}-{r.ActivityEndIndex}], turnaround frame {r.BackswingTurnaroundIndex}. " +
            $"Valid frames {r.ValidFrameCount}/{r.TotalFrameCount}.");

        if (!r.TakebackHeightAnalyzed)
        {
            Debug.Log("[ForehandElbow] Take-back height: not analyzed (wrist/hip visibility in take-back window).");
        }
        else
        {
            string path = r.TakebackHeightOk
                ? "HIGH / OK — wrist stayed at or above hip line during take-back"
                : "LOW — wrist dropped below hip line during take-back";
            string endHow = r.TakebackEndByForwardDisplacement
                ? "take-back end from forward x-displacement (debounced)"
                : "take-back end aligned to elbow turnaround (forward threshold not hit first)";
            string heightWin = r.TakebackHeightUsedExtendedWindow
                ? $"height window [{r.ActivityStartIndex}-{r.TakebackHeightEvalEndFrame}] (extended to turnaround; disp end was frame {r.TakebackEndFrame})"
                : $"height window [{r.ActivityStartIndex}-{r.TakebackHeightEvalEndFrame}]";
            Debug.Log(
                "[ForehandElbow] Take-back path: " + path + ". " + endHow + ". " +
                heightWin + ". " +
                $"max wrist-below-hip={r.TakebackWristYMinusHipMetric:F3}, below-count={r.TakebackFramesBelowHipCount}/{r.TakebackAnalyzedFrameCount}, " +
                $"LOW when >= {TakebackLowMinFramesBelowHip} frames are below mid-hip, y-axis mode={(r.YAxisIsUp ? "up" : "down")}.");
        }

        if (r.SwingSequenceLeadAnalyzed)
        {
            string seq = r.SwingSequenceLead switch
            {
                SwingSequenceLeadKind.HipsLead => "hips lead arm (forward initiation)",
                SwingSequenceLeadKind.Simultaneous => "hips and arm start together (within tolerance)",
                SwingSequenceLeadKind.ArmLeads => "arm leads hips (forward initiation)",
                _ => "unknown"
            };
            Debug.Log(
                "[ForehandElbow] Swing sequence (shot report): " + seq +
                $", window [{r.BackswingTurnaroundIndex}-{r.BackswingTurnaroundIndex + SwingSequenceLeadWindowPastTurnaround}], " +
                $"hipCross={r.SwingSequenceLeadHipCrossSampleIndex}, armCross={r.SwingSequenceLeadArmCrossSampleIndex}.");
        }
        else
        {
            Debug.Log("[ForehandElbow] Swing sequence: not analyzed (visibility or no debounced forward spike in window).");
        }

        if (r.WeightTransferAnalyzed)
        {
            string wtLabel = r.WeightTransfer switch
            {
                WeightTransferKind.Good => "GOOD",
                WeightTransferKind.StaysBack => "STAYS BACK",
                WeightTransferKind.DriftsTooEarly => "DRIFTS TOO EARLY",
                _ => "?"
            };
            Debug.Log(
                $"[ForehandElbow] Weight transfer: {wtLabel} (hipForward={r.WeightTransferHipForwardNorm:F3}, " +
                $"kneeLeadAdv={r.WeightTransferLeadKneeAdvantageNorm:F3}, leadKnee={r.WeightTransferLeadKneeIndex}, " +
                $"hip>={WeightTransferMinHipForwardNorm:F2}, kneeAdv>={WeightTransferMinKneeLeadAdvantageNorm:F2}, " +
                $"window [{r.BackswingTurnaroundIndex}-{r.BackswingTurnaroundIndex + SwingSequenceLeadWindowPastTurnaround}]).");
        }
        else
        {
            Debug.Log("[ForehandElbow] Weight transfer: not analyzed (hip/knee visibility in forward window).");
        }
    }
}
