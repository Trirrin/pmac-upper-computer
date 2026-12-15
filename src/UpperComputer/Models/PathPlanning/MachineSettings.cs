using System;
using System.Runtime.Serialization;

namespace UpperComputer.Models.PathPlanning
{
    /// <summary>
    /// The plan options that describe the stage rather than the drawing: what every program writes to the
    /// controller and the blending it asks for. The workbench keeps them from one drawing to the next;
    /// the other <see cref="PathPlanningOptions"/> are chosen per drawing.
    /// </summary>
    [DataContract]
    public sealed class MachineSettings
    {
        /// <summary>Maps CAD +Y up to the stage's #2+ down direction.</summary>
        [DataMember]
        public bool InvertY { get; set; }

        [DataMember]
        public double MaxAccelMmPerSec2 { get; set; }

        [DataMember]
        public int AccelTimeMs { get; set; }

        [DataMember]
        public int SCurveTimeMs { get; set; }

        /// <summary>Segmentation time; the setup header writes it to I5113.</summary>
        [DataMember]
        public double SegmentationTimeMs { get; set; }

        /// <summary>The values a new installation starts from: the defaults of <see cref="PathPlanningOptions"/>.</summary>
        public MachineSettings()
        {
            TakeDefaults();
        }

        /// <summary>
        /// The serializer builds the object without calling a constructor, so the defaults are put in again
        /// before the file's values: a setting the file leaves out keeps its default.
        /// </summary>
        [OnDeserializing]
        private void TakeDefaults(StreamingContext context)
        {
            TakeDefaults();
        }

        public void ApplyTo(PathPlanningOptions options)
        {
            if (options == null) throw new ArgumentNullException("options");
            options.Mapping.InvertY = InvertY;
            options.MaxAccelMmPerSec2 = MaxAccelMmPerSec2;
            options.AccelTimeMs = AccelTimeMs;
            options.SCurveTimeMs = SCurveTimeMs;
            options.SegmentationTimeMs = SegmentationTimeMs;
        }

        private void TakeDefaults()
        {
            PathPlanningOptions defaults = new PathPlanningOptions();
            InvertY = defaults.Mapping.InvertY;
            MaxAccelMmPerSec2 = defaults.MaxAccelMmPerSec2;
            AccelTimeMs = defaults.AccelTimeMs;
            SCurveTimeMs = defaults.SCurveTimeMs;
            SegmentationTimeMs = defaults.SegmentationTimeMs;
        }
    }
}
