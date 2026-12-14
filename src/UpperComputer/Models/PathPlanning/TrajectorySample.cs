using System;
using System.Collections.Generic;
using UpperComputer.Models;

namespace UpperComputer.Models.PathPlanning
{
    public enum DiagnosticSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    public sealed class PlanDiagnostic
    {
        public DiagnosticSeverity Severity { get; }
        public string Code { get; }
        public string Message { get; }

        public PlanDiagnostic(DiagnosticSeverity severity, string code, string message)
        {
            Severity = severity;
            Code = code ?? string.Empty;
            Message = message ?? string.Empty;
        }
    }

    public sealed class TrajectorySample
    {
        public double TimeMs { get; }
        public double XMm { get; }
        public double YMm { get; }
        public double VxMmPerSec { get; }
        public double VyMmPerSec { get; }
        public double SpeedMmPerSec { get; }
        public double AccelMmPerSec2 { get; }
        public bool IsRapid { get; }

        /// <summary>Index into MotionPlan.OrderedContours, or -1 if untagged (e.g. external hardware log or rapid move).</summary>
        public int ContourIndex { get; }

        public TrajectorySample(
            double timeMs,
            double xMm,
            double yMm,
            double vxMmPerSec,
            double vyMmPerSec,
            double accelMmPerSec2,
            bool isRapid,
            int contourIndex)
        {
            TimeMs = timeMs;
            XMm = xMm;
            YMm = yMm;
            VxMmPerSec = vxMmPerSec;
            VyMmPerSec = vyMmPerSec;
            SpeedMmPerSec = Math.Sqrt(vxMmPerSec * vxMmPerSec + vyMmPerSec * vyMmPerSec);
            AccelMmPerSec2 = accelMmPerSec2;
            IsRapid = isRapid;
            ContourIndex = contourIndex;
        }
    }

    public sealed class BoundsViolation
    {
        public string Source { get; }
        public int ContourIndex { get; }
        public GeoPoint Point { get; }
        public string Axis { get; }
        public double LimitMm { get; }
        public double ActualMm { get; }
        public double OvershootMm { get; }

        public BoundsViolation(
            string source,
            int contourIndex,
            GeoPoint point,
            string axis,
            double limitMm,
            double actualMm,
            double overshootMm)
        {
            Source = source ?? string.Empty;
            ContourIndex = contourIndex;
            Point = new GeoPoint(point.X, point.Y);
            Axis = axis ?? string.Empty;
            LimitMm = limitMm;
            ActualMm = actualMm;
            OvershootMm = overshootMm;
        }
    }

    public sealed class BoundsValidationReport
    {
        public bool IsValid { get { return Violations.Count == 0; } }
        public IReadOnlyList<BoundsViolation> Violations { get; }
        public GeoBounds ActualEnvelope { get; }

        public BoundsValidationReport(IReadOnlyList<BoundsViolation> violations, GeoBounds actualEnvelope)
        {
            Violations = violations ?? new BoundsViolation[0];
            ActualEnvelope = actualEnvelope ?? GeoBounds.Empty;
        }
    }
}
