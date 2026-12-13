namespace UpperComputer.Models
{
    /// <summary>PMAC controller status; null fields indicate unavailable data.</summary>
    public class MachineStatus
    {
        public double? PosX { get; set; }
        public double? PosY { get; set; }
        public bool? IsHomed { get; set; }
        public string AlarmText { get; set; }
        public string ConnectionText { get; set; }

        public MachineStatus()
        {
            AlarmText = "N/A";
            ConnectionText = "未连接";
        }
    }
}
