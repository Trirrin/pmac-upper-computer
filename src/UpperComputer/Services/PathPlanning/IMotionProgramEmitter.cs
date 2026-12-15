using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UpperComputer.Models;
using UpperComputer.Models.PathPlanning;

namespace UpperComputer.Services.PathPlanning
{
    public sealed class ProgramEmitResult
    {
        public bool Success { get; }
        public string ProgramText { get; }
        public IReadOnlyList<string> Errors { get; }

        public ProgramEmitResult(bool success, string programText, IReadOnlyList<string> errors)
        {
            Success = success;
            ProgramText = programText;
            Errors = errors ?? new string[0];
        }
    }

    public interface IMotionProgramEmitter
    {
        string FormatId { get; }
        string FileExtension { get; }
        ProgramEmitResult Emit(MotionPlan plan, PmacEmitOptions options);
    }

    /// <summary>Emits 7-bit ASCII Turbo PMAC motion programs that follow the User Manual rules, behind a hard bounds safety gate.</summary>
    public sealed class PmacProgramEmitter : IMotionProgramEmitter
    {
        public string FormatId { get { return "turbo-pmac-ascii"; } }
        public string FileExtension { get { return ".pmc"; } }

        private enum ActivePmacMode
        {
            None = 0,
            Rapid = 1,
            Linear = 2,
            Circle1 = 3,
            Circle2 = 4,
            Pvt = 5,
            Spline1 = 6
        }

        public ProgramEmitResult Emit(MotionPlan plan, PmacEmitOptions options)
        {
            List<string> errors = new List<string>();
            if (plan == null)
            {
                errors.Add("Motion plan is null.");
                return new ProgramEmitResult(false, null, errors);
            }
            if (plan.Blocks.Count == 0)
            {
                errors.Add("Motion plan contains no motion blocks.");
                return new ProgramEmitResult(false, null, errors);
            }
            if (!plan.Validation.IsValid)
            {
                errors.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "Motion plan violates active stage bounds ({0} violation(s)); export blocked.",
                    plan.Validation.Violations.Count));
                return new ProgramEmitResult(false, null, errors);
            }
            if (plan.HasErrors)
            {
                for (int i = 0; i < plan.Diagnostics.Count; i++)
                {
                    if (plan.Diagnostics[i].Severity == DiagnosticSeverity.Error)
                    {
                        errors.Add(plan.Diagnostics[i].Message);
                    }
                }
                if (errors.Count == 0)
                {
                    errors.Add("Motion plan contains blocking errors; export blocked.");
                }
                return new ProgramEmitResult(false, null, errors);
            }

            PmacEmitOptions emitOpt = options != null ? options.Clone() : new PmacEmitOptions();
            if (emitOpt.ProgramNumber < 1) emitOpt.ProgramNumber = 1;
            if (emitOpt.CoordinateSystem < 1) emitOpt.CoordinateSystem = 1;

            bool blendDisable = plan.RequiresBlendDisable;
            if (blendDisable && !emitOpt.EmitSetupHeader)
            {
                errors.Add("This strategy stops exactly on every block, which needs move blending disabled (Isx92) before the program starts; emit the setup header (EmitSetupHeader).");
                return new ProgramEmitResult(false, null, errors);
            }

