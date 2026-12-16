namespace UpperComputer.Models
{
    /// <summary>PMAC controller status; null fields indicate unavailable data.</summary>
    public class MachineStatus
    {
        public double? PosX { get; set; }
        public double? PosY { get; set; }
        public bool? IsHomed { get; set; }

        /// <summary>
        /// P3000, the state of homing PLC 14: 0 idle, 1 start requested, 10 running, 100 complete, and 900 plus
        /// the fault code (P3007) once a cycle has failed or been aborted (see PmacHomingCycle).
        /// Null when it cannot be read.
        /// </summary>
        public int? HomingState { get; set; }
        public string AlarmText { get; set; }
        public string ConnectionText { get; set; }

        public MachineStatus()
        {
            AlarmText = "N/A";
            ConnectionText = "未连接";
        }
    }
}
