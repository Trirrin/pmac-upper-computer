namespace UpperComputer.Models
{
    /// <summary>下位机运行状态（上位机轮询后刷新到状态栏）。</summary>
    public class MachineStatus
    {
        public double PosX { get; set; }
        public double PosY { get; set; }
        public bool IsHomed { get; set; }
        public string AlarmText { get; set; }
        public string ConnectionText { get; set; }

        public MachineStatus()
        {
            AlarmText = "无";
            ConnectionText = "未连接";
        }
    }
}