            PathPlanningOptions planOpt = plan.Options ?? new PathPlanningOptions();
            StageBounds bounds = plan.ActiveBounds ?? StageBounds.DefaultSoftLimits;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; UpperComputer Motion Program (ASCII)");
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "; Strategy: {0} | Sequencer: {1} | Contours: {2} | Cutting: {3:0.00} mm | Rapid: {4:0.00} mm",
                SanitizeAsciiToken(plan.StrategyId),
                SanitizeAsciiToken(plan.SequencerId),
                plan.Statistics.ContourCount,
                plan.Statistics.CuttingLengthMm,
                plan.Statistics.RapidLengthMm);
            sb.AppendLine();
            sb.AppendFormat(CultureInfo.InvariantCulture, "; Bounds: X[{0:0.00}, {1:0.00}] Y[{2:0.00}, {3:0.00}] mm (1000 cts/mm)",
                bounds.XMinMm,
                bounds.XMaxMm,
                bounds.YMinMm,
                bounds.YMaxMm);
            sb.AppendLine();

            for (int i = 0; i < plan.Diagnostics.Count; i++)
            {
                PlanDiagnostic diag = plan.Diagnostics[i];
                if (diag.Severity == DiagnosticSeverity.Warning)
                {
                    sb.AppendLine("; WARNING [" + SanitizeAsciiToken(diag.Code) + "]: " + AsciiWarningText(diag.Code));
                }
            }

            if (emitOpt.EmitSetupHeader)
            {
                double rapidCtsPerMs = planOpt.RapidSpeedMmPerSec;
                double accelCtsPerMs2 = Math.Max(0.005, planOpt.MaxAccelMmPerSec2 / 1000.0);

                sb.AppendLine("CLOSE");
                sb.AppendFormat(CultureInfo.InvariantCulture, "&{0}", emitOpt.CoordinateSystem);
                sb.AppendLine();
                sb.AppendLine("UNDEFINE ALL");
                sb.AppendLine("#1->1000X");
                sb.AppendLine("#2->1000Y");
                sb.AppendLine("I42=0");
                sb.AppendLine("I5190=1000");
                sb.AppendFormat(CultureInfo.InvariantCulture, "I5113={0}", FormatNum(planOpt.SegmentationTimeMs));
                sb.AppendLine();
                sb.AppendFormat(CultureInfo.InvariantCulture, "I116={0}", FormatNum(rapidCtsPerMs));
                sb.AppendLine();
                sb.AppendFormat(CultureInfo.InvariantCulture, "I216={0}", FormatNum(rapidCtsPerMs));
                sb.AppendLine();
                sb.AppendFormat(CultureInfo.InvariantCulture, "I117={0}", FormatNum(accelCtsPerMs2));
                sb.AppendLine();
                sb.AppendFormat(CultureInfo.InvariantCulture, "I217={0}", FormatNum(accelCtsPerMs2));
                sb.AppendLine();

                // SRM: Isx92 is only acted on when R or S starts a program, so it goes in the setup before the run.
                // Every program sets it, so an aborted exact-stop run cannot leak the setting into the next one.
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0}={1}",
                    CoordinateSystemIVariable(emitOpt.CoordinateSystem, 92),
                    blendDisable ? 1 : 0);
                sb.AppendLine();
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "OPEN PROG {0} CLEAR", emitOpt.ProgramNumber);
            sb.AppendLine();

            if (emitOpt.EmitGatherCommands)
            {
                sb.AppendLine("CMD \"DEL GAT\"");
                sb.AppendLine("CMD \"DEF GAT\"");
                sb.AppendLine("CMD \"GAT\"");
            }

            sb.AppendLine("ABS");
            sb.AppendLine("INC(R)");
            sb.AppendLine("FRAX(X,Y)");
            sb.AppendLine("NORMAL K-1");

            // User Manual p.276: the acceleration time is the minimum time for a blended move segment, and twice
            // that for an exact-stop move. Time-specified micro-segments therefore need TA no longer than their TM.
            int accelTimeMs = planOpt.AccelTimeMs;
            int sCurveTimeMs = planOpt.SCurveTimeMs;
            double? shortestTimedLinearMs = ShortestTimedLinearBlockMs(plan);
            if (shortestTimedLinearMs.HasValue)
            {
                int stopsPerBlock = plan.RequiresBlendDisable ? 2 : 1;
                accelTimeMs = Math.Min(accelTimeMs, Math.Max(2, (int)Math.Floor(shortestTimedLinearMs.Value / stopsPerBlock)));
                sCurveTimeMs = Math.Min(sCurveTimeMs, accelTimeMs / 2);
            }

            sb.AppendFormat(CultureInfo.InvariantCulture, "TA {0}", accelTimeMs);
            sb.AppendLine();
            sb.AppendFormat(CultureInfo.InvariantCulture, "TS {0}", sCurveTimeMs);
            sb.AppendLine();
            sb.AppendFormat(CultureInfo.InvariantCulture, "F {0}", FormatNum(planOpt.FeedrateMmPerSec));
            sb.AppendLine();

            ActivePmacMode mode = ActivePmacMode.None;
            double? activeTmMs = null;
            double? activePvtMs = null;
            double activeFeed = planOpt.FeedrateMmPerSec;
            bool lastWasDwell = false;

            for (int i = 0; i < plan.Blocks.Count; i++)
            {
                MotionBlock block = plan.Blocks[i];
                switch (block.Kind)
                {
                    case MotionBlockKind.Rapid:
                    {
                        if (mode != ActivePmacMode.Rapid)
                        {
                            sb.AppendLine("RAPID");
                            mode = ActivePmacMode.Rapid;
                            activeTmMs = null;
                            activePvtMs = null;
                        }
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "X {0} Y {1}",
                            FormatCoord(block.End.X),
                            FormatCoord(block.End.Y));
                        sb.AppendLine();
                        lastWasDwell = false;
                        break;
                    }

                    case MotionBlockKind.Dwell:
                    {
                        DwellBlock dwell = (DwellBlock)block;
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "DWELL {0}",
                            FormatNum(dwell.DwellTimeMs));
                        sb.AppendLine();
                        mode = ActivePmacMode.None;
                        activeTmMs = null;
                        activePvtMs = null;
                        lastWasDwell = true;
                        break;
                    }

                    case MotionBlockKind.Linear:
                    {
                        LinearBlock lin = (LinearBlock)block;
                        if (mode != ActivePmacMode.Linear)
                        {
                            sb.AppendLine("LINEAR");
                            mode = ActivePmacMode.Linear;
                            activePvtMs = null;
                        }

                        if (lin.MoveTimeMs.HasValue)
                        {
                            double tm = Math.Max(0.1, lin.MoveTimeMs.Value);
                            if (!activeTmMs.HasValue || Math.Abs(activeTmMs.Value - tm) > 1e-3)
                            {
                                sb.AppendFormat(CultureInfo.InvariantCulture, "TM {0}", FormatTime(tm));
                                sb.AppendLine();
                                activeTmMs = tm;
                            }
                        }
                        else
                        {
                            if (activeTmMs.HasValue || Math.Abs(activeFeed - lin.FeedrateMmPerSec) > 1e-4)
                            {
                                sb.AppendFormat(CultureInfo.InvariantCulture, "F {0}", FormatNum(lin.FeedrateMmPerSec));
                                sb.AppendLine();
                                activeFeed = lin.FeedrateMmPerSec;
                                activeTmMs = null;
                            }
                        }

                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "X {0} Y {1}",
                            FormatCoord(lin.End.X),
                            FormatCoord(lin.End.Y));
                        sb.AppendLine();
                        lastWasDwell = false;
                        break;
                    }

                    case MotionBlockKind.Arc:
                    {
                        ArcBlock arc = (ArcBlock)block;
                        ActivePmacMode arcMode = arc.IsClockwiseInMachine ? ActivePmacMode.Circle1 : ActivePmacMode.Circle2;
                        if (mode != arcMode)
                        {
                            sb.AppendLine(arc.IsClockwiseInMachine ? "CIRCLE1" : "CIRCLE2");
                            mode = arcMode;
                            activePvtMs = null;
                        }
                        if (activeTmMs.HasValue || Math.Abs(activeFeed - arc.FeedrateMmPerSec) > 1e-4)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "F {0}", FormatNum(arc.FeedrateMmPerSec));
                            sb.AppendLine();
                            activeFeed = arc.FeedrateMmPerSec;
                            activeTmMs = null;
                        }
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "X {0} Y {1} I {2} J {3}",
                            FormatCoord(arc.End.X),
                            FormatCoord(arc.End.Y),
                            FormatCoord(arc.CenterOffsetI),
                            FormatCoord(arc.CenterOffsetJ));
                        sb.AppendLine();
                        lastWasDwell = false;
                        break;
                    }

                    case MotionBlockKind.Pvt:
                    {
                        PvtBlock pvt = (PvtBlock)block;
                        if (mode != ActivePmacMode.Pvt || !activePvtMs.HasValue || Math.Abs(activePvtMs.Value - pvt.TimeMs) > 1e-3)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "PVT {0}", FormatTime(pvt.TimeMs));
                            sb.AppendLine();
                            mode = ActivePmacMode.Pvt;
                            activePvtMs = pvt.TimeMs;
                            activeTmMs = null;
                        }

                        double vx = pvt.IsChainEnd || Math.Abs(pvt.EndVelocityMmPerSec.X) < 1e-6 ? 0.0 : pvt.EndVelocityMmPerSec.X;
                        double vy = pvt.IsChainEnd || Math.Abs(pvt.EndVelocityMmPerSec.Y) < 1e-6 ? 0.0 : pvt.EndVelocityMmPerSec.Y;

                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "X {0}:{1} Y {2}:{3}",
                            FormatCoord(pvt.End.X),
                            FormatVel(vx),
                            FormatCoord(pvt.End.Y),
                            FormatVel(vy));
                        sb.AppendLine();
                        lastWasDwell = false;
                        break;
                    }

                    case MotionBlockKind.Spline:
                    {
                        SplineBlock sp = (SplineBlock)block;
                        if (mode != ActivePmacMode.Spline1)
                        {
                            sb.AppendLine("SPLINE1");
                            mode = ActivePmacMode.Spline1;
                            activePvtMs = null;
                            activeTmMs = null;
                        }
                        if (!activeTmMs.HasValue || Math.Abs(activeTmMs.Value - sp.SegmentTimeMs) > 1e-3)
                        {
                            sb.AppendFormat(CultureInfo.InvariantCulture, "TM {0}", FormatTime(sp.SegmentTimeMs));
                            sb.AppendLine();
                            activeTmMs = sp.SegmentTimeMs;
                        }
                        sb.AppendFormat(
                            CultureInfo.InvariantCulture,
                            "X {0} Y {1}",
                            FormatCoord(sp.ProgrammedPoint.X),
                            FormatCoord(sp.ProgrammedPoint.Y));
                        sb.AppendLine();
                        lastWasDwell = false;
                        break;
                    }
                }
            }

            if (!lastWasDwell)
            {
                sb.AppendLine("DWELL 0");
            }

            if (blendDisable)
            {
                // A run that reaches the end leaves blending on for whatever runs next.
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0}=0",
                    CoordinateSystemIVariable(emitOpt.CoordinateSystem, 92));
                sb.AppendLine();
            }

            if (emitOpt.ReturnToOriginAtEnd && bounds.Contains(0.0, 0.0))
            {
                sb.AppendLine("RAPID");
                sb.AppendLine("X 0 Y 0");
                sb.AppendLine("DWELL 0");
            }

            if (emitOpt.EmitGatherCommands)
            {
                sb.AppendLine("CMD \"END GAT\"");
            }

            sb.AppendLine("CLOSE");

            string text = sb.ToString();
            IReadOnlyList<string> validationErrors = PmacProgramValidator.Validate(text, emitOpt);
            if (validationErrors.Count > 0)
            {
                return new ProgramEmitResult(false, null, validationErrors);
            }

            return new ProgramEmitResult(true, text, new string[0]);
        }

        /// <summary>
        /// Address of I-variable <paramref name="number"/> of coordinate system <paramref name="coordinateSystem"/>:
        /// I5xnn for systems 1-9, I6(x-10)nn for 10-16 (SRM, I-variable map). I192 would be motor 1's Ixx92.
        /// </summary>
        private static string CoordinateSystemIVariable(int coordinateSystem, int number)
        {
            if (coordinateSystem < 1 || coordinateSystem > 16)
            {
                throw new ArgumentOutOfRangeException(
                    "coordinateSystem",
                    coordinateSystem,
                    "Turbo PMAC has coordinate systems 1 to 16.");
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                coordinateSystem <= 9 ? "I5{0}{1:00}" : "I6{0}{1:00}",
                coordinateSystem <= 9 ? coordinateSystem : coordinateSystem - 10,
                number);
        }

        private static double? ShortestTimedLinearBlockMs(MotionPlan plan)
        {
            double? shortest = null;
            for (int i = 0; i < plan.Blocks.Count; i++)
            {
                LinearBlock linear = plan.Blocks[i] as LinearBlock;
                if (linear == null || !linear.MoveTimeMs.HasValue)
                {
                    continue;
                }
                double tm = linear.MoveTimeMs.Value;
                if (tm > 0.0 && (!shortest.HasValue || tm < shortest.Value))
                {
                    shortest = tm;
                }
            }
            return shortest;
        }

        private static string AsciiWarningText(string code)
        {
            if (string.Equals(code, "SHORT_BLOCK_TIME", StringComparison.Ordinal))
            {
                return "A block time is below the safe minimum; PMAC may abort the program for insufficient move calculation time (User Manual p.340).";
            }
            if (string.Equals(code, "MARGIN_CLAMPED", StringComparison.Ordinal))
            {
                return "The requested safety margin exceeded the stage size and was clamped to zero.";
            }
            return "See the path-planning diagnostics in UpperComputer.";
        }

        private static string FormatCoord(double value)
        {
            if (Math.Abs(value) < 5e-5)
            {
                value = 0.0;
            }
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }

        private static string FormatVel(double value)
        {
            if (Math.Abs(value) < 5e-4)
            {
                return "0";
            }
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string FormatTime(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string FormatNum(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string SanitizeAsciiToken(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "unknown";
            }
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                sb.Append(ch >= 32 && ch <= 126 ? ch : '_');
            }
            return sb.ToString();
        }
    }

    /// <summary>Checks emitted Turbo PMAC ASCII program text for the syntax and timing invariants the emitter must satisfy.</summary>
    public static class PmacProgramValidator
    {
        public static IReadOnlyList<string> Validate(string programText, PmacEmitOptions options)
        {
            List<string> errors = new List<string>();
            if (string.IsNullOrWhiteSpace(programText))
            {
                errors.Add("Program text is empty.");
                return errors;
            }

            for (int i = 0; i < programText.Length; i++)
            {
                if (programText[i] > 127)
                {
                    errors.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "Non-ASCII character (U+{0:X4}) detected at index {1}.",
                        (int)programText[i],
                        i));
                    break;
                }
            }

            string[] lines = programText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            bool inProgram = false;
            int openProgCount = 0;
            int programCloseCount = 0;
            bool hasAxis1Scale = false;
            bool hasAxis2Scale = false;
            double? i5113Value = null;
            double? headerTaMs = null;
            bool usesCircle = false;
            bool hasTimingBeforeCut = false;
            bool inCuttingMode = false;
            bool inPvtMode = false;
            bool inSplineMode = false;
            string lastPvtMoveLine = null;
            bool lastMoveWasDwellOrRapid = true;

            for (int idx = 0; idx < lines.Length; idx++)
            {
                string raw = lines[idx].Trim();
                if (raw.Length == 0 || raw.StartsWith(";", StringComparison.Ordinal))
                {
                    continue;
                }

                if (raw.IndexOf("NaN", StringComparison.OrdinalIgnoreCase) >= 0
                    || raw.IndexOf("Infinity", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    errors.Add("Line " + (idx + 1) + " contains NaN or Infinity.");
                }

                if (raw.Equals("#1->1000X", StringComparison.OrdinalIgnoreCase))
                {
                    hasAxis1Scale = true;
                }
                else if (raw.Equals("#2->1000Y", StringComparison.OrdinalIgnoreCase))
                {
                    hasAxis2Scale = true;
                }
                else if (raw.StartsWith("I5113=", StringComparison.OrdinalIgnoreCase))
                {
                    double val;
                    if (double.TryParse(raw.Substring(6).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out val))
                    {
                        i5113Value = val;
                    }
                }

                if (raw.StartsWith("OPEN PROG ", StringComparison.OrdinalIgnoreCase))
                {
                    openProgCount++;
                    inProgram = true;
                    continue;
                }

                if (raw.Equals("CLOSE", StringComparison.OrdinalIgnoreCase))
                {
                    if (inProgram)
                    {
                        if (inPvtMode && lastPvtMoveLine != null && !IsZeroVelocityPvtLine(lastPvtMoveLine))
                        {
                            errors.Add("PVT chain closed without zero end velocity (:0).");
                        }
                        if (!lastMoveWasDwellOrRapid)
                        {
                            errors.Add("Program ended without DWELL 0 after cutting move.");
                        }
                        programCloseCount++;
                        inProgram = false;
                    }
                    continue;
                }

                if (!inProgram)
                {
                    continue;
                }

                if (raw.StartsWith("F ", StringComparison.OrdinalIgnoreCase))
                {
                    hasTimingBeforeCut = true;
                }
                else if (raw.StartsWith("TA ", StringComparison.OrdinalIgnoreCase))
                {
                    double ta;
                    if (double.TryParse(raw.Substring(3).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out ta))
                    {
                        headerTaMs = ta;
                    }
                }
                else if (raw.StartsWith("TM ", StringComparison.OrdinalIgnoreCase))
                {
                    hasTimingBeforeCut = true;
                    double tm;
                    if (double.TryParse(raw.Substring(3).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out tm))
                    {
                        if (inSplineMode && (tm <= 0.0 || tm > 4096.0))
                        {
                            errors.Add("SPLINE1 TM out of (0, 4096] ms at line " + (idx + 1) + ".");
                        }
                        if (inCuttingMode && !inSplineMode && !inPvtMode && headerTaMs.HasValue && tm < headerTaMs.Value)
                        {
                            // User Manual p.276: a time-specified segment shorter than the acceleration time is
                            // executed in acceleration time, so the programmed timing would silently be ignored.
                            errors.Add("LINEAR TM shorter than TA at line " + (idx + 1) + " (minimum move time rule).");
                        }
                    }
                }
                else if (raw.StartsWith("PVT ", StringComparison.OrdinalIgnoreCase))
                {
                    hasTimingBeforeCut = true;
                    inCuttingMode = true;
                    inPvtMode = true;
                    inSplineMode = false;
                    double pvtMs;
                    if (!double.TryParse(raw.Substring(4).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out pvtMs)
                        || pvtMs <= 0.0
                        || pvtMs > 4096.0)
                    {
                        errors.Add("PVT segment time out of (0, 4096] ms at line " + (idx + 1) + ".");
                    }
                }
                else if (raw.Equals("SPLINE1", StringComparison.OrdinalIgnoreCase))
                {
                    inCuttingMode = true;
                    inSplineMode = true;
                    inPvtMode = false;
                }
                else if (raw.Equals("LINEAR", StringComparison.OrdinalIgnoreCase))
                {
                    inCuttingMode = true;
                    inSplineMode = false;
                    inPvtMode = false;
                }
                else if (raw.Equals("CIRCLE1", StringComparison.OrdinalIgnoreCase)
                    || raw.Equals("CIRCLE2", StringComparison.OrdinalIgnoreCase))
                {
                    usesCircle = true;
                    inCuttingMode = true;
                    inSplineMode = false;
                    inPvtMode = false;
                }
                else if (raw.Equals("RAPID", StringComparison.OrdinalIgnoreCase))
                {
                    if (inPvtMode && lastPvtMoveLine != null && !IsZeroVelocityPvtLine(lastPvtMoveLine))
                    {
                        errors.Add("PVT chain exited to RAPID without zero end velocity (:0) before line " + (idx + 1) + ".");
                    }
                    inCuttingMode = false;
                    inPvtMode = false;
                    inSplineMode = false;
                    lastPvtMoveLine = null;
                }
                else if (raw.StartsWith("DWELL", StringComparison.OrdinalIgnoreCase))
                {
                    if (inPvtMode && lastPvtMoveLine != null && !IsZeroVelocityPvtLine(lastPvtMoveLine))
                    {
                        errors.Add("PVT chain ended at DWELL without zero end velocity (:0) before line " + (idx + 1) + ".");
                    }
                    inPvtMode = false;
                    inSplineMode = false;
                    inCuttingMode = false;
                    lastPvtMoveLine = null;
                    lastMoveWasDwellOrRapid = true;
                }
                else if (raw.StartsWith("X ", StringComparison.OrdinalIgnoreCase))
                {
                    if (inCuttingMode)
                    {
                        if (!hasTimingBeforeCut)
                        {
                            errors.Add("Cutting move at line " + (idx + 1) + " appears before explicit F/TM/PVT.");
                        }
                        lastMoveWasDwellOrRapid = false;
                        if (inPvtMode)
                        {
                            lastPvtMoveLine = raw;
                        }
                    }
                    else
                    {
                        lastMoveWasDwellOrRapid = true;
                    }
                }
            }

            if (openProgCount == 0 || openProgCount != programCloseCount)
            {
                errors.Add("Unbalanced OPEN PROG / CLOSE blocks.");
            }

            bool expectHeader = options == null || options.EmitSetupHeader;
            if (expectHeader)
            {
                if (!hasAxis1Scale || !hasAxis2Scale)
                {
                    errors.Add("Missing required #1->1000X or #2->1000Y axis scale definitions.");
                }
                if (usesCircle && (!i5113Value.HasValue || i5113Value.Value <= 0.0))
                {
                    errors.Add("CIRCLE1/CIRCLE2 emitted without I5113 > 0.");
                }
            }

            return errors;
        }

        private static bool IsZeroVelocityPvtLine(string line)
        {
            // Expected format: "X <pos>:0 Y <pos>:0"
            string[] tokens = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int velTokens = 0;
            for (int i = 0; i < tokens.Length; i++)
            {
                int colon = tokens[i].IndexOf(':');
                if (colon >= 0 && colon < tokens[i].Length - 1)
                {
                    velTokens++;
                    double v;
                    if (!double.TryParse(tokens[i].Substring(colon + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                        || Math.Abs(v) > 1e-6)
                    {
                        return false;
                    }
                }
            }
            return velTokens >= 2;
        }
    }
}
